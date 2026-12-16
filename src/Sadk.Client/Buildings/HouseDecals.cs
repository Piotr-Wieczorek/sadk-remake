using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Gltf;
using Sadk.Presentation.Assets;
using Sadk.Presentation.Rendering;
using Core.Game.Rendering.Terrain;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// The scene side of the ground decals the original's <c>HouseDecalRenderer</c> draws (sadk-resurrected
/// docs/sim/rendering.md §3.9 "Ground decal"): reading a decal mesh from its model file, laying it on the drawn terrain on
/// a worker (<see cref="GroundDecal.Build"/>), and the node that draws it. Shared by the buildings' decals and the decal
/// sets of other owners (<see cref="HouseDecalSet{TKey}"/>).
/// </summary>
public static class DecalMeshes
{
    /// <summary>
    /// The group every caller of <c>HouseDecalRenderer::AddDecal</c> S 006b4400 names (the string S 007fa7e4): the decal
    /// mesh of a building's <c>mesh</c> file (<c>Building::ctor</c> S 006ac810) and of a harbour place's decal file
    /// (<c>Harborplace::ctor</c> S 006db7a0).
    /// </summary>
    public const string GroundMesh = "GROUND";

    /// <summary>
    /// The decal mesh of a model file (<c>HouseDecalRenderer::GetOrLoadMesh</c> S 006b4240 loads the file and keeps the
    /// mesh of the named group): its triangles in model space, three positions per triangle, their first texture
    /// coordinates, their normals (a mesh without normals has (0, 1, 0), as <c>TriangleList::AddMeshTransformed</c>
    /// S 0076e530 takes <c>g_DefaultMeshNormal</c> S 00882864), and the path of its first indexed primitive's diffuse
    /// texture (else that primitive's first texture; null without one). Null when the file has no such mesh or it is empty.
    /// </summary>
    public static (Vector3[] Positions, Vector2[] Uvs, Vector3[] Normals, string? Texture)? Read(SadkModel model, string meshName = GroundMesh)
    {
        if (model.FindMesh(meshName) is not { } g || g.VertexCount == 0) return null;
        var prim = g.Primitives.FirstOrDefault(p => p.Indices.Length > 0);
        var path = prim?.Material?.Texture(SadkTextureUsage.DiffuseColor)?.Path ?? prim?.Material?.Textures.FirstOrDefault()?.Path;
        var uv0 = g.TexCoords.Count > 0 ? g.TexCoords[0] : new System.Numerics.Vector2[g.VertexCount];
        var pos = new List<Vector3>();
        var uvs = new List<Vector2>();
        var nrm = new List<Vector3>();
        foreach (var p in g.Primitives)
            foreach (var i in p.Indices)
            {
                pos.Add(new Vector3(g.Positions[i].X, g.Positions[i].Y, g.Positions[i].Z));
                uvs.Add(new Vector2(uv0[i].X, uv0[i].Y));
                nrm.Add(g.Normals is { } gn ? new Vector3(gn[i].X, gn[i].Y, gn[i].Z) : Vector3.Up);
            }
        return (pos.ToArray(), uvs.ToArray(), nrm.ToArray(), path);
    }

    /// <summary>
    /// Lays a decal mesh placed by <paramref name="toWorld"/> (its owner's world matrix, which <c>HouseDecal::ctor</c>
    /// S 006da650 hands to <c>GroundDecalMesh::Build</c> S 006da2a0) on the finest level of a terrain detail, on the renderer's
    /// workers (renderer.md §13, <see cref="WorkerJob{T}"/>). The mesh is cut by the original's terrain triangles under its world box with their unpacked
    /// vertex normals (<see cref="TerrainGrid.CollectTriangles"/>). Where the finest level is the fine grid (the faithful and
    /// the lowest refined detail: the drawn terrain is flat between the samples) each clipped vertex takes the height the
    /// original's <c>TerrainGrid::SampleHeightAndNormal</c> S 00687e60 gives at it (<see cref="TerrainGrid.SampleHeight"/>;
    /// where it finds no triangle the vertex keeps its height); a finer level's pieces are cut along its lattice and laid on
    /// it (<see cref="TerrainSurface.LevelHeight"/>). Each vertex carries how far every level of the chain lies from the one it
    /// was laid on (<see cref="GroundLevels"/>, <see cref="DecalGeometry.Levels"/>), so the decal shader moves it onto the level
    /// the terrain draws under it, as the streets'. The mesh's normals are turned by the
    /// matrix's 3 × 3, not renormalised (<c>TriangleList::AddMeshTransformed</c> S 0076e530). <paramref name="clip"/>
    /// <see cref="DecalClipMode.Vertical"/> (the remake's setting) stands the edge planes upright (<see cref="Ground"/>);
    /// everything else stays the original's. <paramref name="elapsed"/> gets the Stopwatch ticks the laying took.
    /// </summary>
    public static WorkerJob<DecalGeometry> LayOnWorker(MapData map, TerrainDetail detail, DecalClipMode clip, IReadOnlyList<Vector3> positions,
        Vector2[] uvs, IReadOnlyList<Vector3> normals, Transform3D toWorld, Action<long>? elapsed = null)
    {
        var g = map.Geometry;
        var chain = TerrainLodChain.For(detail, map.Settings.LandscapeLodDistance, g.StepX, g.StepZ);
        var world = positions.Select(p => toWorld * p).ToArray();
        var turned = normals.Select(n => toWorld.Basis * n).ToArray();
        var box = positions.Count > 0 ? GroundDecal.WorldBox(positions, toWorld) : new Aabb();
        return WorkerJob<DecalGeometry>.Start(GodotTerrainWorkers.Shared, "ground decal", () =>
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            var geometry = Lay(g, chain, clip, world, uvs, turned, box);
            elapsed?.Invoke(System.Diagnostics.Stopwatch.GetTimestamp() - start);
            return geometry;
        });
    }

    /// <summary>
    /// <see cref="LayOnWorker"/>'s laying on the calling thread: the decal's world positions (<paramref name="world"/>, three per
    /// triangle), texture coordinates, normals turned by the world matrix's 3 × 3 and world box, laid on the chain's finest
    /// level with every level's offsets. Thread-safe: it reads the geometry only.
    /// </summary>
    public static DecalGeometry Lay(MapGeometry g, TerrainLodChain chain, DecalClipMode clip, IReadOnlyList<Vector3> world,
        IReadOnlyList<Vector2> uvs, IReadOnlyList<Vector3> turned, Aabb box)
    {
        int finest = chain.Resolutions[0];
        var mode = chain.Mode;
        var surface = g.Surface;
        var lattice = finest == TerrainLayer.FineResolution ? null : Lattice(surface, finest);
        Func<Vector3, float> height = finest == TerrainLayer.FineResolution
            ? p => TerrainGrid.SampleHeight(g, p) ?? p.Y
            : p => LevelHeight(surface, finest, mode, p);
        var geometry = GroundDecal.Build(world, uvs, new DecalGround(
            b => Ground(TerrainGrid.CollectTriangles(g, b), clip),
            height,
            (x, z) => { var nn = surface.NormalAt(x, z, mode); return new Vector3(nn.X, nn.Y, nn.Z); },
            lattice), turned, box);
        return geometry with { Levels = LevelsOf(g, chain, geometry.Positions) };
    }

    /// <summary>
    /// What the vertices of a decal laid on the chain's finest level carry to follow the level drawn under them
    /// (<see cref="GroundLevels.At"/>): each level's offset taken from the finest level's, where the vertex lies. Thread-safe.
    /// </summary>
    public static GroundLevelArrays LevelsOf(MapGeometry g, TerrainLodChain chain, IReadOnlyList<Vector3> positions)
    {
        var levels = new GroundLevelArrays(positions.Count);
        for (int i = 0; i < positions.Count; i++)
        {
            var p = positions[i];
            var v = g.LevelsAt(chain, p.X, p.Z);
            float laid = v.Offsets.X;
            levels.Set(i, v with
            {
                Offsets = v.Offsets - new System.Numerics.Vector4(laid),
                Extra = v.Extra with { X = v.Extra.X - laid },
            });
        }
        return levels;
    }

    // the height of a terrain level at a point, as the terrain draws it
    static float LevelHeight(TerrainSurface surface, int resolution, SurfaceMode mode, Vector3 p)
    {
        Span<System.Numerics.Vector2> corners = stackalloc System.Numerics.Vector2[3];
        Span<float> weights = stackalloc float[3];
        return surface.LevelHeight(surface.ToGrid(p.X, p.Z), resolution, mode, corners, weights);
    }

    /// <summary>
    /// The owner's decal box (the mesh placed by <paramref name="toWorld"/>, in x and z) claimed as ground the refined terrain
    /// keeps (<see cref="KeptGround"/>, renderer.md §10.3): the house on it stands at its levelled height samples, which the
    /// levels coarser than the fine grid do not keep. A decal without triangles claims nothing.
    /// </summary>
    public static void Claim(MapData map, object owner, IReadOnlyList<Vector3> positions, Transform3D toWorld)
    {
        if (positions.Count == 0) { map.KeptGround.Release(owner); return; }
        var box = GroundDecal.WorldBox(positions, toWorld);
        map.KeptGround.Claim(owner, new KeptGround.Area(box.Position.X, box.Position.Z, box.End.X, box.End.Z));
    }

    /// <summary>
    /// The owner's decal shape, with the alpha of its <paramref name="texture"/>, claimed as ground that cuts the streets off
    /// (<see cref="PlotCover"/>, renderer.md §8.2): the plots of building sites and harbour places. A decal without triangles
    /// or a texture without a picture covers nothing.
    /// </summary>
    public static void CoverStreets(MapData map, object owner, IReadOnlyList<Vector3> positions, IReadOnlyList<Vector2> uvs,
        Transform3D toWorld, Texture2D texture)
    {
        if (positions.Count == 0 || map.PlotCover.AlphaOf(texture) is not { } alpha) { map.PlotCover.Release(owner); return; }
        var corners = positions.Select(p => toWorld * p).Select(p => new Vector2(p.X, p.Z)).ToArray();
        map.PlotCover.Claim(owner, new PlotCover.Shape(corners, uvs.ToArray(), alpha));
    }

    /// <summary>
    /// The owner's decal lets its claims go (<see cref="Claim"/>, <see cref="CoverStreets"/>).
    /// </summary>
    public static void Release(MapData map, object owner)
    {
        map.KeptGround.Release(owner);
        map.PlotCover.Release(owner);
    }

    /// <summary>
    /// The lattice of a terrain level <paramref name="resolution"/> times finer than the cells along a cell triangle's edge
    /// (<see cref="TerrainSurface.LevelHeight"/>), as lines in Godot's x, z: across the rows (the grid row), and along the
    /// lattice's two slanted directions (the grid column minus and plus half the row).
    /// </summary>
    public static DecalLattice Lattice(TerrainSurface s, int resolution)
    {
        // grid column u = (x − originX) / stepX, grid row = (−z − originZ) / stepZ
        var row = new Vector3(0, -1 / s.StepZ, -s.OriginZ / s.StepZ);
        var u = new Vector3(1 / s.StepX, 0, -s.OriginX / s.StepX);
        return new DecalLattice(row, u - row / 2, u + row / 2, 4f / resolution);
    }

    /// <summary>
    /// The terrain triangles a decal is cut by under a clip mode: <see cref="DecalClipMode.Original"/> as collected (the edge
    /// planes lean along the packed vertex normals, <c>TriangleListNode::BuildEdgePlanes</c> S 006ed590);
    /// <see cref="DecalClipMode.Vertical"/> with every vertex normal (0, 1, 0), so each edge plane passes through the edge and
    /// the point one unit above its middle and stands upright: the pieces lie inside their triangles in x, z and tile the decal.
    /// </summary>
    public static IReadOnlyList<DecalTerrainTriangle> Ground(List<DecalTerrainTriangle> triangles, DecalClipMode clip)
    {
        if (clip == DecalClipMode.Original) return triangles;
        for (int i = 0; i < triangles.Count; i++)
            triangles[i] = triangles[i] with { NA = Vector3.Up, NB = Vector3.Up, NC = Vector3.Up };
        return triangles;
    }

    /// <summary>
    /// The node that draws a laid decal (indexed): its positions are in world space (so it is top level), its levels in <c>CUSTOM0</c>
    /// to <c>CUSTOM3</c> (<see cref="GroundLevelMeshes"/>), on the objects' render layer, casting no shadow; null when the
    /// decal has no triangle.
    /// </summary>
    public static MeshInstance3D? Node(DecalGeometry geometry, Material material, string name)
    {
        if (geometry.TriangleCount == 0) return null;
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = geometry.Positions;
        arrays[(int)Mesh.ArrayType.Normal] = geometry.Normals;
        arrays[(int)Mesh.ArrayType.TexUV] = geometry.Uvs;
        arrays[(int)Mesh.ArrayType.Index] = geometry.Indices;
        var flags = (Mesh.ArrayFormat)0;
        var (below, above) = geometry.Levels is { } levels ? GroundLevelMeshes.Add(arrays, levels, ref flags) : (0f, 0f);
        var mesh = new ArrayMesh { ResourceName = name };
        MeshSurfaces.Add(mesh, Mesh.PrimitiveType.Triangles, arrays, flags);
        mesh.SurfaceSetMaterial(0, material);
        GroundLevelMeshes.Grow(mesh, below, above);
        return new MeshInstance3D
        {
            Name = "Decal", Mesh = mesh, Layers = RenderLayers.Objects, TopLevel = true,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }
}

/// <summary>
/// A ground decal's mesh: the <c>GROUND</c> triangles of a model file in model space (positions, texture coordinates and
/// normals, three per triangle), the texture whose alpha says how much of the ground the plot covers
/// (<see cref="PlotCover"/>), and the material it is drawn with.
/// </summary>
public sealed record HouseDecalMesh(Vector3[] Positions, Vector2[] Uvs, Vector3[] Normals, Texture2D Texture, Material Material);

/// <summary>
/// Ground decals, the original's <c>HouseDecalRenderer</c> (S 006b4400 <c>AddDecal</c>, S 006b3e00 <c>RemoveDecal</c>,
/// S 006b3fe0 <c>Render</c>): each owner key holds one decal, a <c>GROUND</c> mesh placed by the owner's world matrix and laid
/// on the drawn terrain on a worker; the old decal is drawn until a new one is there where it is laid again. The mesh is the
/// owner's (<see cref="Put"/>: a building's type has it resolved) or a model file's (<see cref="Add"/>), loaded once per file
/// (<c>GetOrLoadMesh</c> S 006b4240); a file that does not load gives no decal (reported once), as <c>AddDecal</c> then
/// returns none. Every decal claims its ground as ground the refined terrain keeps (<see cref="DecalMeshes.Claim"/>), and
/// an owner whose plot cuts the streets off claims its shape for that (<see cref="DecalMeshes.CoverStreets"/>). The
/// original draws every decal of the renderer, culled only by the view frustum, with <c>house_decal.fx</c> (fog of war in the
/// shader); a decal's node goes under the set's root or under a node of its owner's (whose visibility it then shares). Used
/// for the buildings' plots (<see cref="BuildingLayer"/>) and the harbour places' (<see cref="Objects.ObjectLayer"/>;
/// <c>Harborplace</c> S 006db7a0).
/// </summary>
/// <typeparam name="TKey">the owner's identity</typeparam>
public sealed class HouseDecalSet<TKey> where TKey : notnull
{
    sealed class Entry
    {
        public required HouseDecalMesh Mesh { get; init; }
        public required string Name { get; init; }
        public Node3D? Parent { get; init; }
        public bool CoversStreets;
        public Transform3D ToWorld;
        public MeshInstance3D? Node;
        public WorkerJob<DecalGeometry>? Job;
    }

    readonly RenderContext rc;
    readonly MapData map;
    readonly Node3D root;
    readonly Action<string> report;
    readonly string shaderPath;
    readonly Dictionary<string, HouseDecalMesh?> meshes = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<TKey, Entry> entries = new();
    readonly List<(TKey Key, Entry Entry)> pending = new();
    Shader? shader;
    bool shaderTried;
    TerrainDetail detail;
    DecalClipMode clip;
    long ticks;

    /// <param name="rc">the render context the model files, textures and the shader load through</param>
    /// <param name="map">the shown map, whose drawn terrain the decals lie on</param>
    /// <param name="root">the node the decals' nodes go under unless their owner names one</param>
    /// <param name="shaderPath">the decal shader (core.game's <c>visuals/buildings.xml</c> <c>decal</c>: house_decal.fx)</param>
    /// <param name="detail">the terrain detail the decals are laid for</param>
    /// <param name="clip">how the decals are cut along the terrain (the setting <c>&lt;Decals clip&gt;</c>)</param>
    /// <param name="report">receives each problem once</param>
    public HouseDecalSet(RenderContext rc, MapData map, Node3D root, string shaderPath, TerrainDetail detail, DecalClipMode clip,
        Action<string> report)
    {
        this.rc = rc;
        this.map = map;
        this.root = root;
        this.shaderPath = shaderPath;
        this.detail = detail;
        this.clip = clip;
        this.report = report;
    }

    /// <summary>
    /// How many owners hold a decal.
    /// </summary>
    public int Count => entries.Count;

    /// <summary>
    /// How many decals were laid, and the time the laying took on the workers in milliseconds.
    /// </summary>
    public (int Laid, double Milliseconds) Laid => (laid, Interlocked.Read(ref ticks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
    int laid;

    /// <summary>
    /// The decal node of an owner once it is laid, else null.
    /// </summary>
    public MeshInstance3D? NodeOf(TKey key) => entries.GetValueOrDefault(key)?.Node;

    /// <summary>
    /// The world matrix an owner's decal was last laid at, or null when it holds none.
    /// </summary>
    public Transform3D? ToWorldOf(TKey key) => entries.TryGetValue(key, out var e) ? e.ToWorld : null;

    /// <summary>
    /// <c>AddDecal</c> S 006b4400: an owner gets the decal of a model file at its world matrix, cutting the streets off (a
    /// harbour place is a plot without its building yet, as a building site's); false when the file gives no decal or the
    /// owner holds one already.
    /// </summary>
    public bool Add(TKey key, string file, Transform3D toWorld)
    {
        if (entries.ContainsKey(key) || Mesh(file) is not { } mesh) return false;
        var e = new Entry { Mesh = mesh, Name = file, ToWorld = toWorld, CoversStreets = true };
        entries[key] = e;
        Lay(key, e);
        return true;
    }

    /// <summary>
    /// <c>AddDecal</c> S 006b4400 with a mesh the owner has resolved: the owner's decal is this one at its world matrix, its
    /// node under <paramref name="parent"/> (the set's root when null); a decal it held goes at once, or, with
    /// <paramref name="keepOld"/>, once the new one is laid. A null mesh takes the owner's decal away.
    /// </summary>
    /// <param name="key">the owner</param>
    /// <param name="mesh">the decal mesh, or null for none</param>
    /// <param name="name">the decal's name in reports and on its mesh</param>
    /// <param name="toWorld">the owner's world matrix</param>
    /// <param name="parent">the node the decal's node goes under</param>
    /// <param name="coversStreets">whether the plot cuts the streets off (<see cref="CoverStreets"/>)</param>
    /// <param name="keepOld">the old decal is drawn until the new one is there</param>
    public void Put(TKey key, HouseDecalMesh? mesh, string name, Transform3D toWorld, Node3D? parent = null, bool coversStreets = false,
        bool keepOld = false)
    {
        if (mesh is null)
        {
            Remove(key);
            return;
        }
        var old = entries.GetValueOrDefault(key);
        old?.Job?.Abandon();
        if (old is not null && !keepOld) Free(old);
        var e = new Entry { Mesh = mesh, Name = name, Parent = parent, ToWorld = toWorld, CoversStreets = coversStreets, Node = keepOld ? old?.Node : null };
        entries[key] = e;
        Lay(key, e);
    }

    /// <summary>
    /// Whether the owner's plot cuts the streets off (<see cref="PlotCover"/>, renderer.md §8.2): its decal's shape is claimed
    /// for that or let go.
    /// </summary>
    public void CoverStreets(TKey key, bool covers)
    {
        if (!entries.TryGetValue(key, out var e) || e.CoversStreets == covers) return;
        e.CoversStreets = covers;
        ClaimStreets(key, e);
    }

    /// <summary>
    /// The owner's decal laid again at a new world matrix (<c>Harborplace::UpdateGroundHeight</c> S 006db8d0 removes it and
    /// adds it again after the owner took the ground's new height); the old decal is drawn until the new one is there.
    /// </summary>
    public bool Relay(TKey key, Transform3D toWorld)
    {
        if (!entries.TryGetValue(key, out var e)) return false;
        e.ToWorld = toWorld;
        Lay(key, e);
        return true;
    }

    /// <summary>
    /// <c>RemoveDecal</c> S 006b3e00 (<c>Harborplace::dtor</c> S 006db700): the owner's decal goes.
    /// </summary>
    public bool Remove(TKey key)
    {
        if (!entries.Remove(key, out var e)) return false;
        e.Job?.Abandon();
        e.Job = null;
        Free(e);
        DecalMeshes.Release(map, (this, key));
        return true;
    }

    /// <summary>
    /// Every decal laid again for another terrain detail (the drawn surface changed; the remake's terrain details) or another
    /// clip mode (<see cref="DecalClipMode"/>); the old decals are drawn until the new ones are there.
    /// </summary>
    public void SetGround(TerrainDetail value, DecalClipMode clipMode)
    {
        if (value == detail && clipMode == clip) return;
        detail = value;
        clip = clipMode;
        foreach (var (key, e) in entries) Lay(key, e);
    }

    /// <summary>
    /// The decals laid since the last frame replace their owners' old ones (an owner removed or laid again since drops its
    /// job).
    /// </summary>
    public void Finish()
    {
        for (int i = pending.Count - 1; i >= 0; i--)
        {
            var (key, e) = pending[i];
            if (e.Job is not { } job || !entries.TryGetValue(key, out var current) || current != e)
            {
                pending.RemoveAt(i);
                continue;
            }
            if (!job.IsCompleted) continue;
            pending.RemoveAt(i);
            e.Job = null;
            if (job.Error is { } error) { Report($"{e.Name}: ground decal: {error.Message}"); continue; }
            laid++;
            Free(e);
            var parent = e.Parent ?? root;
            if (!GodotObject.IsInstanceValid(parent) || DecalMeshes.Node(job.Result, e.Mesh.Material, $"{e.Name}:decal") is not { } node) continue;
            parent.AddChild(node);
            e.Node = node;
        }
    }

    /// <summary>
    /// Every decal goes.
    /// </summary>
    public void Clear()
    {
        foreach (var (key, e) in entries)
        {
            e.Job?.Abandon();
            Free(e);
            DecalMeshes.Release(map, (this, key));
        }
        entries.Clear();
        pending.Clear();
    }

    void Lay(TKey key, Entry e)
    {
        DecalMeshes.Claim(map, (this, key), e.Mesh.Positions, e.ToWorld);
        ClaimStreets(key, e);
        e.Job?.Abandon();
        e.Job = DecalMeshes.LayOnWorker(map, detail, clip, e.Mesh.Positions, e.Mesh.Uvs, e.Mesh.Normals, e.ToWorld,
            t => Interlocked.Add(ref ticks, t));
        pending.Add((key, e));
    }

    void ClaimStreets(TKey key, Entry e)
    {
        if (e.CoversStreets) DecalMeshes.CoverStreets(map, (this, key), e.Mesh.Positions, e.Mesh.Uvs, e.ToWorld, e.Mesh.Texture);
        else map.PlotCover.Release((this, key));
    }

    // GetOrLoadMesh S 006b4240: the file's GROUND mesh and its material, once per file
    HouseDecalMesh? Mesh(string file)
    {
        if (meshes.TryGetValue(file, out var m)) return m;
        m = Load(file);
        meshes[file] = m;
        return m;
    }

    HouseDecalMesh? Load(string file)
    {
        if (rc.Find(file, AssetKinds.Model) is not { } entry) { Report($"decal {file} not found: no ground decal"); return null; }
        SadkModel? model = null;
        try { model = (rc.Assets.Load<object>(entry.Path, AssetKinds.Model) as ModelAsset)?.Data; }
        catch (AssetLoadException x) { Report($"decal {file}: {x.Message}"); return null; }
        if (model is null) { Report($"decal {file} is not a model: no ground decal"); return null; }
        if (DecalMeshes.Read(model) is not { } ground) { Report($"decal {file} has no {DecalMeshes.GroundMesh} mesh: no ground decal"); return null; }
        if (ground.Texture is null) { Report($"decal {file}: its {DecalMeshes.GroundMesh} mesh has no texture: no ground decal"); return null; }
        if (rc.Texture(ground.Texture) is not { } tex) { Report($"decal {file}: texture {ground.Texture} missing: no ground decal"); return null; }
        if (Shader() is not { } s) return null;
        var material = new ShaderMaterial { Shader = s };
        material.SetShaderParameter("albedo_tex", tex);
        return new HouseDecalMesh(ground.Positions, ground.Uvs, ground.Normals, tex, material);
    }

    Shader? Shader()
    {
        if (shaderTried) return shader;
        shaderTried = true;
        if (shaderPath.Length == 0) { Report("no decal shader in visuals/buildings.xml: no ground decals"); return null; }
        try { shader = rc.Assets.Load<Shader>(shaderPath, AssetKinds.Shader); }
        catch (AssetLoadException x) { Report($"{shaderPath}: {x.Message}"); }
        return shader;
    }

    static void Free(Entry e)
    {
        if (e.Node is { } n && GodotObject.IsInstanceValid(n))
        {
            n.GetParent()?.RemoveChild(n);
            n.QueueFree();
        }
        e.Node = null;
    }

    readonly HashSet<string> reported = new(StringComparer.Ordinal);

    void Report(string message)
    {
        if (reported.Add(message)) report(message);
    }
}

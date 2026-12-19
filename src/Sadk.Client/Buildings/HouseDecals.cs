using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Gltf;
using Sadk.Presentation.Assets;
using Sadk.Presentation.Rendering;
using Core.Game.Rendering.Terrain;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// The scene side of the ground decals the original's <c>HouseDecalRenderer</c> draws (sadk-resurrected
/// docs/sim/rendering.md §3.9 "Ground decal"): reading a decal mesh from its model file, splitting it into triangles small
/// enough to lie on the terrain (<see cref="Subdivide"/>), the box it is culled by (<see cref="Bounds"/>), and the ground it
/// claims. Shared by the buildings' decals and the decal sets of other owners (<see cref="HouseDecalSet{TKey}"/>).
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
    /// The world box of a decal mesh placed by <paramref name="toWorld"/>: the box of its transformed positions.
    /// </summary>
    public static Aabb WorldBox(IReadOnlyList<Vector3> positions, Transform3D toWorld)
    {
        var box = new Aabb(toWorld * positions[0], Vector3.Zero);
        for (int i = 1; i < positions.Count; i++) box = box.Expand(toWorld * positions[i]);
        return box;
    }

    /// <summary>
    /// A decal mesh split until no triangle edge is longer than <paramref name="maxEdge"/> in model-space x, z (the mesh is
    /// laid on the ground, its own heights do not count): every vertex is then put on the drawn terrain by the vertex shader
    /// (<c>shaders/buildings/decal.gdshader</c>), and between its vertices a triangle leaves the terrain's only by what the
    /// ground bends over <paramref name="maxEdge"/>. An edge is split at its middle whenever it is too long, whichever
    /// triangle it belongs to, so two triangles sharing an edge split it alike and the mesh stays closed; texture
    /// coordinates and normals are the ends' means. Three entries per triangle in and out.
    /// </summary>
    public static (Vector3[] Positions, Vector2[] Uvs, Vector3[] Normals) Subdivide(IReadOnlyList<Vector3> positions,
        IReadOnlyList<Vector2> uvs, IReadOnlyList<Vector3> normals, float maxEdge)
    {
        if (!(maxEdge > 0)) throw new ArgumentOutOfRangeException(nameof(maxEdge), "the longest edge must be above 0");
        var pos = new List<Vector3>(positions.Count * 4);
        var uv = new List<Vector2>(positions.Count * 4);
        var nrm = new List<Vector3>(positions.Count * 4);
        var work = new Stack<(Corner A, Corner B, Corner C)>();
        for (int i = positions.Count - 3; i >= 0; i -= 3)
            work.Push((new Corner(positions[i], uvs[i], normals[i]), new Corner(positions[i + 1], uvs[i + 1], normals[i + 1]),
                new Corner(positions[i + 2], uvs[i + 2], normals[i + 2])));
        float limit = maxEdge * maxEdge;
        while (work.Count > 0)
        {
            var (a, b, c) = work.Pop();
            bool ab = Long(a, b, limit), bc = Long(b, c, limit), ca = Long(c, a, limit);
            int marked = (ab ? 1 : 0) + (bc ? 1 : 0) + (ca ? 1 : 0);
            if (marked == 0)
            {
                pos.Add(a.Position); pos.Add(b.Position); pos.Add(c.Position);
                uv.Add(a.Uv); uv.Add(b.Uv); uv.Add(c.Uv);
                nrm.Add(a.Normal); nrm.Add(b.Normal); nrm.Add(c.Normal);
                continue;
            }
            // turned so that the edges split are A-B alone, A-B and B-C, or all three
            if (marked == 1 && !ab) (a, b, c) = bc ? (b, c, a) : (c, a, b);
            else if (marked == 2 && !bc) (a, b, c) = (c, a, b);
            else if (marked == 2 && !ab) (a, b, c) = (b, c, a);
            var mab = Corner.Middle(a, b);
            if (marked == 1)
            {
                work.Push((a, mab, c));
                work.Push((mab, b, c));
                continue;
            }
            var mbc = Corner.Middle(b, c);
            work.Push((mab, b, mbc));
            if (marked == 2)
            {
                work.Push((a, mab, mbc));
                work.Push((a, mbc, c));
                continue;
            }
            var mca = Corner.Middle(c, a);
            work.Push((a, mab, mca));
            work.Push((mca, mbc, c));
            work.Push((mab, mbc, mca));
        }
        return (pos.ToArray(), uv.ToArray(), nrm.ToArray());
    }

    readonly record struct Corner(Vector3 Position, Vector2 Uv, Vector3 Normal)
    {
        // the same point from either end, so both triangles of an edge get one vertex
        public static Corner Middle(Corner p, Corner q) =>
            new((p.Position + q.Position) * 0.5f, (p.Uv + q.Uv) * 0.5f, (p.Normal + q.Normal) * 0.5f);
    }

    static bool Long(Corner p, Corner q, float limit)
    {
        float dx = p.Position.X - q.Position.X, dz = p.Position.Z - q.Position.Z;
        return dx * dx + dz * dz > limit;
    }

    /// <summary>
    /// The box a laid decal is culled by, in its owner's space (renderer.md §13.1 "Ground decal"): the mesh's model-space
    /// x, z box, as high as the drawn terrain under it reaches (<see cref="MapGeometry.HeightAt"/> sampled every half vertex
    /// step) plus <see cref="BoxMargin"/> above and below, which the terrain's coarser levels and the refined levels' blend
    /// stay within. The vertex shader puts the mesh's vertices on the ground, so the mesh's own box does not hold them.
    /// </summary>
    public static Aabb Bounds(MapGeometry g, Aabb mesh, Transform3D toWorld)
    {
        Span<Vector3> corners = stackalloc Vector3[4];
        corners[0] = toWorld * new Vector3(mesh.Position.X, 0, mesh.Position.Z);
        corners[1] = toWorld * new Vector3(mesh.End.X, 0, mesh.Position.Z);
        corners[2] = toWorld * new Vector3(mesh.Position.X, 0, mesh.End.Z);
        corners[3] = toWorld * new Vector3(mesh.End.X, 0, mesh.End.Z);
        float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
        foreach (var c in corners)
        {
            x0 = MathF.Min(x0, c.X); x1 = MathF.Max(x1, c.X);
            z0 = MathF.Min(z0, c.Z); z1 = MathF.Max(z1, c.Z);
        }
        float step = g.StepX / 2, low = float.MaxValue, high = float.MinValue;
        int nx = Math.Max(1, (int)MathF.Ceiling((x1 - x0) / step)), nz = Math.Max(1, (int)MathF.Ceiling((z1 - z0) / step));
        for (int j = 0; j <= nz; j++)
            for (int i = 0; i <= nx; i++)
            {
                float h = g.HeightAt(x0 + (x1 - x0) * i / nx, z0 + (z1 - z0) * j / nz);
                low = MathF.Min(low, h);
                high = MathF.Max(high, h);
            }
        float scaleY = toWorld.Basis.Y.Length();
        if (!(scaleY > 1e-6f)) scaleY = 1;
        float y0 = (low - BoxMargin - toWorld.Origin.Y) / scaleY, y1 = (high + BoxMargin - toWorld.Origin.Y) / scaleY;
        return new Aabb(new Vector3(mesh.Position.X, y0, mesh.Position.Z), new Vector3(mesh.Size.X, y1 - y0, mesh.Size.Z));
    }

    /// <summary>
    /// How far a laid decal's box reaches above and below the drawn terrain under it, in world units.
    /// </summary>
    public const float BoxMargin = 1.5f;

    /// <summary>
    /// The longest edge of a laid decal's triangles in fine vertex steps (<see cref="MapGeometry.StepX"/>): half a step, so
    /// every fine triangle of the terrain holds some of the decal's vertices and the decal bends where the ground does
    /// (the remake's own; a building's plot of 9 by 9 units comes to about a thousand triangles).
    /// </summary>
    public const float EdgeSteps = 0.5f;

    /// <summary>
    /// Claims the ground under a decal as ground the refined terrain keeps (<see cref="KeptGround"/>): the box of its mesh
    /// placed by the owner's world matrix.
    /// </summary>
    public static void Claim(MapData map, object owner, IReadOnlyList<Vector3> positions, Transform3D toWorld)
    {
        if (positions.Count == 0) { map.KeptGround.Release(owner); return; }
        var box = WorldBox(positions, toWorld);
        map.KeptGround.Claim(owner, new KeptGround.Area(box.Position.X, box.Position.Z, box.End.X, box.End.Z));
    }

    /// <summary>
    /// Claims a decal's shape as ground that cuts the streets off (<see cref="PlotCover"/>): its mesh placed by the owner's
    /// world matrix and its texture's alpha; released when the texture has no readable alpha.
    /// </summary>
    public static void CoverStreets(MapData map, object owner, IReadOnlyList<Vector3> positions, IReadOnlyList<Vector2> uvs,
        Transform3D toWorld, Texture2D texture)
    {
        if (positions.Count == 0 || map.PlotCover.AlphaOf(texture) is not { } alpha) { map.PlotCover.Release(owner); return; }
        var corners = positions.Select(p => toWorld * p).Select(p => new Vector2(p.X, p.Z)).ToArray();
        map.PlotCover.Claim(owner, new PlotCover.Shape(corners, uvs.ToArray(), alpha));
    }

    /// <summary>
    /// An owner's claims go (<see cref="Claim"/>, <see cref="CoverStreets"/>).
    /// </summary>
    public static void Release(MapData map, object owner)
    {
        map.KeptGround.Release(owner);
        map.PlotCover.Release(owner);
    }

    /// <summary>
    /// The render layers a ground decal is drawn on: the ground's, as the streets, which the main view and the water mirror
    /// draw.
    /// </summary>
    public const uint Layers = RenderLayers.Terrain;
}

/// <summary>
/// A ground decal's mesh: the <c>GROUND</c> triangles of a model file in model space (positions, texture coordinates and
/// normals, three per triangle) and its texture, whose alpha also says how much of the ground the plot covers
/// (<see cref="PlotCover"/>).
/// </summary>
public sealed record HouseDecalMesh(Vector3[] Positions, Vector2[] Uvs, Vector3[] Normals, Texture2D Texture);

/// <summary>
/// Ground decals, the original's <c>HouseDecalRenderer</c> (S 006b4400 <c>AddDecal</c>, S 006b3e00 <c>RemoveDecal</c>,
/// S 006b3fe0 <c>Render</c>): each owner key holds one decal, a <c>GROUND</c> mesh placed by the owner's world matrix. The
/// mesh is the owner's (<see cref="Put"/>: a building's type has it resolved) or a model file's (<see cref="Add"/>), loaded
/// once per file (<c>GetOrLoadMesh</c> S 006b4240); a file that does not load gives no decal (reported once), as
/// <c>AddDecal</c> then returns none. Every decal claims its ground as ground the refined terrain keeps
/// (<see cref="DecalMeshes.Claim"/>), and an owner whose plot cuts the streets off claims its shape for that
/// (<see cref="DecalMeshes.CoverStreets"/>). Used for the buildings' plots (<see cref="BuildingLayer"/>) and the harbour
/// places' (<see cref="Objects.ObjectLayer"/>; <c>Harborplace</c> S 006db7a0).
/// <para>
/// The remake draws a decal as its own mesh (renderer.md §13.1 "Ground decal"; the maintainer's go 2026-12-19): the
/// <c>GROUND</c> triangles with their texture, split once per mesh into triangles of at most
/// <see cref="DecalMeshes.EdgeSteps"/> fine vertex steps (<see cref="DecalMeshes.Subdivide"/>), one mesh instance per owner;
/// the decal shader (<c>visuals/buildings.xml &lt;Shaders decal&gt;</c>) puts every vertex on the level of detail the terrain
/// draws under it, read from the terrain's heights on the graphics processor, so the plot lies on the drawn ground in every
/// view and the water mirror and follows a height change with nothing laid again (<see cref="Relay"/> moves only the box it is
/// culled by). It is drawn after the streets without depth write, lit by the mesh's normals, blended as the original blends,
/// and what stands on the ground covers it. The original instead cuts the mesh against the terrain triangles under it with
/// planes through their edges that lean along the terrain's vertex normals and lays every piece 0.01 above the ground
/// (<c>GroundDecalMesh::Build</c> S 006da2a0), which leaves notches and holes on slopes; that cut is not reproduced. The
/// decal's node goes under the set's root or under a node of its owner's (whose visibility it then shares).
/// </para>
/// </summary>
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
    }

    // a decal mesh as it is drawn: split, with its material (null: nothing to draw, reported)
    sealed record Laid(ArrayMesh Mesh, Aabb Box, int Triangles);

    readonly RenderContext rc;
    readonly MapData map;
    readonly Node3D root;
    readonly Action<string> report;
    readonly Dictionary<string, HouseDecalMesh?> meshes = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<HouseDecalMesh, Laid?> laid = new(ReferenceEqualityComparer.Instance);
    // GROUND meshes share their texture (on MP_6P_ship_ahoi the Bavarian buildings' and the harbour place's are one
    // 1024 x 1024 texture), so they share one material and Godot draws the owners of one mesh in one call
    readonly Dictionary<Texture2D, ShaderMaterial> materials = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<TKey, Entry> entries = new();
    Shader? shader;
    bool shaderLoaded;
    int triangles;

    /// <summary>
    /// A set whose decals go under <paramref name="root"/> unless an owner gives its own node, reporting what does not load
    /// to <paramref name="report"/>.
    /// </summary>
    public HouseDecalSet(RenderContext rc, MapData map, Node3D root, Action<string> report)
    {
        this.rc = rc;
        this.map = map;
        this.root = root;
        this.report = report;
    }

    /// <summary>
    /// How many owners hold a decal.
    /// </summary>
    public int Count => entries.Count;

    /// <summary>
    /// How many decal meshes were split for drawing, and the triangles they came to.
    /// </summary>
    public (int Meshes, int Triangles) Split => (laid.Count(l => l.Value is not null), triangles);

    /// <summary>
    /// The decal's node of an owner, else null.
    /// </summary>
    public MeshInstance3D? NodeOf(TKey key) => entries.GetValueOrDefault(key)?.Node;

    /// <summary>
    /// The world matrix an owner's decal is placed at, or null when it holds none.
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
        Place(key, e);
        return true;
    }

    /// <summary>
    /// <c>AddDecal</c> S 006b4400 with a mesh the owner has resolved: the owner's decal is this one at its world matrix, its
    /// node under <paramref name="parent"/> (the set's root when null); a decal it held goes. A null mesh takes the owner's
    /// decal away.
    /// </summary>
    /// <param name="key">the owner</param>
    /// <param name="mesh">the decal mesh, or null for none</param>
    /// <param name="name">the decal's name in reports</param>
    /// <param name="toWorld">the owner's world matrix</param>
    /// <param name="parent">the node the decal's node goes under</param>
    /// <param name="coversStreets">whether the plot cuts the streets off (<see cref="CoverStreets"/>)</param>
    public void Put(TKey key, HouseDecalMesh? mesh, string name, Transform3D toWorld, Node3D? parent = null, bool coversStreets = false)
    {
        if (mesh is null)
        {
            Remove(key);
            return;
        }
        var old = entries.GetValueOrDefault(key);
        bool keeps = old is not null && old.Parent == parent && ReferenceEquals(old.Mesh, mesh);
        if (old is not null && !keeps) Free(old);
        var e = new Entry
        {
            Mesh = mesh, Name = name, Parent = parent, ToWorld = toWorld, CoversStreets = coversStreets,
            Node = keeps ? old!.Node : null,
        };
        entries[key] = e;
        Place(key, e);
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
    /// The owner's decal placed again at a new world matrix (<c>Harborplace::UpdateGroundHeight</c> S 006db8d0 removes it and
    /// adds it again after the owner took the ground's new height; a building after a height change near it,
    /// <c>Building::RefreshGroundPlacement</c> S 006ab420): its claims and the box it is culled by follow; the mesh itself
    /// reads the ground's height as it is drawn.
    /// </summary>
    public bool Relay(TKey key, Transform3D toWorld)
    {
        if (!entries.TryGetValue(key, out var e)) return false;
        e.ToWorld = toWorld;
        Place(key, e);
        return true;
    }

    /// <summary>
    /// <c>RemoveDecal</c> S 006b3e00 (<c>Harborplace::dtor</c> S 006db700): the owner's decal goes.
    /// </summary>
    public bool Remove(TKey key)
    {
        if (!entries.Remove(key, out var e)) return false;
        Free(e);
        DecalMeshes.Release(map, (this, key));
        return true;
    }

    /// <summary>
    /// Every decal goes.
    /// </summary>
    public void Clear()
    {
        foreach (var (key, e) in entries)
        {
            Free(e);
            DecalMeshes.Release(map, (this, key));
        }
        entries.Clear();
        laid.Clear();
        materials.Clear();
        triangles = 0;
    }

    // the decal's claims and its node at the owner's matrix, made the first time
    void Place(TKey key, Entry e)
    {
        DecalMeshes.Claim(map, (this, key), e.Mesh.Positions, e.ToWorld);
        ClaimStreets(key, e);
        if (LaidOf(e.Mesh, e.Name) is not { } mesh)
        {
            Free(e);
            return;
        }
        if (e.Node is not { } node || !GodotObject.IsInstanceValid(node))
        {
            var parent = e.Parent ?? root;
            if (!GodotObject.IsInstanceValid(parent)) return;
            node = new MeshInstance3D
            {
                Name = "Decal", TopLevel = true, Layers = DecalMeshes.Layers, Mesh = mesh.Mesh,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            parent.AddChild(node);
            e.Node = node;
        }
        node.CustomAabb = DecalMeshes.Bounds(map.Geometry, mesh.Box, e.ToWorld);
        node.GlobalTransform = e.ToWorld;
    }

    /// <summary>
    /// Splits a decal mesh for drawing before an owner places it (the match's load, <see cref="BuildingLayer.Prepare"/>), so
    /// the first building of a type mid-match does not make it then. <paramref name="name"/> names the mesh in reports.
    /// </summary>
    public void Prepare(HouseDecalMesh mesh, string name) => LaidOf(mesh, name);

    // a decal mesh split and with its material, made the first time; null when it cannot be drawn
    Laid? LaidOf(HouseDecalMesh mesh, string name)
    {
        if (laid.TryGetValue(mesh, out var l)) return l;
        return laid[mesh] = Lay(mesh, name);
    }

    Laid? Lay(HouseDecalMesh mesh, string name)
    {
        if (mesh.Positions.Length < 3) return null;
        if (MaterialOf(mesh.Texture) is not { } material)
        {
            Report($"{name}: no ground decal shader (visuals/buildings.xml <Shaders decal>): no ground decal");
            return null;
        }
        var (positions, uvs, normals) = DecalMeshes.Subdivide(mesh.Positions, mesh.Uvs, mesh.Normals,
            DecalMeshes.EdgeSteps * map.Geometry.StepX);
        // drawn indexed: the corners the split triangles share are one vertex, so the vertex shader places each once
        var index = new Dictionary<(Vector3, Vector2, Vector3), int>(positions.Length / 4);
        var vertices = new List<Vector3>(positions.Length / 4);
        var vertexNormals = new List<Vector3>(positions.Length / 4);
        var vertexUvs = new List<Vector2>(positions.Length / 4);
        var indices = new int[positions.Length];
        for (int i = 0; i < positions.Length; i++)
        {
            var key = (positions[i], uvs[i], normals[i]);
            if (!index.TryGetValue(key, out int at))
            {
                index[key] = at = vertices.Count;
                vertices.Add(positions[i]);
                vertexNormals.Add(normals[i]);
                vertexUvs.Add(uvs[i]);
            }
            indices[i] = at;
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Godot.Mesh.ArrayType.Max);
        arrays[(int)Godot.Mesh.ArrayType.Vertex] = vertices.ToArray();
        arrays[(int)Godot.Mesh.ArrayType.Normal] = vertexNormals.ToArray();
        arrays[(int)Godot.Mesh.ArrayType.TexUV] = vertexUvs.ToArray();
        arrays[(int)Godot.Mesh.ArrayType.Index] = indices;
        var made = new ArrayMesh { ResourceName = name };
        made.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
        made.SurfaceSetMaterial(0, material);
        var box = new Aabb(positions[0], Vector3.Zero);
        foreach (var p in positions) box = box.Expand(p);
        triangles += positions.Length / 3;
        return new Laid(made, box, positions.Length / 3);
    }

    // the decal material of a texture, drawn after the streets (DrawOrder.Plots)
    ShaderMaterial? MaterialOf(Texture2D texture)
    {
        if (materials.TryGetValue(texture, out var m)) return m;
        if (!shaderLoaded)
        {
            shaderLoaded = true;
            string path = BuildingLooks.Of(rc).DecalShader;
            if (path.Length > 0)
                try { shader = rc.Assets.Load<Shader>(path, AssetKinds.Shader); }
                catch (AssetLoadException x) { Report($"{path}: {x.Message}"); }
        }
        if (shader is null) return null;
        m = new ShaderMaterial { Shader = shader, RenderPriority = DrawOrder.Plots };
        m.SetShaderParameter("albedo_tex", texture);
        return materials[texture] = m;
    }

    void ClaimStreets(TKey key, Entry e)
    {
        if (e.CoversStreets) DecalMeshes.CoverStreets(map, (this, key), e.Mesh.Positions, e.Mesh.Uvs, e.ToWorld, e.Mesh.Texture);
        else map.PlotCover.Release((this, key));
    }

    // GetOrLoadMesh S 006b4240: the file's GROUND mesh and its texture, once per file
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
        return new HouseDecalMesh(ground.Positions, ground.Uvs, ground.Normals, tex);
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

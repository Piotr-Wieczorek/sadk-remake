using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Gltf;
using Sadk.Presentation.Assets;
using Sadk.Presentation.Rendering;
using Core.Game.Rendering.Terrain;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// The scene side of the ground decals the original's <c>HouseDecalRenderer</c> draws (sadk-resurrected
/// docs/sim/rendering.md §3.9 "Ground decal"): reading a decal mesh from its model file, the box its picture is projected
/// in (<see cref="Box"/>), and the ground it claims. Shared by the buildings' decals and the decal sets of other owners
/// (<see cref="HouseDecalSet{TKey}"/>).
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
    /// Where a decal's picture is projected (renderer.md §13.1 "Ground decal"): a box turned and scaled as its owner, over the
    /// picture's model-space (x, z) box, as high as the drawn terrain under that box reaches (<see cref="MapGeometry.HeightAt"/>
    /// sampled every half vertex step) plus <see cref="BoxMargin"/> above and below, which the refined levels' geomorph stays
    /// within. The Godot <c>Decal</c> projects along its local −y over its <c>size</c> centred on its origin.
    /// </summary>
    public static (Transform3D Transform, Vector3 Size) Box(MapGeometry g, DecalPicture picture, Transform3D toWorld)
    {
        var centre = new Vector3((picture.Min.X + picture.Max.X) / 2, 0, (picture.Min.Y + picture.Max.Y) / 2);
        float sx = picture.Max.X - picture.Min.X, sz = picture.Max.Y - picture.Min.Y;
        Span<Vector3> corners = stackalloc Vector3[4];
        corners[0] = toWorld * new Vector3(picture.Min.X, 0, picture.Min.Y);
        corners[1] = toWorld * new Vector3(picture.Max.X, 0, picture.Min.Y);
        corners[2] = toWorld * new Vector3(picture.Min.X, 0, picture.Max.Y);
        corners[3] = toWorld * new Vector3(picture.Max.X, 0, picture.Max.Y);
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
        var origin = toWorld * centre;
        origin.Y = (low + high) / 2;
        float scaleY = toWorld.Basis.Y.Length();
        float sy = (high - low + 2 * BoxMargin) / (scaleY > 1e-6f ? scaleY : 1f);
        return (new Transform3D(toWorld.Basis, origin), new Vector3(sx, sy, sz));
    }

    /// <summary>
    /// How far a decal's box reaches above and below the drawn terrain under it, in world units.
    /// </summary>
    public const float BoxMargin = 1.5f;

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
    /// The render layers a ground decal is projected onto: the terrain's, the water mirror's included (never the streets, which
    /// <see cref="PlotCover"/> cuts off under a plot, nor the objects, buildings and characters standing on it).
    /// </summary>
    public const uint ProjectedOnto = RenderLayers.Terrain | RenderLayers.TerrainFiner | RenderLayers.MirrorTerrain;
}

/// <summary>
/// A ground decal's mesh: the <c>GROUND</c> triangles of a model file in model space (positions, texture coordinates and
/// normals, three per triangle) and its texture, whose alpha also says how much of the ground the plot covers
/// (<see cref="PlotCover"/>). It is drawn as its picture from above (<see cref="DecalPicture"/>), made once per mesh.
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
/// The remake draws a decal as a Godot <c>Decal</c> (renderer.md §13.1 "Ground decal"; the maintainer's decision
/// 2026-12-16): the mesh's picture from above (<see cref="DecalPicture"/>, made on a worker once per mesh) projected straight
/// down onto the terrain's layers (<see cref="DecalMeshes.ProjectedOnto"/>), so it lies on whatever level of the terrain is
/// drawn, in every view and the water mirror, lit, fogged and darkened by the fog of war as the ground, with a flat normal (the
/// original lights its decal with the mesh's normals, which point up). A height change moves only the box
/// (<see cref="Relay"/>). The original instead cuts the mesh against the terrain triangles under it with planes through
/// their edges that lean along the terrain's vertex normals and lays every piece 0.01 above the ground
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
        public Decal? Node;
    }

    // a mesh's picture: baked on a worker, its texture made on the main thread
    sealed class Picture
    {
        public WorkerJob<DecalPicture?>? Job;
        public DecalPicture? Data;
        public Texture2D? Texture;
        public bool Done;
    }

    readonly RenderContext rc;
    readonly MapData map;
    readonly Node3D root;
    readonly Action<string> report;
    readonly Dictionary<string, HouseDecalMesh?> meshes = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<HouseDecalMesh, Picture> pictures = new(ReferenceEqualityComparer.Instance);
    // the textures' texels, read once for every picture made from them, as PlotCover keeps its alpha per texture: GROUND meshes
    // share their texture (on MP_6P_ship_ahoi the Bavarian buildings' and the harbour place's are one 1024 x 1024 texture, 4 MB)
    readonly Dictionary<Texture2D, (int Width, int Height, byte[] Rgba)?> sources = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<TKey, Entry> entries = new();
    readonly List<(TKey Key, Entry Entry)> pending = new();
    ImageTexture? flatNormal;
    long ticks;
    int baked;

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
    /// How many decal pictures were made, and the time making them took on the workers in milliseconds.
    /// </summary>
    public (int Baked, double Milliseconds) Baked => (baked, Interlocked.Read(ref ticks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);

    /// <summary>
    /// The decal node of an owner once its picture is made, else null.
    /// </summary>
    public Decal? NodeOf(TKey key) => entries.GetValueOrDefault(key)?.Node;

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
    /// node under <paramref name="parent"/> (the set's root when null); a decal it held goes at once, or, with
    /// <paramref name="keepOld"/>, once the new one's picture is made. A null mesh takes the owner's decal away.
    /// </summary>
    /// <param name="key">the owner</param>
    /// <param name="mesh">the decal mesh, or null for none</param>
    /// <param name="name">the decal's name in reports</param>
    /// <param name="toWorld">the owner's world matrix</param>
    /// <param name="parent">the node the decal's node goes under</param>
    /// <param name="coversStreets">whether the plot cuts the streets off (<see cref="CoverStreets"/>)</param>
    /// <param name="keepOld">the old decal is drawn until the new one's picture is made</param>
    public void Put(TKey key, HouseDecalMesh? mesh, string name, Transform3D toWorld, Node3D? parent = null, bool coversStreets = false,
        bool keepOld = false)
    {
        if (mesh is null)
        {
            Remove(key);
            return;
        }
        var old = entries.GetValueOrDefault(key);
        if (old is not null && (!keepOld || old.Parent != parent)) Free(old);
        var e = new Entry
        {
            Mesh = mesh, Name = name, Parent = parent, ToWorld = toWorld, CoversStreets = coversStreets,
            Node = keepOld && old?.Parent == parent ? old?.Node : null,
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
    /// <c>Building::RefreshGroundPlacement</c> S 006ab420): its box follows the ground at once.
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
    /// The pictures made since the last frame get their textures, and the decals waiting for them are placed.
    /// </summary>
    public void Finish()
    {
        for (int i = pending.Count - 1; i >= 0; i--)
        {
            var (key, e) = pending[i];
            if (!entries.TryGetValue(key, out var current) || current != e) { pending.RemoveAt(i); continue; }
            var pic = PictureOf(e);
            if (!pic.Done) continue;
            pending.RemoveAt(i);
            Show(e, pic);
        }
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
        pending.Clear();
        foreach (var pic in pictures.Values) pic.Job?.Abandon();
        pictures.Clear();
        sources.Clear();
    }

    void Place(TKey key, Entry e)
    {
        DecalMeshes.Claim(map, (this, key), e.Mesh.Positions, e.ToWorld);
        ClaimStreets(key, e);
        var pic = PictureOf(e);
        if (pic.Done) Show(e, pic);
        else if (!pending.Contains((key, e))) pending.Add((key, e));
    }

    // the decal's node at its box, made the first time
    void Show(Entry e, Picture pic)
    {
        if (pic.Data is not { } data || pic.Texture is not { } texture)
        {
            Free(e);
            return;
        }
        var (transform, size) = DecalMeshes.Box(map.Geometry, data, e.ToWorld);
        if (e.Node is not { } node || !GodotObject.IsInstanceValid(node))
        {
            var parent = e.Parent ?? root;
            if (!GodotObject.IsInstanceValid(parent)) return;
            node = new Decal
            {
                Name = "Decal", TopLevel = true, Layers = RenderLayers.Objects, CullMask = DecalMeshes.ProjectedOnto,
                UpperFade = 0, LowerFade = 0, NormalFade = 0, AlbedoMix = 1,
            };
            parent.AddChild(node);
            e.Node = node;
        }
        node.TextureAlbedo = texture;
        node.TextureNormal = FlatNormal();
        node.Size = size;
        node.GlobalTransform = transform;
    }

    /// <summary>
    /// Starts the picture of a decal mesh on a worker before an owner places it (the match's load,
    /// <see cref="BuildingLayer.Prepare"/>), so the first building of a type mid-match neither waits for its picture nor makes it
    /// then. <paramref name="name"/> names the mesh in reports.
    /// </summary>
    public void Prepare(HouseDecalMesh mesh, string name) => PictureOf(mesh, name);

    Picture PictureOf(Entry e) => PictureOf(e.Mesh, e.Name);

    // the picture of a decal mesh, its bake started the first time on a worker
    Picture PictureOf(HouseDecalMesh mesh, string name)
    {
        if (pictures.TryGetValue(mesh, out var pic))
        {
            if (!pic.Done && pic.Job is { IsCompleted: true } job) Made(name, pic, job);
            return pic;
        }
        pictures[mesh] = pic = new Picture();
        if (!sources.TryGetValue(mesh.Texture, out var read)) sources[mesh.Texture] = read = Pixels(mesh.Texture);
        if (read is not { } src)
        {
            Report($"{name}: decal texture {mesh.Texture.ResourceName} not readable: no ground decal");
            pic.Done = true;
            return pic;
        }
        pic.Job = WorkerJob<DecalPicture?>.Start(GodotTerrainWorkers.Shared, "decal picture", () =>
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            var made = DecalPicture.Bake(mesh.Positions, mesh.Uvs, src.Width, src.Height, src.Rgba);
            Interlocked.Add(ref ticks, System.Diagnostics.Stopwatch.GetTimestamp() - start);
            return made;
        });
        return pic;
    }

    void Made(string name, Picture pic, WorkerJob<DecalPicture?> job)
    {
        pic.Done = true;
        pic.Job = null;
        if (job.Error is { } error) { Report($"{name}: ground decal picture: {error.Message}"); return; }
        if (job.Result is not { } data) { Report($"{name}: ground decal covers nothing from above: no ground decal"); return; }
        var image = Image.CreateFromData(data.Width, data.Height, false, Image.Format.Rgba8, data.Rgba);
        image.GenerateMipmaps();
        // the picture's texels live in the texture now; the box needs only its bounds
        pic.Data = data with { Rgba = [] };
        pic.Texture = ImageTexture.CreateFromImage(image);
        baked++;
    }

    // a texture's texels as RGBA8, read on the main thread (as PlotCover reads its alpha) once for the meshes that use it
    static (int Width, int Height, byte[] Rgba)? Pixels(Texture2D texture)
    {
        if (texture.GetImage() is not { } image) return null;
        if (image.IsCompressed()) image.Decompress();
        if (image.HasMipmaps()) image.ClearMipmaps();
        if (image.GetFormat() != Image.Format.Rgba8) image.Convert(Image.Format.Rgba8);
        return (image.GetWidth(), image.GetHeight(), image.GetData());
    }

    // the normal every decal lays on the ground under it: straight up (the original's decal meshes carry upward normals)
    ImageTexture FlatNormal()
    {
        if (flatNormal is not null) return flatNormal;
        var image = Image.CreateEmpty(4, 4, false, Image.Format.Rgba8);
        image.Fill(new Color(0.5f, 0.5f, 1f, 1f));
        return flatNormal = ImageTexture.CreateFromImage(image);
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

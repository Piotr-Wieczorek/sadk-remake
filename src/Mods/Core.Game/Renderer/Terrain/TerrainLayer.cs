using System.Runtime.InteropServices;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// core.game's terrain layer (docs/remake/renderer.md §10.1): under the renderer a <c>Terrain</c> node with, per region,
/// a <c>Solid</c> mesh (opaque, casting shadows) and a <c>Blend</c> mesh (alpha-blended through the transition masks,
/// casting none), one surface per pattern in record order. The mesh data comes from <see cref="TerrainMesher"/>; how
/// each pattern type is drawn comes from <see cref="TerrainTypes"/> (<c>shaders/terrain/types.xml</c>).
/// <para>
/// Every material gets the pattern's values as uniforms (<c>diffuse_tex</c>, <c>normal_tex</c>, <c>has_normal</c>,
/// <c>tex_scale</c>, <c>nrm_scale</c>, <c>spec</c>, and <c>mask_tex</c> on the blend pass); a type's entry adds the
/// environment cube map or asks for the mirror picture over the blocks holding its patterns.
/// </para>
/// </summary>
public sealed class TerrainLayer : IMapLayer
{
    MapRenderer? renderer;
    MapData? map;
    Node3D? root;
    TerrainTypes types = new();
    readonly Dictionary<int, (ShaderMaterial Solid, ShaderMaterial? Blend)> materials = new();
    // every material with its type and pass, so a change of the reflection mode swaps their shaders at once
    readonly List<(ShaderMaterial Material, TerrainType Type, string Pass)> shaded = new();
    ReflectionMode reflections;
    readonly List<string> log = new();

    public string Name => "terrain";

    /// <summary>
    /// The terrain's node, or null while no map is shown.
    /// </summary>
    public Node3D? Root => root;

    /// <summary>
    /// The pattern records of the shown map, by map pattern id.
    /// </summary>
    public IReadOnlyDictionary<int, TerrainRecord> Records { get; private set; } = new Dictionary<int, TerrainRecord>();

    /// <summary>
    /// What was built, for the load report (the vertex arrays themselves are let go once the meshes hold them).
    /// </summary>
    public (int RegionsX, int RegionsY, int Surfaces, int Vertices, int Triangles) Stats { get; private set; }

    /// <summary>
    /// How long the mesh data and the Godot meshes took, in milliseconds.
    /// </summary>
    public (long Mesh, long Nodes) Timing { get; private set; }

    public void Show(MapRenderer renderer, MapData map)
    {
        this.renderer = renderer;
        this.map = map;
        reflections = renderer.Settings.Reflections;
        var rc = renderer.Context;
        types = TerrainTypes.Read(rc.Document(TerrainTypes.Path));
        foreach (var p in types.Problems) Note(p);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var g = map.Geometry;
        // a pattern whose type the table does not know is not drawn, like one without a <Pattern>
        TerrainPattern? Drawable(int id)
        {
            var p = map.PatternOf(id);
            if (p is null) return null;
            if (types.Get(p.Type) is null)
            {
                Note($"pattern {p.Name}: type {p.Type} has no entry in {TerrainTypes.Path}: not drawn");
                return null;
            }
            return p;
        }
        var mesher = new TerrainMesher(map.Map, (g.StepX, g.HeightScale, g.StepZ), Drawable, map.TextureSource);
        // the under-water tint comes from the map's water preset; without a complete one there is none
        var water = map.Water is { IsComplete: true } w ? w : null;
        if (water is null) Note("no complete water preset: the ground under water has no tint");
        var data = mesher.Build(water, renderer.Settings.RegionBlocks);
        long tMesh = sw.ElapsedMilliseconds;
        Records = data.Records;
        Stats = (data.RegionsX, data.RegionsY, data.Surfaces.Count, data.VertexCount, data.TriangleCount);
        root = new Node3D { Name = "Terrain" };
        MakeNodes(data);
        renderer.AddChild(root);
        RequestMirror();
        Timing = (tMesh, sw.ElapsedMilliseconds - tMesh);
    }

    public void Clear()
    {
        renderer?.Mirror.Remove(this);
        if (root is not null)
        {
            root.GetParent()?.RemoveChild(root);
            root.QueueFree();
        }
        root = null;
        MirrorBlocks = 0;
        materials.Clear();
        shaded.Clear();
        Records = new Dictionary<int, TerrainRecord>();
        log.Clear();
        map = null;
    }

    /// <summary>
    /// A new reflection mode swaps the shaders of the patterns whose types have variants for it (types.xml); nothing is
    /// rebuilt.
    /// </summary>
    public void ApplySettings()
    {
        if (renderer is null || root is null || renderer.Settings.Reflections == reflections) return;
        reflections = renderer.Settings.Reflections;
        foreach (var (mat, type, pass) in shaded)
            if (ShaderOf(type, pass) is { } shader && mat.Shader != shader) mat.Shader = shader;
    }

    /// <summary>
    /// The shader of a type's pass in the current reflection mode; a reflecting type without a variant for the mode is
    /// reported and drawn with its own shader, without reflection.
    /// </summary>
    Shader? ShaderOf(TerrainType type, string pass)
    {
        var path = type.ShaderFor(pass, reflections, out bool fellBack);
        if (fellBack && type.Mirror) Note($"type {type.Name}: no {reflections} variant in {TerrainTypes.Path}: drawn without reflection");
        return path is null ? null : Shader(path);
    }

    public void Report(List<string> lines)
    {
        if (root is null) return;
        var s = Stats;
        int drawn = Records.Values.Count(r => r.Pattern is not null);
        var byType = Records.Values.Where(r => r.Pattern is not null).GroupBy(r => r.Pattern!.Type).OrderBy(t => t.Key)
            .Select(t => $"{types.Get(t.Key)?.Name ?? $"type {t.Key}"} ×{t.Count()}");
        lines.Add($"terrain: {drawn} of {Records.Count} patterns drawn ({string.Join(", ", byType)}), "
                  + $"{s.RegionsX} × {s.RegionsY} regions, {s.Surfaces} surfaces, {s.Vertices / 1000}k vertices, "
                  + $"{s.Triangles / 1000}k triangles; mesh {Timing.Mesh} ms, nodes {Timing.Nodes} ms"
                  + (MirrorBlocks > 0 ? $"; mirror asked for over {MirrorBlocks} blocks" : ""));
        lines.AddRange(log);
    }

    /// <summary>
    /// Asks for the mirror picture over the blocks that hold a pattern whose type reads it.
    /// </summary>
    void RequestMirror()
    {
        var mirroring = Records.Values.Where(r => r.Pattern is { } p && types.Get(p.Type) is { Mirror: true })
                                      .Select(r => r.MapPatternId).ToHashSet();
        if (mirroring.Count == 0) return;
        var boxes = map!.Blocks.Where(b => b.PatternIds.Overlaps(mirroring)).Select(b => b.Bounds).ToList();
        renderer!.Mirror.Set(this, boxes);
        MirrorBlocks = boxes.Count;
    }

    /// <summary>
    /// How many terrain blocks hold a pattern whose material reads the mirror picture.
    /// </summary>
    public int MirrorBlocks { get; private set; }

    void MakeNodes(TerrainMeshData data)
    {
        foreach (var region in data.Surfaces.GroupBy(s => s.Region))
        {
            var solid = new ArrayMesh();
            var blend = new ArrayMesh();
            foreach (var s in region)
            {
                var mats = MaterialsFor(s.MapPatternId);
                if (!s.Blend) AddSurface(solid, s, mats.Solid);
                else if (mats.Blend is not null) AddSurface(blend, s, mats.Blend);
            }
            if (solid.GetSurfaceCount() > 0)
                root!.AddChild(new MeshInstance3D { Name = $"Solid{region.Key}", Mesh = solid, Layers = RenderLayers.Terrain });
            if (blend.GetSurfaceCount() > 0)
                root!.AddChild(new MeshInstance3D
                {
                    Name = $"Blend{region.Key}", Mesh = blend, Layers = RenderLayers.Terrain,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
        }
    }

    static void AddSurface(ArrayMesh mesh, TerrainSurface s, Material material)
    {
        if (s.Indices.Length == 0) return;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        // System.Numerics and Godot vectors are both sequential floats
        arrays[(int)Mesh.ArrayType.Vertex] = MemoryMarshal.Cast<System.Numerics.Vector3, Vector3>(s.Positions).ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = MemoryMarshal.Cast<System.Numerics.Vector3, Vector3>(s.Normals).ToArray();
        arrays[(int)Mesh.ArrayType.Tangent] = s.Tangents;
        arrays[(int)Mesh.ArrayType.Color] = MemoryMarshal.Cast<System.Numerics.Vector4, Color>(s.Colors).ToArray();
        if (s.Uv2.Length > 0) arrays[(int)Mesh.ArrayType.TexUV2] = MemoryMarshal.Cast<System.Numerics.Vector2, Vector2>(s.Uv2).ToArray();
        arrays[(int)Mesh.ArrayType.Index] = s.Indices;
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
    }

    // ── Materials ───────────────────────────────────────────────────────────────────────────────────────────
    /// <summary>
    /// A pattern's two materials; the blend one is null when the pattern has no transition mask, and its blend patches
    /// are left out.
    /// </summary>
    (ShaderMaterial Solid, ShaderMaterial? Blend) MaterialsFor(int mapPatternId)
    {
        if (materials.TryGetValue(mapPatternId, out var mm)) return mm;
        var rc = renderer!.Context;
        var r = Records[mapPatternId];
        var def = r.Pattern!;
        var tex = r.TextureSource ?? def;
        var type = types.Get(def.Type)!;
        var diffuse = rc.Texture(tex.Texture);
        var normal = rc.Texture(tex.Normal);
        Cubemap? cube = null;
        if (type.EnvironmentCube)
        {
            cube = rc.Cubemap(map!.Settings.EnvironmentCube);
            if (cube is null) Note($"type {type.Name}: no environment cube map (graphics.xml <Enviroment><Cubemap>): drawn without it");
        }
        ShaderMaterial Make(string pass)
        {
            var mat = new ShaderMaterial { Shader = ShaderOf(type, pass) };
            shaded.Add((mat, type, pass));
            mat.SetShaderParameter("diffuse_tex", OrNil(diffuse));
            mat.SetShaderParameter("normal_tex", OrNil(normal));
            mat.SetShaderParameter("has_normal", normal is not null);
            mat.SetShaderParameter("tex_scale", new Vector2(def.TexScale[0], def.TexScale[1]));
            mat.SetShaderParameter("nrm_scale", new Vector2(def.NrmScale[0], def.NrmScale[1]));
            mat.SetShaderParameter("spec", new Vector2(def.SpecularIntensity, def.SpecularPower));
            if (type.EnvironmentCube)
            {
                mat.SetShaderParameter("env_cube", OrNil(cube));
                mat.SetShaderParameter("has_env_cube", cube is not null);
            }
            return mat;
        }
        var solid = Make("solid");
        // a solid pass whose shader reads the screen (a screen-space reflection) is drawn in Godot's transparent pass;
        // the lowest priority keeps it before every blend layer there, as the original draws the solid patches first
        solid.RenderPriority = (int)Material.RenderPriorityMin;
        var transitions = map!.Settings.Transitions;
        var mask = def.Transition >= 0 && def.Transition < transitions.Count ? rc.Texture(transitions[def.Transition]) : null;
        ShaderMaterial? blend = null;
        if (mask is null) Note($"pattern {def.Name}: no transition mask (index {def.Transition}): its blend patches are not drawn");
        else
        {
            blend = Make("blend");
            blend.SetShaderParameter("mask_tex", mask);
            // the blend layers in record order (rendering.md §3.3 draw order); the offset centres Godot's priority range
            blend.RenderPriority = Math.Clamp(r.Order - 64, -128, 127);
        }
        mm = (solid, blend);
        materials[mapPatternId] = mm;
        return mm;
    }

    static Variant OrNil(GodotObject? o) => o is null ? default : Variant.From(o);

    Shader? Shader(string path)
    {
        try { return renderer!.Context.Assets.Load<Shader>(path, AssetKinds.Shader); }
        catch (AssetLoadException e)
        {
            Note($"{path}: {e.Message}");
            return null;
        }
    }

    void Note(string line)
    {
        if (!log.Contains(line)) log.Add(line);
    }
}

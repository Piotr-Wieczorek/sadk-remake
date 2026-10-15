using System.Runtime.InteropServices;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// The terrain as Godot nodes (docs/remake/renderer.md §10.1): per region a <c>Solid</c> mesh (opaque, casting shadows)
/// and a <c>Blend</c> mesh (alpha-blended through the transition masks, casting none), one surface per pattern in record
/// order, each with its pattern type's shader (<c>shaders/terrain/&lt;type&gt;.gdshader</c> and
/// <c>&lt;type&gt;_blend.gdshader</c>, §7.1). The mesh data comes from <see cref="TerrainMesher"/>.
/// </summary>
public sealed partial class TerrainLayer : Node3D
{
    /// <summary>
    /// The shader file of each pattern type (<c>terrain_static_data.xml &lt;Pattern type&gt;</c>, terrain_shader.fx): 0 plain,
    /// 1 under-water ground, 2 swamp, 3 specular, 4 and 5 lava, 6 ice.
    /// </summary>
    public static readonly string[] TypeShaders = { "plain", "underwater", "swamp", "specular", "lava0", "lava1", "ice" };

    readonly RenderContext rc = null!;
    readonly MapData map = null!;
    readonly Dictionary<int, (ShaderMaterial Solid, ShaderMaterial Blend)> materials = new();

    /// <summary>
    /// The pattern records of the map, by map pattern id.
    /// </summary>
    public IReadOnlyDictionary<int, TerrainRecord> Records { get; private set; } = new Dictionary<int, TerrainRecord>();

    /// <summary>
    /// What was built, for the load report (the vertex arrays themselves are let go once the meshes hold them).
    /// </summary>
    public (int RegionsX, int RegionsY, int Surfaces, int Vertices, int Triangles) Stats { get; private set; }

    /// <summary>
    /// Problems met while building (a pattern type without a shader, a shader that does not load), each once.
    /// </summary>
    public List<string> Log { get; } = new();

    /// <summary>
    /// How long the mesh data and the Godot meshes took, in milliseconds.
    /// </summary>
    public (long Mesh, long Nodes) Timing { get; private set; }

    /// <summary>
    /// For Redot, which makes a node type's objects itself in some cases; a layer is always made by <see cref="Build"/>.
    /// </summary>
    public TerrainLayer() { }

    TerrainLayer(RenderContext rc, MapData map)
    {
        this.rc = rc;
        this.map = map;
        Name = "Terrain";
    }

    /// <summary>
    /// The terrain of a map, with regions of <c>regionBlocks</c> × <c>regionBlocks</c> terrain blocks.
    /// </summary>
    public static TerrainLayer Build(RenderContext rc, MapData map, int regionBlocks)
    {
        var layer = new TerrainLayer(rc, map);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var g = map.Geometry;
        var mesher = new TerrainMesher(map.Map, (g.StepX, g.HeightScale, g.StepZ), map.PatternOf, map.TextureSource);
        if (map.Water is null) layer.Note("no water preset: the ground under water has no tint");
        var data = mesher.Build(map.Water, regionBlocks);
        long tMesh = sw.ElapsedMilliseconds;
        layer.Records = data.Records;
        layer.Stats = (data.RegionsX, data.RegionsY, data.Surfaces.Count, data.VertexCount, data.TriangleCount);
        layer.MakeNodes(data);
        layer.Timing = (tMesh, sw.ElapsedMilliseconds - tMesh);
        return layer;
    }

    void MakeNodes(TerrainMeshData data)
    {
        foreach (var region in data.Surfaces.GroupBy(s => s.Region))
        {
            var solid = new ArrayMesh();
            var blend = new ArrayMesh();
            foreach (var s in region)
            {
                var mats = MaterialsFor(s.MapPatternId);
                AddSurface(s.Blend ? blend : solid, s, s.Blend ? mats.Blend : mats.Solid);
            }
            if (solid.GetSurfaceCount() > 0)
                AddChild(new MeshInstance3D { Name = $"Solid{region.Key}", Mesh = solid, Layers = RenderLayers.Terrain });
            if (blend.GetSurfaceCount() > 0)
                AddChild(new MeshInstance3D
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
    (ShaderMaterial Solid, ShaderMaterial Blend) MaterialsFor(int mapPatternId)
    {
        if (materials.TryGetValue(mapPatternId, out var mm)) return mm;
        var r = Records[mapPatternId];
        var def = r.Pattern!;
        var tex = r.TextureSource ?? def;
        var type = def.Type >= 0 && def.Type < TypeShaders.Length ? TypeShaders[def.Type] : null;
        if (type is null)
        {
            Note($"pattern {def.Name}: type {def.Type} has no shader; drawn plain");
            type = "plain";
        }
        var diffuse = rc.Texture(tex.Texture);
        var normal = rc.Texture(tex.Normal);
        // graphics.xml <Enviroment><Cubemap texture>; without it the swamp is drawn without its reflection
        var envCube = def.Type == 2 ? rc.Cubemap(map.Settings.EnvironmentCube) : null;
        if (def.Type == 2 && envCube is null) Note("no environment cube map (graphics.xml <Enviroment><Cubemap>): swamp drawn without its reflection");
        ShaderMaterial Make(string file)
        {
            var mat = new ShaderMaterial { Shader = Shader(file) };
            mat.SetShaderParameter("diffuse_tex", OrNil(diffuse));
            mat.SetShaderParameter("normal_tex", OrNil(normal));
            mat.SetShaderParameter("has_normal", normal is not null);
            mat.SetShaderParameter("tex_scale", new Vector2(def.TexScale[0], def.TexScale[1]));
            mat.SetShaderParameter("nrm_scale", new Vector2(def.NrmScale[0], def.NrmScale[1]));
            if (def.Type == 3) mat.SetShaderParameter("spec", new Vector2(def.SpecularIntensity, def.SpecularPower));
            if (def.Type == 2) mat.SetShaderParameter("env_cube", OrNil(envCube));
            if (def.Type == 2) mat.SetShaderParameter("has_env_cube", envCube is not null);
            return mat;
        }
        var solid = Make($"shaders/terrain/{type}.gdshader");
        var blend = Make($"shaders/terrain/{type}_blend.gdshader");
        var transitions = map.Settings.Transitions;
        blend.SetShaderParameter("mask_tex", OrNil(def.Transition >= 0 && def.Transition < transitions.Count ? rc.Texture(transitions[def.Transition]) : null));
        // the blend layers in record order (rendering.md §3.3 draw order)
        blend.RenderPriority = Math.Clamp(r.Order - 64, -128, 127);
        mm = (solid, blend);
        materials[mapPatternId] = mm;
        return mm;
    }

    static Variant OrNil(GodotObject? o) => o is null ? default : Variant.From(o);

    Shader? Shader(string path)
    {
        try { return rc.Assets.Load<Shader>(path, AssetKinds.Shader); }
        catch (AssetLoadException e)
        {
            Note($"{path}: {e.Message}");
            return null;
        }
    }

    void Note(string line)
    {
        if (!Log.Contains(line)) Log.Add(line);
    }

    /// <summary>
    /// The number of distinct patterns the map uses per pattern type, for the load report.
    /// </summary>
    public IEnumerable<string> TypeCounts() => Records.Values
        .Where(r => r.Pattern is not null)
        .GroupBy(r => r.Pattern!.Type)
        .OrderBy(g => g.Key)
        .Select(g => $"{(g.Key >= 0 && g.Key < TypeShaders.Length ? TypeShaders[g.Key] : $"type {g.Key}")} ×{g.Count()}");
}

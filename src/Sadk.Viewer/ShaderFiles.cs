using Godot;

namespace Sadk.Viewer;

/// <summary>
/// The viewer's shaders, loaded from <c>res://shaders/</c> (the sources and what they port are described in each file).
/// Variants of one shader are chosen by preprocessor defines in front of an include of its <c>.gdshaderinc</c>.
/// </summary>
public static class ShaderFiles
{
    public static readonly Shader TerrainSolid = GD.Load<Shader>("res://shaders/terrain_solid.gdshader");
    public static readonly Shader TerrainBlend = GD.Load<Shader>("res://shaders/terrain_blend.gdshader");
    public static readonly Shader Water = GD.Load<Shader>("res://shaders/water.gdshader");
    public static readonly Shader WaterScreenSpace = GD.Load<Shader>("res://shaders/water_ssr.gdshader");
    public static readonly Shader Settler = GD.Load<Shader>("res://shaders/settler.gdshader");
    public static readonly Shader Building = GD.Load<Shader>("res://shaders/building.gdshader");
    public static readonly Shader BuildingCut = GD.Load<Shader>("res://shaders/building_cut.gdshader");
    public static readonly Shader Sky = GD.Load<Shader>("res://shaders/sky.gdshader");
    public static readonly Shader SkyOriginal = GD.Load<Shader>("res://shaders/sky_original.gdshader");
    public static readonly Shader Overlay = GD.Load<Shader>("res://shaders/overlay.gdshader");
    public static readonly Shader OverlayOnTop = GD.Load<Shader>("res://shaders/overlay_on_top.gdshader");

    /// <summary>
    /// The vertex animation of an object shader of the original (<c>object.gdshaderinc</c>).
    /// </summary>
    public enum ObjectAnim { None, Tree, Willow, Flag, WaterPlant, WaterLily, Duck, Ice, RouteBuoy }

    /// <summary>
    /// The animation that goes with a landscape element's shader (map_objects.xml) or with the route buoy.
    /// </summary>
    public static ObjectAnim AnimOf(string shader, string element) => element == "RouteBuoy" ? ObjectAnim.RouteBuoy : shader.ToLowerInvariant() switch
    {
        "tree_shader.fx" or "tree_shader2.fx" or "tree_shader_winter.fx" => ObjectAnim.Tree,
        "tree_shader_willow.fx" => ObjectAnim.Willow,
        "flag_shader.fx" => ObjectAnim.Flag,        // harborflag_shader.fx computes the strength and never applies it
        "waterplants_shader.fx" => ObjectAnim.WaterPlant,
        "waterlily_shader.fx" => ObjectAnim.WaterLily,
        "duck_shader.fx" => ObjectAnim.Duck,
        "ice_shader.fx" => ObjectAnim.Ice,
        _ => ObjectAnim.None,
    };

    /// <summary>
    /// What an object shader of the original does beyond the plain doodad path (<c>object.gdshaderinc</c>).
    /// </summary>
    public enum ObjectKind { Plain, PassBlend, Stone, Rock, Rock2, WaterHaze, Decal }

    /// <summary>
    /// The direct light of an object shader's vertex shader: saturate(N.L) * lightColor, times the vertex colour in
    /// tree_shader.fx, and lightColor - ambient without N.L in weed_shader.fx.
    /// </summary>
    public enum ObjectLight { Direct, DirectVertexColour, Weed }

    public static ObjectLight LightOf(string shader) => shader.ToLowerInvariant() switch
    {
        "tree_shader.fx" => ObjectLight.DirectVertexColour,
        "weed_shader.fx" => ObjectLight.Weed,
        _ => ObjectLight.Direct,
    };

    /// <summary>
    /// How one material of a landscape element is drawn.
    /// </summary>
    public readonly record struct ObjectStyle(int BlendMode, bool AlphaTest, bool DoubleSided = false,
        ObjectAnim Anim = ObjectAnim.None, ObjectKind Kind = ObjectKind.Plain, bool ClipWater = false,
        bool ShadowReceive = true, ObjectLight Light = ObjectLight.Direct);

    /// <summary>
    /// The kind that goes with an object shader of map_objects.xml (the files in game/gfx/fx_20).
    /// </summary>
    public static ObjectKind KindOf(string shader) => shader.ToLowerInvariant() switch
    {
        "tree_shader2.fx" or "tree_shader_winter.fx" or "tree_shader_willow.fx" or "weed_shader.fx" => ObjectKind.PassBlend,
        "stone_shader.fx" => ObjectKind.Stone,
        "rock_shader.fx" => ObjectKind.Rock,
        "rock_shader2.fx" => ObjectKind.Rock2,
        "waterplants_shader.fx" or "waterlily_shader.fx" or "duck_shader.fx" => ObjectKind.WaterHaze,
        _ => ObjectKind.Plain,
    };

    /// <summary>
    /// The water haze constants of a kind (g_waterHazeColorTop, g_waterHazeColorBottom, g_waterHazeMax of its file).
    /// </summary>
    public static (Vector3 Top, Vector3 Bottom, float Max)? HazeOf(ObjectKind k) => k switch
    {
        ObjectKind.Rock => (new Vector3(0.5f, 0.5f, 0.8f), new Vector3(0, 0, 0.05f), 5.5f),
        ObjectKind.Rock2 => (new Vector3(0.3f, 0.3f, 0.8f), new Vector3(0, 0, 0.05f), 7.0f),
        ObjectKind.WaterHaze => (new Vector3(0, 0.8f, 0.3f), new Vector3(0, 0, 0.05f), 7.0f),
        _ => null,
    };

    public static Shader Object(ObjectStyle st)
    {
        if (objects.TryGetValue(st, out var s)) return s;
        var defines = new List<string>();
        if (st.Kind == ObjectKind.Decal) defines.Add("DECAL");
        else if (st.Kind == ObjectKind.PassBlend) defines.Add("PASS_BLEND");
        else if (st.BlendMode == 1) defines.Add("BLEND_MIX");
        else if (st.BlendMode == 2) defines.Add("BLEND_ADD");
        if (st.Kind == ObjectKind.Stone) defines.Add("STONE");
        else if (st.AlphaTest) defines.Add("ALPHA_TEST");
        if (st.Kind == ObjectKind.Rock2) defines.Add("VCOL_ALL");
        if (HazeOf(st.Kind) is not null) defines.Add("HAZE");
        if (st.DoubleSided) defines.Add("DOUBLE_SIDED");
        if (st.ClipWater) defines.Add("CLIP_WATER");
        if (!st.ShadowReceive) defines.Add("NO_SHADOW_RECEIVE");
        if (st.Light == ObjectLight.DirectVertexColour) defines.Add("VCOL_DIRECT");
        else if (st.Light == ObjectLight.Weed) defines.Add("WEED");
        if (st.Anim != ObjectAnim.None) defines.Add("ANIM_" + st.Anim.ToString().ToUpperInvariant());
        s = new Shader
        {
            Code = "shader_type spatial;\n" + string.Concat(defines.Select(d => $"#define {d}\n"))
                 + "#include \"res://shaders/object.gdshaderinc\"\n",
        };
        objects[st] = s;
        return s;
    }

    static readonly Dictionary<ObjectStyle, Shader> objects = new();

    /// <summary>
    /// A pass of particle_shader.fx (<c>particle.gdshaderinc</c>, sadk-resurrected docs/sim/particles.md §3.11); a
    /// pass index outside 0..5 (no shipped effect has one) falls back to pass 0 here.
    /// </summary>
    public static Shader Particle(int pass)
    {
        if (pass is < 0 or > 5) pass = 0;
        return particles[pass] ??= new Shader
        {
            Code = $"shader_type spatial;\n#define PASS_{pass}\n#include \"res://shaders/particle.gdshaderinc\"\n",
        };
    }

    static readonly Shader?[] particles = new Shader?[6];
}

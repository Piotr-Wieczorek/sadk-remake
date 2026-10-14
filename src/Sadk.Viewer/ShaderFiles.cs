using Godot;

namespace Sadk.Viewer;

/// The viewer's shaders, loaded from `res://shaders/` (the sources and what they port are described in each file).
/// Variants of one shader are chosen by preprocessor defines in front of an include of its `.gdshaderinc`.
public static class ShaderFiles
{
    public static readonly Shader TerrainSolid = GD.Load<Shader>("res://shaders/terrain_solid.gdshader");
    public static readonly Shader TerrainBlend = GD.Load<Shader>("res://shaders/terrain_blend.gdshader");
    public static readonly Shader Water = GD.Load<Shader>("res://shaders/water.gdshader");
    public static readonly Shader Sky = GD.Load<Shader>("res://shaders/sky.gdshader");
    public static readonly Shader Overlay = GD.Load<Shader>("res://shaders/overlay.gdshader");
    public static readonly Shader OverlayOnTop = GD.Load<Shader>("res://shaders/overlay_on_top.gdshader");

    /// The vertex animation of an object shader of the original (`object.gdshaderinc`).
    public enum ObjectAnim { None, Tree, Willow, Flag, WaterPlant, WaterLily, Duck, Ice, RouteBuoy }

    /// The animation that goes with a landscape element's shader (map_objects.xml) or with the route buoy.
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

    /// The object shader for a blend mode (rendering.md §3.11: 0 alpha test, 1 alpha test and blending, 2 additive),
    /// alpha test, double-sidedness and vertex animation.
    public static Shader Object(int blendMode, bool alphaTest, bool doubleSided = false, ObjectAnim anim = ObjectAnim.None)
    {
        var key = (blendMode, alphaTest, doubleSided, anim);
        if (objects.TryGetValue(key, out var s)) return s;
        var defines = new List<string>();
        if (blendMode == 1) defines.Add("BLEND_MIX");
        if (blendMode == 2) defines.Add("BLEND_ADD");
        if (alphaTest) defines.Add("ALPHA_TEST");
        if (doubleSided) defines.Add("DOUBLE_SIDED");
        if (anim != ObjectAnim.None) defines.Add("ANIM_" + anim.ToString().ToUpperInvariant());
        s = new Shader
        {
            Code = "shader_type spatial;\n" + string.Concat(defines.Select(d => $"#define {d}\n"))
                 + "#include \"res://shaders/object.gdshaderinc\"\n",
        };
        objects[key] = s;
        return s;
    }

    static readonly Dictionary<(int, bool, bool, ObjectAnim), Shader> objects = new();
}

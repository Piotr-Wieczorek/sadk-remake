using Godot;

namespace Sadk.Viewer;

/// The original's light model (rendering.md §3.4, §3.13; `shared.inc` CalcLight, `terrain_shader.fx`), shared by
/// every lit shader of the viewer through global shader parameters:
///
///     light  = ambient + lightColor * saturate(dot(N, -mainLight)) * shadow        (gamma space)
///     colour = light * texture
///
/// `shadow` is 1 where lit and `g_ShadowIntensity` in shadow, which the device holds as
/// 1 - clamp(elevationFactor * env.shadowIntensity, 0, 1) (SetInverseClampedFloat_15c S 004f5120).
/// The light is computed in gamma space and handed to Godot as its linear value, and the texture is linearised the
/// same way, so their product comes out as the original's gamma-space product. Godot's own ambient and reflected
/// light must be off in the environment.
public static class OriginalLight
{
    public static void Register()
    {
        var known = RenderingServer.GlobalShaderParameterGetList();
        void Add(string name, RenderingServer.GlobalShaderParameterType type, Variant value)
        {
            if (!known.Contains(name)) RenderingServer.GlobalShaderParameterAdd(name, type, value);
        }
        Add("sadk_light_color", RenderingServer.GlobalShaderParameterType.Vec3, new Vector3(0.9375f, 0.898f, 0.781f));
        Add("sadk_ambient", RenderingServer.GlobalShaderParameterType.Vec3, new Vector3(0.6f, 0.5f, 0.6f));
        Add("sadk_shadow", RenderingServer.GlobalShaderParameterType.Float, 0.1f);
        Add("sadk_light_dir", RenderingServer.GlobalShaderParameterType.Vec3, new Vector3(0, -1, 0));
    }

    /// <param name="lightDirD3D">the direction the light travels, in the original's world (Godot's with z negated)</param>
    public static void Set(Vector3 lightColor, Vector3 ambient, float shadow, Vector3 lightDirD3D)
    {
        RenderingServer.GlobalShaderParameterSet("sadk_light_color", lightColor);
        RenderingServer.GlobalShaderParameterSet("sadk_ambient", ambient);
        RenderingServer.GlobalShaderParameterSet("sadk_shadow", shadow);
        RenderingServer.GlobalShaderParameterSet("sadk_light_dir", lightDirD3D);
    }

    /// The factor of the direct light in shadow: 1 - clamp(clamp((|elevation| - 20°) / 20°, 0, 1) * shadowIntensity,
    /// 0, 1) (MapEnvData::ApplyToDevice S 006ae3a0, SetInverseClampedFloat_15c S 004f5120).
    public static float ShadowFactor(int elevationDeg, float shadowIntensity)
    {
        float e = Math.Clamp((MathF.Abs(elevationDeg) - 20f) / 20f, 0, 1);
        return 1 - Math.Clamp(e * shadowIntensity, 0, 1);
    }

    /// The light() function of every lit shader. The scene has one directional light; its shadow map gives
    /// ATTENUATION (1 lit, 0 in shadow), its colour is not used.
    public const string LightFunction = """
global uniform vec3 sadk_light_color;
global uniform vec3 sadk_ambient;
global uniform float sadk_shadow;
void light() {
	float ndl = clamp(dot(NORMAL, LIGHT), 0.0, 1.0);
	float sh = mix(sadk_shadow, 1.0, ATTENUATION);
	DIFFUSE_LIGHT = pow(max(sadk_ambient + sadk_light_color * ndl * sh, vec3(0.0)), vec3(2.2));
}
""";

    /// Material of a .KEX mesh: texture times the light. `mode` is the landscape element's blend mode
    /// (rendering.md §3.11): 0 alpha test at 0.5 when the texture has alpha, 1 alpha test and blending, 2 additive
    /// without fog. Mode 1 first writes depth for its opaque pixels (Godot's alpha depth prepass), unlike the original,
    /// whose blending turns depth writes off (SetAlphaBlend S 004d4710): with instances drawn unsorted that lets
    /// foliage cards paint over nearer ones in hard rectangles. Translucent parts still blend in drawing order.
    /// Back faces are culled as in the original (D3DCULL_CW in the main view, Scene::RenderPasses
    /// S 0067eb20 and CGraphicDevice::SetCullMode S 004d3c20); `doubleSided` for the shaders whose passes set
    /// `Cullmode = None` (of the map objects only `weed_shader.fx`).
    public static Shader ObjectShader(int mode, bool alphaTest, bool doubleSided = false)
    {
        if (!Shaders.TryGetValue((mode, alphaTest, doubleSided), out var s))
            Shaders[(mode, alphaTest, doubleSided)] = s = new Shader { Code = ObjectCode(mode, alphaTest, doubleSided) };
        return s;
    }

    static readonly Dictionary<(int, bool, bool), Shader> Shaders = new();

    static string ObjectCode(int mode, bool alphaTest, bool doubleSided) => $$"""
shader_type spatial;
render_mode {{(doubleSided ? "cull_disabled" : "cull_back")}}{{mode switch { 1 => ", blend_mix, depth_prepass_alpha", 2 => ", blend_add, depth_draw_never, fog_disabled", _ => "" }}};
uniform sampler2D albedo_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_tex = false;
uniform vec3 tint = vec3(1.0);
{{LightFunction}}
void fragment() {
	vec4 t = has_tex ? texture(albedo_tex, UV) : vec4(tint, 1.0);
	ALBEDO = pow(max(t.rgb, vec3(0.0)), vec3(2.2));
	{{(alphaTest || mode == 1 ? "if (t.a < 0.5) discard;" : "")}}
	{{(mode is 1 or 2 ? "ALPHA = t.a;" : "")}}
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	// Godot turns the normal of a back face toward the viewer; the original lights the back of a double-sided
	// mesh with the mesh's own normal.
	if (!FRONT_FACING) NORMAL = -NORMAL;
}
""";
}

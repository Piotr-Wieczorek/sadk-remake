using Godot;

namespace Sadk.Viewer;

/// The original's light model (rendering.md §3.4, §3.13; `shared.inc` CalcLight, `terrain_shader.fx`), shared by
/// every lit shader of the viewer (`shaders/original_light.gdshaderinc`) through global shader parameters:
///
///     light  = ambient + lightColor * saturate(dot(N, -mainLight)) * shadow        (gamma space)
///     colour = light * texture
///
/// `shadow` is 1 where lit and `g_ShadowIntensity` in shadow, which the device holds as
/// 1 - clamp(elevationFactor * env.shadowIntensity, 0, 1) (SetInverseClampedFloat_15c S 004f5120).
/// The light is computed in gamma space and handed to Godot as its linear value, and the texture is linearised the
/// same way, so their product comes out as the original's gamma-space product. Godot's own ambient and reflected
/// light must be off in the environment. The global parameters are declared in project.godot ([shader_globals]).
public static class OriginalLight
{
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
}

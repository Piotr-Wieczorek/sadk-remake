using Godot;

namespace Sadk.Viewer;

/// <summary>
/// The original's light model (rendering.md §3.4, §3.13; <c>shared.inc</c> CalcLight, <c>terrain_shader.fx</c>), shared by
/// every lit shader of the viewer (<c>shaders/original_light.gdshaderinc</c>) through global shader parameters:
/// <code><![CDATA[
/// light  = ambient + lightColor * saturate(dot(N, -mainLight)) * shadow        (gamma space)
/// colour = light * texture
/// ]]></code>
/// <para>
/// <c>shadow</c> is 1 where lit and <c>g_ShadowIntensity</c> in shadow, which the device holds as
/// 1 - clamp(elevationFactor * env.shadowIntensity, 0, 1) (SetInverseClampedFloat_15c S 004f5120).
/// The light is computed in gamma space and handed to Godot as its linear value, and the texture is linearised the
/// same way, so their product comes out as the original's gamma-space product. Godot's own ambient and reflected
/// light must be off in the environment. The global parameters are declared in project.godot ([shader_globals]).
/// </para>
/// </summary>
public static class OriginalLight
{
    /// <param name="lightColor">the sun's colour, in gamma space</param>
    /// <param name="ambient">the ambient colour, in gamma space</param>
    /// <param name="shadow">the factor of the direct light in shadow (<see cref="ShadowFactor"/>)</param>
    /// <param name="lightDirD3D">the direction the light travels, in the original's world (Godot's with z negated)</param>
    public static void Set(Vector3 lightColor, Vector3 ambient, float shadow, Vector3 lightDirD3D)
    {
        RenderingServer.GlobalShaderParameterSet("sadk_light_color", lightColor);
        RenderingServer.GlobalShaderParameterSet("sadk_ambient", ambient);
        RenderingServer.GlobalShaderParameterSet("sadk_shadow", shadow);
        RenderingServer.GlobalShaderParameterSet("sadk_light_dir", lightDirD3D);
    }

    /// <summary>
    /// The factor of the direct light in shadow: 1 - clamp(clamp((|elevation| - 20°) / 20°, 0, 1) * shadowIntensity,
    /// 0, 1) (MapEnvData::ApplyToDevice S 006ae3a0, SetInverseClampedFloat_15c S 004f5120).
    /// </summary>
    public static float ShadowFactor(int elevationDeg, float shadowIntensity)
    {
        float e = Math.Clamp((MathF.Abs(elevationDeg) - 20f) / 20f, 0, 1);
        return 1 - Math.Clamp(e * shadowIntensity, 0, 1);
    }
}

using Godot;
using Sadk.Engine;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// A terrain pattern's values as its material's uniforms (renderer.md §10.4): what every pattern type's shader may declare
/// (<c>shaders/terrain/types.xml</c>, compiled without <c>TERRAIN_GPU</c>: one pattern drawn on its own). The terrain reads the same
/// values from its pattern table (<see cref="TerrainGpu"/>); whoever draws a pattern outside the terrain (the map editor's test patch of
/// a new texture, map-editor.md §4.4) sets them here, so a pattern looks the same wherever it is drawn:
/// <list type="bullet">
/// <item><description><c>diffuse_tex</c>, <c>normal_tex</c>, <c>has_normal</c>: the picture and the normal map (none: drawn flat);</description></item>
/// <item><description><c>tex_scale</c>, <c>nrm_scale</c>: <c>texScale</c> and <c>nrmScale</c>;</description></item>
/// <item><description><c>spec</c>: <c>specularIntensity</c>, <c>specularPower</c>;</description></item>
/// <item><description><c>depth_tex</c>, <c>has_depth</c>, <c>parallax_depth</c>: the depth map and how deep it reaches
/// (<c>parallaxHeight</c>), the remake's own (renderer.md §25 item 3; no depth map: no parallax).</description></item>
/// </list>
/// </summary>
[ModApi(Since = "0.3")]
public static class TerrainPatternMaterial
{
    /// <summary>
    /// Sets a pattern's uniforms on a material of its type's shader.
    /// </summary>
    /// <param name="material">the material</param>
    /// <param name="pattern">the pattern (its scales and shading values)</param>
    /// <param name="diffuse">its picture (an alias's: its base pattern's)</param>
    /// <param name="normal">its normal map, or null</param>
    /// <param name="depth">its depth map, or null</param>
    public static void Set(ShaderMaterial material, TerrainPattern pattern, Texture2D? diffuse, Texture2D? normal, Texture2D? depth)
    {
        material.SetShaderParameter("diffuse_tex", OrNil(diffuse));
        material.SetShaderParameter("normal_tex", OrNil(normal));
        material.SetShaderParameter("has_normal", normal is not null);
        material.SetShaderParameter("tex_scale", new Vector2(pattern.TexScale[0], pattern.TexScale[1]));
        material.SetShaderParameter("nrm_scale", new Vector2(pattern.NrmScale[0], pattern.NrmScale[1]));
        material.SetShaderParameter("spec", new Vector2(pattern.SpecularIntensity, pattern.SpecularPower));
        material.SetShaderParameter("depth_tex", OrNil(depth));
        material.SetShaderParameter("has_depth", depth is not null && pattern.ParallaxHeight > 0);
        material.SetShaderParameter("parallax_depth", pattern.ParallaxHeight);
    }

    static Variant OrNil(GodotObject? o) => o is null ? default : Variant.From(o);
}

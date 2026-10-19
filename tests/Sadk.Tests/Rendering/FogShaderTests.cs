namespace Sadk.Tests.Rendering;

/// <summary>
/// The original's fog in every world pass (sadk-resurrected docs/sim/rendering.md §3.13, docs/remake/renderer.md §11.1):
/// each spatial shader of core.game and the engine writes Godot's <c>FOG</c> output through
/// <c>shaders/sadk/fog.gdshaderinc</c>, or declares <c>fog_disabled</c> as the original draws it without fog (additive
/// objects). A pass that did neither would fall back to Godot's depth fog, a smoothstep on the radial distance. A pass that
/// blends as the original blends (<c>shaders/sadk/gamma_blend.gdshaderinc</c>) turns Godot's fog off in Forward+ and mixes
/// the same fog into its colour itself.
/// </summary>
public sealed class FogShaderTests
{
    public static IEnumerable<object[]> SpatialShaders() =>
        ShaderSources.SpatialShaders().SelectMany(s => ShaderSources.Renderers.Select(r => new object[] { s, r }));

    [Theory]
    [MemberData(nameof(SpatialShaders))]
    public void EveryWorldPassWritesTheOriginalsFogOrNone(string shader, string renderer)
    {
        var text = ShaderSources.For(shader, renderer);
        bool writes = text.Contains("FOG = ", StringComparison.Ordinal) && text.Contains("sadk_fog", StringComparison.Ordinal);
        bool none = ShaderSources.RenderModes(text).Contains("fog_disabled");
        bool folded = text.Contains("sadk_blend_light(", StringComparison.Ordinal);
        Assert.True(writes || none, $"{shader} ({renderer}) writes no FOG and does not declare fog_disabled");
        Assert.False(writes && none && !folded, $"{shader} ({renderer}) writes FOG although fog_disabled drops it");
    }

    [Fact]
    public void TheOriginalSkyDomeIsFogged()
    {
        var text = ShaderSources.Expand("shaders/sky/sky_original.gdshader");
        Assert.Contains("sadk_fog_amount(", text);
        Assert.Contains("uniform bool mirror_view", text);
    }
}

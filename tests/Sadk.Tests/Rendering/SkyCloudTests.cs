using System.Text.RegularExpressions;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The sky's cloud scroll (sadk-resurrected docs/sim/rendering.md §3.13, docs/remake/renderer.md §11): the original moves the
/// skydome texture by <c>g_Timer.y × (0.015, 0.005)</c> (<c>enviroment_shader.fx</c> <c>Main_VertexShader</c>), where
/// <c>g_Timer.y</c> is the logic's accumulated game time in seconds (<c>Scene::UpdateDetailFlagsAndTime</c> S 0067f6b0 copies
/// <c>NLogic::System +0x7c</c> into <c>Scene +0x4c</c>, <c>BeginRendering</c> S 004d78a0 publishes it), the same value in the
/// main view and in the mirror (<c>RenderReflectionPass</c> S 00680ab0). The remake's shaders read the presentation clock
/// <c>sadk_time</c> (seconds of game time, stopped while paused) in every view, and the mirror meets the main camera's cloud
/// layer, as the original's mirror meets the main camera's dome.
/// </summary>
public sealed partial class SkyCloudTests
{
    static string Repo()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "Sadk.Presentation", "assets"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("the repository root");
    }

    static string Shader(string logical) => File.ReadAllText(Path.Combine(Repo(), "src", "Sadk.Presentation", "assets", logical));

    [GeneratedRegex(@"const\s+vec2\s+SKY_SCROLL\s*=\s*vec2\(\s*([0-9.]+)\s*,\s*([0-9.]+)\s*\)\s*;")]
    private static partial Regex Scroll();

    [Fact]
    public void TheCloudsMoveByTheOriginalsOffsetPerSecond()
    {
        var layer = Shader("shaders/sky/layer.gdshaderinc");
        var m = Scroll().Match(layer);
        Assert.True(m.Success, "layer.gdshaderinc declares SKY_SCROLL");
        // enviroment_shader.fx: texcoord0.x += g_Timer.y * 0.015; texcoord0.y += g_Timer.y * 0.005 (after the rotation,
        // RenderSkydome S 00683e50), g_Timer.y in seconds (S 0067f6b0)
        Assert.Equal(0.015, double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(0.005, double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
        // declared and added once, after the rotation, scaled by the time argument alone
        Assert.Equal(2, Regex.Matches(layer, @"\bSKY_SCROLL\b").Count);
        Assert.Contains("+ time * SKY_SCROLL;", layer, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\b(layered_sky_from|layered_sky|dome_sky)\s*\(")]
    private static partial Regex SkyCall();

    // the last top-level argument of the call whose opening parenthesis ends at index open
    static string LastArgument(string text, int open)
    {
        int depth = 1, start = open;
        for (int i = open; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '(') depth++;
            else if (c == ')' && --depth == 0) return text[start..i].Trim();
            else if (c == ',' && depth == 1) start = i + 1;
        }
        throw new InvalidDataException("an unclosed call");
    }

    [Theory]
    [InlineData("shaders/sky/sky.gdshader")]
    [InlineData("shaders/sky/sky_original.gdshader")]
    [InlineData("shaders/sadk/reflection_ssr.gdshaderinc")]
    public void EveryViewTakesTheCloudTimeFromThePresentationClock(string shader)
    {
        var text = Shader(shader);
        Assert.DoesNotMatch(new Regex(@"\bTIME\b"), text);
        // the time is the last argument of every sky call: sadk_time, in the main view and the mirror alike (a function's
        // own declaration names its parameter "time")
        var calls = SkyCall().Matches(text).Cast<Match>().Select(m => LastArgument(text, m.Index + m.Length))
            .Where(a => !a.StartsWith("float ", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(calls);
        Assert.All(calls, a => Assert.Equal("sadk_time", a));
    }

    [Fact]
    public void TheMirrorMeetsTheMainCamerasCloudLayer()
    {
        // the original's mirror draws the dome of the main camera (SkyRenderer::Update S 006af210 takes the eye once per
        // frame): seen from the mirrored eye, as far below the water as the eye is above it
        var layer = Shader("shaders/sky/layer.gdshaderinc");
        Assert.Contains("2.0 * sadk_water_level - eye.y", layer, StringComparison.Ordinal);
        Assert.Contains("float rise = sadk_sky_apex.y - origin.y;", layer, StringComparison.Ordinal);
        var sky = Shader("shaders/sky/sky.gdshader");
        Assert.Contains("uniform bool mirror_view;", sky, StringComparison.Ordinal);
        Assert.Contains("layered_sky_from(sky_mirrored_eye(), EYEDIR, sadk_time)", sky, StringComparison.Ordinal);
    }
}

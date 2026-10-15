using System.Text.RegularExpressions;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The original's fog in every world pass (sadk-resurrected docs/sim/rendering.md §3.13, docs/remake/renderer.md §11.1):
/// each spatial shader of core.game and the engine writes Godot's <c>FOG</c> output through
/// <c>shaders/sadk/fog.gdshaderinc</c>, or declares <c>fog_disabled</c> as the original draws it without fog (additive
/// objects). A pass that did neither would fall back to Godot's depth fog, a smoothstep on the radial distance.
/// </summary>
public sealed partial class FogShaderTests
{
    [GeneratedRegex("^\\s*#include\\s+\"([^\"]+)\"", RegexOptions.Multiline)]
    private static partial Regex Include();

    static string Repo()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "Mods", "Core.Game", "assets"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("the repository root");
    }

    // the layers a shader's includes resolve through, top first: core.game's assets over the engine's
    static readonly string[] Layers =
    {
        Path.Combine(Repo(), "src", "Mods", "Core.Game", "assets"),
        Path.Combine(Repo(), "src", "Sadk.Presentation", "assets"),
    };

    static string? Find(string logical) =>
        Layers.Select(l => Path.Combine(l, logical)).FirstOrDefault(File.Exists);

    // a shader's text with its includes expanded, each file once (as Godot's preprocessor includes it)
    static string Expand(string logical, HashSet<string> seen)
    {
        if (!seen.Add(logical)) return "";
        var path = Find(logical) ?? throw new FileNotFoundException(logical);
        var text = File.ReadAllText(path);
        var dir = Path.GetDirectoryName(logical)!.Replace('\\', '/');
        return Include().Replace(text, m =>
        {
            var target = m.Groups[1].Value;
            var resolved = target.StartsWith("vfs://", StringComparison.Ordinal)
                ? target["vfs://".Length..]
                : Path.GetFullPath(Path.Combine("/", dir, target)).Replace('\\', '/').TrimStart('/');
            return Expand(resolved, seen);
        });
    }

    public static IEnumerable<object[]> SpatialShaders() =>
        Layers.SelectMany(l => Directory.EnumerateFiles(Path.Combine(l, "shaders"), "*.gdshader", SearchOption.AllDirectories)
                                        .Select(f => Path.GetRelativePath(l, f).Replace('\\', '/')))
              .Distinct()
              .Where(s => File.ReadAllText(Find(s)!).Contains("shader_type spatial", StringComparison.Ordinal))
              .Order(StringComparer.Ordinal)
              .Select(s => new object[] { s });

    [Theory]
    [MemberData(nameof(SpatialShaders))]
    public void EveryWorldPassWritesTheOriginalsFogOrNone(string shader)
    {
        var text = Regex.Replace(Expand(shader, new HashSet<string>()), "//[^\n]*", "");
        bool writes = text.Contains("FOG = ", StringComparison.Ordinal) && text.Contains("sadk_fog", StringComparison.Ordinal);
        bool none = Regex.IsMatch(text, @"render_mode[^;]*\bfog_disabled\b");
        Assert.True(writes || none, $"{shader} writes no FOG and does not declare fog_disabled");
        Assert.False(writes && none, $"{shader} writes FOG although fog_disabled drops it");
    }

    [Fact]
    public void TheOriginalSkyDomeIsFogged()
    {
        var text = Expand("shaders/sky/sky_original.gdshader", new HashSet<string>());
        Assert.Contains("sadk_fog_amount(", text);
        Assert.Contains("uniform bool mirror_view", text);
    }
}

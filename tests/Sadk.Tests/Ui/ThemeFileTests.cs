using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Sadk.Tests.Ui;

/// <summary>
/// The UI theme files (<c>assets/ui/theme.tres</c> of the engine and the mods, Sadk.Presentation.Ui.UiTheme) against the
/// code that names their type variations: a name the code uses but no theme declares would silently fall back to the
/// plain control's look.
/// </summary>
public sealed partial class ThemeFileTests
{
    static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));
    static string Src => Path.Combine(Repo(), "src");
    static string EngineTheme => Path.Combine(Src, "Sadk.Presentation", "assets", "ui", "theme.tres");

    [GeneratedRegex("""^(\w+)/base_type = &"(\w+)"$""", RegexOptions.Multiline)]
    private static partial Regex BaseType();

    [GeneratedRegex("""^\[ext_resource [^\]]*\bpath="([^"]+)"[^\]]*\]$""", RegexOptions.Multiline)]
    private static partial Regex ExtResource();

    [GeneratedRegex("""public const string (\w+) = "(\w+)";""")]
    private static partial Regex Constant();

    [GeneratedRegex("""ThemeTypeVariation = (?:(\w+)\.(\w+)|"(\w+)")""")]
    private static partial Regex Use();

    static IEnumerable<string> ThemeFiles() =>
        Directory.EnumerateFiles(Src, "theme.tres", SearchOption.AllDirectories)
            .Where(f => f.Replace('\\', '/').EndsWith("/assets/ui/theme.tres", StringComparison.Ordinal));

    static IEnumerable<string> SourceFiles() =>
        Directory.EnumerateFiles(Src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}Sadk.Viewer{Path.DirectorySeparatorChar}"));

    static Dictionary<string, string> Declared(string themeFile) =>
        BaseType().Matches(File.ReadAllText(themeFile)).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);

    [Fact]
    public void TheEngineThemeDeclaresEveryNamedVariation()
    {
        var declared = Declared(EngineTheme);
        var names = Constant().Matches(File.ReadAllText(Path.Combine(Src, "Sadk.Presentation", "Ui", "ThemeVariations.cs")))
            .Select(m => m.Groups[2].Value).ToList();
        Assert.NotEmpty(names);
        var missing = names.Where(n => !declared.ContainsKey(n)).ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void EveryVariationTheCodeUsesIsDeclaredInATheme()
    {
        var declared = ThemeFiles().SelectMany(f => Declared(f).Keys).ToHashSet(StringComparer.Ordinal);
        // the classes of names (ThemeVariations, a mod's own such as MainMenuTheme) and their constants
        var constants = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in SourceFiles())
        {
            var text = File.ReadAllText(file);
            foreach (Match c in Regex.Matches(text, """public static class (\w+)\s*\{(?<body>(?:[^{}]|\{[^{}]*\})*)\}"""))
                foreach (Match k in Constant().Matches(c.Groups["body"].Value))
                    constants[$"{c.Groups[1].Value}.{k.Groups[1].Value}"] = k.Groups[2].Value;
        }
        var missing = new List<string>();
        int uses = 0;
        foreach (var file in SourceFiles())
            foreach (Match u in Use().Matches(File.ReadAllText(file)))
            {
                uses++;
                string? name = u.Groups[3].Success ? u.Groups[3].Value
                    : constants.GetValueOrDefault($"{u.Groups[1].Value}.{u.Groups[2].Value}");
                if (name is null || !declared.Contains(name)) missing.Add($"{Path.GetFileName(file)}: {u.Value}");
            }
        Assert.True(uses > 10, $"only {uses} uses found");
        Assert.Empty(missing);
    }

    [Fact]
    public void ThemeFilesNameOnlyFilesThatExist()
    {
        var themes = ThemeFiles().ToList();
        Assert.Contains(EngineTheme, themes);
        var missing = new List<string>();
        foreach (var theme in themes)
            foreach (Match m in ExtResource().Matches(File.ReadAllText(theme)))
            {
                var path = m.Groups[1].Value;
                // relative paths name files next to the theme (VfsResourceLoader writes them against its vfs:// folder)
                if (!path.Contains("://", StringComparison.Ordinal) && !File.Exists(Path.Combine(Path.GetDirectoryName(theme)!, path)))
                    missing.Add($"{theme}: {path}");
            }
        Assert.Empty(missing);
    }

    [Theory]
    [InlineData("Head_Garamond")]
    [InlineData("Chapter_Garamond")]
    [InlineData("Subline_Garamond")]
    [InlineData("Body_Arial")]
    [InlineData("small_no_alias_white")]
    [InlineData("Mini_Silk")]
    public void EveryFontOfTheLayoutsHasItsOwnVectorStyle(string font)
    {
        // the vector interface font draws each of the original's fonts in a style of its own (UiFonts): its variation names
        // a font, a size and a colour, and the font file is one of the engine's
        var variation = Sadk.Presentation.Ui.UiFonts.LayoutVariation(font);
        Assert.NotNull(variation);
        var text = File.ReadAllText(EngineTheme);
        Assert.Matches($"(?m)^{variation}/fonts/font = SubResource\\(", text);
        Assert.Matches($"(?m)^{variation}/font_sizes/font_size = \\d+$", text);
        Assert.Matches($"(?m)^{variation}/colors/(font_color|garamond_body) = Color\\(", text);
    }

    [Fact]
    public void TheEngineThemesFontsAreTheEnginesFiles()
    {
        var fonts = ExtResource().Matches(File.ReadAllText(EngineTheme)).Select(m => m.Groups[1].Value)
            .Where(p => p.StartsWith("vfs://fonts/", StringComparison.Ordinal)).ToList();
        Assert.True(fonts.Count >= 3, string.Join(", ", fonts));
        var assets = Path.Combine(Src, "Sadk.Presentation", "assets");
        foreach (var f in fonts)
        {
            var file = Path.Combine(assets, f["vfs://".Length..]);
            Assert.True(File.Exists(file), file);
            // every bundled font carries its licence next to it
            Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(file)!, "OFL.txt")), file);
        }
    }
}

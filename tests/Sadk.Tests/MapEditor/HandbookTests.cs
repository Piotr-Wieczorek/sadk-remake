using System.Diagnostics;
using System.Text.RegularExpressions;
using Core.MapEditor;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The editor's handbook (docs/remake/map-editor.md §3, Help): both languages' Markdown pages exist, have the same structure and
/// convert; every picture they name is one <c>tools/handbook-shots.sh</c> takes; a picture that is missing shows its caption.
/// </summary>
public sealed partial class HandbookTests
{
    static string Root
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Sadk.sln"))) dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("the repository's root was not found");
        }
    }

    static string Page(string language) =>
        File.ReadAllText(Path.Combine(Root, "src/Base/core.mapeditor/assets/mapeditor/handbook", $"handbook.{language}.md"));

    [GeneratedRegex(@"^(#{1,6}) ", RegexOptions.Multiline)]
    private static partial Regex HeadingLine();

    // the sections: the number of headings of each level
    static int[] Levels(string markdown) =>
        HeadingLine().Matches(markdown).GroupBy(m => m.Groups[1].Length).OrderBy(g => g.Key).Select(g => g.Count()).ToArray();

    /// <summary>
    /// Both pages exist and say something; the pictures a page shows are named like the editor's own.
    /// </summary>
    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    public void ThePagesConvert(string language)
    {
        var markdown = Page(language);
        Assert.True(markdown.Length > 5000);
        var html = Handbook.Html(language, [markdown], _ => null);
        Assert.Contains("<!DOCTYPE html>", html);
        Assert.Contains("<nav class=\"contents\">", html);
        Assert.DoesNotContain(Handbook.ContentsMarker, html);
        Assert.Contains("<h2 id=", html);
        // every table of contents entry points at a heading that is there
        foreach (Match link in Regex.Matches(html, "<li><a href=\"#([^\"]+)\">"))
            Assert.Contains($"id=\"{link.Groups[1].Value}\"", html);
    }

    /// <summary>
    /// English and German have the same structure: the same headings of each level, the same pictures in the same order.
    /// </summary>
    [Fact]
    public void BothLanguagesHaveTheSameStructure()
    {
        string en = Page("en"), de = Page("de");
        Assert.Equal(Levels(en), Levels(de));
        Assert.Equal(Handbook.PictureNames(en).Select(Stem), Handbook.PictureNames(de).Select(Stem));
    }

    static string Stem(string path) => Path.GetFileNameWithoutExtension(path);

    /// <summary>
    /// Every picture the Markdown names is one the picture script takes, in the folder of its language.
    /// </summary>
    [Fact]
    public void EveryPictureIsOneTheScriptTakes()
    {
        var script = File.ReadAllText(Path.Combine(Root, "tools/handbook-shots.sh"));
        var taken = Regex.Matches(script, @"^([a-z0-9-]+)\|", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToHashSet();
        Assert.True(taken.Count > 20);
        foreach (var language in new[] { "en", "de" })
            foreach (var picture in Handbook.PictureNames(Page(language)))
            {
                var expected = language == "en" ? $"pictures/{Stem(picture)}.jpg" : $"pictures/de/{Stem(picture)}.jpg";
                Assert.Equal(expected, picture);
                Assert.Contains(Stem(picture), taken);
            }
    }

    /// <summary>
    /// A picture that is there is embedded in the file; a missing one shows its caption in its place.
    /// </summary>
    [Fact]
    public void AMissingPictureGivesItsCaption()
    {
        const string markdown = "# T\n\n## A\n\n![The first caption](pictures/a.jpg)\n\n![The second caption](pictures/b.jpg)\n";
        var html = Handbook.Html("en", [markdown], name => name == "pictures/a.jpg" ? [1, 2, 3] : null);
        Assert.Contains("<img src=\"data:image/jpeg;base64,AQID\"", html);
        Assert.Contains("<figcaption>The first caption</figcaption>", html);
        Assert.Contains("<figure class=\"missing\"><figcaption>The second caption</figcaption>", html);
        Assert.DoesNotContain("pictures/b.jpg", html);
    }

    /// <summary>
    /// The player's locale picks the page through a chain: the locale, its language, then English; a mod's third language is found.
    /// </summary>
    [Theory]
    [InlineData("de", "de,en")]
    [InlineData("de-AT", "de-at,de,en")]
    [InlineData("pt_BR", "pt-br,pt,en")]
    [InlineData("en", "en")]
    [InlineData("fr", "fr,en")]
    [InlineData("", "en")]
    public void TheLocalePicksThePageThroughAChain(string player, string chain) =>
        Assert.Equal(chain, string.Join(',', Handbook.PageLanguages(player)));

    /// <summary>
    /// Every picture the script takes is used by the English page (none is left over).
    /// </summary>
    [Fact]
    public void EveryPictureOfTheScriptIsShown()
    {
        var script = File.ReadAllText(Path.Combine(Root, "tools/handbook-shots.sh"));
        var taken = Regex.Matches(script, @"^([a-z0-9-]+)\|", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToHashSet();
        var shown = Handbook.PictureNames(Page("en")).Select(Stem).ToHashSet();
        Assert.Empty(taken.Except(shown));
    }
}

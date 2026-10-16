using System.Xml.Linq;
using Core.Game.Rendering.Panels;
using Godot;
using Sadk.Presentation.Ui;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The layout reader's text and pictures as the original builds them (sadk-resurrected docs/sim/ui-toolkit.md §3.1, §3.4,
/// ingame-ui.md §3.1.7, §3.10): the defaults a widget's text and a label's text have (<c>Text::ctor</c> S 004b3eee,
/// <c>Label::CreateWithText</c> S 004b2040), the fonts the layouts name and the theme variations they take, and the mapping
/// on a texture whose sides are no power of two (<c>CTexture::CreateD3DTexture</c> S 004e7a9e).
/// </summary>
public sealed class UiTextTests
{
    static UiElement Element(string xml) => new UiTemplates(null).Element(XElement.Parse(xml));

    static XDocument? Converted(string path) =>
        Simulation.MatchKit.Conversion is { } c && File.Exists(Path.Combine(c, "data", path)) ? XDocument.Load(Path.Combine(c, "data", path)) : null;

    [Fact]
    public void AWidgetsTextIsCentredInBodyArialAndALabelsLeftInSublineGaramond()
    {
        var e = Element("<w><text content=\"!X\"/></w>");
        var widget = e.Text()!;
        Assert.Equal("center", widget.Align);
        Assert.Null(widget.Font);
        var label = e.Text(label: true)!;
        Assert.Equal("left", label.Align);
        Assert.Equal("Subline_Garamond", label.Font);
        // what the layout gives wins over both
        var own = Element("<w><text font=\"Mini_Silk\" align=\"right\" wrapSize=\"420 200\"/></w>").Text(label: true)!;
        Assert.Equal(("Mini_Silk", "right"), (own.Font, own.Align));
        Assert.Equal(new Vector2(420, 200), own.Wrap);
    }

    [Theory]
    [InlineData("Head_Garamond", ThemeVariations.GaramondHead, GaramondRole.Head)]
    [InlineData("chapter_garamond", ThemeVariations.GaramondChapter, GaramondRole.Chapter)]
    [InlineData("Subline_Garamond", ThemeVariations.GaramondSubline, GaramondRole.Subline)]
    [InlineData("body_arial", ThemeVariations.BodyArial, null)]
    [InlineData("Mini_Silk", ThemeVariations.MiniSilk, null)]
    [InlineData("small_no_alias_white", ThemeVariations.SmallNoAliasWhite, null)]
    [InlineData("Gamertags_Garamond", null, null)]
    public void TheLayoutsFontsTakeTheirRoles(string font, string? variation, GaramondRole? role)
    {
        Assert.Equal(variation, UiFonts.LayoutVariation(font));
        Assert.Equal(role, UiFonts.Role(font));
    }

    [Fact]
    public void EveryFontTheShippedLayoutsNameHasARole()
    {
        var folder = Simulation.MatchKit.Conversion is { } c ? Path.Combine(c, "data", "game", "ui", "layout") : null;
        if (folder is null || !Directory.Exists(folder)) return;
        var unknown = Directory.EnumerateFiles(folder, "*.xml")
            .SelectMany(f => XDocument.Load(f).Descendants().SelectMany(e => e.Attributes()))
            .Where(a => a.Name.LocalName is "font" or "font_cursorover")
            .Select(a => a.Value).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(f => UiFonts.LayoutVariation(f) is null && !f.Equals("light_system_outlined", StringComparison.OrdinalIgnoreCase))
            .ToList();
        // light_system_outlined: only menusplash_dev.xml (the developers' splash), which the remake does not build
        Assert.Empty(unknown);
    }

    [Fact]
    public void AMappingOnATextureOfNoPowerOfTwoSizeIsScaledToTheFile()
    {
        // ui_loadingscreen: 1024 × 768 in the file, mapped 0 0 1024 1024 (menuLoading.xml): the whole picture
        Assert.Equal(new Rect2(0, 0, 1024, 768), UiBuilder.FileRegion(new Vector2(1024, 768), new Rect2(0, 0, 1024, 1024)));
        // a power-of-two texture keeps its mapping
        Assert.Equal(new Rect2(160, 896, 122, 20), UiBuilder.FileRegion(new Vector2(1024, 1024), new Rect2(160, 896, 122, 20)));
        if (Converted(LoadingPanelLayout) is { } doc)
            Assert.Equal("0 0 1024 1024", (string?)doc.Root!.Element("shape")?.Attribute("mapping"));
    }

    const string LoadingPanelLayout = "game/ui/layout/menuLoading.xml";

    [Fact]
    public void AColourAboveOneDrawsAsOne()
    {
        // NormalDialog_Title: color="1.0 1.0 1.0 255"
        Assert.Equal(new Color(1, 1, 1, 1), UiBuilder.Clamped(new Color(1f, 1f, 1f, 255f)));
    }
}

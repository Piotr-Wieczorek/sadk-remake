using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Core.Game.Rendering.Panels;
using Godot;
using Sadk.Presentation.Ui;

namespace Sadk.Tests.Ui;

/// <summary>
/// Where a text stands in its widget (<see cref="TextPlacement"/>): the original's arithmetic of <c>Text::Draw</c> S 004b43c0,
/// <c>BitmapFont::BuildGlyphQuads</c> S 004e2c60 and <c>Button::LayoutCaption</c> S 004afa10 (sadk-resurrected
/// docs/sim/ui-toolkit.md §3.1, §3.4), against numbers worked out by hand from the disassembly and against the original's
/// own pixels in the maintainer's screenshots (2560 × 1440).
/// </summary>
public sealed partial class TextPlacementTests
{
    static readonly Vector2I Screen768 = new(1024, 768), Screen1080 = new(1920, 1080), Screen1440 = new(2560, 1440);

    [Fact]
    public void APlaceInPixelsIsRoundedHalfUpAndTruncatedTowardsZero()
    {
        // (int)(float)(screen × value + 0.5): 12.732 → 12, 12.5 → 13, −4.5 + 0.5 → −4
        Assert.Equal(12, TextPlacement.Pixels(12.232f / 768f, 768));
        Assert.Equal(13, TextPlacement.Pixels(12.5f / 768f, 768));
        Assert.Equal(-4, TextPlacement.Pixels(-4.5f / 768f, 768));
        Assert.Equal(-4, TextPlacement.Pixels(-4.9f / 768f, 768));
        // a layout's whole pixels come back whole, at any screen
        foreach (var screen in new[] { Screen768, Screen1080, Screen1440 })
            Assert.Equal(new Vector2I(15, 19), TextPlacement.Point(new Vector2(15, 19), Vector2.Zero, screen));
        Assert.Equal(new Vector2I(30, 13), TextPlacement.Point(new Vector2(32, 13), new Vector2(-2, 0), Screen1440));
    }

    [Fact]
    public void ALineIsCentredOnItsPointByHalfItsLineHeightTruncated()
    {
        // lineTop = (int)(float)(y − lineHeight × 0.5): an even line height halves exactly, an odd one goes half a pixel
        // further up, and a negative start truncates towards zero (the line then sits half a pixel lower)
        Assert.Equal(3, TextPlacement.LineTop(12, 18));
        Assert.Equal(5, TextPlacement.LineTop(13, 15));
        Assert.Equal(8, TextPlacement.LineTop(19, 22));
        Assert.Equal(-4, TextPlacement.LineTop(3, 15));
        Assert.Equal(4, TextPlacement.LineTop(22, 36));
    }

    [Theory]
    // style 12 (no change), the combo box header of the top bar (124 × 32, offset −10 −3): y = 16 − 0.001·H − 3, + 0.5, truncated
    [InlineData(124, 32, 12, -10, -3, 1024, 768, 52, 12)]
    [InlineData(124, 32, 12, -10, -3, 1920, 1080, 52, 12)]
    [InlineData(124, 32, 12, -10, -3, 2560, 1440, 52, 12)]
    // the tab button (82 × 20, style 12, offset 0 2): 10 − 0.001·H + 2
    [InlineData(82, 20, 12, 0, 2, 1024, 768, 41, 11)]
    [InlineData(82, 20, 12, 0, 2, 2560, 1440, 41, 11)]
    // styles 1 to 3 and 7 to 11: one pixel down
    [InlineData(152, 20, 1, 0, 0, 1024, 768, 76, 10)]
    [InlineData(152, 20, 9, 0, 0, 2560, 1440, 76, 10)]
    // styles 4 and 5: x = 32, four pixels down
    [InlineData(28, 28, 4, 0, 0, 1024, 768, 32, 17)]
    [InlineData(28, 28, 5, 0, 0, 2560, 1440, 32, 17)]
    // style 0, 6 and the rest: 0.002 of the screen height further up, so the caption climbs with the resolution
    [InlineData(208, 32, 0, 0, 0, 1024, 768, 104, 14)]
    [InlineData(208, 20, 0, 0, 0, 1024, 768, 104, 8)]
    [InlineData(208, 20, 6, 0, 0, 2560, 1440, 104, 6)]
    [InlineData(208, 20, 13, 0, 0, 1920, 1080, 104, 7)]
    public void ACaptionsPointFollowsLayoutCaption(int w, int h, int style, int ox, int oy, int sw, int sh, int x, int y) =>
        Assert.Equal(new Vector2I(x, y), TextPlacement.CaptionPoint(new Vector2(w, h), style, new Vector2(ox, oy), new Vector2I(sw, sh)));

    [Fact]
    public void ALineIsAlignedOnItsPointByItsWidth()
    {
        Assert.Equal(52, TextPlacement.LineLeft(52, 81, "left"));
        Assert.Equal(11, TextPlacement.LineLeft(52, 81, "center"));
        Assert.Equal(12, TextPlacement.LineLeft(52, 80, "center"));
        Assert.Equal(-29, TextPlacement.LineLeft(52, 81, "right"));
    }

    [Fact]
    public void AFontsLineBoxIsItsAscentAndDescentInWholePixels()
    {
        // a bitmap font: base and lineHeight exactly; a vector font given the bitmap's box (UiFonts.LineBox) within half a pixel
        Assert.Equal((14, 18), TextPlacement.LineBox(14f, 4f));
        Assert.Equal((11, 15), TextPlacement.LineBox(10.955f, 4.33f));
        Assert.Equal((11, 15), TextPlacement.LineBox(11.4f, 3.6f));
        // a label's top is the line's top for that box
        Assert.Equal(3, TextPlacement.LabelTop(12, 14.3f, 3.8f));
    }

    static string? Converted(string path) =>
        Simulation.MatchKit.Conversion is { } c && File.Exists(Path.Combine(c, "data", path)) ? Path.Combine(c, "data", path) : null;

    [GeneratedRegex(@"^common\s.*\blineHeight=(\d+)\s+base=(\d+)", RegexOptions.Multiline)]
    private static partial Regex Common();

    static (int LineHeight, int Base)? Font(string name)
    {
        if (Converted($"game/language/de/fonts/{name}.fnt") is not { } path) return null;
        var m = Common().Match(File.ReadAllText(path));
        return m.Success ? (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)) : null;
    }

    [Fact]
    public void TheTopBarsMessagesHeaderStandsWhereTheOriginalDrawsIt()
    {
        // menuingame.xml <cbMessages template="combobox">: the header button of templates.xml <combobox> (124 × 32, style 12,
        // font Subline_Garamond) with the instance's text offset; the maintainer's screenshot of the original at 2560 × 1440
        // shows its caption "NACHRICHTEN" with the face's lowest row at y 16 from the button's top: the baseline at 17
        if (Converted("game/ui/layout/menuingame.xml") is not { } layoutPath || Converted("game/ui/layout/templates.xml") is not { } templatesPath
            || Font("Subline_Garamond") is not { } subline) return;
        var templates = new UiTemplates(XDocument.Load(templatesPath));
        var combo = templates.Element(XDocument.Load(layoutPath).Root!.Element("cbMessages")!);
        var button = combo.Child("button");
        Assert.Equal("Subline_Garamond", button.Attr("font"));
        var size = button.Rect(new Vector2(124, 32), new Vector2(1024, 768)).Size;
        var text = button.Text()!;
        var at = TextPlacement.CaptionPoint(size, button.Int("type", 12), text.Offset, Screen1440);
        int top = TextPlacement.LineTop(at.Y, subline.LineHeight);
        Assert.Equal(17, top + subline.Base);
        // and at the layouts' reference screen too
        var at768 = TextPlacement.CaptionPoint(size, 12, text.Offset, Screen768);
        Assert.Equal(17, TextPlacement.LineTop(at768.Y, subline.LineHeight) + subline.Base);
    }

    [Fact]
    public void TheInfoBoxHeadlineStandsOnItsPointByChapterGaramondsLine()
    {
        // menuingame.xml <infoboxes><headline><text pos="15 19" font="Chapter_Garamond" align="left">: the line's top at
        // 19 − lineHeight ÷ 2, its baseline base below
        if (Converted("game/ui/layout/menuingame.xml") is not { } layoutPath || Font("Chapter_Garamond") is not { } chapter) return;
        var head = XDocument.Load(layoutPath).Descendants("infoboxes").First().Element("headline")!.Element("text")!;
        var pos = new UiTemplates(null).Element(head).Pair("pos")!.Value;
        var at = TextPlacement.Point(pos, Vector2.Zero, Screen1440);
        Assert.Equal(new Vector2I(15, 19), at);
        Assert.Equal(19 - chapter.LineHeight / 2, TextPlacement.LineTop(at.Y, chapter.LineHeight));
    }
}

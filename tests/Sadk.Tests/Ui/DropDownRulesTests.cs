using System.Xml.Linq;
using Godot;
using Sadk.Presentation.Ui;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Ui;

/// <summary>
/// Where a combo box's drop-down stands (<see cref="DropDownRules"/>): below the box, lifted to end on the screen's bottom as
/// the original's <c>DropDownMenu::LayoutItems</c> S 004b29c0 lifts it, or, taller than the screen, the screen's worth of rows
/// with the layouts' scroll bar, the chosen entry among them, the wheel and a click on a shown row.
/// </summary>
public sealed class DropDownRulesTests
{
    // comboboxSettings: rows of 18 pixels, the list 18 under the box's top; a 900-pixel screen
    const float Row = 18, Bottom = 900;

    [Fact]
    public void AListThatEndsOnTheScreenOpensBelowTheBox()
    {
        var p = DropDownRules.Place(below: 400 + 18, Row, count: 10, screenTop: 0, Bottom);
        Assert.Equal(new DropDownRules.Placement(418, 10), p);
        // exactly on the bottom still fits
        Assert.Equal(new DropDownRules.Placement(720, 10), DropDownRules.Place(720, Row, 10, 0, Bottom));
        Assert.Equal(0, DropDownRules.Steps(10, 10));
    }

    [Fact]
    public void AListPastTheBottomIsLiftedToEndOnIt()
    {
        // the statistics filter: the box at 745, ten rows would end at 943; every row gains 900 − 943, the last ends on 900
        var p = DropDownRules.Place(745 + 18, Row, 10, 0, Bottom);
        Assert.Equal(new DropDownRules.Placement(720, 10), p);
        Assert.Equal(Bottom, p.Top + p.Visible * Row);
        // a layer moved down the screen: the same rule in its own units
        Assert.Equal(new DropDownRules.Placement(720 - 300, 10), DropDownRules.Place(745 + 18 - 300, Row, 10, -300, Bottom - 300));
    }

    [Fact]
    public void AListTallerThanTheScreenScrollsWithTheChosenEntryShown()
    {
        // 60 rows on a 900-pixel screen: 50 show, ending on the bottom; the scroll bar has a step per first row
        var p = DropDownRules.Place(100, Row, 60, 0, Bottom);
        Assert.Equal(new DropDownRules.Placement(0, 50), p);
        Assert.Equal(11, DropDownRules.Steps(60, 50));
        // a screen not a whole number of rows high: the rows it holds, ending on the bottom
        Assert.Equal(new DropDownRules.Placement(768 - 42 * Row, 42), DropDownRules.Place(500, Row, 60, 0, 768));
        // opened: the chosen entry the first row shown, as far as the list's end allows
        Assert.Equal(0, DropDownRules.FirstShown(-1, 60, 50));
        Assert.Equal(5, DropDownRules.FirstShown(5, 60, 50));
        Assert.Equal(10, DropDownRules.FirstShown(57, 60, 50));
        int first = DropDownRules.FirstShown(57, 60, 50);
        Assert.InRange(57, first, first + 50 - 1);
    }

    [Fact]
    public void TheWheelStepsAScrolledListAndAClickChoosesTheShownRowsEntry()
    {
        var scroll = new SliderExState();
        scroll.SetCount(DropDownRules.Steps(60, 50));
        scroll.SetValue(DropDownRules.FirstShown(57, 60, 50), notify: false);
        int moved = 0;
        scroll.Moved += () => moved++;
        // down shows later rows, up earlier ones, clamped to the list's ends
        scroll.StepValue(DropDownRules.WheelStep(down: true), notify: true);
        Assert.Equal(10, scroll.Value);
        scroll.StepValue(DropDownRules.WheelStep(down: false), notify: true);
        scroll.StepValue(DropDownRules.WheelStep(down: false), notify: true);
        Assert.Equal(8, scroll.Value);
        Assert.Equal(3, moved);
        for (int i = 0; i < 20; i++) scroll.StepValue(DropDownRules.WheelStep(down: false), notify: true);
        Assert.Equal(0, scroll.Value);
        // scrolled by three rows, the fifth row shown is entry 7
        scroll.SetValue(3, notify: true);
        Assert.Equal(7, DropDownRules.EntryAt(scroll.Value, 4));
    }

    [Fact]
    public void TheScrollBarIsTheLayoutsAndItsArrowsStandOutsideItsTrack()
    {
        if (MatchKit.Conversion is not { } c) return;
        var templates = new UiTemplates(XDocument.Load(Path.Combine(c, "data", UiLayout.TemplatesFile)));
        var bar = templates.Template(UiCombo.ScrollTemplate);
        Assert.NotNull(bar);
        // sliderV: the Decrease arrow 27 pixels above the track's top, the Increase arrow 28 below its bottom
        Assert.Equal((27f, 28f), DropDownRules.ArrowRoom(bar!, new Vector2(1024, 768)));
    }
}

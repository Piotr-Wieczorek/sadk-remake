using Core.Game.Rendering;
using Core.Game.Rendering.Hud;
using Core.Game.Rendering.Panels;
using Godot;
using Sadk.Engine.Simulation;
using Xunit;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The HUD's and the panels' rules checked against the original's code: the MSVC sort of the quest log, the index slider and
/// the list box of the layouts, the combo box's caption, the statistics curves' colours.
/// </summary>
public class HudPanelRulesTests
{
    [Fact]
    public void TheMsvcSortSortsAndKeepsTiesInOrderUpToThirtyTwo()
    {
        // _Sort S 005e9bc0: 32 or fewer elements go through the insertion sort alone, which is stable
        var rng = new Random(7);
        for (int n = 0; n <= 32; n++)
        {
            var items = Enumerable.Range(0, n).Select(i => (Key: rng.Next(4), Index: i)).ToList();
            MsvcSort.Sort(items, (a, b) => a.Key < b.Key);
            Assert.Equal(items.OrderBy(x => x.Key).ThenBy(x => x.Index), items);
        }
        // above 32 the partition runs: still sorted
        for (int n = 33; n <= 200; n += 7)
        {
            var items = Enumerable.Range(0, n).Select(i => (Key: rng.Next(10), Index: i)).ToList();
            MsvcSort.Sort(items, (a, b) => a.Key < b.Key);
            for (int i = 1; i < n; i++) Assert.True(items[i - 1].Key <= items[i].Key);
            Assert.Equal(Enumerable.Range(0, n), items.Select(x => x.Index).OrderBy(x => x));
        }
    }

    [Fact]
    public void TheQuestLogComparesKindZeroAgainstAnyOtherAndTheStartUnsigned()
    {
        // the comparator of S 005e94b0: kind 0 first; kinds 1 and 3 are equal, ordered by the unsigned start
        QuestChanged Q(int slot, int kind, int start) => new(slot, kind, $"q{slot}", false, false, MapPos.None, "", true, StartTick: start);
        Assert.True(QuestBook.ListedBefore(Q(0, 0, 100), Q(1, 1, 5)));
        Assert.True(QuestBook.ListedBefore(Q(0, 3, 5), Q(1, 1, 6)));
        Assert.False(QuestBook.ListedBefore(Q(0, 3, 6), Q(1, 1, 6)));
        Assert.True(QuestBook.ListedBefore(Q(0, 1, 5), Q(1, 1, -1)));
        var book = new QuestBook();
        book.Note(Q(0, 3, 20), 30);
        book.Note(Q(1, 1, 10), 30);
        book.Note(Q(2, 1, 20), 30);
        Assert.Equal(new[] { "q1", "q0", "q2" }, book.Listed().Select(q => q.Id));
    }

    [Fact]
    public void TheIndexSliderClampsStepsAndPlacesItsThrottle()
    {
        var s = new SliderExState();
        Assert.Equal(SliderExState.Unlimited, s.Count);
        // no count: no step (StepValue S 004b9270)
        s.StepValue(1, true);
        Assert.Equal(0, s.Value);
        int changes = 0;
        s.ValueChanged += _ => changes++;
        s.SetCount(5);
        s.StepValue(3, true);
        s.StepValue(3, true);
        Assert.Equal(4, s.Value);
        Assert.Equal(2, changes);
        s.SetCount(3);
        Assert.Equal(2, s.Value);
        Assert.Equal(2, changes);
        s.SetCount(0);
        Assert.Equal(SliderExState.Unlimited, s.Count);
        s.Enabled = false;
        s.SetCount(5);
        s.StepValue(-1, true);
        Assert.Equal(2, s.Value);
        // UpdateThrottlePosition S 004b9a40 / UpdateThrottleRange S 004b9bb0: 2 px from each end, by value / (count - 1)
        Assert.Equal((2f, 74f - 2f - 17f), SliderExState.Range(74f, 17f));
        Assert.Equal(0.5f, SliderExState.Ratio(2, 5));
        Assert.Equal(0f, SliderExState.Ratio(3, 1));
        Assert.Equal(1f, SliderExState.Ratio(9, 5));
        // Update S 004b9890: (cursor - throttle/2 - min) / (max - min) x count, truncated
        Assert.Equal(2, SliderExState.DragValue(37.5f, 17f, 2f, 55f, 4));
        Assert.Equal(0, SliderExState.DragValue(0f, 17f, 2f, 55f, 4));
        Assert.Equal(6, SliderExState.DragValue(100f, 17f, 2f, 55f, 4));   // SetValue clamps it
        // a zero range leaves the division out
        Assert.Equal(12, SliderExState.DragValue(10f, 4f, 2f, 2f, 2));
    }

    [Fact]
    public void TheListBoxCountsItsStepsByTheFirstRow()
    {
        // LayoutItems S 004b8880: none while the rows fit, else ceil((total - list) / first row) + 1
        Assert.Equal(0, ListBox2Rules.Count(100f, 103f, 20f));
        Assert.Equal(0, ListBox2Rules.Count(103f, 103f, 20f));
        Assert.Equal(2, ListBox2Rules.Count(120f, 103f, 20f));
        Assert.Equal(3, ListBox2Rules.Count(140f, 103f, 20f));
        // Update S 004b8590: the container moves by value x (spacing + first row), rows outside the list are hidden
        Assert.Equal(-40f, ListBox2Rules.ScrollY(2, 3, 0f, 20f, 768f));
        Assert.Equal(0f, ListBox2Rules.ScrollY(2, SliderExState.Unlimited, 0f, 20f, 768f));
        Assert.False(ListBox2Rules.Shown(-20f, 20f, 103f));
        Assert.True(ListBox2Rules.Shown(-19f, 20f, 103f));
        Assert.True(ListBox2Rules.Shown(102f, 20f, 103f));
        Assert.False(ListBox2Rules.Shown(103f, 20f, 103f));
    }

    [Fact]
    public void TheComboCaptionStandsAtHalfTheButtonOrThirtyTwoPixels()
    {
        // LayoutCaption S 004afa10: half the width, 32 px for the types 4 and 5; SetSelectedIndex S 004cb350 truncates each term
        Assert.Equal(9.5f, UiCombo.CaptionX(12, 19f));
        Assert.Equal(32f, UiCombo.CaptionX(4, 19f));
        Assert.Equal(32f, UiCombo.CaptionX(5, 19f));
        Assert.Equal(128 - 19 - 9, UiCombo.FitWidth(128.7f, 19.9f, 9.5f));
    }

    [Fact]
    public void TheStatisticsCurvesTakeTheInterfaceColours()
    {
        // RefreshGraphs S 00642fe0 → S 0060ee20: the table S 0087f8c8 (iconconfig.xml PlayerColors) at the colour index
        var table = UiPlayerColours.ImageDefaults;
        Assert.Equal(new Color(1f, 0.9f, 0f, 1f), StatisticsPanel.CurveColour(table, 3));
        Assert.Equal(Colors.White, StatisticsPanel.CurveColour(table, -1));
        var colours = new PlayerColours(_ => Colors.Black);
        colours.Set(2, 6);
        Assert.Equal(6, colours.IndexOf(2));
        Assert.Equal(-1, colours.IndexOf(1));
    }
}

public class HudPanelRulesMoreTests
{
    [Fact]
    public void AClickPutsTheCaretAsSetCursorFromPixelDoes()
    {
        // SetCursorFromPixel S 00499cd0: glyphs at 0, 6, 14, 20 (three glyphs), a widget of 100 x 18, line height 14
        int[] bounds = { 0, 6, 14, 20 };
        int? At(int x, int y = 5, int scroll = 0) => UiEdit.CursorFromPixel(x, y, 100, 18, 14, scroll, bounds);
        Assert.Null(At(-1));
        Assert.Null(At(5, -1));
        Assert.Null(At(100));
        Assert.Null(At(5, 18));
        Assert.Equal(0, At(0));
        Assert.Equal(0, At(2));
        Assert.Equal(1, At(3));        // the half of a 6-wide glyph rounds right
        Assert.Equal(1, At(9));
        Assert.Equal(2, At(10));       // 10 - 8/2 - 6 = 0: right
        Assert.Equal(3, At(20));       // at or past the line's width: the count
        Assert.Equal(2, At(4, scroll: 6));
        Assert.Equal(0, At(9, y: 15)); // below the line: no line holds y
    }

    [Fact]
    public void FadesEaseTheInterpolatedAlpha()
    {
        // AnimationAlphaFade::Update S 004d2220: smootherstep of from + (to - from) t, not of t
        Assert.Equal(UiFader.Smootherstep(0.7f), UiFader.FadeAlpha(0.4f, 1f, 0.5f, eased: true));
        Assert.Equal(0.7f, UiFader.FadeAlpha(0.4f, 1f, 0.5f, eased: false));
        Assert.Equal(1f, UiFader.FadeAlpha(0f, 1f, 1f, eased: true));
        Assert.Equal(0f, UiFader.FadeAlpha(1f, 0f, 1f, eased: true));
    }

    [Fact]
    public void ADetachedOwnersTipHidesAtOnceAndKeepsTheHoverTime()
    {
        var s = new UiTipState();
        int opened = 0, hidden = 0, faded = 0;
        for (int i = 0; i < 10; i++) s.Update(true, true, false, false, 0.01f, () => { opened++; return true; }, () => { }, () => faded++);
        Assert.True(s.Shown);
        float hover = s.HoverTime;
        s.Detach(() => hidden++);
        Assert.False(s.Shown);
        Assert.Equal(1, hidden);
        Assert.Equal(0, faded);
        Assert.Equal(hover, s.HoverTime);
        s.Detach(() => hidden++);
        Assert.Equal(1, hidden);
    }

    [Fact]
    public void AWrappedCentredTextStartsByTheWholeStringsWidth()
    {
        // BuildGlyphQuads S 004e2c60: the start x once from the whole single-line width, every line from there
        Assert.Equal(100f - 150f, UiBuilder.WrappedStartX(100f, "center", 300f));
        Assert.Equal(100f - 300f, UiBuilder.WrappedStartX(100f, "right", 300f));
        Assert.Equal(100f, UiBuilder.WrappedStartX(100f, "left", 300f));
    }

    [Fact]
    public void AFlashRealignsItselfByItsOwnAlignment()
    {
        // ApplyAlignment S 004bc0b0
        Assert.Equal((100f - 93f) * 0.5f + 2f, UiFlash.Align("center", 7f, 100f, 93f, 2f));
        Assert.Equal(100f - 93f + 2f, UiFlash.Align("right", 7f, 100f, 93f, 2f));
        Assert.Equal(2f, UiFlash.Align("left", 7f, 100f, 93f, 2f));
        Assert.Equal(7f, UiFlash.Align(null, 7f, 100f, 93f, 2f));
        // Deployment::LoadFromXml S 004bcb80: alignx knows left/center/right, aligny top/center/bottom, case ignored (__stricmp)
        Assert.Equal(2f, UiFlash.Align("Top", 7f, 100f, 93f, 2f, vertical: true));
        Assert.Equal(100f - 93f + 2f, UiFlash.Align("bottom", 7f, 100f, 93f, 2f, vertical: true));
        Assert.Equal(7f, UiFlash.Align("top", 7f, 100f, 93f, 2f));
        Assert.Equal(7f, UiFlash.Align("left", 7f, 100f, 93f, 2f, vertical: true));
    }

    [Fact]
    public void AnUnknownAlignmentWordKeepsTheValueTheLayersBeforeGave()
    {
        // Deployment::LoadFromXml S 004bcb80 assigns alignx / aligny only on a word it knows: a template's centre survives the
        // element's unknown word, and a known word of a later layer replaces it (case ignored)
        var doc = System.Xml.Linq.XDocument.Parse(
            "<templates><flashT><deployment alignx=\"center\" aligny=\"Bottom\"/></flashT></templates>");
        var t = new UiTemplates(doc);
        var unknown = t.Element(System.Xml.Linq.XElement.Parse("<f template=\"flashT\"><deployment alignx=\"middle\" aligny=\"left\"/></f>"));
        Assert.Equal("center", unknown.DeploymentWord("alignx", UiElement.AlignXWords));
        Assert.Equal("bottom", unknown.DeploymentWord("aligny", UiElement.AlignYWords));
        var known = t.Element(System.Xml.Linq.XElement.Parse("<f template=\"flashT\"><deployment alignx=\"RIGHT\" aligny=\"none\"/></f>"));
        Assert.Equal("right", known.DeploymentWord("alignx", UiElement.AlignXWords));
        Assert.Equal("none", known.DeploymentWord("aligny", UiElement.AlignYWords));
        // no layer with a known word: the field's default (none), which keeps the place
        var none = t.Element(System.Xml.Linq.XElement.Parse("<f><deployment alignx=\"middle\"/></f>"));
        Assert.Null(none.DeploymentWord("alignx", UiElement.AlignXWords));
        Assert.Equal(7f, UiFlash.Align(none.DeploymentWord("alignx", UiElement.AlignXWords), 7f, 100f, 93f, 2f));
    }
}

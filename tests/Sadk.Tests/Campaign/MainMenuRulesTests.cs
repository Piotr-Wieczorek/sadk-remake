using Core.MainMenu;
using Godot;
using Xunit;

namespace Sadk.Tests.Campaign;

/// <summary>
/// The main menu's rules without its widgets (<see cref="MainMenuRules"/>; frontend-screens.md §3.2–§3.8).
/// </summary>
public sealed class MainMenuRulesTests
{
    [Fact]
    public void ThePanelsRowsAreTheirFirstRowAndSmallestStep()
    {
        // PanelMain: BtLobby and the hidden BtMultiplayer share row 130
        Assert.Equal((50f, 80f), MainMenuRules.RowGeometry(new[] { 50f, 130f, 130f, 210f, 290f, 370f }));
        // in any order
        Assert.Equal((50f, 80f), MainMenuRules.RowGeometry(new[] { 370f, 130f, 50f, 210f }));
        Assert.Null(MainMenuRules.RowGeometry(new[] { 50f }));
        Assert.Null(MainMenuRules.RowGeometry(new[] { 50f, 50f }));
    }

    [Fact]
    public void TheLastRowEndsAboveTheLimit()
    {
        // a 1080 screen: the logo (256 high, 50 above the bottom) starts at 774; a 60 high button ends above it on row 690
        Assert.Equal(690f, MainMenuRules.LastRow(50, 80, 60, 1080 - 306));
        // 768: the original's five rows exactly
        Assert.Equal(370f, MainMenuRules.LastRow(50, 80, 60, 768 - 306));
        // a button ending on the limit fits
        Assert.Equal(370f, MainMenuRules.LastRow(50, 80, 60, 430));
        // no room at all: the first row
        Assert.Equal(50f, MainMenuRules.LastRow(50, 80, 60, 20));
    }

    [Fact]
    public void TheLimitStartsBelowThePicturesTransparentRows()
    {
        // a picture drawn from row 58 of 256 (the banner's logo); the rows above are empty in every column
        float Logo(int x, int y) => y >= 58 && x is > 20 and < 230 ? 1f : 0f;
        Assert.Equal(58, MainMenuRules.TransparentRows(Logo, new Rect2I(0, 0, 256, 256)));
        // a mapping below the empty rows starts drawing at once; an empty picture is empty to its bottom
        Assert.Equal(0, MainMenuRules.TransparentRows(Logo, new Rect2I(0, 100, 256, 50)));
        Assert.Equal(16, MainMenuRules.TransparentRows((_, _) => 0f, new Rect2I(0, 0, 8, 16)));
        // one opaque pixel anywhere in a row ends the empty rows
        Assert.Equal(3, MainMenuRules.TransparentRows((x, y) => x == 7 && y == 3 ? 0.01f : 0f, new Rect2I(0, 0, 8, 16)));
        // the original's six rows fit above the logo's drawing at 768 (box top 462, drawing from 520)
        Assert.Equal(450f, MainMenuRules.LastRow(50, 80, 60, 768 - 306 + 58));
    }

    [Fact]
    public void TheEntriesOfAPanelAreInOrderThenAsAdded()
    {
        var added = new[]
        {
            new MenuItem("a", Order: 300), new MenuItem("b", Order: 100), new MenuItem("c", Order: 300), new MenuItem("d", Panel: "Other"),
        };
        Assert.Equal(new[] { "b", "a", "c" }, MainMenuRules.PanelEntries(added, MainMenuRules.PanelMain).Select(i => i.Id));
        Assert.Equal(new[] { "d" }, MainMenuRules.PanelEntries(added, "Other").Select(i => i.Id));
        // of two entries naming the same layout button on a panel the later added stands, at its own order
        var takeover = new[] { new MenuItem("x", Button: "BtLoad", Order: 300), new MenuItem("y", Button: "BtLoad", Order: 50) };
        Assert.Equal(new[] { "y" }, MainMenuRules.PanelEntries(takeover, MainMenuRules.PanelMain).Select(i => i.Id));
    }

    [Fact]
    public void AnEntryWithoutAnIntentHasNone()
    {
        Assert.Null(new MenuItem("lobby", Button: "BtLobby").Intent);
        var sp = new MenuItem("sp", Emit: "core.mainmenu.panel", Params: "id=PanelSinglePlayer").Intent!;
        Assert.Equal(("core.mainmenu.panel", "PanelSinglePlayer"), (sp.Key, sp.String("id")));
        Assert.Equal(MainMenuRules.PanelMain, new MenuItem("x").PanelId);
    }

    [Fact]
    public void AHotkeyIsACharacterOrATwoDigitCode()
    {
        Assert.Equal('s', MainMenuRules.ParseHotkey("s"));
        Assert.Equal('S', MainMenuRules.ParseHotkey("S"));
        Assert.Equal('1', MainMenuRules.ParseHotkey("1"));
        Assert.Equal(27, MainMenuRules.ParseHotkey("27"));
        Assert.Equal(13, MainMenuRules.ParseHotkey("13"));
        Assert.Equal(-1, MainMenuRules.ParseHotkey("a1"));
        Assert.Equal(-1, MainMenuRules.ParseHotkey("100"));
        Assert.Equal(-1, MainMenuRules.ParseHotkey(""));
        Assert.Equal(-1, MainMenuRules.ParseHotkey(null));
        Assert.Equal(27, MainMenuRules.CharCode(0, Key.Escape));
        Assert.Equal(13, MainMenuRules.CharCode(0, Key.KpEnter));
        Assert.Equal('s', MainMenuRules.CharCode('s', Key.S));
        Assert.Equal(-1, MainMenuRules.CharCode(0, Key.F1));
    }

    [Fact]
    public void FloatsReadAsAtofReadsThem()
    {
        Assert.Equal(0.05f, MainMenuRules.ParseFloat("0.05f", 1f));
        Assert.Equal(0.2f, MainMenuRules.ParseFloat("0.2", 1f));
        Assert.Equal(1f, MainMenuRules.ParseFloat(null, 1f));
        Assert.Equal(1f, MainMenuRules.ParseFloat("x", 1f));
    }

    [Fact]
    public void TheButtonsLookCrossFades()
    {
        // fadeInTime 0.2 while hovered, fadeOutTime 0.5 after (mainmenubutton)
        Assert.Equal(0.5f, MainMenuRules.Blend(1f, true, 0.1f, 0.2f, 0.5f), 4);
        Assert.Equal(0f, MainMenuRules.Blend(0.5f, true, 0.2f, 0.2f, 0.5f));
        Assert.Equal(0.2f, MainMenuRules.Blend(0f, false, 0.1f, 0.2f, 0.5f), 4);
        Assert.Equal(1f, MainMenuRules.Blend(0.9f, false, 1f, 0.2f, 0.5f));
        // a time of 0 moves nothing
        Assert.Equal(0.3f, MainMenuRules.Blend(0.3f, true, 1f, 0f, 0f));
    }

    [Fact]
    public void TheScrollerFollowsTheCursorInFixedSteps()
    {
        var frame = new Rect2(100, 100, 200, 400);
        Assert.Equal(new Vector2(0.5f, 0.25f), MainMenuRules.ScrollTarget(new Vector2(200, 200), frame));
        // clamped, also outside the frame
        Assert.Equal(new Vector2(0f, 1f), MainMenuRules.ScrollTarget(new Vector2(0, 900), frame));
        double carry = 0;
        var s = MainMenuRules.Scroll(Vector2.Zero, Vector2.One, 0.5f, 0.025, ref carry);
        // two steps of 0.01 s: 0.5, then 0.75; 0.005 s kept
        Assert.Equal(0.75f, s.X, 4);
        Assert.Equal(0.005, carry, 6);
        // after a pause of more than 0.5 s only a resync
        Assert.Equal(s, MainMenuRules.Scroll(s, Vector2.Zero, 0.5f, 0.6, ref carry));
        Assert.Equal(0, carry);
        Assert.Equal(new Vector2(0, -280), MainMenuRules.BigChildOffset(new Vector2(0.5f, 0.5f), new Vector2(382, 400), new Vector2(382, 960)));
    }

    [Fact]
    public void ACreditsLinesFirstCharacterPicksItsStyle()
    {
        Assert.Equal((CreditsStyle.Percent, "RISE OF CULTURES"), MainMenuRules.CreditsLine("%Rise of Cultures"));
        Assert.Equal((CreditsStyle.Gatter, "FUNATICS"), MainMenuRules.CreditsLine("#FUNATICS"));
        Assert.Equal((CreditsStyle.Default, "Thomas"), MainMenuRules.CreditsLine("Thomas"));
        Assert.Equal((CreditsStyle.Default, ""), MainMenuRules.CreditsLine(""));
        Assert.Equal("cr000", MainMenuRules.CreditsKey(0));
        Assert.Equal("cr400", MainMenuRules.CreditsKey(400));
        Assert.Equal("!core.mainmenu.cr007", MainMenuRules.RemakeCreditsKey(7));
        // faded over the border at the top and the bottom
        Assert.Equal(0.5f, MainMenuRules.CreditsAlpha(50, 768, 100, 1f), 4);
        Assert.Equal(0.25f, MainMenuRules.CreditsAlpha(743, 768, 100, 1f), 4);
        Assert.Equal(1f, MainMenuRules.CreditsAlpha(300, 768, 100, 1f));
    }

    [Fact]
    public void ThePanelsEntriesStandInRowsWithTheLastOneBelowThem()
    {
        // the original's five: four rows and the last one below them
        var five = MainMenuRules.Rows(5, 50, 80, 690);
        Assert.Equal(new[] { 50f, 130f, 210f, 290f }, five.Entries);
        Assert.Equal(370f, five.Last);
        Assert.False(five.Scrolls);
        // exactly as many as fit: the last one on the lowest row, nothing scrolls
        var full = MainMenuRules.Rows(6, 50, 80, 450);
        Assert.Equal(450f, full.Last);
        Assert.False(full.Scrolls);
        // one entry is the last one
        var one = MainMenuRules.Rows(1, 50, 80, 450);
        Assert.Empty(one.Entries);
        Assert.Equal(50f, one.Last);
        Assert.Empty(MainMenuRules.Rows(0, 50, 80, 450).Entries);
    }

    [Fact]
    public void TheEntriesThatDoNotFitScrollAboveTheLastOne()
    {
        var many = MainMenuRules.Rows(10, 50, 80, 450);
        // the spacing stays the original's; the last one takes the lowest row and five entries show above it
        Assert.Equal(9, many.Entries.Length);
        Assert.Equal(50f + 8 * 80f, many.Entries[^1]);
        Assert.Equal(450f, many.Last);
        Assert.Equal(5, many.Visible);
        Assert.True(many.Scrolls);
        Assert.Equal(5, many.Positions);
        // a cramped panel still shows one entry
        Assert.Equal(1, MainMenuRules.Rows(4, 50, 80, 100).Visible);
    }
}

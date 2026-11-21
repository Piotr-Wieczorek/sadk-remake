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
    public void BackGoesFromTheCampaignToSinglePlayerAndElseToTheMainPanel()
    {
        Assert.Equal(MainMenuRules.PanelSinglePlayer, MainMenuRules.BackFrom(MainMenuRules.PanelCampaign));
        Assert.Equal(MainMenuRules.PanelMain, MainMenuRules.BackFrom(MainMenuRules.PanelSinglePlayer));
        Assert.Equal(MainMenuRules.PanelMain, MainMenuRules.BackFrom(MainMenuRules.PanelMods));
    }

    [Fact]
    public void TheButtonKeysAreTheOriginals()
    {
        // keys 0..10 and 0x16 as OnInitLoadXml S 005e0bb0 registers them; BtMultiplayer is not among them
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 0x16 }, MainMenuRules.Buttons.Select(b => b.Key));
        Assert.DoesNotContain(MainMenuRules.Buttons, b => b.Name == "BtMultiplayer");
        Assert.All(MainMenuRules.Buttons, b => Assert.Equal(b.Key switch { <= 4 => 0, <= 9 => 1, _ => 2 }, b.Panel));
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
        // faded over the border at the top and the bottom
        Assert.Equal(0.5f, MainMenuRules.CreditsAlpha(50, 768, 100, 1f), 4);
        Assert.Equal(0.25f, MainMenuRules.CreditsAlpha(743, 768, 100, 1f), 4);
        Assert.Equal(1f, MainMenuRules.CreditsAlpha(300, 768, 100, 1f));
    }

    [Fact]
    public void TheModsEntriesTakeTheExitButtonsRow()
    {
        var (rows, moved) = MainMenuRules.ExtraRows(370, 80, 1);
        Assert.Equal(new[] { 370f }, rows);
        Assert.Equal(450f, moved);
        // the mods panel: the entries and its back button below them at the panels' spacing
        var few = MainMenuRules.ModsPanel(2, 50, 80, 450);
        Assert.Equal(new[] { 50f, 130f }, few.Entries);
        Assert.Equal(210f, few.Back);
        Assert.False(few.Scrolls);
        // exactly as many as fit: the back button on the lowest row, nothing scrolls
        var full = MainMenuRules.ModsPanel(5, 50, 80, 450);
        Assert.Equal(450f, full.Back);
        Assert.False(full.Scrolls);
    }

    [Fact]
    public void TheModsEntriesThatDoNotFitScrollAboveTheBackButton()
    {
        var many = MainMenuRules.ModsPanel(9, 50, 80, 450);
        // the spacing stays the original's; the back button takes the lowest row and five entries show above it
        Assert.Equal(9, many.Entries.Length);
        Assert.Equal(50f + 8 * 80f, many.Entries[^1]);
        Assert.Equal(450f, many.Back);
        Assert.Equal(5, many.Visible);
        Assert.True(many.Scrolls);
        Assert.Equal(5, many.Positions);
        // a cramped panel still shows one entry
        Assert.Equal(1, MainMenuRules.ModsPanel(3, 50, 80, 100).Visible);
    }
}

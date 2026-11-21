using Core.MainMenu;
using Xunit;
using static Core.MainMenu.MainMenuRules;

namespace Sadk.Tests.MainMenu;

/// <summary>
/// The rules of the 3D world behind the main menu (<see cref="MainMenuRules.WorldWrite"/>; sadk-resurrected
/// docs/sim/lobby-rendering.md §3.9, frontend-screens.md §3.2): <c>BG_3D</c>, the writes of <c>worldActive</c>, the camera
/// preset of a panel.
/// </summary>
public sealed class MainMenuBackdropRulesTests
{
    [Theory]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("1", true)]
    [InlineData("false", false)]
    [InlineData("0", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void BgThreeDIsReadAsALayoutBoolWithDefaultFalse(string? text, bool expected) =>
        Assert.Equal(expected, LayoutWorldActive(text));

    [Fact]
    public void ALayoutLoadSetsTheFlagToItsBgThreeD()
    {
        Assert.True(WorldActiveAfter(WorldWrite.LayoutLoaded, "true"));
        Assert.False(WorldActiveAfter(WorldWrite.LayoutLoaded, "false"));
        // a layout without the attribute (the requester, the message box, every dialog) clears it
        Assert.False(WorldActiveAfter(WorldWrite.LayoutLoaded, null));
    }

    [Fact]
    public void TheMenusOwnWritesAreThoseOfTheOriginal()
    {
        // set: exit requester (after its load), free game, its BindWidgets, the online lobby back to the main screen
        foreach (var w in new[] { WorldWrite.ExitRequesterOpened, WorldWrite.FreeGameOpened, WorldWrite.FreeGameBound, WorldWrite.LobbyToMain })
            Assert.True(WorldActiveAfter(w), w.ToString());
        // cleared: continue, a mission tile, StartFreeGame, the lobby into the game, Main's destructor
        foreach (var w in new[] { WorldWrite.ContinueClicked, WorldWrite.CampaignMapStarted, WorldWrite.FreeGameStarted, WorldWrite.LobbyToGame, WorldWrite.MenuDestroyed })
            Assert.False(WorldActiveAfter(w), w.ToString());
    }

    [Fact]
    public void PanelsZeroAndOneCutTheCameraAndTheCampaignPanelLeavesIt()
    {
        Assert.Equal(0, PresetOfPanel(PanelMain));
        Assert.Equal(1, PresetOfPanel(PanelSinglePlayer));
        Assert.Null(PresetOfPanel(PanelCampaign));
        Assert.Null(PresetOfPanel(NoPanel));
        Assert.Null(PresetOfPanel(PanelMods));
    }

    [Fact]
    public void TheVillageStandsWhenTheFlagAndTheSettingAreOn()
    {
        Assert.True(BackdropShown(true, true));
        Assert.False(BackdropShown(false, true));
        Assert.False(BackdropShown(true, false));
    }

    [Fact]
    public void TheSettingIsOnByDefault()
    {
        var s = new Sadk.Engine.Mods.ModSettings();
        s.Declare("core.mainmenu", new MainMenuSettings());
        Assert.True(s.Get<bool>(MainMenuSettings.Backdrop));
    }

    [Fact]
    public void TheInstallsLayoutsCarryBgThreeDAsTheSpecSays()
    {
        if (TestPaths.Conversion() is not { } conversion) return;
        string Bg(string file) => (string?)System.Xml.Linq.XDocument.Load(Path.Combine(conversion, "data/game/ui/layout", file)).Root?.Attribute("BG_3D") ?? "";
        // lobby-rendering.md §3.9: menumain.xml and menucampaign.xml true, the splash screens false
        Assert.True(LayoutWorldActive(Bg("menumain.xml")));
        Assert.True(LayoutWorldActive(Bg("menucampaign.xml")));
        Assert.False(LayoutWorldActive(Bg("menusplash.xml")));
        // a dialog layout lacks it
        Assert.False(LayoutWorldActive(Bg("menurequester.xml")));
    }
}

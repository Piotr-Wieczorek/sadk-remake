using System.Xml.Linq;
using Core.Game;
using Core.Game.Rendering;
using Core.Game.Rendering.Hud;
using Core.Game.Rendering.Panels;
using Core.Game.ReadModel.Queries;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;
using Xunit;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The interface's player listings show a match's eight players (docs/ui-coverage.md "Player listings"): the rows of cards
/// (<see cref="PlayerCards"/>, the statistics' and the diplomacy's), core.game's patches that give them the seventh and eighth
/// card and the slider, and the sacrifice target chooser over every slot.
/// </summary>
public class PlayerListingTests
{
    // the statistics' cards as the layout places them in contPlayerInfo (850 wide): 113 wide, 140 apart from x 18.5
    static Rect2[] StatisticsCards(int n) => Enumerable.Range(0, n).Select(i => new Rect2(18.5f + 140 * i, 30, 113, 177)).ToArray();

    [Fact]
    public void TheCardsInsideTheContainerFitAndAMatchOfMorePlayersShowsEveryCard()
    {
        var cards = StatisticsCards(8);
        int fits = PlayerCards.Fits(cards, 850);
        Assert.Equal(6, fits);
        // a match of two or six players shows the original's six; one of seven or eight every card, the last window full
        Assert.Equal(6, PlayerCards.Shown(fits, 8, 2));
        Assert.Equal(6, PlayerCards.Shown(fits, 8, 6));
        Assert.Equal(8, PlayerCards.Shown(fits, 8, 7));
        Assert.Equal(8, PlayerCards.Shown(fits, 8, 8));
        // the layout's six alone: nothing more to show
        Assert.Equal(6, PlayerCards.Shown(PlayerCards.Fits(StatisticsCards(6), 850), 6, 8));
        // a card at a time: three first cards for eight shown, the slider's ends and middle
        int positions = PlayerCards.Positions(8, fits);
        Assert.Equal(3, positions);
        Assert.Equal(1, PlayerCards.Positions(6, fits));
        Assert.Equal([0, 1, 2], new[] { 0f, 0.5f, 1f }.Select(v => PlayerCards.FirstOf(v, positions)));
        Assert.Equal(0, PlayerCards.FirstOf(0.7f, 1));
        // the window of cards 2 .. 7 stands where 0 .. 5 stand
        Assert.Equal(280f, PlayerCards.Shift(cards, 2));
        Assert.Equal(0f, PlayerCards.Shift(cards, 0));
    }

    [Fact]
    public void AListingNeedsTheSlotsUpToTheLastActivePlayerOrStart()
    {
        static PlayerRoster Roster(params int[] active) =>
            new(Enumerable.Range(0, 8).Select(i => PlayerRow.None(i) with { Active = active.Contains(i) }));
        static MapFacts Map(params int[] starts) =>
            new("m", 0, Enumerable.Range(0, 8).Select(i => starts.Contains(i) ? new MapPos(i, i) : (MapPos?)null).ToList());
        Assert.Equal(2, PlayerCards.Needed(Roster(0, 1), Map(0, 1)));
        Assert.Equal(6, PlayerCards.Needed(Roster(0, 1, 2, 3, 4, 5), Map()));
        // a map of eight starts with two players in it still lists the eight slots it was made for
        Assert.Equal(8, PlayerCards.Needed(Roster(0, 1), Map(0, 1, 2, 3, 4, 5, 6, 7)));
        Assert.Equal(7, PlayerCards.Needed(Roster(0, 6), Map(0)));
        Assert.Equal(0, PlayerCards.Needed(Roster(), Map()));
    }

    [Fact]
    public void TheSacrificeChooserOffersTheSeventhAndEighthPlayer()
    {
        // every other slot an enemy of slot 0, active, named
        var roster = new PlayerRoster(Enumerable.Range(0, 8).Select(i =>
            PlayerRow.None(i) with { Active = true, Name = $"p{i}", Kind = SlotKind.Computer, Enemies = i == 0 ? 0xfeu : 1u }));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], SacrificeTargetPanel.Eligible(roster, _ => true, false, 0));
        Assert.Equal([7], SacrificeTargetPanel.Eligible(roster, i => i == 7, false, 0));
    }

    static string Repo([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    // the converted layouts with core.game's patches, as a match reads them
    static (PresentationDocuments Docs, UiTemplates Templates)? Patched(VirtualFileSystem vfs)
    {
        if (TestPaths.Conversion() is not { } conversion) return null;
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        var mod = new DirectoryLayer("mod:core.game", Path.Combine(Repo(), "src", "Base", "core.game"));
        var docs = new PresentationDocuments(vfs, [("core.game", (VfsLayer)mod)], _ => { });
        return (docs, new UiTemplates(docs.Get(UiLayout.TemplatesFile)));
    }

    static readonly Vector2 Screen = new(1024, 768);

    [Fact]
    public void TheStatisticsLayoutHasEightRowsOfWhichTheOriginalsSixFit()
    {
        using var vfs = new VirtualFileSystem();
        if (Patched(vfs) is not var (docs, templates)) return;
        var layout = docs.Get(StatisticsPanel.LayoutFile)!;
        Assert.False(docs.Problems.HasErrors, string.Join("\n", docs.Problems.Select(p => p.Message)));
        var root = templates.Element(layout.Root!);
        var cont = root.Child("contPlayerInfo");
        var size = cont.Rect(new Vector2(940, 670), Screen).Size;
        Assert.Equal(new Vector2(850, 230), size);
        var shared = root.Child("playerInfo");
        var cards = Enumerable.Range(0, 99).TakeWhile(i => root.Child($"playerInfo{i}").Exists)
            .Select(i => shared.Then(root.Child($"playerInfo{i}")).Rect(size, Screen)).ToList();
        Assert.Equal(8, cards.Count);
        Assert.Equal(6, PlayerCards.Fits(cards, size.X));
        // the two rows continue the original's spacing on the same line
        Assert.All(Enumerable.Range(1, 7), i => Assert.Equal(140f, cards[i].Position.X - cards[i - 1].Position.X));
        Assert.All(cards, c => Assert.Equal(cards[0].Position.Y, c.Position.Y));
        // the slider: the templates' slider2, right of the headline, clear of the cards
        var scroll = cont.Child("playerScroll");
        Assert.Equal("slider2", scroll.Attr("controltype"));
        var at = scroll.Rect(size, Screen);
        Assert.True(at.End.Y <= cards[0].Position.Y && at.End.X <= size.X, at.ToString());
        Assert.False(scroll.Bool("visible", true));
    }

    [Fact]
    public void TheDiplomacyLayoutHasEightRowsOfWhichTheOriginalsSixFit()
    {
        using var vfs = new VirtualFileSystem();
        if (Patched(vfs) is not var (docs, templates)) return;
        var layout = docs.Get(IngameSettingsPanel.LayoutFile)!;
        Assert.False(docs.Problems.HasErrors, string.Join("\n", docs.Problems.Select(p => p.Message)));
        var contDiplomacy = templates.Element(layout.Descendants("contDiplomacy").Single());
        var players = contDiplomacy.Child("contPlayers");
        var size = players.Rect(new Vector2(830, 200), Screen).Size;
        Assert.Equal(new Vector2(783, 111), size);
        var cards = Enumerable.Range(0, 99).TakeWhile(i => players.Child($"player{i}").Exists)
            .Select(i => players.Child($"player{i}").Rect(size, Screen)).ToList();
        Assert.Equal(8, cards.Count);
        Assert.Equal(6, PlayerCards.Fits(cards, size.X));
        Assert.All(Enumerable.Range(1, 7), i => Assert.Equal(134f, cards[i].Position.X - cards[i - 1].Position.X));
        // each new row is the original's row: the same members as player0
        static string[] Members(XElement e) => e.Elements().Select(c => c.Name.LocalName).ToArray();
        var original = Members(layout.Descendants("player0").Single());
        Assert.Equal(original, Members(layout.Descendants("player6").Single()));
        Assert.Equal(original, Members(layout.Descendants("player7").Single()));
        var scroll = contDiplomacy.Child("playerScroll");
        Assert.Equal("slider2", scroll.Attr("controltype"));
        Assert.False(scroll.Bool("visible", true));
    }
}

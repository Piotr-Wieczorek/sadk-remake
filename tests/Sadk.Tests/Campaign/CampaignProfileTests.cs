using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Presentation.Campaign;
using Sadk.Presentation.Ui;
using Xunit;

namespace Sadk.Tests.Campaign;

/// <summary>
/// The user profile's campaign part (<see cref="UserProfile"/>, <see cref="UserMapStates"/>; app-shell.md §2.6, §3.8, §3.9) and
/// the campaign table with its unlock rule (<see cref="CampaignTable"/>, <see cref="CampaignRules"/>; S 005df440, S 005decf0).
/// </summary>
public sealed class CampaignProfileTests
{
    // the shape of the install's campaigns.xml (a cut of its graph: C01 → C02 → C03 → {C04, C05}, C06 needs C04 and C05)
    const string Table = """
        <Campaigns>
          <Campaign name="Main">
            <Map name="C01" desc="C01_desc" filename="C01" type="map"/>
            <Map name="C02" desc="C02_desc" filename="C02" type="map" prerequisite0="C01"/>
            <Map name="C03" desc="C03_desc" filename="C03" type="map" prerequisite0="C02"/>
            <Map name="C04" desc="C04_desc" filename="C04" type="map" prerequisite0="C03"/>
            <Map name="C05" desc="C05_desc" filename="C05" type="map" prerequisite0="C03"/>
            <Map name="C06" desc="C06_desc" filename="C06" type="scenario" prerequisite0="C04" prerequisite1="C05" prerequisite3="C99"/>
            <map name="X" filename="X"/>
            <Other/>
          </Campaign>
          <campaign name="Second"/>
        </Campaigns>
        """;

    static CampaignData MainCampaign() => CampaignTable.Read(XDocument.Parse(Table)).Find("Main")!;

    [Fact]
    public void TheTableReadsItsMapsAsTheOriginal()
    {
        var table = CampaignTable.Read(XDocument.Parse(Table));
        Assert.Equal(new[] { "Main", "Second" }, table.Campaigns.Select(c => c.Name));
        var main = table.Find("Main")!;
        Assert.Equal(7, main.Maps.Count);
        Assert.Equal(new CampaignMap("C02", "C02_desc", "C02", 0, main.Maps[1].Prerequisites), main.Maps[1]);
        Assert.Equal(new[] { "C01" }, main.Maps[1].Prerequisites);
        // prerequisite<n> read until one is missing: prerequisite3 is never reached
        Assert.Equal(new[] { "C04", "C05" }, main.Maps[5].Prerequisites);
        // type: 0 for exactly "map", 1 for another value (map type 0x65), −1 without it
        Assert.Equal(1, main.Maps[5].Kind);
        Assert.Equal(0x65, main.Maps[5].MapType);
        Assert.Equal(-1, main.Maps[6].Kind);
        Assert.Equal(1, main.Maps[6].MapType);
        Assert.Equal(1, main.Maps[0].MapType);
        Assert.Null(table.Find("Third"));
        Assert.Empty(CampaignTable.Read(null).Campaigns);
    }

    [Fact]
    public void AMapUnlocksWhenAllItsPrerequisitesAreCompleted()
    {
        var main = MainCampaign();
        var states = UserProfile.InMemory().MapStates;
        Assert.Equal(new[] { true, false, false, false, false, false, true }, main.Maps.Select(m => m.IsUnlocked(states)));
        // a started map is no completed one
        states.MarkStarted("C01");
        Assert.False(main.Maps[1].IsUnlocked(states));
        states.RecordCompleted("C01", 0);
        states.RecordCompleted("C02", 1);
        states.RecordCompleted("C03", 2);
        Assert.True(main.Maps[3].IsUnlocked(states));
        Assert.True(main.Maps[4].IsUnlocked(states));
        Assert.False(main.Maps[5].IsUnlocked(states));
        states.RecordCompleted("C04", 2);
        Assert.False(main.Maps[5].IsUnlocked(states));
        states.RecordCompleted("C05", 2);
        Assert.True(main.Maps[5].IsUnlocked(states));
        // only "completed" counts: a later start of a completed map keeps it
        states.MarkStarted("C05");
        Assert.True(main.Maps[5].IsUnlocked(states));
    }

    [Fact]
    public void ATileShowsTheBadgeOfTheHighestDifficultyItWasWonWith()
    {
        var main = MainCampaign();
        var states = UserProfile.InMemory().MapStates;
        Assert.Equal(new CampaignTile(true, -1), CampaignRules.Tile(main.Maps[0], states));
        states.RecordCompleted("C01", 2);
        states.RecordCompleted("C01", 1);
        Assert.Equal(new CampaignTile(true, 2), CampaignRules.Tile(main.Maps[0], states));
        states.RecordCompleted("C01", 3);
        Assert.Equal(new CampaignTile(true, 3), CampaignRules.Tile(main.Maps[0], states));
        // a locked tile shows none, even with a completed record of its own (completed through the cheat, say)
        states.RecordCompleted("C04", 1);
        Assert.Equal(new CampaignTile(false, -1), CampaignRules.Tile(main.Maps[3], states));
    }

    [Fact]
    public void TheFourthDifficultyShowsOnceTheLastMapIsCompleted()
    {
        var main = MainCampaign();
        var states = UserProfile.InMemory().MapStates;
        Assert.False(CampaignRules.FourthDifficultyShown(main, states));
        states.RecordCompleted("C06", 0);
        Assert.False(CampaignRules.FourthDifficultyShown(main, states));
        states.RecordCompleted("X", 0);
        Assert.True(CampaignRules.FourthDifficultyShown(main, states));
    }

    static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    [Fact]
    public void TheDiamondStandsFromTheStartAndTheDifficultiesAreFittedAroundIt()
    {
        // core.mainmenu's patch takes the layout's visible="false" from DiffButton3, so the diamond stands without the unlock;
        // the container is then fitted to its four buttons as S 005df440 fits it (Object::FitToChildrenBounds S 004a14f0)
        if (TestPaths.Conversion() is not { } conversion) return;
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        var mod = new DirectoryLayer("mod:core.mainmenu", Path.Combine(Repo(), "src", "Base", "core.mainmenu"));
        var docs = new PresentationDocuments(vfs, new[] { ("core.mainmenu", (VfsLayer)mod) }, _ => { });
        var layout = docs.Get("game/ui/layout/menumain.xml")!;
        Assert.False(docs.Problems.HasErrors, string.Join("\n", docs.Problems.Select(p => p.Message)));
        var panel = new UiTemplates(docs.Get(UiLayout.TemplatesFile)).Element(layout.Root!).Child("Banner").Child("PanelCampaign");
        var container = panel.Child("DiffContainer");
        var buttons = Enumerable.Range(0, 4).Select(n => container.Child($"DiffButton{n}")).ToList();
        Assert.All(buttons, b => Assert.True(b.Bool("visible", true)));
        Assert.Equal(3, buttons[3].Int("data", -1));
        Assert.Equal("830 625 72 72", buttons[3].Child("background").Attr("mapping"));   // the diamond of ui_ingame5
        Assert.Equal("!tooltip_severity_hardcore", buttons[3].Child("tip").Attr("description"));

        var screen = new Vector2(1024, 768);
        var panelSize = panel.Rect(screen, screen).Size;
        var before = container.Rect(panelSize, screen);
        Assert.Equal(new Vector2(200, 100), before.Size);
        // the headline's place (the first child) and the four buttons' far edges: 282 wide, 96 high
        var fitted = UiElement.FitToChildren(container.Created().Select(c => (c.Rect(before.Size, screen), c.Bool("visible", true))).ToList());
        Assert.Equal(new Vector2(282, 96), fitted);
        // aligned again: the row of four centred in the panel, the buttons 4 above the container's new bottom
        var after = container.Rect(panelSize, screen, fitted);
        Assert.Equal(panelSize.X / 2, after.Position.X + after.Size.X / 2);
        Assert.Equal(new Rect2(210, 20, 72, 72), buttons[3].Rect(after.Size, screen));
        // a hidden child does not count: with DiffButton3 hidden the far edge is the third button's
        var three = container.Created().Select(c => (c.Rect(before.Size, screen), c.Name != "DiffButton3")).ToList();
        Assert.Equal(new Vector2(212, 96), UiElement.FitToChildren(three));
    }

    [Fact]
    public void AStartTakesTheHighestMarkedDifficulty()
    {
        Assert.Equal(2, CampaignRules.MarkedDifficulty(new[] { false, false, false, false }));
        Assert.Equal(0, CampaignRules.MarkedDifficulty(new[] { true, false, false, false }));
        Assert.Equal(3, CampaignRules.MarkedDifficulty(new[] { true, false, true, true }));
        Assert.Equal("!MISSION 1", CampaignRules.Headline(0));
        Assert.Equal("!MISSION 11", CampaignRules.Headline(10));
        // the third tile names the file C03 (core.game starts it: MainMenuIntentsTests)
        Assert.Equal("C03", MainCampaign().Maps[2].FileName);
    }

    [Fact]
    public void AMapStateGoesThroughTheOriginalsStates()
    {
        var states = UserProfile.InMemory().MapStates;
        int changes = 0;
        states.Changed += () => changes++;
        states.MarkStarted("C01");
        Assert.Equal(MapStateKind.Started, states.Get("C01")!.State);
        Assert.False(states.Get("C01")!.Completed);
        Assert.Equal(-1, states.Get("C01")!.Difficulty);
        Assert.Equal(1, changes);
        // a second start changes nothing
        states.MarkStarted("C01");
        Assert.Equal(1, changes);
        states.RecordCompleted("C01", 2, winCondition: 1);
        Assert.True(states.IsCompletionPending("C01"));
        Assert.Equal(1, states.Get("C01")!.WinCondition);
        states.MarkCompletionShown("C01");
        Assert.Equal(MapStateKind.CompletionShown, states.Get("C01")!.State);
        // a second win keeps the shown state (no second dialog) and the higher difficulty
        states.RecordCompleted("C01", 1);
        Assert.False(states.IsCompletionPending("C01"));
        Assert.Equal(2, states.Get("C01")!.Difficulty);
        // a new start: state 2, completed and difficulty kept; the next win is pending again
        states.MarkStarted("C01");
        Assert.Equal(MapStateKind.Started, states.Get("C01")!.State);
        Assert.True(states.Get("C01")!.Completed);
        Assert.Equal(2, states.Get("C01")!.Difficulty);
        states.RecordCompleted("C01", 0);
        Assert.True(states.IsCompletionPending("C01"));
        // the cheat on a map never started makes its record
        states.RecordCompleted("C09", 3);
        Assert.True(states.IsCompleted("C09"));
        Assert.Equal(new[] { "C01", "C09" }, states.All.Select(s => s.Name));
    }

    [Fact]
    public void TheProfileRoundTripsThroughItsFileAndKeepsWhatItDoesNotKnow()
    {
        var folder = Path.Combine(Path.GetTempPath(), "sadk-profile-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(folder, UserProfile.FileName);
        try
        {
            // no file: the defaults (difficulty 2, no last save, no states), nothing written yet
            var profile = UserProfile.Load(path);
            Assert.Equal(UserProfile.DefaultDifficulty, profile.Difficulty);
            Assert.Equal("", profile.LastSaveName);
            Assert.Empty(profile.MapStates.All);
            Assert.False(File.Exists(path));

            int changed = 0;
            profile.Changed += () => changed++;
            profile.Difficulty = 3;
            profile.LastSaveName = "2026-11-20 12-00-00 C01";
            profile.MapStates.MarkStarted("C02");
            profile.MapStates.RecordCompleted("C01", 1, winCondition: 2);
            Assert.Equal(4, changed);
            Assert.True(File.Exists(path));

            // a mod's element in the file survives the next write
            var doc = XDocument.Load(path);
            doc.Root!.Add(new XElement("ModThing", new XAttribute("x", "1")));
            doc.Save(path);
            var again = UserProfile.Load(path);
            Assert.Equal(3, again.Difficulty);
            Assert.Equal("2026-11-20 12-00-00 C01", again.LastSaveName);
            var c01 = again.MapStates.Get("C01")!;
            Assert.True(c01.Completed);
            Assert.Equal(1, c01.Difficulty);
            Assert.Equal(MapStateKind.CompletionPending, c01.State);
            // the win condition is not stored (as in the original's data.cfg)
            Assert.Equal(4, c01.WinCondition);
            Assert.Equal(MapStateKind.Started, again.MapStates.Get("C02")!.State);
            again.Difficulty = 0;
            Assert.NotNull(XDocument.Load(path).Root!.Element("ModThing"));
            Assert.Equal(0, UserProfile.Load(path).Difficulty);

            // an unreadable file gives an empty profile
            File.WriteAllText(path, "<Profile><broken");
            Assert.Equal(UserProfile.DefaultDifficulty, UserProfile.Load(path).Difficulty);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void TheInstallsCampaignTableHasElevenMissionsWithTheirGraph()
    {
        if (TestPaths.Conversion() is not { } conversion) return;
        var file = Path.Combine(conversion, "data", CampaignTable.LayoutFile);
        if (!File.Exists(file)) return;
        var main = CampaignTable.Read(XDocument.Load(file)).Find("Main");
        Assert.NotNull(main);
        Assert.Equal(CampaignRules.MaxTiles, main!.Maps.Count);
        Assert.All(main.Maps, m => Assert.Equal(0, m.Kind));
        Assert.Equal(new[] { "C04", "C07", "C10" }, main.Maps[10].Prerequisites);
        var states = UserProfile.InMemory().MapStates;
        Assert.Equal(1, main.Maps.Count(m => m.IsUnlocked(states)));
    }
}

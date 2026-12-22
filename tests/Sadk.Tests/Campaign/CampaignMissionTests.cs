using System.Xml.Linq;
using Core.Game.MapScript;
using Core.Game.Rendering.Hud;
using Core.MainMenu;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Campaign;
using Sadk.Session;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Campaign;

/// <summary>
/// The 11 missions' packages, <c>DontWantToLose</c> progression and main-menu campaign scroller math. The maps' own runs are
/// <c>Simulation/MapScriptTests</c>' campaign runs.
/// </summary>
public sealed class CampaignMissionTests
{
    [Fact]
    public void AllElevenCampaignPackagesExistAndParseAsCampaignMaps()
    {
        if (TestPaths.Conversion() is not { } conversion || !MatchKit.Available) return;
        var layoutPath = Path.Combine(conversion, "data", CampaignTable.LayoutFile);
        if (!File.Exists(layoutPath)) return;

        var main = CampaignTable.Read(XDocument.Load(layoutPath)).Find("Main");
        Assert.NotNull(main);
        Assert.Equal(CampaignRules.MaxTiles, main!.Maps.Count);

        foreach (var mission in main.Maps)
        {
            var loaded = MatchKit.Map(mission.FileName);
            Assert.True(loaded.IsCampaign, $"{mission.FileName} should have IsCampaign == true");
            Assert.NotNull(loaded.Script);
            Assert.Equal($"script/{mission.FileName}.lua", loaded.Script!.Name);
            Assert.Equal(1, MatchSetups.ForMap(loaded, MatchKit.Registry).MapType);
            // the tile's click names this file to core.game.match (core.mainmenu.campaignmap, MainMenuIntentsTests)
        }
    }

    [Fact]
    public void DontWantToLoseAndProfileProgressionUnlockNextMission()
    {
        if (TestPaths.Conversion() is not { } conversion) return;
        var layoutPath = Path.Combine(conversion, "data", CampaignTable.LayoutFile);
        if (!File.Exists(layoutPath)) return;

        var main = CampaignTable.Read(XDocument.Load(layoutPath)).Find("Main")!;
        var c01 = main.Maps[0];
        var c02 = main.Maps[1];
        Assert.Equal("C01", c01.FileName);
        Assert.Equal("C02", c02.FileName);

        var tempDir = Path.Combine(Path.GetTempPath(), "sadk-campaign-test-" + Guid.NewGuid().ToString("N"));
        var profilePath = Path.Combine(tempDir, UserProfile.FileName);
        try
        {
            var profile = UserProfile.Load(profilePath);
            profile.Difficulty = 1;

            Assert.Equal(new CampaignTile(Unlocked: true, Badge: -1), CampaignRules.Tile(c01, profile.MapStates));
            Assert.Equal(new CampaignTile(Unlocked: false, Badge: -1), CampaignRules.Tile(c02, profile.MapStates));

            profile.MapStates.MarkStarted("C01");
            Assert.Equal(new CampaignTile(Unlocked: false, Badge: -1), CampaignRules.Tile(c02, profile.MapStates));

            using var scope = new Sadk.Engine.Mods.RegistrySet("match");
            TypedCommands.Register(scope.For("core.game"));
            scope.Services.Provide<Core.Game.Rendering.IMatchOutcome>(new Completion(() =>
            {
                profile.MapStates.RecordCompleted("C01", profile.Difficulty, winCondition: 4);
                if (profile.MapStates.IsCompletionPending("C01"))
                    profile.MapStates.MarkCompletionShown("C01");
            }));
            var commands = scope.Get(TypedCommands.Registry);
            void Type(string line) => TypedCommands.Run(commands, new TypedCommandContext(line, _ => { }, scope.Services));

            Type("dontwanttolose");
            Assert.False(profile.MapStates.IsCompleted("C01"));

            Type("DontWantToLose");

            var reloaded = UserProfile.Load(profilePath);
            Assert.Equal(1, reloaded.Difficulty);
            var state = reloaded.MapStates.Get("C01");
            Assert.NotNull(state);
            Assert.True(state!.Completed);
            Assert.Equal(1, state.Difficulty);
            Assert.Equal(MapStateKind.CompletionShown, state.State);

            Assert.Equal(new CampaignTile(Unlocked: true, Badge: 1), CampaignRules.Tile(c01, reloaded.MapStates));
            Assert.Equal(new CampaignTile(Unlocked: true, Badge: -1), CampaignRules.Tile(c02, reloaded.MapStates));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void CampaignScrollerStaysAtTopOnlyWhenCursorIsAboveFrame()
    {
        var scrollerFrame = new Rect2(1129f, 117f, 382f, 418.5f);
        var bigChild = new Vector2(382f, 960f);

        var topTarget = MainMenuRules.ScrollTarget(new Vector2(1326f, 60f), scrollerFrame);
        Assert.Equal(0f, topTarget.Y);
        Assert.Equal(0f, MainMenuRules.BigChildOffset(topTarget, scrollerFrame.Size, bigChild).Y);

        var bottomTarget = MainMenuRules.ScrollTarget(new Vector2(960f, 540f), scrollerFrame);
        Assert.Equal(1f, bottomTarget.Y);
        Assert.Equal(scrollerFrame.Size.Y - bigChild.Y, MainMenuRules.BigChildOffset(bottomTarget, scrollerFrame.Size, bigChild).Y);
    }

    // the match's end as the typed DontWantToLose reaches it
    sealed class Completion(Action complete) : Core.Game.Rendering.IMatchOutcome
    {
        public bool Ended { get; private set; }

        public void CompleteLocally()
        {
            Ended = true;
            complete();
        }
    }
}

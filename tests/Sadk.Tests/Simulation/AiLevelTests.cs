using System.Text;
using Core.Game;
using Core.Game.AI;
using Core.Game.Rendering.FreeGame;
using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The computer levels as data (<see cref="AiLevels"/>, <see cref="AiProfileDef.Level"/>): core.game's data gives the original's
/// three profiles the levels the executable's rule gives them (S 005abb60), a mod's profile adds a level that the free game
/// offers and a match plays, and an update withdraws one.
/// </summary>
public sealed class AiLevelTests
{
    const string Master = """
        <Defs>
          <AiProfile key="master.master" parent="ai_strong" Name="Master" Level="3" LevelText="!CPU Master" MilitaryMode="Aggressive">
            <AttackLimiter Delay="600" AttackCount="5"/>
          </AiProfile>
        </Defs>
        """;

    const string WithdrawWeak = """
        <Defs>
          <Update kind="aiProfile" key="ai_weak" LevelText=""/>
        </Defs>
        """;

    static Action<Sadk.Engine.Registry.Registry> Mod(string xml) => r =>
    {
        foreach (var stage in new[] { DataSubStage.Definitions, DataSubStage.Updates })
            Assert.Empty(XmlDefinitions.Apply(r, "master", stage, new[] { ("defs/master.xml", Encoding.UTF8.GetBytes(xml)) }));
    };

    [Fact]
    public void TheOriginalsLevelsPlayItsProfilesOneToThree()
    {
        if (!MatchKit.Available) return;
        var levels = AiLevels.Of(MatchKit.Registry);
        Assert.Equal(
            [(0, "!CPU Easy", "ai_weak", 1), (1, "!CPU Medium", "ai_normal", 2), (2, "!CPU Hard", "ai_strong", 3)],
            levels.Select(l => (l.Level, l.Text, l.Profile.Key, l.Profile.Id)).ToArray());
        // a level nothing offers plays the lowest, as the original plays profile 1 for any level but 1 and 2
        Assert.Equal((1, 2, 3, 1, 1), (AiLevels.ProfileId(MatchKit.Registry, 0), AiLevels.ProfileId(MatchKit.Registry, 1),
            AiLevels.ProfileId(MatchKit.Registry, 2), AiLevels.ProfileId(MatchKit.Registry, 3), AiLevels.ProfileId(MatchKit.Registry, -1)));
    }

    [Fact]
    public void AModsLevelIsOfferedAndPlayed()
    {
        if (MatchKit.RegistryWith(Mod(Master)) is not { } registry) return;
        var levels = AiLevels.Of(registry);
        Assert.Equal([0, 1, 2, 3], levels.Select(l => l.Level).ToArray());
        var master = levels[3];
        var strong = registry.Get<AiProfileDef>(BaseKinds.AiProfile, "ai_strong");
        // a copy of ai_strong made before core.game's updates: Strong's values, its own level and what it states
        Assert.Equal(("master.master", "!CPU Master", strong.StartFrameProducerCount, strong.MaximumSmithies, AiMilitaryMode.Aggressive, 600, 5),
            (master.Profile.Key, master.Text, master.Definition.StartFrameProducerCount, master.Definition.MaximumSmithies,
             master.Definition.MilitaryMode, master.Definition.AttackLimiter.Delay, master.Definition.AttackLimiter.AttackCount));

        // the free game offers it after Hard and gives the row its number
        var setup = new FreeGameSetup(registry);
        Assert.Equal(["!Closed", "!CPU Easy", "!CPU Medium", "!CPU Hard", "!CPU Master"], setup.TypeEntries);
        setup.SetType(1, 4);
        Assert.Equal((SlotKind.Computer, 3, 4), (setup.Slot(1).Kind, setup.Slot(1).AiLevel, setup.TypeEntry(1)));

        // a match plays its profile and names the player by the level's text keys
        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_steinfjord");
        var world = new World(MatchKit.Catalog(), MatchKit.Setup(map, (i, s) => i == 1 ? s with { Kind = SlotKind.Computer, AiLevel = 3 } : s),
            new WorldInputs(registry, map.Map));
        var ai = world.System<ComputerPlayerSystem>().AiPlayers[1];
        Assert.Same(master.Definition, ai.Profile);
        Assert.Equal(master.Profile.Id, ai.ProfileId);
        Assert.Matches("_AI_3_1$", world.System<PlayerTable>()[1].Name);
    }

    [Fact]
    public void AnUpdateWithdrawsALevel()
    {
        if (MatchKit.RegistryWith(Mod(WithdrawWeak)) is not { } registry) return;
        Assert.Equal([1, 2], AiLevels.Of(registry).Select(l => l.Level).ToArray());
        // a slot of the withdrawn level plays the lowest offered one
        Assert.Equal(2, AiLevels.ProfileId(registry, 0));
        Assert.Equal(["!Closed", "!CPU Medium", "!CPU Hard"], new FreeGameSetup(registry).TypeEntries);
    }
}

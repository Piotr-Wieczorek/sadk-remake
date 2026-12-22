using Core.Game.AI;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Which AI profile a computer player plays (<c>ai.profile</c>, <see cref="IAiProfileRule"/>, mod-surface.md A3): the profile the
/// set-up chose for its slot (core.game's slot setting <c>core.game.aiProfile</c>, <see cref="ComputerPlayerSystem.ChosenProfiles"/>),
/// else the level's (<c>Game_CreatePlayersFromDescriptor</c> S 005abb60 over the profiles' levels); a mod's layer decides, here by a
/// slot setting of its own, the set-up's value per slot; a key no profile has plays the level's with a warning. On
/// MP_2P_steinfjord, whose slot 1 is a computer.
/// </summary>
public sealed class AiProfileRuleTests
{
    const string MapName = "MP_2P_steinfjord";
    const string Chosen = "profiles.chosen";
    const string BaseChoice = "core.game.aiProfile";

    static int ProfileOf(World world) => world.System<ComputerPlayerSystem>().AiPlayers[1].ProfileId;

    static int IdOf(string key) => MatchKit.Registry.Get(BaseKinds.AiProfile, key).Id;

    static SimulationCatalog LayeredCatalog()
    {
        var settings = new ModSettings();
        settings.DeclareMod("profiles", new[] { typeof(ChosenOrStrongProfile) });
        var catalog = SimKit.Build(new[] { SimKit.CoreGame, SimulationSource.Of("profiles", typeof(ChosenOrStrongProfile)) }, settings);
        Assert.Empty(catalog.Diagnostics.Errors);
        return catalog;
    }

    static World Build(int level, string? chosen = null, SimulationCatalog? catalog = null, string setting = Chosen)
    {
        var map = MatchKit.Map(MapName);
        var setup = MatchKit.Setup(map, (i, s) => i != 1 ? s : chosen is null ? s with { AiLevel = level }
            : (s with { AiLevel = level }).WithValue(setting, chosen));
        return MatchKit.Build(map, setup, catalog);
    }

    static World BaseChosen(int level, string? chosen) => Build(level, chosen, setting: BaseChoice);

    [Fact]
    public void TheLevelChoosesInTheBaseGame()
    {
        if (!MatchKit.Available) return;
        Assert.Equal(IdOf("ai_weak"), ProfileOf(Build(0)));
        Assert.Equal(IdOf("ai_normal"), ProfileOf(Build(1)));
        Assert.Equal(IdOf("ai_strong"), ProfileOf(Build(2)));
        Assert.Equal(IdOf("ai_strong"), Build(2).System<ComputerPlayerSystem>().ProfileFor(1, 2));
    }

    [Fact]
    public void AModsLayerChoosesTheProfileBySlot()
    {
        if (!MatchKit.Available) return;
        var catalog = LayeredCatalog();
        Assert.Equal(IdOf("ai_strong"), ProfileOf(Build(0, catalog: catalog)));
        Assert.Equal(IdOf("ai_normal"), ProfileOf(Build(1, catalog: catalog)));
        Assert.Equal(IdOf("ai_normal"), ProfileOf(Build(0, "ai_normal", catalog)));
        var unknown = Build(2, "test.nope", catalog);
        Assert.Equal(IdOf("ai_strong"), ProfileOf(unknown));
        Assert.Contains(unknown.BuildWarnings, w => w.Contains("'test.nope'"));
    }

    [Fact]
    public void TheSetUpsChoiceForTheSlotChoosesInTheBaseGame()
    {
        if (!MatchKit.Available) return;
        var chosen = BaseChosen(0, "ai_strong");
        Assert.Empty(chosen.BuildWarnings.Where(w => w.Contains("slot setting")));
        Assert.Equal(IdOf("ai_strong"), ProfileOf(chosen));
        Assert.Equal("ai_strong", chosen.System<ComputerPlayerSystem>().ChosenProfiles[1]);
        Assert.Equal(new[] { (1, BaseChoice, "ai_strong") }, chosen.Identity.SlotSettings);
        // a stored campaign profile plays as stored: the set-ups do not offer it (AiDifficulties), the world takes every profile
        // the data defines
        Assert.Equal(IdOf("ai_c5_pirates"), ProfileOf(BaseChosen(1, "ai_c5_pirates")));

        // the default chooses nothing: the level's, and the match is the one without the setting
        var plain = Build(2);
        var named = BaseChosen(2, "");
        Assert.Equal(IdOf("ai_strong"), ProfileOf(named));
        Assert.Null(named.Identity.SlotSettings);
        Assert.Equal(plain.ComputeStateHash(), named.ComputeStateHash());
        Assert.NotEqual(plain.ComputeStateHash(), BaseChosen(2, "ai_strong").ComputeStateHash());
    }

    [Fact]
    public void AKeyNoProfileHasIsWarnedAndTheSlotPlaysItsLevel()
    {
        if (!MatchKit.Available) return;
        var world = BaseChosen(1, "test.nope");
        Assert.Contains(world.BuildWarnings, w => w.Contains($"the slot setting {BaseChoice}=test.nope of slot 1"));
        Assert.Equal(IdOf("ai_normal"), ProfileOf(world));
        Assert.Null(world.Identity.SlotSettings);
    }

    [Fact]
    public void AModsLayerHearsTheSetUpsChoice()
    {
        if (!MatchKit.Available) return;
        // the layer passes a level-0 slot on to its strong profile; the base game's choice reaches it as the query's Chosen
        var catalog = LayeredCatalog();
        var map = MatchKit.Map(MapName);
        var setup = MatchKit.Setup(map, (i, s) => i != 1 ? s : (s with { AiLevel = 1 }).WithValue(BaseChoice, "ai_weak"));
        Assert.Equal(IdOf("ai_weak"), ProfileOf(MatchKit.Build(map, setup, catalog)));
    }

    [Fact, Heavy]
    public void ASaveKeepsTheChoiceAndTheLoadedWorldPlaysIt()
    {
        if (!MatchKit.Available) return;
        var world = BaseChosen(0, "ai_strong");
        var host = MatchKit.Host(world);
        host.Step(20);
        var bytes = world.Save(world.CurrentClock);
        var loaded = World.Load(world.Catalog, MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        Assert.Equal("ai_strong", loaded.Setup.Slots[1].Values[BaseChoice]);
        Assert.Equal(IdOf("ai_strong"), ProfileOf(loaded));
        Assert.Equal(world.Identity.SlotSettings, loaded.Identity.SlotSettings);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
    }

    /// <summary>
    /// A set-up of an older room or save whose slot that is no computer's holds a computer's setting: the world leaves it out
    /// without a warning (<see cref="MatchSlot.Applicable"/>), so its set-up (which its saves write), its identity and its state
    /// are the plain set-up's.
    /// </summary>
    [Fact]
    public void AComputersValueOnASlotThatIsNoComputersLeavesTheMatchAsItWas()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(MapName);
        var plain = MatchKit.Setup(map);
        Assert.Equal(SlotKind.LocalHuman, plain.Slots[0].Kind);
        var stale = MatchKit.Setup(map, (i, s) => i == 0 ? s.WithValue(BaseChoice, "ai_strong") : s);
        Assert.NotEqual(Bytes(plain.Write), Bytes(stale.Write));
        var a = MatchKit.Build(map, plain);
        var b = MatchKit.Build(map, stale);
        Assert.DoesNotContain(b.BuildWarnings, w => w.Contains(BaseChoice));
        Assert.Empty(b.Setup.Slots[0].Values);
        Assert.Equal(Bytes(a.Setup.Write), Bytes(b.Setup.Write));
        Assert.Equal(Bytes(a.Identity.Write), Bytes(b.Identity.Write));
        Assert.Equal(a.ComputeStateHash(), b.ComputeStateHash());
        // the computer's slot keeps its choice
        var both = MatchKit.Build(map, MatchKit.Setup(map, (i, s) => s.WithValue(BaseChoice, "ai_strong")));
        Assert.Equal(new[] { (1, BaseChoice, "ai_strong") }, both.Identity.SlotSettings);
    }

    static byte[] Bytes(Action<SimBinaryWriter> write)
    {
        var w = new SimBinaryWriter();
        write(w);
        return w.ToArray();
    }
}

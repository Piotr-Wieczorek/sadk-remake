using Core.Game.AI;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Which AI profile a computer player plays (<c>ai.profile</c>, <see cref="IAiProfileRule"/>, mod-surface.md A3): the level's
/// (<c>Game_CreatePlayersFromDescriptor</c> S 005abb60 over the profiles' levels); a mod's layer decides, here by a slot setting
/// of its own, the set-up's value per slot; a key no profile has plays the level's with a warning. On MP_2P_steinfjord, whose
/// slot 1 is a computer.
/// </summary>
public sealed class AiProfileRuleTests
{
    const string MapName = "MP_2P_steinfjord";
    const string Chosen = "profiles.chosen";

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

    static World Build(int level, string? chosen = null, SimulationCatalog? catalog = null)
    {
        var map = MatchKit.Map(MapName);
        var setup = MatchKit.Setup(map, (i, s) => i != 1 ? s : chosen is null ? s with { AiLevel = level }
            : (s with { AiLevel = level }).WithValue(Chosen, chosen));
        return MatchKit.Build(map, setup, catalog);
    }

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
}

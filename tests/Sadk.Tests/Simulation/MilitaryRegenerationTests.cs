using Core.Game.Military;
using Sadk.Engine.Simulation;
using SimTestTypes;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The rule <c>military.regeneration</c> (<see cref="IRegenerationRule"/>, docs/remake/mod-api.md api-30, S 0065dbc0): core.game's
/// answers the original's <c>(Rate, Present ? 1 : 0)</c>; a soldier of a match without a mod's layer regains its first point
/// after 102 ticks; a mod's layer changes the period and the points.
/// </summary>
public sealed class MilitaryRegenerationTests(ITestOutputHelper output)
{
    [Fact]
    public void CoreGamesRuleIsTheOriginals()
    {
        var r = CoreGameRegeneration.Instance;
        Assert.Equal(new Regeneration(100, 1), r.Regenerate(new RegenerationQuery(0, new EntityId(5), true, 10, 20, 100)));
        Assert.Equal(new Regeneration(100, 0), r.Regenerate(new RegenerationQuery(0, new EntityId(5), false, 10, 20, 100)));
        var core = SimKit.Catalog(SimKit.CoreGame);
        Assert.IsType<CoreGameRegeneration>(new World(core, new MatchSetup { Players = new[] { 0, 1 } }).System<MilitarySystem>().Regeneration);
    }

    // a garrisoned soldier of player 0 down to 1 life point; returns its life points each tick for the ticks given
    static (World World, List<int> Life)? Wounded(int ticks, params Type[] types)
    {
        if (MilitaryFightTacticsTests.Garrisoned(types) is not { } scene) return null;
        var (world, _, own) = scene;
        var military = world.System<MilitarySystem>();
        var soldier = military.Garrisons.GarrisonOf(own[0]).First(s => military.IsPresentInBuilding(s, false));
        soldier.HitPoints = 1;
        soldier.RegenCounter = 0;
        var life = new List<int>();
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
            life.Add(soldier.HitPoints);
        }
        return (world, life);
    }

    [Heavy]
    [Fact]
    public void AModsLayerChangesThePeriodAndThePoints()
    {
        if (Wounded(110) is not { } plain || Wounded(8, typeof(FastRegeneration)) is not { } fast) return;
        var gains = Enumerable.Range(1, plain.Life.Count - 1).Where(i => plain.Life[i] != plain.Life[i - 1]).ToList();
        output.WriteLine($"plain gains at {string.Join(", ", gains)}; fast: {string.Join(" ", fast.Life)}");
        // the original's: the first point after 102 ticks (the counter climbs 0..100, then the point)
        Assert.Equal(101, gains[0]);
        Assert.Equal(2, plain.Life[101]);
        // the mod's: three points every other tick
        Assert.Equal(new[] { 1, 4, 4, 7, 7, 10, 10, 13 }, fast.Life);
        Assert.IsType<FastRegeneration>(fast.World.System<MilitarySystem>().Regeneration);
    }
}

using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A system that takes another's slot in the tick (<see cref="SimSystemAttribute.Replaces"/>, docs/remake/mods.md §14.4): it
/// runs right after the replaced one's place, whose own tick no longer runs while its state stays (saved, loaded, called);
/// a second replacement, one with an anchor and one of an unknown system are load errors.
/// </summary>
public sealed class SystemReplacementTests
{
    static SimulationCatalog Catalog(params (string Owner, Type Type)[] mods) =>
        SimulationCatalog.Build(new[] { SimKit.CoreGame }.Concat(mods.Select(m => SimulationSource.Of(m.Owner, m.Type))));

    [Fact]
    public void AReplacementTakesTheSlotAndTheReplacedSystemKeepsItsState()
    {
        var catalog = Catalog(("test", typeof(SimTestTypes.SavedCounter)), ("replacer", typeof(SimTestTypes.CounterReplacement)));
        Assert.Empty(catalog.Diagnostics.Errors);
        var ids = catalog.Systems.Select(s => s.Id).ToList();
        Assert.Equal(ids.IndexOf("test.savedCounter") + 1, ids.IndexOf("replacer.counter"));
        Assert.Equal("replacer.counter", catalog.Systems.Single(s => s.Id == "test.savedCounter").ReplacedBy);

        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map), MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.SavedCounter)),
            SimulationSource.Of("replacer", typeof(SimTestTypes.CounterReplacement))));
        for (int i = 0; i < 7; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
        var counter = world.System<SimTestTypes.SavedCounter>();
        Assert.Equal(0, counter.Ticks);                                  // its own tick no longer runs
        Assert.Equal(7, world.System<SimTestTypes.CounterReplacement>().Calls);
        Assert.Equal(7, counter.PerBuilding[new EntityId(1)]);           // the replacement called it
        var loaded = World.Load(world.Catalog, MatchKit.Registry, SaveGame.Parse(world.Save(world.CurrentClock), MatchKit.Registry));
        Assert.Equal(7, loaded.System<SimTestTypes.SavedCounter>().PerBuilding[new EntityId(1)]);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
    }

    [Fact]
    public void ASecondReplacementAnAnchorAndAnUnknownSystemAreLoadErrors()
    {
        var twice = Catalog(("test", typeof(SimTestTypes.SavedCounter)), ("replacer", typeof(SimTestTypes.CounterReplacement)),
            ("again", typeof(SimTestTypes.SecondCounterReplacement)));
        Assert.Contains(twice.Diagnostics.Errors.Texts(), e => e.StartsWith("[again]") && e.Contains("replace replacer.counter instead"));
        var anchored = Catalog(("test", typeof(SimTestTypes.SavedCounter)), ("anchored", typeof(SimTestTypes.AnchoredReplacement)));
        Assert.Contains(anchored.Diagnostics.Errors.Texts(), e => e.StartsWith("[anchored]") && e.Contains("names no After or Before"));
        var orphan = Catalog(("orphan", typeof(SimTestTypes.OrphanReplacement)));
        Assert.Contains(orphan.Diagnostics.Errors.Texts(), e => e.StartsWith("[orphan]") && e.Contains("test.nothing"));
    }
}

using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A system's period (<see cref="SimSystemAttribute.Every"/>: its update on the ticks whose number is a multiple of it, the
/// phase taken from the match's tick, no counter of its own) and the capabilities a world serves
/// (<see cref="World.Capabilities{T}"/>: every system of an interface marked <see cref="CapabilityAttribute"/>, in tick order,
/// one list per world).
/// </summary>
public sealed class SystemPeriodTests
{
    static World World() =>
        new(SimulationCatalog.Build(new[] { SimulationSource.Of("period", typeof(EveryThirdTick), typeof(EveryTick)) }),
            new MatchSetup { Players = new[] { 0 } });

    [Fact]
    public void ASystemWithAPeriodRunsOnTheTicksThatAreMultiplesOfIt()
    {
        var w = World();
        var ticks = new List<int>();
        for (int i = 0; i < 10; i++)
        {
            w.BeginTick();
            ticks.Add(w.Tick);
            w.UpdateSystems();
        }
        Assert.Equal(ticks.Where(t => t % 3 == 0), w.System<EveryThirdTick>().Ran);
        Assert.Equal(10, w.System<EveryTick>().Runs);
        var catalog = SimulationCatalog.Build(new[] { SimulationSource.Of("period", typeof(NeverTick)) });
        Assert.Equal("[period] period.never: SimTestTypes.NeverTick runs every 0 ticks; a system's period (Every) is 1 or more",
            Assert.Single(catalog.Diagnostics.Errors).ToString());
    }

    [Fact]
    public void AWorldServesEachCapabilityAsOneListInTickOrder()
    {
        var w = World();
        var named = w.Capabilities<INamesItself>();
        Assert.Equal(new[] { "third", "every" }, named.Select(n => n.Name));
        long before = GC.GetAllocatedBytesForCurrentThread();
        var again = w.Capabilities<INamesItself>();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Same(named, again);
        Assert.Throws<InvalidOperationException>(() => w.Capabilities<INotACapability>());
    }
}

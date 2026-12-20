using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Net.Kernels;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// <c>net.routing</c> (<see cref="IRoutingRule"/>, docs/remake/mod-api.md api-31): the street net's searches ask a mod's
/// layer with the step's query; with the base game's alone they ask the original's answers directly.
/// </summary>
public class RoutingTests
{
    sealed class Recorder : IRoutingRule
    {
        public readonly List<LinkUsableQuery> Usables = new();
        public readonly List<LinkCostQuery> Costs = new();

        public bool Usable(in LinkUsableQuery q)
        {
            Usables.Add(q);
            return q.Usable;
        }

        public int LinkCost(in LinkCostQuery q)
        {
            Costs.Add(q);
            return new CoreGameRouting().LinkCost(q);
        }
    }

    [Fact]
    public void TheBaseGameAloneAsksTheOriginalsAnswers()
    {
        var world = PlacementTests.Build();
        Assert.False(world.System<StreetNetSystem>().LinkCosts.Layered);
        Assert.True(world.Rules.Slot<IRoutingRule>().IsBase);
        Assert.IsType<CoreGameRouting>(world.Rules.Slot<IRoutingRule>().Top);
    }

    [Fact]
    public void ALayerIsAskedWithTheStepsQuery()
    {
        var world = PlacementTests.Build();
        var net = world.System<StreetNetSystem>();
        var planners = world.System<StreetPlannerSystem>();
        var start = net.FlagsOf(0)[0];
        var end = HexGrid.Step(start.Cell, 0, 4);
        var planner = planners[0];
        planner.BuildStreet(start.Cell, StreetType.Land);
        planner.ExtendTo(end);
        net.LogicPlaceFlag(0, end);
        var street = planners.BuildPlannedStreet(0)!;
        var other = net.FindFlagAt(0, end)!;
        var recorder = new Recorder();
        var costs = new NetLinkCosts(recorder);
        Assert.True(costs.Layered);
        foreach (int kind in new[] { 0, 1 })
            Assert.Equal(street.IsUsable(kind), costs.Usable(start, other, street, kind));
        Assert.Equal(new LinkUsableQuery(street, start.Id, other.Id, 1, true), recorder.Usables[^1]);
        // the walking net: the carriers are not asked; the preferred street costs 1
        Assert.Equal(street.Length, costs.Cost(other, start, street, 1, false, null));
        Assert.Equal(new LinkCostQuery(street, other.Id, start.Id, 1, false, false, false), recorder.Costs[^1]);
        Assert.Equal(1, costs.Cost(start, other, street, 1, false, unchecked((ulong)street.Id.Value)));
        Assert.True(recorder.Costs[^1].Preferred);
        // the goods net with the penalty: no carrier yet, so busy, three times the length as the original's
        int original = OriginalLinkCosts<Flag, Street>.LinkCost(street, 0, true, null);
        Assert.Equal(original, costs.Cost(start, other, street, 0, true, null));
        Assert.Equal(!street.HasCarrierWithFreeHands, recorder.Costs[^1].Busy);
        Assert.Equal(street.Length * CoreGameRouting.BusyFactor, original);
        // a search over a layer allocates nothing once warm, as one over the original's answers
        foreach (var answers in new[] { new NetLinkCosts(new SimTestTypes.HopCountRouting(new CoreGameRouting())), new NetLinkCosts(null) })
        {
            var finder = new FlagPathFinder<Flag, Street, NetLinkCosts>(net.SearchStamps.Reset, answers);
            for (int i = 0; i < 3; i++) Assert.Same(other, finder.GetNextHopFlag(start, other, 1, true));
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                finder.Search(start, other, 1, false, unchecked((ulong)street.Id.Value));
                finder.PathCost();
                finder.GetNextHopFlag(other, start, 1, true);
            }
            Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
        }
    }

    static SimulationCatalog With(Type layer) => MatchKit.Catalog(SimulationSource.Of("test", layer));

    /// <summary>
    /// A mod's layer that forwards every question leaves a free game with its computer players as it is, tick for tick; one
    /// that makes every walking street cost 1 changes how settlers walk; a save of a match with a layer loads to the same state.
    /// </summary>
    [Fact, Trait("Category", "Heavy")]
    public void AForwardingLayerChangesNothingAndAnotherChangesTheWalks()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_6P_middle_of_nowhere");
        var plain = MatchKit.Build(map);
        var forwarded = MatchKit.Build(map, catalog: With(typeof(SimTestTypes.ForwardingRouting)));
        var hops = MatchKit.Build(map, catalog: With(typeof(SimTestTypes.HopCountRouting)));
        Assert.True(forwarded.System<StreetNetSystem>().LinkCosts.Layered);
        var (p, f, h) = (MatchKit.GameSpeedHost(plain), MatchKit.GameSpeedHost(forwarded), MatchKit.GameSpeedHost(hops));
        bool differed = false;
        for (int step = 0; step < 8; step++)
        {
            p.Step(500);
            f.Step(500);
            h.Step(500);
            Assert.Equal(plain.ComputeStateHashes(), forwarded.ComputeStateHashes());
            differed |= !plain.ComputeStateHashes().SequenceEqual(hops.ComputeStateHashes());
        }
        Assert.True(differed);
        var save = SaveGame.Parse(h.Save(), hops.Registry!);
        var loaded = World.Load(With(typeof(SimTestTypes.HopCountRouting)), hops.Registry!, save);
        Assert.Equal(hops.ComputeStateHashes(), loaded.ComputeStateHashes());
        h.Step(500);
        var again = MatchKit.GameSpeedHost(loaded);
        again.Step(500);
        Assert.Equal(hops.ComputeStateHashes(), loaded.ComputeStateHashes());
    }
}

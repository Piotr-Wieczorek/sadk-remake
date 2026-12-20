using Core.Game.AI;
using Core.Game.Net.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Paths of the simulation thread that a steady match runs again and again, and that allocate nothing once warm: the street
/// net's path-cost cache filled again after it was emptied, and the AI's check of a building type's cost against its stock.
/// </summary>
public sealed class SimLeftoverAllocationTests
{
    /// <summary>
    /// A player's cache is emptied at every continent recompute and filled again; its inner maps are kept, so the second fill
    /// allocates nothing and holds what the first held (it made a map per flag again and grew each through its capacities:
    /// 4 MB a minute of a late 1024 x 1024 match).
    /// </summary>
    [Fact]
    public void AnEmptiedCostCacheIsFilledAgainWithoutAllocating()
    {
        var cache = new PathCostCache();
        void Fill()
        {
            for (ulong from = 1; from <= 40; from++)
                for (ulong to = 1; to <= 60; to++) cache.Store(3, 1, from * 7, to * 11, (int)(from + to));
        }
        Fill();
        int count = cache.Count(3, 1);
        cache.Clear(3, 1);
        Assert.Equal(0, cache.Count(3, 1));
        long before = GC.GetAllocatedBytesForCurrentThread();
        Fill();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.Equal(count, cache.Count(3, 1));
        Assert.True(cache.TryGet(3, 1, 7 * 40, 11 * 60, out int cost) && cost == 100);
        cache.ClearAll();
        Assert.Equal(0, cache.Count(3, 1));
    }

    /// <summary>
    /// <see cref="AiPlayer.StockHasCost"/> answers as <see cref="AiPlayer.StockHasAll"/> of <see cref="AiData.CostSet"/> for
    /// every building type, once and twice the cost, at the start of a match and later, and allocates nothing (the set was a
    /// dictionary a call, a step of every construction order and expansion).
    /// </summary>
    [Fact]
    public void TheAiCostCheckAnswersAsTheCostSetWithoutAllocating()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_6P_ship_ahoi");
        var setup = MatchKit.Setup(map, (_, s) => s.Kind == SlotKind.LocalHuman ? s with { Kind = SlotKind.Computer } : s);
        var world = MatchKit.Build(map, setup);
        var host = MatchKit.GameSpeedHost(world);
        var types = MatchKit.Registry.EntriesById(BaseKinds.Building).Select(e => e.Definition).OfType<BuildingDef>().ToArray();
        var players = world.System<ComputerPlayerSystem>().AiPlayers.Where(p => p.Active).ToArray();
        Assert.NotEmpty(players);
        int yes = 0, no = 0;
        for (int round = 0; round < 3; round++)
        {
            foreach (var p in players)
                foreach (var t in types)
                    for (int times = 1; times <= 2; times++)
                    {
                        bool expected = p.StockHasAll(AiData.CostSet(t, times));
                        Assert.Equal(expected, p.StockHasCost(t, times));
                        if (expected) yes++;
                        else no++;
                    }
            host.Step(1000);
        }
        Assert.True(yes > 0 && no > 0, $"{yes} affordable, {no} not");
        var player = players[0];
        player.StockHasCost(types[0], 1);
        long before = GC.GetAllocatedBytesForCurrentThread();
        foreach (var t in types) player.StockHasCost(t, 2);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}

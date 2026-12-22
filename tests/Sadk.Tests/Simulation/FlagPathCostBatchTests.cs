using Core.Game;
using Core.Game.Net;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The street net's path costs of many targets in one search (<see cref="StreetNetSystem.GetFlagPathCosts"/>) leave what the
/// calls of <see cref="StreetNetSystem.GetFlagPathCost"/> (S 00667f30) one after the other leave: on two equal worlds of a
/// shipped six-player map after its computer players have built, from flags of every player to lists of their flags (with a
/// target asked twice, the start itself and a flag of another player among them), in both nets, with the cache emptied first
/// and then filled: the same costs and the same state hash, which holds the cache (the search marks are scratch,
/// <see cref="Flag.SearchMark"/>).
/// </summary>
public sealed class FlagPathCostBatchTests
{
    [Heavy]
    [Fact]
    public void OneSearchForManyTargetsLeavesWhatTheCallsOneByOneLeave()
    {
        if (!MatchKit.Available) return;
        var one = Run();
        var all = Run();
        Assert.Equal(one.ComputeStateHash(), all.ComputeStateHash());
        var netOne = one.System<StreetNetSystem>();
        var netAll = all.System<StreetNetSystem>();
        int lists = 0, missed = 0;
        for (int p = 0; p < PlayerTable.SlotCount; p++)
        {
            var flagsOne = netOne.FlagsOf(p);
            var flagsAll = netAll.FlagsOf(p);
            Assert.Equal(flagsOne.Count, flagsAll.Count);
            if (flagsOne.Count < 4) continue;
            int other = Enumerable.Range(0, PlayerTable.SlotCount).FirstOrDefault(q => q != p && netOne.FlagsOf(q).Count > 0, -1);
            foreach (int s in new[] { 0, flagsOne.Count / 3, 2 * flagsOne.Count / 3 })
                for (int kind = 0; kind < 2; kind++)
                {
                    // every second flag, one of them again, the start itself and, when there is one, a flag of another player
                    var picks = Enumerable.Range(0, flagsOne.Count).Where(i => i % 2 == 1).Append(1).Append(s).ToList();
                    var targetsOne = picks.Select(i => flagsOne[i]).ToList();
                    var targetsAll = picks.Select(i => flagsAll[i]).ToList();
                    if (other >= 0)
                    {
                        targetsOne.Insert(targetsOne.Count / 2, netOne.FlagsOf(other)[0]);
                        targetsAll.Insert(targetsAll.Count / 2, netAll.FlagsOf(other)[0]);
                    }
                    var costs = Compare(p, s, kind, "mixed", targetsOne, targetsAll);
                    // the same flags of the player by their cost, so that the farthest is asked last (the shared search ends
                    // at its pop), then the list with the other player's flag last (the last call stops before any search)
                    var byCost = Enumerable.Range(0, targetsOne.Count).Where(i => targetsOne[i].Owner == p)
                        .GroupBy(i => targetsOne[i].Id).Select(g => g.First()).OrderBy(i => costs[i]).ToList();
                    Compare(p, s, kind, "by cost", byCost.Select(i => targetsOne[i]).ToList(), byCost.Select(i => targetsAll[i]).ToList());
                    if (other >= 0)
                        Compare(p, s, kind, "foreign last", byCost.Select(i => targetsOne[i]).Append(netOne.FlagsOf(other)[0]).ToList(),
                            byCost.Select(i => targetsAll[i]).Append(netAll.FlagsOf(other)[0]).ToList());
                }
        }
        Assert.True(lists >= 60, $"{lists} lists");
        Assert.True(missed >= 600, $"{missed} targets missed");

        // the list asked of both worlds, with the cache of the player and kind emptied first and then as it was filled
        int[] Compare(int p, int s, int kind, string shape, List<Flag> targetsOne, List<Flag> targetsAll)
        {
            int[] expected = [];
            for (int round = 0; round < 2; round++)
            {
                if (round == 0)
                {
                    netOne.PathCosts.Clear(p, kind);
                    netAll.PathCosts.Clear(p, kind);
                }
                expected = targetsOne.Select(t => netOne.GetFlagPathCost(netOne.FlagsOf(p)[s], t, kind)).ToArray();
                var costs = new int[targetsAll.Count];
                netAll.GetFlagPathCosts(netAll.FlagsOf(p)[s], targetsAll, kind, costs);
                Assert.Equal(expected, costs);
                Assert.True(one.ComputeStateHash() == all.ComputeStateHash(), $"player {p}, start {s}, kind {kind}, {shape}, round {round}");
                lists++;
                if (round == 0) missed += expected.Length;
            }
            return expected;
        }
    }

    static World Run()
    {
        var world = MatchKit.Build(MatchKit.Map("MP_6P_ship_ahoi"));
        MatchKit.Host(world).Step(2000);
        return world;
    }
}

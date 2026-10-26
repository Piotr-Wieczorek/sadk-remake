using Core.Game;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// <c>!No resources found.</c> of a gatherer (<c>NMovie::LookForDeposit::Start</c> S 00778d50) on MP_2P_steinfjord with the
/// shipped data and a god's woodcutter or stone pit (complete with its worker in the tick it is placed): the original posts it from
/// the worker's search start (and a mine's resource search, S 0055ded0), never at the placement, and only while the workplace has no linked deposit and its productivity
/// (<c>Statistics::GetProductivity</c> S 005373b0, 0.5 from the placement) is below 0.5. The deposit is linked by the
/// building's own search (<c>Building::UpdateDepositSearch</c> S 0055bfb0, every 51 ticks) among the deposits within its
/// working radius, so a hut with a deposit in reach never gets the message, and one without gets it once the first 600-tick
/// decay has taken its productivity below 0.5.
/// </summary>
public sealed class NoResourcesMessageTests(ITestOutputHelper output)
{
    // player 0's gatherers of deposits: the tribe's buildings of working mode 1 whose product's mining good has deposits
    // (the woodcutter, the stone pit), in the tribe's order
    static IEnumerable<RegistryEntry> Gatherers(World world) =>
        world.System<PlayerTable>()[0].TribeDef!.Buildings.Select(r => r.Entry!)
            .Where(e => e.Definition is BuildingDef { Production.WorkingMode: BuildingWorkingMode.Mining } d
                        && d.Production.Product.Good?.Entry?.Definition is GoodDef { MiningGood.Entry.Definition: GoodDef { EnableDeposits: true } });

    // places a god's gatherer (the first of the tribe's for which there is such a cell) at the first cell around the castle
    // where it fits and the free-deposit search finds a deposit (withDeposit) or none; the run's posts of the message for
    // player 0, with their ticks
    (Building Building, List<int> Posts, bool Linked)? Run(bool withDeposit, int ticks)
    {
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map) with { GodPlayers = new[] { 0 } });
        // past tick 0, which is a decay tick (Statistics::Update S 00537ba0: (uint)tick % 600 == 0): a building finished before
        // it would start at 0.45
        for (int i = 0; i < 10; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
        }
        world.TakeEvents();
        var castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        var resources = world.System<ResourceSystem>();
        var (type, cell) = Gatherers(world).Select(t =>
        {
            var d = (BuildingDef)t.Definition;
            var mining = ((GoodDef)d.Production.Product.Good!.Entry!.Definition).MiningGood!.Entry!;
            return (t, HexGrid.Spiral(castle.Cell, 16).FirstOrDefault(c => HexGrid.Distance(c, castle.Cell) >= 4
                && world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(d, c, 0)
                && resources.FindNearestFreeDeposit(c, mining, d.Production.WorkingRadius) is not null == withDeposit, MapPos.None));
        }).FirstOrDefault(x => !x.Item2.IsNone);
        if (type is null) return null;
        Assert.True(world.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), 0).Accepted);
        var b = world.System<VillageSystem>().Buildings.Single(x => x.Owner == 0 && x.Cell == cell);
        output.WriteLine($"{type.Key} at {cell} (tick {world.Tick}), deposit in reach: {withDeposit}");
        var posts = new List<int>();
        bool linked = false;
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            linked |= b.Deposit.IsValid;
            foreach (var m in world.TakeEvents().OfType<MessagePosted>())
                if (m.Player == 0 && m.MessageKey == "!No resources found.")
                {
                    Assert.Equal((3, cell, true), (m.Type, m.Cell, m.Refresh));
                    posts.Add(world.Tick);
                }
        }
        output.WriteLine($"linked {linked}; posts at {string.Join(", ", posts)}");
        return (b, posts, linked);
    }

    [Fact]
    public void AGathererWithADepositInReachLinksOneAndIsNeverWarned()
    {
        if (!MatchKit.Available) return;
        if (Run(withDeposit: true, ticks: 2400) is not { } r) return;
        Assert.True(r.Linked);
        Assert.Empty(r.Posts);
    }

    [Fact]
    public void AGathererWithoutADepositInReachIsWarnedOnlyAfterTheFirstDecay()
    {
        if (!MatchKit.Available) return;
        if (Run(withDeposit: false, ticks: 1400) is not { } r)
        {
            output.WriteLine("no place without a deposit in reach");
            return;
        }
        Assert.False(r.Linked);
        Assert.NotEmpty(r.Posts);
        // productivity 0.5 from the placement: no post before the first decay tick (tick % 600 == 0) lowered it to 0.45
        Assert.All(r.Posts, t => Assert.True(t >= 600));
    }
}

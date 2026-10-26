using Core.Game;
using Core.Game.Net;
using Core.Game.Transport;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// <c>Player::Update</c> S 005bf8a0 (players-victory.md §3.9) on MP_2P_steinfjord: the stock caches recounted in phase 0 of the
/// 22-tick cycle that <c>Init</c> staggers by <c>index × 2</c>, and the <c>!low resources</c> / <c>!low soldiers</c> warnings in
/// phase 10 after tick 50.
/// </summary>
public sealed class PlayerUpdateTests(ITestOutputHelper output)
{
    static (World World, Player P0, Player P1, Building Castle0)? Open()
    {
        if (!MatchKit.Available) return null;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        world.TakeEvents();
        var players = world.System<PlayerTable>();
        var castle0 = world.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        return (world, players[0], players[1], castle0);
    }

    static void Tick(World world)
    {
        world.BeginTick();
        world.UpdateSystems();
    }

    [Fact]
    public void TheStockCacheIsRecountedInPhaseZeroOfEachPlayersOwnCycle()
    {
        if (Open() is not var (world, p0, p1, castle0)) return;
        var castle1 = world.System<VillageSystem>().Buildings.First(b => b.Owner == 1);
        var plank0 = castle0.OutputStock.Entries.Select(e => e.Key).First(g => g.Key == "plank");
        int id = plank0.OriginalId!.Value;
        int before0 = p0.Stock.CountOf(id), before1 = p1.Stock.CountOf(id);
        Assert.Equal(castle0.OutputStock.GetCount(plank0), before0);
        castle0.OutputStock.RemoveEntry(plank0, 5);
        castle1.OutputStock.RemoveEntry(plank0, 7);
        var package = world.System<TransportSystem>().PutPackageOnFlag(world.System<StreetNetSystem>().FlagById(castle0.EntranceFlag)!, plank0);
        Assert.Equal(-1, world.Tick);
        // player 0's phase after the update of tick t is (t + 1) mod 22, player 1's (t + 3) mod 22
        // the recount runs in step 3, before the village: it sees the castles as the previous tick left them
        for (int t = 0; t <= 21; t++)
        {
            int castle0Now = castle0.OutputStock.GetCount(plank0), castle1Now = castle1.OutputStock.GetCount(plank0);
            int cache0 = p0.Stock.CountOf(id), cache1 = p1.Stock.CountOf(id);
            Tick(world);
            Assert.Equal((t + 1) % 22, p0.UpdatePhase);
            Assert.Equal((t + 3) % 22, p1.UpdatePhase);
            Assert.Equal(t == 21 ? castle0Now : cache0, p0.Stock.CountOf(id));
            Assert.Equal(t == 19 ? castle1Now : cache1, p1.Stock.CountOf(id));
            if (t < 21) Assert.Equal(before0, p0.Stock.CountOf(id));
            if (t < 19) Assert.Equal(before1, p1.Stock.CountOf(id));
            if (t < 21) Assert.Equal(0, p0.MobileStock.CountOf(id));
        }
        Assert.NotEqual(before0, p0.Stock.CountOf(id));
        Assert.NotEqual(before1, p1.Stock.CountOf(id));
        // the package: on the castle's flag it is counted in the mobile stock, taken in it is in the castle's
        output.WriteLine($"package {package.Id}: mobile {p0.MobileStock.CountOf(id)}, stock {p0.Stock.CountOf(id)}, castle {castle0.OutputStock.GetCount(plank0)}");
        Assert.Equal(world.System<TransportSystem>().PackageById(package.Id) is null ? 0 : 1, p0.MobileStock.CountOf(id));
        // phase 1 the tick after: the castle counted under its type
        Tick(world);
        Assert.Equal(1, p0.UpdatePhase);
        Assert.Equal((1, 0), p0.BuildingCounts[castle0.TypeId]);
    }

    [Fact]
    public void LowResourcesAndLowSoldiersAreWarnedInPhaseTenAfterTickFifty()
    {
        if (Open() is not var (world, p0, p1, castle0)) return;
        var tribe = p0.TribeDef!;
        var thresholds = PlayerTable.LowResourceThresholds(tribe);
        output.WriteLine($"thresholds: {string.Join(", ", thresholds.Select(t => $"{t.Good.Key} {t.Threshold}"))}");
        Assert.Equal(20, thresholds[0].Threshold);
        Assert.Equal(5, thresholds[^1].Threshold);
        Assert.Equal(tribe.WorkerToolGood!.Entry, thresholds[^1].Good);
        // player 0 loses its first construction material and every soldier
        var material = thresholds[0].Good;
        castle0.OutputStock.RemoveEntry(material, castle0.OutputStock.GetCount(material));
        var players = world.System<PlayerTable>();
        foreach (var (good, n) in castle0.OutputStock.Entries.ToArray())
            if (good.Definition is GoodDef { SettlerType: SettlerType.Soldier }) castle0.OutputStock.RemoveEntry(good, n);
        Assert.True(players.StockedSoldiers(p1) >= 5);
        var messages = new List<(int Tick, MessagePosted M)>();
        for (int i = 0; i < 80; i++)
        {
            Tick(world);
            messages.AddRange(world.TakeEvents().OfType<MessagePosted>().Select(m => (world.Tick, m)));
        }
        Assert.Equal(0, players.StockedSoldiers(p0));
        foreach (var (t, m) in messages) output.WriteLine($"{t}: {m.Player} {m.MessageKey} {string.Join(",", m.Args)} {m.Cell} refresh {m.Refresh}");
        var low = messages.Where(m => m.M.MessageKey is "!low resources" or "!low soldiers").ToList();
        // player 0's phase 10 falls on ticks 9, 31, 53, 75; only those after tick 50 warn
        Assert.Equal(new[] { 53, 53, 75, 75 }, low.Select(m => m.Tick));
        Assert.All(low, m => Assert.Equal(0, m.M.Player));
        Assert.All(low, m => Assert.True(m.M.Refresh));
        Assert.All(low, m => Assert.Equal(MapPos.None, m.M.Cell));
        Assert.Equal(("!low resources", 3, ((GoodDef)material.Definition!).Name), (low[0].M.MessageKey, low[0].M.Type, low[0].M.Args.Single()));
        Assert.Equal(("!low soldiers", 1, ""), (low[1].M.MessageKey, low[1].M.Type, low[1].M.Args.Single()));
    }
}

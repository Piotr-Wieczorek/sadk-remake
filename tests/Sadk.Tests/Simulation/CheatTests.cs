using Core.Game;
using Core.Game.Debug;
using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The typed cheats' simulation parts (<see cref="Cheats"/>) through the command path on MP_2P_steinfjord with the shipped data:
/// <c>ItsLikeAJackpot</c> adds 10 of each of the tribe's goods and jobs (good types 2 and 3 skipped) to the first finished depot
/// (S 005eba50, S 00558730), <c>WhatCanEyeSee</c> explores the whole map (S 005ec340, S 00674800), both are refused in a network
/// match, and a session with cheats replays to the same checksums.
/// </summary>
public sealed class CheatTests
{
    static World? Open(bool network = false, params Type[] mod)
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var catalog = mod.Length == 0 ? null : MatchKit.Catalog(SimulationSource.Of("test", mod));
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map) with { Network = network }, catalog);
        world.TakeEvents();
        return world;
    }

    [Fact]
    public void TheJackpotAddsTenOfEachGoodToTheFirstFinishedDepot()
    {
        if (Open() is not { } world) return;
        var village = world.System<VillageSystem>();
        var depot = village.FirstFinishedDepot(0);
        Assert.NotNull(depot);
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        var goods = Cheats.JackpotGoods(tribe).Select(g => g.Entry).ToList();
        Assert.NotEmpty(goods);
        Assert.DoesNotContain(Cheats.JackpotGoods(tribe), g => g.Good.Type is GoodType.WareGroup or GoodType.EitherGroup);
        var before = goods.Distinct().ToDictionary(g => g, g => depot!.OutputStock.GetCount(g));
        var others = village.DepotBuildings.Where(b => b != depot).ToDictionary(b => b, b => b.OutputStock.TotalUnits);
        Assert.True(world.Execute(new CheatJackpot(), 0).Accepted);
        // an entry listed twice gets 10 per listing, as the original's loop adds per entry
        foreach (var g in before.Keys)
            Assert.Equal(before[g] + Cheats.JackpotAmount * goods.Count(x => x == g), depot!.OutputStock.GetCount(g));
        foreach (var (b, total) in others) Assert.Equal(total, b.OutputStock.TotalUnits);
        Assert.Contains(world.TakeEvents(), e => e is BuildingStockChanged c && c.Id == depot!.Id);
        // typed again, it adds again
        Assert.True(world.Execute(new CheatJackpot(), 0).Accepted);
        var first = before.Keys.First();
        Assert.Equal(before[first] + 2 * Cheats.JackpotAmount * goods.Count(x => x == first), depot!.OutputStock.GetCount(first));
    }

    [Fact]
    public void EyeSeeExploresTheMapForTheSender()
    {
        if (Open() is not { } world) return;
        var map = world.System<MapSystem>();
        int Explored(int p) => Enumerable.Range(0, map.Width * map.Height).Count(i => map.IsExplored(new MapPos(i % map.Width, i / map.Width), p));
        int before = Explored(0), other = Explored(1);
        Assert.True(before < map.Width * map.Height);
        Assert.True(world.Execute(new CheatExplore(), 0).Accepted);
        Assert.True(Explored(0) > before);
        // the other player is player 0's enemy on this map: it explores nothing
        Assert.Equal(other, Explored(1));
    }

    [Fact]
    public void CheatsAreRefusedInANetworkMatch()
    {
        if (Open(network: true) is not { } world) return;
        Assert.Equal("cheat-offline-only", world.Execute(new CheatJackpot(), 0).Reason);
        Assert.Equal("cheat-offline-only", world.Execute(new CheatExplore(), 0).Reason);
    }

    [Fact]
    public void AModsCheatRunsByItsNameAndAModTakesACheatAway()
    {
        if (Open(false, typeof(SimTestTypes.PeaceCheat), typeof(SimTestTypes.NoJackpot)) is not { } world) return;
        var table = world.System<PlayerTable>();
        Assert.True(table.IsEnemy(0, 1));
        Assert.True(world.Execute(new CheatCommand(SimTestTypes.PeaceCheat.Name), 0).Accepted);
        Assert.Equal(PlayerRelation.Allied, table.RelationOf(0, 1));
        Assert.False(table.IsEnemy(0, 1));
        Assert.Equal("test-no-jackpot", world.Execute(new CheatJackpot(), 0).Reason);
        Assert.Equal("test-no-jackpot", world.Execute(new CheatCommand(CheatNames.Jackpot), 0).Reason);
        Assert.Equal("no-cheat", world.Execute(new CheatCommand("test.cheat.none"), 0).Reason);
        // core.game's other cheat is still there, and by its name too
        Assert.True(world.Execute(new CheatCommand(CheatNames.Explore), 0).Accepted);
        Assert.IsType<CoreGameExploreCheat>(Cheats.Of(world, CheatNames.Explore));
    }

    [Fact]
    public void AModsCheatIsRefusedInANetworkMatch()
    {
        if (Open(true, typeof(SimTestTypes.PeaceCheat)) is not { } world) return;
        Assert.Equal("cheat-offline-only", world.Execute(new CheatCommand(SimTestTypes.PeaceCheat.Name), 0).Reason);
    }

    /// <summary>
    /// A session that types the cheats (as commands of the local player, with the speed of <c>WhatTheHell</c>) replays to the
    /// same net tick checksums; the log holds the cheats.
    /// </summary>
    [Fact]
    public void ASessionWithCheatsReplaysToTheSameChecksums()
    {
        if (Open() is not { } world) return;
        var host = MatchKit.Host(world);
        host.Step(2);
        Assert.True(host.Submit(new CheatJackpot()).Queued);
        host.Step(3);
        Assert.True(host.Submit(new CheatExplore()).Queued);
        Assert.True(host.Submit(new SetGameSpeed(20)).Queued);
        host.Step(5);
        var log = host.FinishLog();
        Assert.Contains(log.Commands, c => c.Command is CheatJackpot);
        Assert.Contains(log.Commands, c => c.Command is CheatExplore);
        var stream = new MemoryStream();
        log.Write(stream, world.Catalog.Commands);
        var read = CommandLog.Read(stream.ToArray(), world.Catalog.Commands);
        Assert.Equal(log.Commands, read.Commands);
        var result = Replay.Run(world.Catalog, read, SimKit.Options(), inputs: new WorldInputs(MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord").Map));
        Assert.True(result.Matches, string.Join("; ", result.Mismatches));
        Assert.Equal(log.EndStateHash, result.EndStateHash);
    }
}

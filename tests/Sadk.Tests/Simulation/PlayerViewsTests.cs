using Core.Game;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The views the interface reads of the players' goods, buildings and settings (sim-boundary.md §4, §6.1): each reports what
/// its system holds, for a player outside the table nothing, and reading it changes no state (the world's checksum stays).
/// The cases need the converted installation (MP_2P_steinfjord).
/// </summary>
public sealed class PlayerViewsTests
{
    static World? Open() => MatchKit.Available ? MatchKit.Build(MatchKit.Map("MP_2P_steinfjord")) : null;

    [Fact]
    public void TheStockViewReportsTheStocksOfThePlayer()
    {
        if (Open() is not { } world) return;
        var stock = world.View<IPlayerStockView>();
        Assert.Same(world.System<VillageSystem>(), stock);
        var p = world.System<PlayerTable>()[0];
        var tribe = p.TribeDef!;
        uint before = world.ComputeStateHash();
        foreach (var good in tribe.Goods.Select(r => r.Entry!))
            Assert.Equal(p.Stock.CountOf(good.Id) + p.MobileStock.CountOf(good.Id), stock!.StockAndPending(0, good).Amount);
        var wood = tribe.Goods.Select(r => r.Entry!).First(e => p.Stock.CountOf(e.Id) > 0);
        Assert.True(stock!.StockAndPending(0, wood).Amount > 0);
        Assert.Equal(default, stock.StockAndPending(-1, wood));
        Assert.Equal(default, stock.StockAndPending(PlayerTable.SlotCount, wood));
        Assert.Equal(before, world.ComputeStateHash());
    }

    [Fact]
    public void TheBuildingsViewReportsTheCountsTheMeansAndTheNearestBuilding()
    {
        if (Open() is not { } world) return;
        var host = MatchKit.Host(world);
        host.Step(24);
        var buildings = world.View<IPlayerBuildingsView>()!;
        var p = world.System<PlayerTable>()[0];
        var castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        var castleType = p.TribeDef!.Buildings.Select(r => r.Entry!).First(e => ReferenceEquals(e.Definition, castle.Definition));
        uint before = world.ComputeStateHash();
        Assert.Equal(p.BuildingCounts[castleType.Id], buildings.CountOf(0, castleType));
        Assert.Equal(castle.Id, buildings.NearestOfType(0, castle.Cell, castleType, 0, completedOnly: false));
        Assert.Equal(EntityId.None, buildings.NearestOfType(1, castle.Cell, castleType, 0, completedOnly: false));
        if (castle.Definition.Health > 0) Assert.Equal(castle.HitpointRatio, buildings.AverageHealth(0, castleType));
        Assert.Equal(0f, buildings.AverageHealth(-1, castleType));
        // no productivity entry for a building the statistics never counted
        Assert.Equal(0f, buildings.AverageProductivity(1, castleType));
        Assert.Equal(before, world.ComputeStateHash());
    }

    [Fact]
    public void TheSettingsViewReportsThePrioritiesAndTheDistributionOfThePlayer()
    {
        if (Open() is not { } world) return;
        var settings = world.View<IPlayerSettingsView>()!;
        Assert.Same(world.System<PlayerTable>(), settings);
        var p = world.System<PlayerTable>()[0];
        Assert.NotEmpty(p.Priorities.Entries);
        Assert.Equal(p.Priorities.Entries, settings.PrioritiesOf(0));
        var groups = settings.ArrangementOf(0);
        Assert.Equal(p.Arrangement.Groups.Select(g => g.GroupId), groups.Select(g => g.GroupId));
        for (int i = 0; i < groups.Count; i++)
            Assert.Equal(p.Arrangement.Groups[i].Entries.Select(e => (e.BuildingType, e.Weight)), groups[i].Entries.Select(e => (e.BuildingType, e.Weight)));
        Assert.Empty(settings.PrioritiesOf(-1));
        Assert.Empty(settings.ArrangementOf(PlayerTable.SlotCount));
        // the view follows the commands: a weight sent shows in it
        var first = groups[0];
        Assert.True(world.Execute(new SetDistributionWeight(first.GroupId, 0, 0.5f), 0).Accepted);
        Assert.Equal(0.5f, settings.ArrangementOf(0)[0].Entries[0].Weight);
    }
}

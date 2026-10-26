using Core.Game;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// <c>NVillage::OrderSystem::GetSupplyStatus</c> S 00562820 on MP_2P_steinfjord: without a supplier the fallback is
/// <c>FindNearestReachable_ListDef54_AnyDist</c> S 005586d0, which always searches the depot list (def+0x54), for soldier goods
/// too, through <c>BuildingList_FindNearestReachable</c> S 00557fe0 mode 0: the player's own flag on the position, then a
/// finished depot in that flag's layer-1 net component (S 00557ef0).
/// </summary>
public sealed class SupplyStatusTests(ITestOutputHelper output)
{
    [Fact]
    public void ASoldierGoodFallsBackToTheDepotList()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded) with { GodPlayers = new[] { 0 } });
        world.TakeEvents();
        var net = world.System<StreetNetSystem>();
        var village = world.System<VillageSystem>();
        var castle = village.DepotBuildings.First(b => b.Owner == 0);
        var tribe = world.System<PlayerTable>()[0].Tribe!;
        var soldier = SoldierTable.GetSoldier(village.MilitaryConfig, tribe, 0, 0)!.Entry!;
        var q = world.System<MapSystem>().Query;

        // a finished depot that is no barracks, not connected to the castle
        Building? store = null;
        var types = world.System<PlayerTable>()[0].TribeDef!.Buildings.Select(r => r.Entry!)
            .Where(e => e.Definition is BuildingDef { Depot: true } d && !d.Military.Casern && !ReferenceEquals(d, castle.Definition));
        foreach (var type in types)
        {
            foreach (var cell in Enumerable.Range(6, 6).SelectMany(d => HexGrid.Ring(castle.Cell, d)))
            {
                if (!q.CanPlaceBuildingTypeAt((BuildingDef)type.Definition!, cell, 0)) continue;
                if (!world.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), 0).Accepted) continue;
                store = village.BuildingAt(cell);
                break;
            }
            if (store is not null) break;
        }
        Assert.NotNull(store);
        Assert.True(store!.Finished);
        Assert.DoesNotContain(store, village.CasernBuildings);
        var flag = net.FlagById(store.EntranceFlag)!;
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        Assert.NotEqual(castleFlag.NetContinent(1), flag.NetContinent(1));
        output.WriteLine($"store {store.Definition.Name} at {store.Cell}, flag {flag.Cell}; castle flag {castleFlag.Cell}");

        // no barracks reaches the store's flag, but the store itself is a finished depot in its net: 2 (the barracks list gave 1)
        Assert.Equal(2, village.GetSupplyStatus(0, soldier, flag.Cell));
        // no own flag on the position: 1
        var bare = HexGrid.Ring(flag.Cell, 2).First(c => net.FindFlagAt(0, c) is null);
        Assert.Equal(1, village.GetSupplyStatus(0, soldier, bare));
        // another player's request at the store's flag: S 00557fe0 needs that player's flag there: 1
        Assert.Equal(1, village.GetSupplyStatus(1, soldier, flag.Cell));
    }
}

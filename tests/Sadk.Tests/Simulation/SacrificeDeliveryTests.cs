using Core.Game;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The cost goods of an ordered sacrifice reach its building through the transport (quests-sacrifices-stats.md §3.2.2;
/// streets-transport.md §3.11): a request of a building that is no finished depot is served through the goods distribution
/// when the owner has a group for the good (<c>GoodOrderIndex_SelectOrderForNode</c> S 00652e00 →
/// <c>GoodOrderBucket_SelectByArrangement</c> S 00652b70), which hands a good only to a building whose type is an entry of
/// the group. The groups come from the tribe's building types and the inputs of their product slot 0
/// (<c>GoodArrangement::InitFromTribe</c> S 005c1370): a temple's product is the sacrifice good, whose costs list every
/// sacrifice cost and its group (<c>sf_addCost</c> S 0054f520), so a temple is an entry of every group a sacrifice needs; an
/// olympic flame's product (<c>sacrificeGoodOlympicFlame</c>) lists only its own six goods.
/// </summary>
public sealed class SacrificeDeliveryTests(ITestOutputHelper output)
{
    /// <summary>
    /// A god Egyptian player 0 on MP_2P_steinfjord, the sacrifice building of the type next to the castle with a street to the
    /// castle's flag, the sacrifice researched and ordered (command 0x20024); after <c>ticks</c> ticks the units of each cost
    /// good in the building's input stock, and the distribution groups of those goods with whether the type is an entry.
    /// </summary>
    (Dictionary<string, int> Delivered, Dictionary<string, (int Needed, bool Grouped, bool Entry)> Costs)? Deliver(string buildingKey,
        string sacrificeKey, int ticks)
    {
        if (!MatchKit.Available) return null;
        foreach (var name in MatchKit.FreeGameMaps)
            if (Deliver(name, buildingKey, sacrificeKey, ticks) is { } d) return d;
        Assert.Fail($"no map has room for {buildingKey} next to the castle of slot 0");
        return null;
    }

    (Dictionary<string, int> Delivered, Dictionary<string, (int Needed, bool Grouped, bool Entry)> Costs)? Deliver(string mapName,
        string buildingKey, string sacrificeKey, int ticks)
    {
        var map = MatchKit.Map(mapName);
        int tribeId = MatchKit.Registry.Get(BaseKinds.Tribe, "egyptians").OriginalId!.Value;
        var world = MatchKit.Build(map, MatchKit.Setup(map, (i, s) => i == 0 ? s with { Tribe = tribeId } : s) with { GodPlayers = new[] { 0 } });
        world.TakeEvents();
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        var type = world.Registry!.Get(BaseKinds.Building, buildingKey);
        var def = (BuildingDef)type.Definition;
        var queries = (IStreetNetQueries)net;
        var path = new List<MapPos>();
        MapPos cell = MapPos.None;
        foreach (var c in HexGrid.Spiral(castle.Cell, 14))
        {
            if (HexGrid.Distance(c, castle.Cell) < 4 || !world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(def, c, 0)) continue;
            if (queries.PreviewStreet(0, StreetType.Land, new[] { castleFlag.Cell }, HexGrid.Step(c, 1), path) && path.Count >= 2)
            {
                cell = c;
                break;
            }
        }
        if (cell.IsNone) return null;
        Assert.True(world.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), 0).Accepted);
        var site = village.BuildingAt(cell)!;
        Assert.False(site.UnderConstruction);
        Assert.NotNull(net.BuildStreet(0, new[] { castleFlag.Cell }.Concat(path).ToList(), StreetType.Land));
        var sacrifice = world.Registry.Get(BaseKinds.Sacrifice, sacrificeKey);
        world.System<SacrificeSystem>().PlayerData(0).Research.Researched[sacrifice.OriginalId!.Value] = 0;
        var order = world.Execute(new OrderSacrifice(site.Id.Value, sacrifice.OriginalId!.Value), 0);
        Assert.True(order.Accepted, order.ToString());
        var arrangement = world.System<PlayerTable>()[0].Arrangement;
        var costs = new Dictionary<string, (int, bool, bool)>();
        foreach (var cost in ((SacrificeDef)sacrifice.Definition).Costs)
        {
            var good = (GoodDef)cost.Good!.Entry!.Definition;
            var group = arrangement.FindGroupForGood(good);
            costs[cost.Good.Entry.Key] = (cost.Amount, group is not null, group?.Entries.Any(e => e.BuildingType == type.OriginalId) == true);
        }
        for (int t = 0; t < ticks; t++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
        var delivered = costs.Keys.ToDictionary(k => k, k => site.InputStock.GetCount(world.Registry.Get(BaseKinds.Good, k)));
        output.WriteLine($"{mapName}: {sacrificeKey} at {buildingKey} {site.Cell}, {ticks} ticks: " +
                         string.Join(", ", costs.Select(c => $"{c.Key} {delivered[c.Key]}/{c.Value.Item1}" +
                             (c.Value.Item2 ? c.Value.Item3 ? " (group, entry)" : " (group, not an entry)" : " (no group)"))) +
                         $"; state {site.Sacrifice.State}");
        return (delivered, costs);
    }

    /// <summary>
    /// A temple (<c>sacrificeClay</c>) is an entry of every distribution group a sacrifice needs and receives all its costs; an
    /// olympic flame is an entry only of its own product's groups, so its <c>milk</c> (group <c>milk</c>: bakery, dairy, temple)
    /// never arrives while its ungrouped <c>tool</c> and its <c>goat</c> do. The original's rule (S 00652b70, S 005c1370), kept in
    /// both modes.
    /// </summary>
    [Fact]
    public void ATempleReceivesGroupedGoodsAndAnOlympicFlameDoesNot()
    {
        if (Deliver("sacrificeClay", "sacrifice_nilfloodEgypt", 8000) is not { } temple) return;
        Assert.All(temple.Costs, c => Assert.True(!c.Value.Grouped || c.Value.Entry, $"{c.Key}: the temple is no entry of its group"));
        Assert.All(temple.Costs, c => Assert.Equal(c.Value.Needed, temple.Delivered[c.Key]));
        var flame = Deliver("sacrificeOlympicFlame", "sacrifice_nilfloodEgypt", 8000)!.Value;
        Assert.Equal((12, true, false), flame.Costs["milk"]);
        Assert.Equal(0, flame.Delivered["milk"]);
        Assert.Equal(4, flame.Delivered["tool"]);
        Assert.Equal(6, flame.Delivered["goat"]);
    }
}

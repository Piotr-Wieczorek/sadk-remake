using Core.Game;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Sacrifices;
using Core.Game.Village;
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
    /// castle's flag, the sacrifice researched and ordered (command 0x20024); over <c>ticks</c> ticks the most units of each cost
    /// good the building's input stock held and whether the sacrifice started there, and after them the distribution groups of
    /// those goods with whether the type is an entry.
    /// </summary>
    (Dictionary<string, int> Delivered, Dictionary<string, (int Needed, bool Grouped, bool Entry)> Costs, bool Started)? Deliver(string buildingKey,
        string sacrificeKey, int ticks, SimulationCatalog? catalog = null)
    {
        if (!MatchKit.Available) return null;
        foreach (var name in MatchKit.FreeGameMaps)
            if (Deliver(name, buildingKey, sacrificeKey, ticks, catalog) is { } d) return d;
        Assert.Fail($"no map has room for {buildingKey} next to the castle of slot 0");
        return null;
    }

    (Dictionary<string, int> Delivered, Dictionary<string, (int Needed, bool Grouped, bool Entry)> Costs, bool Started)? Deliver(string mapName,
        string buildingKey, string sacrificeKey, int ticks, SimulationCatalog? catalog)
    {
        var map = MatchKit.Map(mapName);
        int tribeId = MatchKit.Registry.Get(BaseKinds.Tribe, "egyptians").OriginalId!.Value;
        var world = MatchKit.Build(map, MatchKit.Setup(map, (i, s) => i == 0 ? s with { Tribe = tribeId } : s) with { GodPlayers = new[] { 0 } },
            catalog);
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
        // the olympic flame (construction time -1) is no type of the build menu, so core.game's place command refuses it
        // (village.placeBuilding): it is placed as a map script places it
        if (def.Construction.ConstructionTime > 0) Assert.True(world.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), 0).Accepted);
        else village.PlaceBuilding(world.System<PlayerTable>()[0], type, cell);
        var site = village.BuildingAt(cell)!;
        Assert.False(site.UnderConstruction);
        Assert.NotNull(net.BuildStreet(0, new[] { castleFlag.Cell }.Concat(path).ToList(), StreetType.Land));
        var sacrifice = world.Registry.Get(BaseKinds.Sacrifice, sacrificeKey);
        world.System<SacrificeSystem>().PlayerData(0).Research.Researched[sacrifice.OriginalId!.Value] = 0;
        var order = world.Execute(new OrderSacrifice(site.Id.Value, sacrifice.OriginalId!.Value), 0);
        Assert.True(order.Accepted, order.ToString());
        var arrangement = world.System<PlayerTable>()[0].Arrangement;
        var costGoods = ((SacrificeDef)sacrifice.Definition).Costs.Select(c => c.Good!.Entry!).ToList();
        var delivered = costGoods.ToDictionary(g => g.Key, _ => 0);
        bool started = false;
        for (int t = 0; t < ticks; t++)
        {
            world.BeginTick();
            world.UpdateSystems();
            foreach (var e in world.TakeEvents())
                if (e is SacrificeState { State: SacrificeStateKind.Started } st && st.Building == site.Id) started = true;
            // the most of each cost good the stock held: a building that starts its sacrifice by itself (the flame) uses them up
            foreach (var g in costGoods) delivered[g.Key] = Math.Max(delivered[g.Key], site.InputStock.GetCount(g));
        }
        // the groups after the run: core.game's rule adds the building to the groups of the goods it needed
        var costs = new Dictionary<string, (int, bool, bool)>();
        foreach (var cost in ((SacrificeDef)sacrifice.Definition).Costs)
        {
            var good = (GoodDef)cost.Good!.Entry!.Definition;
            var group = arrangement.FindGroupForGood(good);
            costs[cost.Good.Entry.Key] = (cost.Amount, group is not null, group?.Entries.Any(e => e.BuildingType == type.OriginalId) == true);
        }
        output.WriteLine($"{mapName} ({world.Rules.Find("transport.groupMembership")}): {sacrificeKey} at {buildingKey} {site.Cell}, {ticks} ticks: " +
                         string.Join(", ", costs.Select(c => $"{c.Key} {delivered[c.Key]}/{c.Value.Item1}" +
                             (c.Value.Item2 ? c.Value.Item3 ? " (group, entry)" : " (group, not an entry)" : " (no group)"))) +
                         $"; state {site.Sacrifice.State}{(started ? ", started" : "")}");
        return (delivered, costs, started);
    }

    /// <summary>
    /// core.game's <c>transport.groupMembership</c> (<c>CoreGameGroupMembership</c>): a building that needs a grouped good becomes
    /// an entry of its group when its need meets the group's selection, so the olympic flame receives its <c>milk</c> (group
    /// <c>milk</c>: bakery, dairy, temple), every cost arrives and the flame starts the sacrifice; the temple
    /// (<c>sacrificeClay</c>), an entry of every group its sacrifice needs, gets all its costs. In the original the flame is an
    /// entry only of its own product's groups (S 00652b70, S 005c1370), so its <c>milk</c> never arrives.
    /// </summary>
    [Heavy]
    [Fact]
    public void ATempleAndAnOlympicFlameReceiveTheirGroupedGoods()
    {
        if (Deliver("sacrificeClay", "sacrifice_nilfloodEgypt", 8000) is not { } temple) return;
        Assert.All(temple.Costs, c => Assert.True(!c.Value.Grouped || c.Value.Entry, $"{c.Key}: the temple is no entry of its group"));
        Assert.All(temple.Costs, c => Assert.Equal(c.Value.Needed, temple.Delivered[c.Key]));
        var flame = Deliver("sacrificeOlympicFlame", "sacrifice_nilfloodEgypt", 8000)!.Value;
        Assert.Equal((12, true, true), flame.Costs["milk"]);
        Assert.All(flame.Costs, c => Assert.Equal(c.Value.Needed, flame.Delivered[c.Key]));
        Assert.True(flame.Started, "the flame starts the sacrifice once its costs are in");
    }
}

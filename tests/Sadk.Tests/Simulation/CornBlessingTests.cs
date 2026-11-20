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
/// The blessing of the fields (<c>sacrifice_nilflood</c>, <c>sacrifice_nilfloodEgypt</c>: effect 12 <c>CornDoubleProduction</c>;
/// quests-sacrifices-stats.md §3.2.5) on a shipped map with the shipped data: a farm of the tribe next to its castle, a flame
/// running the tribe's blessing from the farm's first reaping on, and per harvest the goods the farmer puts down at the
/// farm's flag (<c>PutDownPackage::Update</c> S 0077a8e0 → <c>GetEntryWithModifiers</c> S 00661c50 → S 00663450).
/// </summary>
public sealed class CornBlessingTests(ITestOutputHelper output)
{
    sealed record Harvests(string Product, List<int> PerHarvest, int ReapingTick);

    /// <summary>
    /// A god player 0 of the tribe on MP_2P_steinfjord with the tribe's farm (working mode 2) next to the castle, connected
    /// by a street; when <c>blessing</c> names a sacrifice, a flame of player 0 runs it from the first reaping on. Per harvest:
    /// the units of the farm's product the farmer holds in his hands until the next reaping (the carried package and the
    /// extra packages made at the flag).
    /// </summary>
    Harvests? Farm(string tribeKey, string? blessing, int harvests, SimulationCatalog? catalog = null, Action<World>? afterFirstHarvest = null)
    {
        if (!MatchKit.Available) return null;
        foreach (var name in MatchKit.FreeGameMaps)
            if (Farm(name, tribeKey, blessing, harvests, catalog, afterFirstHarvest) is { } h) return h;
        Assert.Fail($"no map has room for a {tribeKey} farm next to the castle of slot 0");
        return null;
    }

    Harvests? Farm(string mapName, string tribeKey, string? blessing, int harvests, SimulationCatalog? catalog, Action<World>? afterFirstHarvest)
    {
        var map = MatchKit.Map(mapName);
        int tribeId = MatchKit.Registry.Get(BaseKinds.Tribe, tribeKey).OriginalId!.Value;
        var setup = MatchKit.Setup(map, (i, s) => i == 0 ? s with { Tribe = tribeId } : s) with { GodPlayers = new[] { 0 } };
        var world = MatchKit.Build(map, setup, catalog);
        world.TakeEvents();
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        var type = tribe.Buildings.Select(r => r.Entry!).First(e => e.Definition is BuildingDef d && d.Production.WorkingMode == BuildingWorkingMode.Farming);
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
        var farm = village.BuildingAt(cell)!;
        Assert.NotNull(net.BuildStreet(0, new[] { castleFlag.Cell }.Concat(path).ToList(), StreetType.Land));
        var product = def.Production.Product.Good!.Entry!;
        EntityId worker = EntityId.None;
        var perHarvest = new List<int>();
        int reaping = -1;
        bool started = blessing is null;
        for (int t = 0; t < 40000 && perHarvest.Count <= harvests; t++)
        {
            world.BeginTick();
            world.UpdateSystems();
            foreach (var e in world.TakeEvents())
                switch (e)
                {
                    case EntityAdded { Kind.Name: "settler" } a when worker == EntityId.None && a.Owner == 0
                        && ReferenceEquals(a.Type, def.Production.Worker?.Entry):
                        worker = a.Id;
                        break;
                    case ActionTimerStarted { Kind: 4 } k when k.Entity == worker:
                        if (reaping < 0) reaping = world.Tick;
                        perHarvest.Add(0);
                        if (perHarvest.Count == 2) afterFirstHarvest?.Invoke(world);
                        break;
                    case CarriedPackageChanged p when p.Settler == worker && ReferenceEquals(p.Good, product) && perHarvest.Count > 0:
                        perHarvest[^1]++;
                        break;
                }
            if (!started && reaping >= 0)
            {
                StartBlessing(world, blessing!);
                started = true;
            }
        }
        var units = perHarvest.Take(harvests).ToList();
        output.WriteLine($"{mapName}: {tribeKey} {type.Key} at {farm.Cell}, product {product.Key} {def.Production.Product.Amount}, " +
                         $"blessing {blessing ?? "none"}, rules {world.Rules.Find("production.productAmount")}: first reaping at {reaping}, units per harvest {string.Join(", ", units)}; " +
                         $"flag 12 = {world.System<SacrificeSystem>().CornDoublingFlag(0)}, output stock {farm.OutputStock.TotalUnits}");
        return new Harvests(product.Key, units, reaping);
    }

    /// <summary>
    /// A flame of player 0 that runs the sacrifice from the next tick: researched, ordered (command 0x20024) and its cost
    /// goods put into the input stock as the carriers would.
    /// </summary>
    static void StartBlessing(World world, string key)
    {
        var village = world.System<VillageSystem>();
        var sacrifices = world.System<SacrificeSystem>();
        var flameType = world.Registry!.Get(BaseKinds.Building, "sacrificeOlympicFlame");
        var castle = village.Buildings.First(b => b.Owner == 0);
        var map = world.System<MapSystem>();
        // the flame stands finished at once (construction time −1); NVillage::System::PlaceBuilding tests nothing itself, so
        // any free cell of the territory away from the castle and the farm will do when no cell passes the placement test
        bool Free(MapPos c) => HexGrid.Distance(c, castle.Cell) >= 4 && map.InMap(c) && map.TerritoryAt(c) == 0
            && HexGrid.Spiral(c, 2).All(n => map.InMap(n) && map.TerritoryAt(n) == 0
                && !map.HasBits(n, GridBits.Blocked | GridBits.Building | GridBits.Water)
                && !map.ObjectAt(n, CellLayer.Flag).IsValid && !map.ObjectAt(n, CellLayer.Street).IsValid)
            && !map.ObjectAt(HexGrid.Step(c, 1), CellLayer.Flag).IsValid;
        var spiral = HexGrid.Spiral(castle.Cell, 16).ToList();
        var cell = spiral.FirstOrDefault(c => map.Query.CanPlaceBuildingTypeAt((BuildingDef)flameType.Definition, c, 0), MapPos.None);
        if (cell.IsNone) cell = spiral.First(Free);
        var flame = village.PlaceBuilding(world.System<PlayerTable>()[0], flameType, cell);
        var def = world.Registry.Get(BaseKinds.Sacrifice, key);
        sacrifices.PlayerData(0).Research.Researched[def.OriginalId!.Value] = 0;
        Assert.True(world.Execute(new OrderSacrifice(flame.Id.Value, def.OriginalId!.Value), 0).Accepted);
        flame.Requests.ClearAll();
        foreach (var cost in ((SacrificeDef)def.Definition).Costs) flame.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
    }

    /// <summary>
    /// core.game's rule <c>production.productAmount</c> as the original: a harvest of the Bavarians' farm (<c>corn</c> 2) puts down 2
    /// units, 4 under <c>sacrifice_nilflood</c>; the Egyptians' farm (<c>egyptCorn</c> 1) puts down 1 with or without
    /// <c>sacrifice_nilfloodEgypt</c>, since the original doubles only the literal <c>corn</c> (S 00661c50).
    /// </summary>
    [Heavy]
    [Fact]
    public void TheOriginalRuleDoublesOnlyCorn()
    {
        if (Farm("bavarians", null, 3) is not { } bavarians) return;
        Assert.Equal(new[] { 2, 2, 2 }, bavarians.PerHarvest);
        Assert.Equal(new[] { 4, 4, 4 }, Farm("bavarians", "sacrifice_nilflood", 3)!.PerHarvest);
        Assert.Equal(new[] { 1, 1, 1 }, Farm("egyptians", null, 3)!.PerHarvest);
        Assert.Equal(new[] { 1, 1, 1 }, Farm("egyptians", "sacrifice_nilfloodEgypt", 3)!.PerHarvest);
    }

    /// <summary>
    /// The refined mod (<c>{core.game, refined}</c>, its rule <c>Refined.FieldBlessingOfEveryFarm</c>): the blessing doubles every
    /// farm's product, so the Bavarians' still doubles <c>corn</c> and the Egyptians' now doubles <c>egyptCorn</c>; without a
    /// blessing nothing changes. With its setting <c>refined.fieldBlessing</c> off the rule is the original's again.
    /// </summary>
    [Heavy]
    [Fact]
    public void TheRefinedModDoublesEachTribesGrain()
    {
        var refined = MatchKit.Available ? MatchKit.RefinedCatalog() : null;
        if (Farm("bavarians", "sacrifice_nilflood", 3, refined) is not { } bavarians) return;
        Assert.Equal(new[] { 4, 4, 4 }, bavarians.PerHarvest);
        Assert.Equal(new[] { 1, 1, 1 }, Farm("egyptians", null, 3, refined)!.PerHarvest);
        Assert.Equal(new[] { 2, 2, 2 }, Farm("egyptians", "sacrifice_nilfloodEgypt", 3, refined)!.PerHarvest);
        var off = MatchKit.RefinedCatalog(("fieldBlessing", "false"));
        Assert.Equal(new[] { 1, 1, 1 }, Farm("egyptians", "sacrifice_nilfloodEgypt", 3, off)!.PerHarvest);
        Assert.Equal(new[] { 4, 4, 4 }, Farm("bavarians", "sacrifice_nilflood", 3, off)!.PerHarvest);
    }

    [Fact]
    public void TheFieldBlessingOfTheEgyptiansDoublesFromTheTickOfItsSwitch()
    {
        // refined's fix switched off for the match, on by the match setting's command as the second harvest begins: the blessed
        // Egyptian farm reaps the original's single unit until then, twice that from the next harvest on
        var off = MatchKit.Available ? MatchKit.RefinedCatalog(("fieldBlessing", "false")) : null;
        int? switchedAt = null;
        if (Farm("egyptians", "sacrifice_nilfloodEgypt", 3, off, world =>
            {
                Assert.True(world.Execute(new SetMatchSetting("refined.fieldBlessing", "true"), 0).Accepted);
                switchedAt = world.Tick;
            }) is not { } h) return;
        Assert.NotNull(switchedAt);
        Assert.Equal(new[] { 1, 2, 2 }, h.PerHarvest);
    }
}

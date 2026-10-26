using Core.Game;
using Core.Game.Rendering.Hud;
using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A good and a building a mod defines without an original id (mods.md §6.4) in a match: the ids the registry freeze gives
/// them key the stock, the statistics and the placement command as the original's ids do.
/// </summary>
public sealed class ModContentMatchTests
{
    const string Malt = "testmod.malt", Maltery = "testmod.maltery";

    // the mod's data stage: a good and a small building, both in the first tribe's lists
    static void Define(Sadk.Engine.Registry.Registry r)
    {
        var tribe = r.Entries(BaseKinds.Tribe)[0];
        var tribeDef = (TribeDef)tribe.Definition;
        var good = new GoodDef { Name = "Malt" };
        good.TransportPriority[Ref<TribeDef>.To(tribe)] = 1;
        r.Define(BaseKinds.Good, Malt, good, "testmod");
        var building = new BuildingDef { Name = "Maltery", Size = 7 };
        building.Construction.ConstructionTime = 500;
        r.Define(BaseKinds.Building, Maltery, building, "testmod");
        tribeDef.Goods.Add(Malt);
        tribeDef.Buildings.Add(Maltery);
    }

    [Fact]
    public void AModsGoodAndBuildingWorkInAMatch()
    {
        if (MatchKit.RegistryWith(Define) is not { } registry) return;
        var malt = registry.Get(BaseKinds.Good, Malt);
        var maltery = registry.Get(BaseKinds.Building, Maltery);
        Assert.Null(malt.OriginalId);
        Assert.Equal(Sadk.Engine.Registry.Registry.IdFromKey(Malt), malt.Id);
        Assert.Equal(Sadk.Engine.Registry.Registry.IdFromKey(Maltery), maltery.Id);

        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_steinfjord");
        var setup = MatchKit.Setup(map, (_, s) => s with { Tribe = registry.Entries(BaseKinds.Tribe)[0].Id });
        var world = new World(MatchKit.Catalog(), setup, new WorldInputs(registry, map.Map));
        var player = world.System<PlayerTable>()[0];

        // the stock and the statistics count the good by its id
        player.Stock.Add(malt.Id, 5);
        Assert.Equal(5, player.Stock.CountOf(malt.Id));
        Assert.Equal(5, StatisticsRules.GoodRow(world.View<IPlayerStockView>()!, 0, malt).Count);

        // the placement command carries the building's id
        var village = world.System<VillageSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var def = (BuildingDef)maltery.Definition;
        var cell = HexGrid.Spiral(castle.Cell, 8).First(c => HexGrid.Distance(c, castle.Cell) >= 4
            && world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(def, c, 0));
        Assert.True(world.Execute(new PlaceBuilding(maltery.Id, cell.X, cell.Y), 0).Accepted);
        var site = village.BuildingAt(cell)!;
        Assert.Same(maltery, site.Type);
        Assert.Equal(maltery.Id, site.TypeId);

        // the statistics' building row counts the site (PlayerUpdate phase 1 recounts every type by its id)
        var host = MatchKit.Host(world);
        host.Step(24);
        Assert.Contains(maltery, StatisticsRules.BuildingTypes((TribeDef)registry.Entries(BaseKinds.Tribe)[0].Definition));
        Assert.Equal((0, 1), (StatisticsRules.BuildingRow(world.View<IPlayerBuildingsView>()!, 0, maltery).Finished, StatisticsRules.BuildingRow(world.View<IPlayerBuildingsView>()!, 0, maltery).Unfinished));

        // a save writes the site's type by its id, as the original's entries, and a load finds it again
        var loaded = World.Load(MatchKit.Catalog(), registry, SaveGame.Parse(host.Save(), registry));
        Assert.Same(maltery, loaded.System<VillageSystem>().BuildingAt(cell)!.Type);
    }
}

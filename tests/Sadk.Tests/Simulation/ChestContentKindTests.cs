using Core.Game.Chests;
using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The chest contents as a kind (<see cref="IChestContent"/>, docs/remake/mods.md §14.6): the base game's two are the
/// original's content kinds 0 (the referee's) and 1 (goods, the record's good and count); a mod's content pays itself when its
/// chest opens, and its chest is saved with the chest number and loaded back; a kind no content has is refused.
/// </summary>
public sealed class ChestContentKindTests
{
    [Fact]
    public void TheBaseContentsAreTheOriginalsTwoKinds()
    {
        var world = new World(SimKit.Catalog(SimKit.CoreGame), new MatchSetup { Players = new[] { 0, 1 } });
        var chests = world.System<ChestSystem>();
        Assert.Equal(new[] { 0, 1 }, chests.Contents.Select(c => c.Id));
        Assert.Equal(new[] { false, true }, chests.Contents.Select(c => c.HoldsGoods));
        Assert.IsType<CoreGameGoodsContent>(chests.ContentOf(Chest.GoodsContent));
        Assert.IsType<CoreGameRefereeContent>(chests.ContentOf(Chest.RefereeContent));
        Assert.Null(chests.ContentOf(3));
        Assert.Equal(1, chests.ContentId(ChestContentNames.Goods));
    }

    [Fact]
    public void AModsContentPaysItselfAndItsChestSurvivesASave()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var catalog = MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.TreasureContent)));
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map), catalog);
        var chests = world.System<ChestSystem>();
        Assert.Equal(new[] { 0, 1, 3 }, chests.Contents.Select(c => c.Id));
        Assert.Throws<ArgumentException>(() => chests.AddChest(4, new MapPos(10, 10)));
        Assert.Throws<ArgumentException>(() => chests.AddChest("test.none", new MapPos(10, 10)));
        var (player, cell) = CellInTerritory(world);
        var chest = chests.AddChest(SimTestTypes.TreasureContent.Name, cell);
        Assert.Equal(3, chest.ContentKind);

        var host = MatchKit.Host(world);
        host.Step(10);
        var save = host.Save();
        var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(save, MatchKit.Registry));
        var loadedHost = MatchKit.Host(loaded);
        Assert.Equal(save, loadedHost.Save());
        Assert.Equal(3, loaded.System<ChestSystem>().Chests.Single(c => c.Id == chest.Id).ContentKind);

        int steps = chests.OwningTime;
        host.Step(steps);
        loadedHost.Step(steps);
        var opened = Assert.Single(SimTestTypes.TreasureContent.Of(world));
        Assert.Equal((chest.Id, player), (opened.Chest, opened.Owner));
        Assert.Equal(opened, Assert.Single(SimTestTypes.TreasureContent.Of(loaded)));
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());

        // a save that names a content the match has not is refused
        var plain = MatchKit.Catalog();
        Assert.ThrowsAny<Exception>(() => World.Load(plain, MatchKit.Registry, SaveGame.Parse(save, MatchKit.Registry)));
    }

    static (int Player, MapPos Cell) CellInTerritory(World world)
    {
        var village = world.System<VillageSystem>();
        var map = world.System<MapSystem>();
        var hq = village.DepotBuildings.First(b => VillageSystem.IsHeadquartersType(b.Definition));
        for (int r = 3; r < 10; r++)
            foreach (var c in HexGrid.Spiral(hq.Cell, r))
            {
                if (!map.InMap(c) || HexGrid.Distance(c, hq.Cell) != r || map.TerritoryAt(c) != hq.Owner) continue;
                if (map.HasBits(c, GridBits.LogicObject) || map.ObjectAt(c, CellLayer.Building).IsValid || map.ObjectAt(c, CellLayer.Flag).IsValid)
                    continue;
                return (hq.Owner, c);
            }
        throw new InvalidOperationException("no free cell in the headquarters' territory");
    }
}

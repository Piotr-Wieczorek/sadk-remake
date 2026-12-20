using Core.Game.Entities;
using Core.Game.Map;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The world's rules of api-31 (docs/remake/mod-api.md): <c>map.cellOwner</c> (mod-surface.md E8) asked for every cell a
/// territory recomputation touches, <c>map.resourceConsume</c> (E7) asked when a unit of ground resources is taken.
/// </summary>
public class WorldRuleTests
{
    static World Build(Type? layer) =>
        PlacementTests.Build(catalog: layer is null ? null : MatchKit.Catalog(SimulationSource.Of("test", layer)));

    static int[] Territory(World world)
    {
        var map = world.System<MapSystem>();
        var owners = new int[map.Width * map.Height];
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++) owners[y * map.Width + x] = map.TerritoryAt(new MapPos(x, y));
        return owners;
    }

    [Fact]
    public void AForwardingCellOwnerGivesTheOriginalsTerritory()
    {
        var plain = Build(null);
        var forwarded = Build(typeof(SimTestTypes.ForwardingCellOwner));
        Assert.Equal(Territory(plain), Territory(forwarded));
        plain.System<MapSystem>().RecalcTerritoryAll(MapPos.None, false);
        forwarded.System<MapSystem>().RecalcTerritoryAll(MapPos.None, false);
        Assert.Equal(Territory(plain), Territory(forwarded));
    }

    [Fact]
    public void ACellOwnerLayerDecidesEveryRecomputedCell()
    {
        var plain = Territory(Build(null));
        SimTestTypes.TightTerritory.Asked = 0;
        var world = Build(typeof(SimTestTypes.TightTerritory));
        Assert.True(SimTestTypes.TightTerritory.Asked > 0);
        var tight = Territory(world);
        int owned = 0;
        for (int i = 0; i < tight.Length; i++)
        {
            if (tight[i] == -1) continue;
            owned++;
            Assert.Equal(plain[i], tight[i]);                       // the original's first rule: the nearest source's player
        }
        Assert.InRange(owned, 1, plain.Count(o => o != -1) - 1);
        var map = world.System<MapSystem>();
        int asked = SimTestTypes.TightTerritory.Asked;
        map.RecalcTerritoryAll(MapPos.None, false);
        Assert.Equal(map.Width * map.Height, SimTestTypes.TightTerritory.Asked - asked);
        Assert.Equal(tight, Territory(world));
    }

    static (MapSystem Map, MapPos Cell) Ground(Type? layer, int amount)
    {
        var map = Build(layer).System<MapSystem>();
        var cell = new MapPos(map.Width / 2, map.Height / 2);
        map.SetResource(cell, new CellResource(amount, 5));
        return (map, cell);
    }

    [Fact]
    public void AResourceConsumeLayerDecidesWhatACellKeeps()
    {
        var (plain, a) = Ground(null, 2);
        plain.ConsumeResourceAt(a, 5);
        Assert.Equal(new CellResource(1, 5), plain.ResourceAt(a));
        Assert.True(plain.ConsumeAnyResourceAt(a) == false && plain.ResourceAt(a) == new CellResource(0, -1));
        var (unlimited, u) = Ground(null, GroundResources.Unlimited);
        unlimited.ConsumeResourceAt(u, 5);
        Assert.Equal(new CellResource(GroundResources.Unlimited, 5), unlimited.ResourceAt(u));

        var (endless, e) = Ground(typeof(SimTestTypes.EndlessGround), 2);
        for (int i = 0; i < 10; i++) Assert.True(endless.ConsumeAnyResourceAt(e));
        Assert.Equal(new CellResource(2, 5), endless.ResourceAt(e));

        var (forwarded, f) = Ground(typeof(SimTestTypes.ForwardingResourceConsume), 2);
        forwarded.ConsumeResourceAt(f, 5);
        Assert.Equal(new CellResource(1, 5), forwarded.ResourceAt(f));

        var (overfull, o) = Ground(typeof(SimTestTypes.OverfullGround), 2);
        Assert.Throws<InvalidOperationException>(() => overfull.ConsumeResourceAt(o, 5));
    }
}

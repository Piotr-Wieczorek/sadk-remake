using Core.Game;
using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// <c>map.siteTest</c> (<see cref="ISiteTestRule"/>, docs/remake/mod-api.md api-31): a layer waives a failed sub-test of a
/// building site; the placement test and the construction flags agree with it; a forwarding layer gives the original's answers.
/// </summary>
public class SiteTestTests
{
    static World Build(Type? layer) =>
        PlacementTests.Build(catalog: layer is null ? null : MatchKit.Catalog(SimulationSource.Of("test", layer)));

    static IEnumerable<MapPos> Around(World world, int radius)
    {
        var hq = world.System<VillageSystem>().TerritoryBuildings.First(b => b.Owner == 0);
        var map = world.System<MapSystem>();
        var cells = new List<MapPos>();
        foreach (var c in HexGrid.SpiralWalk(hq.Cell, radius))
            if (map.InMap(c)) cells.Add(c);
        return cells;
    }

    // the size masks of the tribe's building types, each once
    static IReadOnlyList<int> Sizes(World world) =>
        world.Registry!.EntriesById(BaseKinds.Building).Select(e => ((BuildingDef)e.Definition!).Size).Distinct().Order().ToList();

    [Fact]
    public void AForwardingLayerGivesTheOriginalsAnswers()
    {
        var plain = Build(null);
        var forwarded = Build(typeof(SimTestTypes.ForwardingSiteTest));
        var (a, b) = (plain.System<MapSystem>().Query, forwarded.System<MapSystem>().Query);
        foreach (var cell in Around(plain, 12))
        {
            foreach (int size in Sizes(plain)) Assert.Equal(a.CanPlaceBuildingAt(size, cell, 0), b.CanPlaceBuildingAt(size, cell, 0));
            Assert.Equal(a.ComputeCellFlags(cell, 0), b.ComputeCellFlags(cell, 0));
        }
    }

    [Fact]
    public void ALayerWaivesTheMilitarySpacingAndTheFlagsAgree()
    {
        var plain = Build(null);
        var close = Build(typeof(SimTestTypes.CloseTowersSiteTest));
        var (a, b) = (plain.System<MapSystem>().Query, close.System<MapSystem>().Query);
        var military = Sizes(plain).Where(s => ((uint)s & PlacementClassSet.MilitaryBit) != 0).ToList();
        Assert.NotEmpty(military);
        int widened = 0;
        foreach (var cell in Around(plain, 8))
        {
            foreach (int size in Sizes(plain))
            {
                bool before = a.CanPlaceBuildingAt(size, cell, 0), after = b.CanPlaceBuildingAt(size, cell, 0);
                if (before) Assert.True(after);                             // a waiver only widens
                if (!before && after)
                {
                    Assert.Contains(size, military);
                    Assert.False(a.HasNoTerritoryBuildingWithinRadius4(cell));
                    widened++;
                }
            }
            // the flags' military mark follows: a cell whose small plot fits carries it
            uint flags = b.ComputeCellFlags(cell, 0);
            if ((flags & 1) != 0) Assert.NotEqual(0u, flags & PlacementClassSet.MilitaryBit);
            Assert.Equal(a.ComputeCellFlags(cell, 0) & ~PlacementClassSet.MilitaryBit, flags & ~PlacementClassSet.MilitaryBit);
        }
        Assert.True(widened > 0);
    }
}

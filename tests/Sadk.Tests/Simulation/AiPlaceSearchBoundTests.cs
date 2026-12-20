using Core.Game.AI;
using Core.Game.AI.Construction;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The construction place search's bounded A* (<see cref="SearchConstructionPlace.SearchLimit"/>) decides as the search to the
/// end, the original's: on shipped maps, from the headquarters' entrances and from random land cells to the land around them,
/// for several maximum distances and both step costs (the free walk's, the water streets' analyzer's), a bounded search that
/// finds a path finds the same step count, and one that gives up leaves a search to the end without a path or with
/// <c>2D</c> steps or more, which <c>EvaluateCell</c> (S 005a9080) refuses.
/// </summary>
public sealed class AiPlaceSearchBoundTests(ITestOutputHelper output)
{
    [Theory]
    [Trait("Category", "Heavy")]
    [InlineData("MP_2P_steinfjord")]
    [InlineData("MP_6P_ship_ahoi")]
    public void TheBoundedSearchDecidesAsTheSearchToTheEnd(string mapName)
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map(mapName));
        var map = world.System<MapSystem>();
        var grid = map.Grid;
        var ai = world.System<ComputerPlayerSystem>().AiPlayers.First(p => p.Active);
        var costs = new (string Name, IAStarStepCost Cost, int Min, int Max)[]
        {
            ("walk", new FreeWalkStepCost(grid, grid), FreeWalkStepCost.MinStepCost, FreeWalkStepCost.MaxStepCost),
            ("water streets", ConstructionStepCost.For(ai), ConstructionStepCost.MinStepCost, ConstructionStepCost.MaxStepCost),
        };
        int[] distances = [3, 8, 12];

        var origins = world.System<VillageSystem>().Buildings
            .Where(b => VillageSystem.IsHeadquartersType(b.Definition) && map.InMap(b.Entrance)).Select(b => b.Entrance).ToList();
        var rnd = new SimRandom(0x5EA7C4);
        while (origins.Count < 12)
        {
            var c = new MapPos((int)(rnd.Next() % (uint)map.Width), (int)(rnd.Next() % (uint)map.Height));
            if (grid.IsWalkable(MapGrid.Of(c))) origins.Add(c);
        }

        var full = new AStar(grid);
        var bounded = new AStar(grid);
        int pairs = 0, foundBeyond = 0, noPath = 0;
        long fullExpanded = 0, boundedExpanded = 0;
        foreach (var (name, cost, min, max) in costs)
            foreach (var from in origins)
                for (int r = 2; r <= 2 * distances[^1] + 4; r++)
                {
                    int i = 0;
                    foreach (var to in HexGrid.Ring(from, r))
                    {
                        if (i++ % 5 != 0 || !map.InMap(to) || !grid.IsWalkable(MapGrid.Of(to))) continue;
                        var (f, t) = (MapGrid.Of(from), MapGrid.Of(to));
                        int whole = full.FindPath(f, t, cost, 0) == AStarState.Found
                            ? SearchConstructionPlace.PathStepCount(full, grid) : 1000000;
                        fullExpanded += full.Expanded;
                        if (whole == 1000000) noPath++;
                        foreach (int d in distances)
                        {
                            pairs++;
                            int limit = SearchConstructionPlace.SearchLimit(d, min, max);
                            int part = bounded.FindPath(f, t, cost, 0, limit) == AStarState.Found
                                ? SearchConstructionPlace.PathStepCount(bounded, grid) : 1000000;
                            boundedExpanded += bounded.Expanded;
                            if (part != 1000000) Assert.Equal(whole, part);
                            else
                            {
                                Assert.True(whole >= 2 * d, $"{mapName}, {name}: {from} to {to}, D {d}: gave up, the search to the end has {whole} steps");
                                if (whole != 1000000) foundBeyond++;
                            }
                        }
                    }
                }
        output.WriteLine($"{mapName}: {pairs} pairs × distances; {noPath} searches to the end without a path, {foundBeyond} bounded searches gave up on a path of 2D steps or more; " +
                         $"expanded {fullExpanded} nodes to the end, {boundedExpanded} bounded (all distances)");
        Assert.True(foundBeyond > 0, "no bounded search gave up on a path that exists: the case is not exercised");
    }

    [Fact]
    public void TheLimitFollowsTheDistanceAndTheStepCosts()
    {
        // B = cMax × (2D − 1) + 2 − cMin
        Assert.Equal(9 * 15 + 2 - 3, SearchConstructionPlace.SearchLimit(8, FreeWalkStepCost.MinStepCost, FreeWalkStepCost.MaxStepCost));
        Assert.Equal(9 * 15 + 2 - 1, SearchConstructionPlace.SearchLimit(8, ConstructionStepCost.MinStepCost, ConstructionStepCost.MaxStepCost));
        Assert.Equal(0, SearchConstructionPlace.SearchLimit(0, 3, 9));
        Assert.Equal(int.MaxValue, SearchConstructionPlace.SearchLimit(int.MaxValue, 3, 9));
    }

    /// <summary>
    /// The bound follows the world's walking table (<c>terrain.walk</c>): the original's gives the numbers of the original's step
    /// costs (the free walk 3 to 9, the water streets' analyzer 1 to 9); a dearer table bounds the search farther out, so a
    /// mod's dearer walking does not cut the place search short; a table with a free step leaves it unbounded.
    /// </summary>
    [Fact]
    public void TheLimitTakesTheWorldsWalkingTable()
    {
        var original = TerrainWalk.Original;
        Assert.Equal(SearchConstructionPlace.SearchLimit(8, FreeWalkStepCost.MinStepCost, FreeWalkStepCost.MaxStepCost),
            SearchConstructionPlace.SearchLimit(original, false, 8));
        Assert.Equal(SearchConstructionPlace.SearchLimit(8, ConstructionStepCost.MinStepCost, ConstructionStepCost.MaxStepCost),
            SearchConstructionPlace.SearchLimit(original, true, 8));
        var dearer = new TerrainWalk(SlopeRules.SpeedFactor, (c, deposit) => 2 * (SlopeRules.FreeWalkCost(c) + (deposit ? 2 : 0)));
        Assert.Equal(SearchConstructionPlace.SearchLimit(8, 6, 18), SearchConstructionPlace.SearchLimit(dearer, false, 8));
        Assert.Equal(SearchConstructionPlace.SearchLimit(8, 1, 18), SearchConstructionPlace.SearchLimit(dearer, true, 8));
        var free = new TerrainWalk(SlopeRules.SpeedFactor, (c, deposit) => c == 0 && !deposit ? 0 : 3);
        Assert.Equal(int.MaxValue, SearchConstructionPlace.SearchLimit(free, false, 8));
        Assert.Equal(int.MaxValue, SearchConstructionPlace.SearchLimit(free, true, 8));
    }
}

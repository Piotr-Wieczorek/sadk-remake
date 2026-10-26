using Core.Game.AI;
using Core.Game.AI.Streets;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The computer players' streets (ai-player.md §3.7): the accept tests of the street plans, the step cost of the shared
/// <see cref="StreetPathAnalyzer"/> on MP_2P_steinfjord, a randomised plan, and a match with the map's own setup (slot 1 is a
/// computer) in which the computer's first construction sites get streets to its castle and are finished; plus determinism.
/// </summary>
public sealed class AiStreetsTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(6, 3, true)]
    [InlineData(7, 3, false)]
    [InlineData(0, 0, true)]
    [InlineData(1, 0, false)]
    public void APlannedPathMayTakeTwiceTheHexDistanceInSteps(int steps, int distance, bool accepted) =>
        Assert.Equal(accepted, AiStreetPlan.AcceptSteps(steps, distance));

    [Theory]
    [InlineData(7, 3, true)]
    [InlineData(8, 3, false)]
    [InlineData(1, 0, true)]
    [InlineData(0, 5, false)]
    public void ABuiltPathMayHaveTwiceTheHexDistancePlusOneCellsAndAnEmptyOneNever(int cells, int distance, bool accepted) =>
        Assert.Equal(accepted, AiStreetPlan.AcceptCells(cells, distance));

    static (World World, ComputerPlayerSystem Ai, Flag Castle) Steinfjord()
    {
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var ai = world.System<ComputerPlayerSystem>();
        var castle = world.System<StreetNetSystem>().FlagsOf(1)[0];
        return (world, ai, castle);
    }

    [Fact]
    public void TheStepCostIsTheWalkersCostBothWaysOnAFreeOwnedCell()
    {
        if (!MatchKit.Available) return;
        var (world, ai, castle) = Steinfjord();
        var map = world.System<MapSystem>();
        var analyzer = ai.StreetPathAnalyzer;
        analyzer.Flag = castle;
        var walk = new FreeWalkStepCost(map.Grid, map.Grid);
        var to = castle.Cell;
        int tested = 0;
        foreach (var a in Ring(castle.Cell, 3))
            for (int dir = 0; dir < 6; dir++)
            {
                var b = HexGrid.Step(a, dir);
                if (!map.InMap(a) || !map.InMap(b)) continue;
                var query = new AStarQuery(MapGrid.Of(HexGrid.Step(to, 3)), MapGrid.Of(to));
                int cost = analyzer.GetStepCost(query, MapGrid.Of(a), MapGrid.Of(b), 0);
                bool free = map.Query.IsOwnedCellFree(b, 1, false) && !map.HasBits(b, GridBits.Street) && !map.ObjectAt(b, CellLayer.Flag).IsValid;
                if (!free)
                {
                    if (b != MapGrid.Of(query.From)) Assert.Equal(-1, cost);
                    continue;
                }
                int ab = walk.GetStepCost(query, MapGrid.Of(a), MapGrid.Of(b), 0);
                int expected = ab == -1 ? -1 : ab + walk.GetStepCost(query, MapGrid.Of(b), MapGrid.Of(a), 0);
                Assert.Equal(expected, cost);
                tested++;
            }
        Assert.True(tested > 6, $"only {tested} free owned steps around the castle");
    }

    [Fact]
    public void TheStepCostRejectsFarCellsExcludedCellsAndFlagsExceptAtTheStart()
    {
        if (!MatchKit.Available) return;
        var (world, ai, castle) = Steinfjord();
        var map = world.System<MapSystem>();
        var analyzer = ai.StreetPathAnalyzer;
        analyzer.Flag = castle;
        var to = castle.Cell;
        // a free owned cell two steps from the flag, entered from its neighbour towards the flag
        bool Free(MapPos c) => map.InMap(c) && map.Query.IsOwnedCellFree(c, 1, false) && map.Grid.IsWalkable(MapGrid.Of(c))
                               && !map.HasBits(c, GridBits.Street) && !map.ObjectAt(c, CellLayer.Flag).IsValid;
        var b = Ring(to, 2).First(c => Free(c) && Enumerable.Range(0, 6).Any(d => Free(HexGrid.Step(c, d))));
        var a = Enumerable.Range(0, 6).Select(d => HexGrid.Step(b, d)).First(Free);
        var near = new AStarQuery(MapGrid.Of(HexGrid.Step(to, 0)), MapGrid.Of(to));
        Assert.True(analyzer.GetStepCost(near, MapGrid.Of(a), MapGrid.Of(b), 0) > 0);
        // with ends one cell apart, a cell two away from To is beyond 4 x 1 only past distance 4
        var farCell = Ring(to, 5).First(map.InMap);
        Assert.Equal(-1, analyzer.GetStepCost(near, MapGrid.Of(HexGrid.Step(farCell, 0)), MapGrid.Of(farCell), 0));
        analyzer.SetExcludedCells(new[] { b });
        Assert.Equal(-1, analyzer.GetStepCost(near, MapGrid.Of(a), MapGrid.Of(b), 0));
        var startAtB = new AStarQuery(MapGrid.Of(b), MapGrid.Of(to));
        Assert.True(analyzer.GetStepCost(startAtB, MapGrid.Of(a), MapGrid.Of(b), 0) > 0);
        analyzer.ClearExcludedCells();
        // the castle's flag cell: a layer-0 object, entered only as the start cell
        var beside = Enumerable.Range(0, 6).Select(d => HexGrid.Step(to, d)).First(map.InMap);
        Assert.Equal(-1, analyzer.GetStepCost(new AStarQuery(MapGrid.Of(HexGrid.Step(to, 3)), MapGrid.Of(HexGrid.Step(to, 0))),
            MapGrid.Of(beside), MapGrid.Of(to), 0));
        analyzer.Flag = null;
    }

    [Fact]
    public void APlanDrawsRandomNumbersAndStaysWithinTwiceTheDistance()
    {
        if (!MatchKit.Available) return;
        var (world, ai, castle) = Steinfjord();
        var map = world.System<MapSystem>();
        var target = Ring(castle.Cell, 4).First(c => map.InMap(c) && map.Query.CanPlaceFlagAt(c, 1, false));
        // a flag there makes the target a valid search end (CanSearch S 005895f0)
        var net = world.System<StreetNetSystem>();
        net.LogicPlaceFlag(1, target);
        var plan = new AiStreetPlan(ai);
        plan.Begin(net.FindFlagAt(1, target));
        long before = world.Random.Draws;
        plan.PlanPath(castle.Cell, target, false);
        Assert.True(plan.Valid);
        Assert.True(world.Random.Draws > before);
        var path = plan.Path;
        Assert.Equal(castle.Cell, path[0]);
        Assert.Equal(target, path[^1]);
        for (int i = 1; i < path.Count; i++) Assert.Equal(1, HexGrid.Distance(path[i - 1], path[i]));
        Assert.True(plan.PathLength <= 8);
        Assert.True(plan.Analyzer.PathTravelCost() >= 2 * plan.PathLength);
        plan.End();
        Assert.Null(ai.StreetPathAnalyzer.Flag);
    }

    sealed class Run(World world)
    {
        public World World { get; } = world;

        public void Ticks(int n)
        {
            for (int i = 0; i < n; i++)
            {
                World.BeginTick();
                World.UpdateSystems();
                World.TakeEvents();
            }
        }
    }

    [Fact]
    public void TheComputersFirstSitesGetStreetsToTheCastleAndAreFinished()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var run = new Run(MatchKit.Build(map));
        var village = run.World.System<VillageSystem>();
        var net = run.World.System<StreetNetSystem>();
        var castleFlag = net.FlagsOf(1)[0];
        run.Ticks(3000);
        var own = village.Buildings.Where(b => b.Owner == 1).ToList();
        foreach (var b in own) output.WriteLine($"{b.Definition.Entry?.Key} at {b.Cell}: {(b.Finished ? "finished" : "site")}");
        output.WriteLine($"flags {net.FlagsOf(1).Count}, streets {net.Streets(1).Count}");
        var placed = own.Where(b => b.EntranceFlag != castleFlag.Id && b.Id != own[0].Id).ToList();
        Assert.NotEmpty(placed);
        Assert.NotEmpty(net.Streets(1));
        Assert.Contains(placed, b => b.Finished);
        foreach (var b in placed.Where(b => b.Finished))
            Assert.Equal(castleFlag.NetContinent(0), net.FlagById(b.EntranceFlag)!.NetContinent(0));
        var streets = run.World.System<ComputerPlayerSystem>().AiPlayers[1].Construction.Streets;
        Assert.True(streets.Active);
    }

    [Heavy]
    [Fact]
    public void TwoMatchesWithTheComputerStayIdentical()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var a = new Run(MatchKit.Build(map));
        var b = new Run(MatchKit.Build(map));
        for (int step = 0; step < 15; step++)
        {
            a.Ticks(100);
            b.Ticks(100);
            Assert.Equal(a.World.ComputeStateHash(), b.World.ComputeStateHash());
            Assert.Equal(a.World.Random.Draws, b.World.Random.Draws);
        }
        Assert.NotEmpty(a.World.System<StreetNetSystem>().Streets(1));
    }

    // the hex ring of a radius around a cell, in the original's ring order (one step in direction 4 per ring, then radius
    // steps in each of the directions 0..5)
    static IEnumerable<MapPos> Ring(MapPos centre, int radius)
    {
        var c = centre;
        for (int i = 0; i < radius; i++) c = HexGrid.Step(c, 4);
        for (int dir = 0; dir < 6; dir++)
            for (int i = 0; i < radius; i++)
            {
                c = HexGrid.Step(c, dir);
                yield return c;
            }
    }
}

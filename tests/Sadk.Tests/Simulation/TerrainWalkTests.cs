using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Core.Game.Net.Kernels;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// <c>terrain.walk</c> (<see cref="ITerrainWalkRule"/>, <see cref="TerrainWalk"/>, docs/remake/mod-api.md api-31): one table
/// per world for the steps' speed factors, the streets' lengths and the free walkers' step costs.
/// </summary>
public class TerrainWalkTests
{
    // the original's constants as the code had them before the table (S 0052d9e0, S 00676840)
    static int OldStepCost(int slopeClass, bool deposit) => slopeClass switch { -3 => 7, -2 => 5, -1 => 4, _ => 3 } + (deposit ? 2 : 0);

    [Fact]
    public void TheOriginalTableIsTheOldCodesNumbers()
    {
        var walk = TerrainWalk.Original;
        for (int c = -6; c <= 6; c++)
        {
            Assert.Equal(StreetLength.SpeedFactor(c, false), walk.SpeedFactor(c));
            Assert.Equal(SlopeRules.SpeedFactor(c), walk.SpeedFactor(c));
            foreach (bool deposit in new[] { false, true }) Assert.Equal(OldStepCost(c, deposit), walk.StepCost(c, deposit));
            for (int back = -6; back <= 6; back++)
                foreach (bool water in new[] { false, true })
                {
                    var step = new StreetStep(c, back, water);
                    Assert.Equal(BitConverter.SingleToUInt32Bits(StreetLength.StepTerm(step)), BitConverter.SingleToUInt32Bits(walk.StepTerm(step)));
                }
        }
        Assert.Equal((FreeWalkStepCost.MinStepCost, FreeWalkStepCost.MaxStepCost), (walk.MinStepCost, walk.MaxStepCost));
        var world = PlacementTests.Build();
        Assert.Same(TerrainWalk.Original, world.System<MapSystem>().Walk);
        Assert.Same(TerrainWalk.Original, world.System<MapSystem>().Grid.Walk);
    }

    [Fact]
    public void AModsLayerMakesTheWorldsTable()
    {
        var world = PlacementTests.Build(catalog: MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.FlatTerrainWalk))));
        var map = world.System<MapSystem>();
        var walk = map.Walk;
        Assert.NotSame(TerrainWalk.Original, walk);
        for (int c = -4; c <= 4; c++)
        {
            Assert.Equal(1f, walk.SpeedFactor(c));
            Assert.Equal(3, walk.StepCost(c, false));
            Assert.Equal(5, walk.StepCost(c, true));
        }
        Assert.Equal(2f, walk.StepTerm(new StreetStep(3, -3, false)));
        // the free walkers' step cost reads the world's table
        var cost = new FreeWalkStepCost(map.Grid, map.Grid);
        var a = new GridCell(10, 10);
        var b = map.Grid.Step(a, 0);
        Assert.Equal(map.Grid.HasDepositBit(b) ? 5 : 3, cost.GetStepCost(new AStarQuery(a, b), a, b, 1));
        var refused = Assert.ThrowsAny<Exception>(() =>
            PlacementTests.Build(catalog: MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.StuckTerrainWalk)))).System<MapSystem>().Walk);
        Assert.Contains("slope class 4", refused.ToString());
    }

    /// <summary>
    /// With the flat layer a street on a slope is as long as one on level ground, a save of the world loads to the same state
    /// (the table is made again from the rule), and a free game with its computer players plays otherwise than the base game's.
    /// </summary>
    [Fact, Trait("Category", "Heavy")]
    public void AFlatLayerShortensStreetsAndKeepsThroughASave()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.FlatTerrainWalk)));
        var map = MatchKit.Map("MP_6P_middle_of_nowhere");
        var flat = MatchKit.Build(map, catalog: catalog);
        var plain = MatchKit.Build(map);
        var (f, p) = (MatchKit.GameSpeedHost(flat), MatchKit.GameSpeedHost(plain));
        f.Step(3000);
        p.Step(3000);
        Assert.NotEqual(plain.ComputeStateHashes(), flat.ComputeStateHashes());
        var streets = Enumerable.Range(0, 8).SelectMany(flat.System<StreetNetSystem>().Streets).Where(s => s.Attached && s.StreetType != StreetType.Sea).ToList();
        Assert.NotEmpty(streets);
        Assert.All(streets, s => Assert.Equal(2 * (s.Path.Count - 1), s.Length));
        var save = SaveGame.Parse(f.Save(), flat.Registry!);
        var loaded = World.Load(catalog, flat.Registry!, save);
        Assert.Equal(flat.ComputeStateHashes(), loaded.ComputeStateHashes());
        f.Step(500);
        MatchKit.GameSpeedHost(loaded).Step(500);
        Assert.Equal(flat.ComputeStateHashes(), loaded.ComputeStateHashes());
    }
}

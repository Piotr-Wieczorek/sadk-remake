namespace Core.Game.Map.Kernels;

/// <summary>
/// What walking and the free-walker path search read from the map's grids (map-resources.md §2.3, §3.2), implemented
/// by the integration on <c>GridStates</c> and the vertex heights.
/// </summary>
public interface IWalkTerrain
{
    /// <summary>
    /// <c>Map_IsCellWalkable</c> S 0052df20: none of the <c>GridStates</c> bits blocked 0x1, water 0x4, cliff 0x40,
    /// building footprint 0x100, logic object 0x400 is set.
    /// </summary>
    bool IsWalkable(GridCell c);

    /// <summary>
    /// The water bit <c>GridStates &amp; 0x4</c> (the exemption of <c>Movement_GetSlopeSpeedFactorOnLand</c> S 0052e250).
    /// </summary>
    bool IsWater(GridCell c);

    /// <summary>
    /// The deposit bit <c>GridStates &amp; 0x80</c> (+2 in the free walkers' A* step cost, S 00676840).
    /// </summary>
    bool HasDepositBit(GridCell c);

    /// <summary>
    /// The height of a vertex, index <c>y·(4W+1) + x</c> of the height grid.
    /// </summary>
    int VertexHeight(FinePoint v);

    /// <summary>
    /// The walking table of the terrain's world (<c>terrain.walk</c>, <see cref="TerrainWalk"/>): the original's for a
    /// terrain that belongs to no world.
    /// </summary>
    TerrainWalk Walk => TerrainWalk.Original;
}

/// <summary>
/// What walking a slope costs and how fast it goes, by slope class, as one world's <c>terrain.walk</c> answered it when the
/// world was built (<c>Core.Game.Map.ITerrainWalkRule</c>): the speed factor of a step (<c>Movement_GetSlopeSpeedFactor</c>
/// S 0052d9e0), which the settlers' steps (<c>Movement_GetSlopeSpeedFactorOnLand</c> S 0052e250,
/// <c>Movement_GetSlopeSpeedFactorBetweenCells</c> S 0052dd10) and a street's length (<c>Street::UpdateLength</c>
/// S 00668f90) read, and the free walkers' path search step cost (<c>NMap::AStar::GetStepCost</c> S 00676840) with its
/// deposit surcharge, which every search built on it reads (settlers, soldiers, animals, the street search's base cost, the
/// computer players' estimates). A class outside −4..4 (none comes from <see cref="SlopeRules.SlopeClass"/>) reads as level.
/// <para>
/// The slope classes themselves (<see cref="SlopeRules.SlopeClass"/>, S 00675d30) stay the original's thresholds.
/// </para>
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class TerrainWalk
{
    readonly float[] factors = new float[9];
    readonly int[] costs = new int[18];

    /// <summary>
    /// The original's table: speed factors 1.0, 0.8 (class 1), 0.6 (2), 0.4 (3 and 4); step costs 3, 4 (class −1), 5 (−2),
    /// 7 (−3), 2 more onto a cell with the deposit bit.
    /// </summary>
    public static TerrainWalk Original { get; } = new(SlopeRules.SpeedFactor, (c, deposit) => SlopeRules.FreeWalkCost(c) + (deposit ? 2 : 0));

    /// <summary>
    /// A table of the answers of <paramref name="speedFactor"/> and <paramref name="stepCost"/> for the classes −4..4 (the
    /// step cost onto a cell without and with the deposit bit): a factor must be finite and above 0, a cost at least 0.
    /// </summary>
    public TerrainWalk(Func<int, float> speedFactor, Func<int, bool, int> stepCost)
    {
        for (int c = -4; c <= 4; c++)
        {
            float f = speedFactor(c);
            if (!float.IsFinite(f) || f <= 0f) throw new InvalidOperationException($"terrain.walk gives the slope class {c} the speed factor {f}: it must be above 0");
            factors[c + 4] = f;
            for (int d = 0; d < 2; d++)
            {
                int cost = stepCost(c, d == 1);
                if (cost < 0) throw new InvalidOperationException($"terrain.walk gives the slope class {c} the step cost {cost}: it must be at least 0");
                costs[d * 9 + c + 4] = cost;
            }
        }
        MinStepCost = costs.Min();
        MaxStepCost = costs.Max();
    }

    /// <summary>
    /// The cheapest step of the table (3 in the original's).
    /// </summary>
    public int MinStepCost { get; }

    /// <summary>
    /// The dearest step of the table (9 in the original's: class −3 onto a deposit cell).
    /// </summary>
    public int MaxStepCost { get; }

    /// <summary>
    /// The speed factor of a step of the slope class (S 0052d9e0).
    /// </summary>
    public float SpeedFactor(int slopeClass) => factors[(uint)(slopeClass + 4) < 9u ? slopeClass + 4 : 4];

    /// <summary>
    /// The free walkers' cost of a step of the slope class (S 00676840), onto a cell with the deposit bit or not.
    /// </summary>
    public int StepCost(int slopeClass, bool deposit) => costs[(deposit ? 9 : 0) + ((uint)(slopeClass + 4) < 9u ? slopeClass + 4 : 4)];

    /// <summary>
    /// The free walkers' path search cost of a step of the slope class (<c>NMap::AStar::GetStepCost</c> S 00676840): 7, 5, 4
    /// for the classes −3, −2, −1 (the walker goes up), 3 for any other (−4 costs 3 as read).
    /// </summary>
    public static int FreeWalkCost(int slopeClass) => slopeClass switch
    {
        -3 => 7,
        -2 => 5,
        -1 => 4,
        _ => 3,
    };

    /// <summary>
    /// <c>Movement_GetSlopeSpeedFactorOnLand</c> S 0052e250, the factor of a cell step: 1.0 when either cell has the water
    /// bit, else <see cref="SpeedFactor"/> of the cells' slope class.
    /// </summary>
    public float CellStepFactor(IHexGrid grid, IWalkTerrain terrain, GridCell from, GridCell to) =>
        terrain.IsWater(from) || terrain.IsWater(to) ? 1.0f : SpeedFactor(SlopeRules.CellSlopeClass(grid, terrain, from, to));

    /// <summary>
    /// <c>Movement_GetSlopeSpeedFactorBetweenCells</c> S 0052dd10, the factor of a fine step: the slope class between the
    /// two vertices, without the water exemption.
    /// </summary>
    public float FineStepFactor(IWalkTerrain terrain, FinePoint from, FinePoint to) =>
        SpeedFactor(SlopeRules.FineSlopeClass(terrain, from, to));

    /// <summary>
    /// A street step's float32 term of its length (<c>Movement_GetRoundTripCostBetweenCells</c> S 0052e320):
    /// <c>float(1 / f(a→b)) + 1 / f(b→a)</c>, the factor 1.0 both ways when either cell is water.
    /// </summary>
    public float StepTerm(Core.Game.Net.Kernels.StreetStep step)
    {
        float forward = 1f / (step.Water ? 1f : SpeedFactor(step.ClassForward));
        return forward + 1f / (step.Water ? 1f : SpeedFactor(step.ClassBackward));
    }
}

/// <summary>
/// Slope classes and the original's walking speed factors and step costs (map-resources.md §3.2, settlers-jobs.md §3.8.1).
/// The game reads the factors and costs from its world's <c>terrain.walk</c> table (<see cref="TerrainWalk"/>), built from
/// these unless a mod layers the rule.
/// </summary>
public static class SlopeRules
{
    /// <summary>
    /// <c>Elevation_HeightDiffToSlopeClass(d)</c> S 00675d30, <c>d = height(to) − height(from)</c>:
    /// <c>&gt; 2400</c> → 4, <c>&gt; 1200</c> → 3, <c>&gt; 600</c> → 2, <c>&gt; 200</c> → 1, the mirrored thresholds give −1..−4,
    /// else 0.
    /// </summary>
    public static int SlopeClass(int heightDiff) => heightDiff switch
    {
        > 2400 => 4,
        > 1200 => 3,
        > 600 => 2,
        > 200 => 1,
        < -2400 => -4,
        < -1200 => -3,
        < -600 => -2,
        < -200 => -1,
        _ => 0,
    };

    /// <summary>
    /// <c>NMap::Elevations::GetSlopeClassBetween</c> S 00676200: the class of the height difference between the two
    /// cells' sample vertices (their fine centres).
    /// </summary>
    public static int CellSlopeClass(IHexGrid grid, IWalkTerrain terrain, GridCell from, GridCell to) =>
        SlopeClass(terrain.VertexHeight(grid.CenterOf(to)) - terrain.VertexHeight(grid.CenterOf(from)));

    /// <summary>
    /// The class between two fine positions as <c>Movement_GetSlopeSpeedFactorBetweenCells</c> S 0052dd10 reads it: the
    /// heights at the two vertices themselves (no cell-to-vertex conversion).
    /// </summary>
    public static int FineSlopeClass(IWalkTerrain terrain, FinePoint from, FinePoint to) =>
        SlopeClass(terrain.VertexHeight(to) - terrain.VertexHeight(from));

    /// <summary>
    /// The speed factor of a slope class, S 0052d9e0: class 1 → 0.8 (float S 007d9c3c), 2 → 0.6 (S 007e7ad0), 3 and
    /// 4 → 0.4 (S 007e77f0), anything else (flat, downhill) → 1.0. The constants are float32 in the original.
    /// </summary>
    public static float SpeedFactor(int slopeClass) => slopeClass switch
    {
        1 => 0.8f,
        2 => 0.6f,
        3 or 4 => 0.4f,
        _ => 1.0f,
    };

    /// <summary>
    /// The free walkers' path search cost of a step of the slope class (<c>NMap::AStar::GetStepCost</c> S 00676840): 7, 5, 4
    /// for the classes −3, −2, −1 (the walker goes up), 3 for any other (−4 costs 3 as read).
    /// </summary>
    public static int FreeWalkCost(int slopeClass) => slopeClass switch
    {
        -3 => 7,
        -2 => 5,
        -1 => 4,
        _ => 3,
    };

    /// <summary>
    /// <c>Movement_GetSlopeSpeedFactorOnLand</c> S 0052e250, the factor of a cell step: 1.0 when either cell has the water
    /// bit, else <see cref="SpeedFactor"/> of the cells' slope class.
    /// </summary>
    public static float CellStepFactor(IHexGrid grid, IWalkTerrain terrain, GridCell from, GridCell to) =>
        terrain.IsWater(from) || terrain.IsWater(to) ? 1.0f : SpeedFactor(CellSlopeClass(grid, terrain, from, to));

    /// <summary>
    /// <c>Movement_GetSlopeSpeedFactorBetweenCells</c> S 0052dd10, the factor of a fine step: the slope class between the
    /// two vertices, without the water exemption.
    /// </summary>
    public static float FineStepFactor(IWalkTerrain terrain, FinePoint from, FinePoint to) =>
        SpeedFactor(FineSlopeClass(terrain, from, to));
}

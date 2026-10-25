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
}

/// <summary>
/// Slope classes and the walking speed factor (map-resources.md §3.2, settlers-jobs.md §3.8.1).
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

namespace Core.Game.Map.Kernels;

/// <summary>
/// A cell of the logic grid, the original's <c>MapPos</c> (map-resources.md §2.1): <c>0..W-1</c>, <c>0..H-1</c>, odd rows
/// shifted half a cell toward +x. <see cref="None"/> is the original's "no cell" (−1, −1).
/// <para>
/// The kernels keep their own type so that they build without the engine's map; it mirrors the engine's <c>MapPos</c>
/// field for field.
/// </para>
/// </summary>
/// <remarks>
/// <para>
/// The kernels of this folder and of Settlers/Kernels are pure rules: they see the map only through the small interfaces
/// below, which the integration implements on the engine's hex geometry (Sadk.Engine.Simulation.HexGrid, MapPos, FinePos) and
/// on the map's grids. GridCell and FinePoint have the shape of the engine's MapPos and FinePos (X, Y; "none" is (-1, -1)),
/// so the adapter is a field copy.
/// </para>
/// </remarks>
public readonly record struct GridCell(int X, int Y)
{
    /// <summary>
    /// No cell: (−1, −1). The original tests only <c>x == -1</c> in most places ("x = -1 when none").
    /// </summary>
    public static GridCell None => new(-1, -1);

    /// <summary>
    /// The original's test for "no cell": <c>x == -1</c>.
    /// </summary>
    public bool IsNone => X == -1;

    public override string ToString() => $"({X}, {Y})";
}

/// <summary>
/// A fine position, a vertex of the height grid (map-resources.md §2.1): <c>0..4W</c>, <c>0..4H</c>, rows shifted like
/// the cells'. A cell's centre is the fine position <c>(4x + 2(y &amp; 1), 4y)</c>; one cell is four fine steps.
/// </summary>
public readonly record struct FinePoint(int X, int Y)
{
    public override string ToString() => $"({X}, {Y})";
}

/// <summary>
/// The hex geometry the kernels need, implemented by the integration on the engine's <c>HexGrid</c>
/// (map-resources.md §3.1). Every method is the original's function named in its comment; nothing here is a rule of
/// the kernels.
/// <para>
/// Directions are the original's numbers 0..5 (<c>MapPos::StepDirection</c> S 00675000, tables S 00880f28 / S 00880f68),
/// stepped with the parity of the row the step starts from:
/// </para>
/// <code><![CDATA[
/// dir        0        1         2         3        4         5
/// y even  (+1, 0)  (0, -1)   (-1, -1)  (-1, 0)  (-1, +1)  (0, +1)
/// y odd   (+1, 0)  (+1, -1)  (0, -1)   (-1, 0)  (0, +1)   (+1, +1)
/// ]]></code>
/// <para>
/// The fine grid uses the same stepping, distance and direction functions as the cell grid (settlers-jobs.md §2.9).
/// </para>
/// </summary>
public interface IHexGrid
{
    /// <summary>
    /// Cells per row, <c>g_MapWidth</c> (S 00880fb0).
    /// </summary>
    int Width { get; }

    /// <summary>
    /// Rows, <c>g_MapHeight</c> (S 00880fb4).
    /// </summary>
    int Height { get; }

    /// <summary>
    /// Fine positions per row, <c>g_MapVertexWidth</c> = <c>4W + 1</c> (S 00880fa8).
    /// </summary>
    int FineWidth { get; }

    /// <summary>
    /// Fine rows, <c>g_MapVertexHeight</c> = <c>4H + 1</c> (S 00880fac).
    /// </summary>
    int FineHeight { get; }

    /// <summary>
    /// One step in direction <c>dir</c> (0..5) with the parity of <c>c.Y</c> (<c>MapPos::StepDirection(dir, 1)</c>
    /// S 00675000). The result may lie outside the map.
    /// </summary>
    GridCell Step(GridCell c, int dir);

    /// <summary>
    /// The same step on the fine grid.
    /// </summary>
    FinePoint Step(FinePoint p, int dir);

    /// <summary>
    /// <c>MapPos::HexDistance</c> S 00675040.
    /// </summary>
    int Distance(GridCell a, GridCell b);

    /// <summary>
    /// <c>MapPos::HexDistance</c> S 00675040 on fine positions.
    /// </summary>
    int Distance(FinePoint a, FinePoint b);

    /// <summary>
    /// <c>MapPos::GetHexDirectionTo(from, to)</c> S 00675090: the direction 0..5 of the angle from <c>from</c> to
    /// <c>to</c> (map-resources.md §3.1); equal points give 0.
    /// </summary>
    int DirectionTo(FinePoint from, FinePoint to);

    /// <summary>
    /// The fine position of a cell's centre, its height sample vertex: <c>(4x + 2(y &amp; 1), 4y)</c> (S 00657f10,
    /// S 00676200).
    /// </summary>
    FinePoint CenterOf(GridCell c);

    /// <summary>
    /// <c>MapPos::SetFromFinePos</c> S 00675160: <c>cy = fy / 4</c>, <c>cx = (fx − 2(cy &amp; 1)) / 4</c>, truncating.
    /// </summary>
    GridCell CellOf(FinePoint p);

    /// <summary>
    /// The cell is inside the map: <c>0 &lt;= x &lt; W</c>, <c>0 &lt;= y &lt; H</c>.
    /// </summary>
    bool InMap(GridCell c) => c.X >= 0 && c.Y >= 0 && c.X < Width && c.Y < Height;

    /// <summary>
    /// The fine position is inside the fine grid (the bounds test of <c>FinePath::SetTarget</c> S 00774f10).
    /// </summary>
    bool InFineGrid(FinePoint p) => p.X >= 0 && p.Y >= 0 && p.X < FineWidth && p.Y < FineHeight;
}

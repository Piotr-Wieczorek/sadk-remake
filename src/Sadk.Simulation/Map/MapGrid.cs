using Core.Game.Map.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Map;

/// <summary>
/// The map system's geometry and grids as the kernels see them (<see cref="IHexGrid"/>, <see cref="IWalkTerrain"/>): the
/// engine's <see cref="HexGrid"/> with the map's size, and the grid-state bits and vertex heights of
/// <see cref="MapSystem"/>, read as they are now. <see cref="GridCell"/> and <see cref="FinePoint"/> are field copies of the
/// engine's <see cref="MapPos"/> and <see cref="FinePos"/>.
/// </summary>
public sealed class MapGrid : IHexGrid, IWalkTerrain
{
    readonly MapSystem map;

    public MapGrid(MapSystem map) => this.map = map;

    public static MapPos Of(GridCell c) => new(c.X, c.Y);
    public static FinePos Of(FinePoint p) => new(p.X, p.Y);
    public static GridCell Of(MapPos c) => new(c.X, c.Y);
    public static FinePoint Of(FinePos p) => new(p.X, p.Y);

    public TerrainWalk Walk => map.Walk;

    public int Width => map.Width;
    public int Height => map.Height;
    public int FineWidth => map.VertexWidth;
    public int FineHeight => map.VertexHeight;

    public GridCell Step(GridCell c, int dir) => Of(HexGrid.Step(Of(c), dir));
    public FinePoint Step(FinePoint p, int dir) => Of(HexGrid.Step(Of(p), dir));
    public int Distance(GridCell a, GridCell b) => HexGrid.Distance(Of(a), Of(b));
    public int Distance(FinePoint a, FinePoint b) => HexGrid.Distance(Of(a), Of(b));
    public int DirectionTo(FinePoint from, FinePoint to) => HexGrid.DirectionTo(Of(from), Of(to));
    public FinePoint CenterOf(GridCell c) => Of(HexGrid.SampleVertex(Of(c)));
    public GridCell CellOf(FinePoint p) => Of(HexGrid.CellOfVertex(Of(p)));

    /// <summary>
    /// <c>Map_IsCellWalkable</c> S 0052df20: none of the bits blocked, water, cliff, building footprint, logic object; a cell
    /// outside the map is not walkable.
    /// </summary>
    public bool IsWalkable(GridCell c) =>
        map.InMap(Of(c)) && (map.GridStateAt(Of(c)) & (GridBits.Blocked | GridBits.Water | GridBits.Cliff | GridBits.Building | GridBits.LogicObject)) == 0;

    public bool IsWater(GridCell c) => map.InMap(Of(c)) && map.HasBits(Of(c), GridBits.Water);

    public bool HasDepositBit(GridCell c) => map.InMap(Of(c)) && map.HasBits(Of(c), GridBits.Deposit);

    public int VertexHeight(FinePoint v) => map.HeightAt(Of(v));
}

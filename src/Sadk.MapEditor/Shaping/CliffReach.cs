using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Shaping;

/// <summary>
/// The tools' reach at cliffs (docs/remake/map-editor.md §4.3, Cliff mode): of a disc, only the part reached from its centre
/// without crossing a drawn cliff (<see cref="CliffMarks"/>) while cliffs stop the tools, or the coast while it counts as a
/// cliff. Raising the ground on one side of a cliff leaves the other side alone; a beach painted with the coast as a cliff
/// stops at the water. The remake's own rule.
/// <para>
/// The places are walked from the centre, step by step to their six neighbours inside the disc; a step between two vertices of
/// different cells (each vertex belongs to its nearest cell, <see cref="HexGrid.NearestCell"/>, the cell whose hexagon holds it)
/// crosses those cells' edge. The result keeps the hex walk's order (<see cref="HexGrid.Spiral(FinePos, int)"/>). With both
/// switches off it is the whole disc (<see cref="WholeDisc"/>).
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class CliffReach : IEditorReach
{
    readonly CliffMarks cliffs;
    readonly MapSystem map;
    int[]? cellOfVertex;

    public CliffReach(CliffMarks cliffs, MapSystem map)
    {
        this.cliffs = cliffs;
        this.map = map;
    }

    bool Free => cliffs.Free;

    public IEnumerable<FinePos> Vertices(FinePos centre, int radius)
    {
        if (Free || !map.InVertexGrid(centre)) return WholeDisc.Instance.Vertices(centre, radius);
        var reached = new HashSet<FinePos> { centre };
        var queue = new Queue<FinePos>();
        queue.Enqueue(centre);
        while (queue.Count > 0)
        {
            var v = queue.Dequeue();
            var cv = CellOf(v);
            for (int dir = 0; dir < 6; dir++)
            {
                var w = HexGrid.Step(v, dir);
                if (!map.InVertexGrid(w) || HexGrid.Distance(w, centre) > radius || reached.Contains(w)) continue;
                if (cliffs.Stops(cv, CellOf(w), IsWater)) continue;
                reached.Add(w);
                queue.Enqueue(w);
            }
        }
        return HexGrid.Spiral(centre, radius).Where(reached.Contains).ToList();
    }

    public IEnumerable<MapPos> Cells(MapPos centre, int radius)
    {
        if (Free || !map.InMap(centre)) return WholeDisc.Instance.Cells(centre, radius);
        var reached = new HashSet<MapPos> { centre };
        var queue = new Queue<MapPos>();
        queue.Enqueue(centre);
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            for (int dir = 0; dir < 6; dir++)
            {
                var n = HexGrid.Step(c, dir);
                if (!map.InMap(n) || HexGrid.Distance(n, centre) > radius || reached.Contains(n)) continue;
                if (cliffs.Stops(c, n, IsWater)) continue;
                reached.Add(n);
                queue.Enqueue(n);
            }
        }
        return HexGrid.Spiral(centre, radius).Where(reached.Contains).ToList();
    }

    /// <summary>
    /// Whether no drawn cliff (or the coast, while it counts as one) lies between two neighbouring vertices' cells.
    /// </summary>
    public bool Joins(FinePos a, FinePos b) =>
        Free || !map.InVertexGrid(a) || !map.InVertexGrid(b) || !cliffs.Stops(CellOf(a), CellOf(b), IsWater);

    bool IsWater(MapPos c) => map.HasBits(c, GridBits.Water);

    /// <summary>
    /// The cell a vertex belongs to (its nearest cell), computed once per vertex.
    /// </summary>
    public MapPos CellOf(FinePos v)
    {
        cellOfVertex ??= Enumerable.Repeat(-1, map.VertexWidth * map.VertexHeight).ToArray();
        int i = v.Y * map.VertexWidth + v.X;
        if (cellOfVertex[i] < 0)
        {
            var c = HexGrid.NearestCell(v, map.Width, map.Height);
            cellOfVertex[i] = c.Y * map.Width + c.X;
        }
        return new MapPos(cellOfVertex[i] % map.Width, cellOfVertex[i] / map.Width);
    }
}

using Core.Game.Editing;
using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Shaping;

/// <summary>
/// The cliffs of an open map as the editor sees them (docs/remake/map-editor.md §4.3, Cliff mode): the edges between cells the
/// game's cliff pass marks (<see cref="GridBitPasses.IsCliffEdge"/>: two land cells whose sample heights differ by more than
/// 2400), derived from the heights alone, so a map in any format keeps them; and the editor's two switches for the tools'
/// reach (<see cref="CliffReach"/>): whether cliffs stop the tools, and whether the coast does too.
/// <para>
/// An edge is named once, at the cell it leaves in direction 0, 1 or 2 (east, the two upper ones; map-format.md §5.1): the
/// edge of a cell in direction 3, 4 or 5 is its neighbour's in direction 0, 1 or 2. An edge on the map's border has no cell
/// on its other side.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class CliffEdges(MapSystem map)
{
    bool coast;
    bool stop = true;

    /// <summary>
    /// Whether the cliffs stop the other tools (on at first): a tool then reaches only its cursor's side of a cliff.
    /// </summary>
    public bool CliffsStop
    {
        get => stop;
        set
        {
            if (value == stop) return;
            stop = value;
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Whether the coast (an edge between a water cell and a land cell, bit 0x4) stops the tools too (off at first).
    /// </summary>
    public bool CoastIsCliff
    {
        get => coast;
        set
        {
            if (value == coast) return;
            coast = value;
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// One of the switches changed.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// The named form of the edge of <paramref name="cell"/> in direction <paramref name="dir"/> (0..5): the cell it is named
    /// at and its direction there (0..2); none when the edge lies on the map's border.
    /// </summary>
    public (MapPos Cell, int Dir)? Edge(MapPos cell, int dir)
    {
        var n = HexGrid.Step(cell, dir);
        if (!map.InMap(cell) || !map.InMap(n)) return null;
        return dir < 3 ? (cell, dir) : (n, dir - 3);
    }

    /// <summary>
    /// Whether the edge between two neighbouring cells is a cliff in the game's eyes.
    /// </summary>
    public bool IsCliff(MapPos a, MapPos b) => GridBitPasses.IsCliffEdge(map, a, b);

    /// <summary>
    /// Whether a tool is stopped between two neighbouring cells: they are a cliff's two sides and <see cref="CliffsStop"/> is on,
    /// or the coast counts as a cliff and one of them is water and the other is not. Cells that are not neighbours are never
    /// stopped.
    /// </summary>
    public bool Stops(MapPos a, MapPos b)
    {
        if (a == b || !map.InMap(a) || !map.InMap(b) || HexGrid.Distance(a, b) != 1) return false;
        if (stop && IsCliff(a, b)) return true;
        return coast && map.HasBits(a, GridBits.Water) != map.HasBits(b, GridBits.Water);
    }

    /// <summary>
    /// Whether neither switch is on, so the tools reach their whole disc.
    /// </summary>
    public bool Free => !stop && !coast;

    /// <summary>
    /// Every cliff edge of the map, in its named form (row by row, then direction).
    /// </summary>
    public IEnumerable<(MapPos Cell, int Dir)> All()
    {
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var c = new MapPos(x, y);
                for (int d = 0; d < 3; d++)
                    if (HexGrid.Step(c, d) is var n && map.InMap(n) && IsCliff(c, n)) yield return (c, d);
            }
    }
}

using Core.Game.Editing;
using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Shaping;

/// <summary>
/// One side of an edge between two neighbouring cells, as Cliff mode collects them: <see cref="High"/> is the cell on the
/// side that rises (or stays above), <see cref="Low"/> the one on the side that sinks.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct CliffEdge(MapPos High, MapPos Low);

/// <summary>
/// Cliff mode's change of the ground (docs/remake/map-editor.md §4.3; the maintainer, 2026-12-11: the mode only shapes the
/// heights, so that the game's own cliff pass sees a cliff, in the remake and in the original alike): along a line of edges
/// the two sides are pulled apart (<see cref="Raise"/>) or together (<see cref="Flatten"/>).
/// <para>
/// Each edge's two cells move as a whole, every vertex of the cell (the vertices whose nearest cell it is) by the same
/// amount, half the change on each side, so the step between their sample heights changes by the whole amount and the wall
/// stands on the edge between them. The ground behind follows: a vertex takes the amount of the nearest moved cell on the
/// vertex grid, less and less with the distance, to nothing as many cells away as keep the change from one cell to the next
/// within <see cref="FollowStep"/> (the tool's radius at least), so a slope behind the cliff seldom becomes a second one;
/// past the line's ends the two sides meet and the cliff runs out within about a cell. Where a cell is the high
/// side of one edge and the low side of another, its first part in the line counts. The remake's own tool: the original's
/// editor has none.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public static class CliffShaper
{
    /// <summary>
    /// The least step the game takes for a cliff's: more than 2400 (slope class 4, <c>Elevation_HeightDiffToSlopeClass</c>
    /// S 00675d30).
    /// </summary>
    public const int CliffStep = 2401;

    /// <summary>
    /// The most the ground behind a moved cell changes from one cell to the next (two slope classes below a cliff's, 600,
    /// <c>Elevation_HeightDiffToSlopeClass</c> S 00675d30): the ground follows over as many cells as that takes, the tool's
    /// radius at least, so a slope that was no cliff seldom becomes one.
    /// </summary>
    public const int FollowStep = 600;

    /// <summary>
    /// Raises the high side and lowers the low side of every edge until the step between its two cells' sample heights is at
    /// least <paramref name="height"/> (raised to <see cref="CliffStep"/> when lower); an edge that is that steep already
    /// stays. Must run inside an open edit (<see cref="MapEditing.Begin"/>). Returns how many vertices changed.
    /// </summary>
    public static int Raise(MapEditing edit, IReadOnlyList<CliffEdge> edges, int height, int radius)
    {
        var map = edit.Map;
        height = Math.Max(height, CliffStep);
        return Move(edit, edges, radius, e => Math.Max(0, height - (map.SampleHeight(e.High) - map.SampleHeight(e.Low))), +1);
    }

    /// <summary>
    /// Lowers the high side and raises the low side of every edge until the step between its two cells' sample heights is at
    /// most <paramref name="step"/> (lowered to 2400 when higher, so no cliff is left); a gentler edge stays. Must run inside
    /// an open edit. Returns how many vertices changed.
    /// </summary>
    public static int Flatten(MapEditing edit, IReadOnlyList<CliffEdge> edges, int step, int radius)
    {
        var map = edit.Map;
        step = Math.Clamp(step, 0, CliffStep - 1);
        return Move(edit, edges, radius, e => Math.Max(0, map.SampleHeight(e.High) - map.SampleHeight(e.Low) - step), -1);
    }

    /// <summary>
    /// The edge between two neighbouring cells, its high side the one whose sample height is higher (the first on a tie).
    /// </summary>
    public static CliffEdge ByHeight(MapSystem map, MapPos a, MapPos b) =>
        map.SampleHeight(a) >= map.SampleHeight(b) ? new CliffEdge(a, b) : new CliffEdge(b, a);

    // a side's weight at a vertex its own side is dist away from and the other side other away: 1 on its own cells, 0 on the
    // other's, a half where both are as near, falling off steeply between (the fourth power of the distances)
    static double Weight(int dist, int other)
    {
        if (dist == 0) return 1;
        if (other == 0) return 0;
        if (other == int.MaxValue) return 1;
        double a = Math.Pow(dist, 4), b = Math.Pow(other, 4);
        return b / (a + b);
    }

    // a side's field: the vertices of its moved cells at distance 0 with the cell's share, the vertex grid outwards from them
    // to reach steps, each vertex with its nearest cell's share faded by the distance
    static Dictionary<FinePos, (int Dist, double Value)> Field(MapSystem map, IEnumerable<(MapPos Cell, int Half)> cells, int reach)
    {
        var field = new Dictionary<FinePos, (int Dist, double Value)>();
        var queue = new Queue<(FinePos V, int Half, int Dist)>();
        foreach (var (c, half) in cells)
            foreach (var v in HexGrid.Spiral(c.SampleVertex, 3))
                if (map.InVertexGrid(v) && HexGrid.NearestCell(v, map.Width, map.Height) == c && !field.ContainsKey(v))
                {
                    field[v] = (0, half);
                    queue.Enqueue((v, half, 0));
                }
        while (queue.Count > 0)
        {
            var (v, half, dist) = queue.Dequeue();
            if (dist >= reach) continue;
            for (int dir = 0; dir < 6; dir++)
            {
                var w = HexGrid.Step(v, dir);
                if (!map.InVertexGrid(w) || field.ContainsKey(w)) continue;
                int d = dist + 1;
                field[w] = (d, half * (1 - d / (double)(reach + 1)));
                queue.Enqueue((w, half, d));
            }
        }
        return field;
    }

    // moves the high cells by sign × half the edge's amount and the low cells against it, the ground behind fading out
    static int Move(MapEditing edit, IReadOnlyList<CliffEdge> edges, int radius, Func<CliffEdge, int> amount, int sign)
    {
        var map = edit.Map;
        // each cell's share: its first side in the line, the largest half amount of its edges on that side
        var share = new Dictionary<MapPos, (int Side, int Half)>();
        var order = new List<MapPos>();
        foreach (var e in edges)
        {
            if (!map.InMap(e.High) || !map.InMap(e.Low) || HexGrid.Distance(e.High, e.Low) != 1) continue;
            int half = (amount(e) + 1) / 2;
            Take(e.High, +sign, half);
            Take(e.Low, -sign, half);
        }
        void Take(MapPos c, int side, int half)
        {
            if (!share.TryGetValue(c, out var s))
            {
                share[c] = (side, half);
                order.Add(c);
            }
            else if (s.Side == side && half > s.Half) share[c] = (side, half);
        }
        if (order.All(c => share[c].Half == 0)) return 0;

        // each side's field: from its moved cells' vertices outwards on the vertex grid, every vertex taking its nearest cell's
        // share, less and less with the distance, over as many cells as keep the change from one cell to the next within
        // FollowStep
        int most = order.Max(c => share[c].Half);
        int reach = 4 * Math.Max(Math.Max(radius, 1), (most + FollowStep - 1) / FollowStep);
        // (the side that rises and the side that sinks: the high and the low side when raising, the other way round when
        // flattening)
        var up = Field(map, order.Where(c => share[c].Side > 0).Select(c => (c, share[c].Half)), reach);
        var down = Field(map, order.Where(c => share[c].Side < 0).Select(c => (c, share[c].Half)), reach);

        // the two fields blended by how near each side is: a moved cell's own vertices take their side alone, so the wall
        // stands on the line at its whole height; past the line's ends, where both sides are about as near, they cancel out
        var offset = new Dictionary<FinePos, int>();
        foreach (var v in up.Keys.Union(down.Keys))
        {
            bool u = up.TryGetValue(v, out var fu), d = down.TryGetValue(v, out var fd);
            double wu = u ? Weight(fu.Dist, d ? fd.Dist : int.MaxValue) : 0;
            offset[v] = (int)Math.Round((u ? wu * fu.Value : 0) - (d ? (1 - wu) * fd.Value : 0));
        }

        int changed = 0;
        foreach (var (v, o) in offset.OrderBy(p => p.Key.Y * map.VertexWidth + p.Key.X))
        {
            if (o == 0) continue;
            edit.SetHeight(v, map.HeightAt(v) + o);
            changed++;
        }
        return changed;
    }
}

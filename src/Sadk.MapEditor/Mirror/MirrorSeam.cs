using Core.Game.Editing;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Mirror;

/// <summary>
/// The seam a mirror smooths (docs/remake/map-editor.md §3.4, the heights' row; <see cref="MirrorRows.Seam"/>): where a copy's heights
/// meet the ground beside its part (the original part, another copy, a cell without a partner, or the ground around a part turned
/// over), a turned copy meets with a step, since its edge comes from another edge of the original. The heights within a number of
/// cells of every such border are blended towards their mean over the vertices around them (a box of the band's width on the vertex
/// grid, summed through a table of running sums, so a wide band on a large map stays quick), fully at the border and fading out to
/// its edge (a smoothstep), so the step becomes a slope and the ground beyond the band stays as it is. A mirror's copy meets its
/// original without a step, and the blend only softens the ground along its line. The remake's own: the original editor has no
/// mirror.
/// </summary>
[ModApi(Since = "0.3")]
public static class MirrorSeam
{
    /// <summary>
    /// The vertex steps a cell spans (a cell's sample vertex every fourth vertex, map-format.md §5.2): a band of <c>n</c> cells is
    /// <c>4 n</c> vertices wide on each side of the border.
    /// </summary>
    public static int StepsPerCell { get; set; } = 4;

    /// <summary>
    /// Smooths the seams of the copies put down, inside the open edit; returns how many heights changed.
    /// </summary>
    /// <param name="edit">the world in set-up mode, with an edit open and the copies' heights put down</param>
    /// <param name="copies">the copies whose borders are smoothed</param>
    /// <param name="cells">how far from a border the heights blend, in cells; 0 smooths nothing</param>
    public static int Smooth(MapEditing edit, IReadOnlyList<MirrorCopy> copies, int cells)
    {
        if (cells <= 0 || copies.Count == 0) return 0;
        var map = edit.Map;
        int w = map.VertexWidth, h = map.VertexHeight;
        int Index(FinePos v) => v.Y * w + v.X;
        // the part each vertex belongs to: a copy's index, or −1 for the ground no copy writes
        var part = new int[w * h];
        Array.Fill(part, -1);
        for (int k = 0; k < copies.Count; k++)
            foreach (var (t, _) in copies[k].Vertices)
                if (map.InVertexGrid(t)) part[Index(t)] = k;
        int reach = cells * StepsPerCell;
        // the distance of each vertex from the nearest border between two parts, one of them a copy (breadth first, up to reach)
        var distance = new int[w * h];
        Array.Fill(distance, int.MaxValue);
        var queue = new Queue<FinePos>();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var v = new FinePos(x, y);
                int p = part[Index(v)];
                for (int dir = 0; dir < 6; dir++)
                {
                    var n = HexGrid.Step(v, dir);
                    if (!map.InVertexGrid(n) || part[Index(n)] == p || (p < 0 && part[Index(n)] < 0)) continue;
                    distance[Index(v)] = 0;
                    queue.Enqueue(v);
                    break;
                }
            }
        var band = new List<FinePos>();
        while (queue.Count > 0)
        {
            var v = queue.Dequeue();
            band.Add(v);
            int d = distance[Index(v)];
            if (d >= reach) continue;
            for (int dir = 0; dir < 6; dir++)
            {
                var n = HexGrid.Step(v, dir);
                if (!map.InVertexGrid(n) || distance[Index(n)] <= d + 1) continue;
                distance[Index(n)] = d + 1;
                queue.Enqueue(n);
            }
        }
        // the new heights from the heights as the copies left them (the running sums of the vertex grid), then written
        int stride = w + 1;
        var sums = new long[stride * (h + 1)];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                sums[(y + 1) * stride + x + 1] = map.HeightAt(new FinePos(x, y)) + sums[y * stride + x + 1] + sums[(y + 1) * stride + x] - sums[y * stride + x];
        var changed = new List<(FinePos Vertex, int Height)>();
        foreach (var v in band)
        {
            int x0 = Math.Max(0, v.X - reach), x1 = Math.Min(w - 1, v.X + reach);
            int y0 = Math.Max(0, v.Y - reach), y1 = Math.Min(h - 1, v.Y + reach);
            long sum = sums[(y1 + 1) * stride + x1 + 1] - sums[y0 * stride + x1 + 1] - sums[(y1 + 1) * stride + x0] + sums[y0 * stride + x0];
            int count = (x1 - x0 + 1) * (y1 - y0 + 1);
            double t = 1 - distance[Index(v)] / (double)(reach + 1);
            double weight = t * t * (3 - 2 * t);
            int old = map.HeightAt(v);
            int now = (int)Math.Round(old + ((double)sum / count - old) * weight);
            if (now != old) changed.Add((v, now));
        }
        if (changed.Count == 0) return 0;
        using (edit.DeferWater())
            foreach (var (v, height) in changed) edit.SetHeight(v, height);
        return changed.Count;
    }
}

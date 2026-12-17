using Core.Game.Map.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Map;

/// <remarks>
/// <para>
/// The terrain edits of gameplay (ai::map::MapModifier, map-resources.md §3.4): the flag's flattening and the bulldozing's
/// levelling. They write heights directly inside an elevation bracket of their own and grow the elevation dirty rectangle by
/// every vertex whose height changed; the outermost bracket's close announces it (inflated by 16). Water, shore and cliff
/// bits are not refreshed (map-resources.md §3.3).
/// </para>
/// </remarks>
public sealed partial class MapSystem
{
    /// <summary>
    /// <c>NMap::Elevations::GetAverageHeightInRadius</c> S 00675f40 (read 2026-10-16): the truncating integer mean of
    /// <c>max(height, waterLevel)</c> at the sample vertices of the in-map cells of the spiral of <c>radius</c>; 0 when no cell
    /// is in the map.
    /// </summary>
    public int AverageHeightInRadius(MapPos cell, int radius)
    {
        int sum = 0, count = 0;
        // the spiral's cells row by row: a sum does not depend on the order
        for (int y = Math.Max(0, cell.Y - radius); y <= Math.Min(Height - 1, cell.Y + radius); y++)
        {
            var (x0, x1) = HexGrid.RowWithin(cell, radius, y);
            x0 = Math.Max(0, x0);
            x1 = Math.Min(Width - 1, x1);
            for (int x = x0, i = SampleIndex(new MapPos(x0, y)); x <= x1; x++, i += 4)
            {
                count++;
                sum += Math.Max(heights[i], WaterLevel);
            }
        }
        return count != 0 ? sum / count : sum;
    }

    /// <summary>
    /// <c>NMap::Elevations::GetSlopeClassFromHeight</c> S 00675ec0: the slope class (<see cref="SlopeRules.SlopeClass"/>) of the
    /// height at the cell's sample vertex (not clamped to the water level) minus <c>reference</c>.
    /// </summary>
    public int SlopeClassFrom(int reference, MapPos cell) => SlopeRules.SlopeClass(heights[SampleIndex(cell)] - reference);

    /// <summary>
    /// The height at a cell's sample vertex.
    /// </summary>
    public int SampleHeight(MapPos cell) => heights[SampleIndex(cell)];

    int SampleIndex(MapPos c) => 4 * c.Y * VertexWidth + 4 * c.X + 2 * (c.Y & 1);

    /// <summary>
    /// <c>MapModifier::FlattenAroundCell</c> S 00673bd0 (read 2026-10-16; the flag's constructor): inside an elevation bracket,
    /// the vertices of the vertex spiral of radius 1 around the cell's sample vertex (the vertex itself, then vertex ring 1)
    /// that lie in the vertex grid take the sample vertex's height.
    /// </summary>
    public void FlattenAroundCell(MapPos cell)
    {
        if (KeepsGround) return;
        var centre = HexGrid.SampleVertex(cell);
        int target = heights[SampleIndex(cell)];
        elevationDepth++;
        foreach (var v in HexGrid.Spiral(centre, 1)) WriteHeight(v, target);
        CloseElevationBracket();
    }

    /// <summary>
    /// <c>MapModifier::LevelVertexDisk(vertex, h)</c> S 00674100 (read 2026-10-16): inside an elevation bracket, every vertex of
    /// the vertex spiral of radius 2 that lies in the vertex grid takes <c>h</c>, then vertex ring 3 is smoothed
    /// (<see cref="SmoothElevationRing3"/>).
    /// </summary>
    public void LevelVertexDisk(FinePos vertex, int height)
    {
        elevationDepth++;
        foreach (var v in HexGrid.Spiral(vertex, 2)) WriteHeight(v, height);
        SmoothElevationRing3(vertex);
        CloseElevationBracket();
    }

    /// <summary>
    /// <c>MapModifier::SmoothElevationRing3</c> S 00673910 (re-read 2026-10-16 in the disassembly, 00673991..006739f5): the ring
    /// walker starts three vertex steps in direction 4 from <c>vertex</c> and takes three steps in each direction 0..5,
    /// visiting the vertex after every step. A visited vertex inside the grid takes the truncating mean of the in-grid
    /// vertices met by a second walker that starts on it and takes <b>one step in each direction 0..5 without returning</b>:
    /// the six corners of the hexagon whose sixth corner is the ring vertex itself, centred one step away in direction 1 —
    /// not the ring vertex's six neighbours, as map-resources.md §3.4 says. The pass is sequential: a later vertex sees the
    /// already smoothed earlier ones.
    /// </summary>
    void SmoothElevationRing3(FinePos vertex)
    {
        var ring = HexGrid.Step(vertex, 4, 3);
        for (int side = 0; side < 6; side++)
            for (int s = 0; s < 3; s++)
            {
                ring = HexGrid.Step(ring, side);
                if (!InVertexGrid(ring)) continue;
                int sum = 0, count = 0;
                var nb = ring;
                for (int dir = 0; dir < 6; dir++)
                {
                    nb = HexGrid.Step(nb, dir);
                    if (!InVertexGrid(nb)) continue;
                    count++;
                    sum += heights[nb.Y * VertexWidth + nb.X];
                }
                WriteHeight(ring, sum / count);
            }
    }

    /// <summary>
    /// <c>MapModifier::LevelCellToAverageHeight(cell, radius)</c> S 006744f0: the vertex disk of the cell's sample vertex levelled
    /// to <see cref="AverageHeightInRadius"/>, then the construction flags around the cell invalidated.
    /// </summary>
    public void LevelCellToAverageHeight(MapPos cell, int radius)
    {
        if (KeepsGround) return;
        int average = AverageHeightInRadius(cell, radius);
        LevelVertexDisk(HexGrid.SampleVertex(cell), average);
        World.MapBatch.InvalidateConstructionAround(cell, Width, Height);
    }

    /// <summary>
    /// <c>MapModifier::LevelCellToCellHeight(cell, refCell)</c> S 00674560: the vertex disk of the cell's sample vertex levelled
    /// to the height of the reference cell's sample vertex, then the construction flags around the cell invalidated.
    /// </summary>
    public void LevelCellToCellHeight(MapPos cell, MapPos reference)
    {
        if (KeepsGround) return;
        int h = heights[SampleIndex(reference)];
        LevelVertexDisk(HexGrid.SampleVertex(cell), h);
        World.MapBatch.InvalidateConstructionAround(cell, Width, Height);
    }

    // a vertex in the grid takes a height; a change grows the elevation dirty rectangle (MapRect::ExpandToPoint)
    void WriteHeight(FinePos v, int h)
    {
        if (!InVertexGrid(v)) return;
        int i = v.Y * VertexWidth + v.X;
        if (heights[i] == h) return;
        heights[i] = h;
        elevationDirty = elevationDirty.Include(v.X, v.Y);
    }

    // the end of a terrain edit's own bracket: the outermost close flushes (MapModifier_FlushElevationDirtyRect S 00672df0)
    void CloseElevationBracket()
    {
        elevationDepth--;
        if (elevationDepth == 0) FlushElevation();
    }
}

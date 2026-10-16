using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Rendering.Borders;

/// <summary>
/// One territory border post: the cell, its owner and whether it stands in water (a buoy) or on land (a post).
/// </summary>
public readonly record struct BorderPoint(int X, int Y, int Owner, bool Water);

/// <summary>
/// Where the original puts its territory border posts (sadk-resurrected docs/sim/rendering.md §3.8;
/// <c>PlayerBorderPoints::BuildFromMap</c> S 006d8f50, read 2026-10-16): for each player 0..7 every cell whose territory owner
/// is that player and whose grid bit 0x20 (territory border, set by <c>MapCellUpdater::RefreshTerritoryBorderBits</c>
/// S 0067b910) is set, at the cell's sample vertex (<c>TerrainGrid::CellToWorldPos</c> S 00687790: x from vertex
/// <c>(4x + 2·(y odd), 4y)</c>, y its stored height, z the row); list A (the <c>limes</c> posts) when the cell's water bit 0x4
/// is clear, list B (the <c>buoy</c> posts) when set. The original appends the cells in a greedy nearest-neighbour order
/// starting at the last cell of the scan; posts have no rotation, so the order has no visible effect [inferred] and the
/// remake keeps the scan order (rows, then columns).
/// </summary>
public static class TerritoryBorders
{
    /// <summary>
    /// The posts of the cells inside an inclusive cell rectangle (clamped to the map), row by row.
    /// </summary>
    public static IEnumerable<BorderPoint> Points(S2mMap map, GridRect cells)
    {
        var r = cells.Clamp(map.Width, map.Height);
        if (r.IsEmpty || map.Territory.Length < map.Width * map.Height || map.GridStates.Length < map.Width * map.Height) yield break;
        for (int y = r.Y0; y <= r.Y1; y++)
            for (int x = r.X0; x <= r.X1; x++)
            {
                int i = y * map.Width + x;
                int owner = map.Territory[i];
                if (owner is < 0 or >= 8 || (map.GridStates[i] & GridBits.Border) == 0) continue;
                yield return new BorderPoint(x, y, owner, (map.GridStates[i] & GridBits.Water) != 0);
            }
    }
}

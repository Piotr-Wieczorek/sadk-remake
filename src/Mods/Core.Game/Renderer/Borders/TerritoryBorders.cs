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
/// is clear, list B (the <c>buoy</c> posts) when set.
/// <para>
/// The original appends a player's cells in a greedy nearest-neighbour order [known: S 006d8f50]: it starts at the last
/// cell of the scan, then repeatedly takes the remaining cell nearest to the last one taken (squared cell distance, strict
/// <c>&lt;</c>, so the first index wins a tie) and swap-removes it with the last remaining cell. The remake keeps the scan
/// order (rows, then columns) and builds per region (<see cref="BorderLayer"/>), not per player over the whole map. Posts
/// have no rotation and their consumers do not depend on the order (<c>BorderMgr::RenderSet</c> S 006b2ae0 culls by the
/// player's box and fills instances in list order; the buoy's bob is computed from its position), so the order matters
/// only where two posts overlap on screen with blended alpha (<c>border_shader.fx</c>: z-write, alpha blending and alpha test
/// 127, the colour times the fog-of-war alpha): there the first drawn changes the blended pixel. Presentation only.
/// </para>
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

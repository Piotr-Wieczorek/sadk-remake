using Core.Game.Map;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// The cell predicates of the street net that read only the map (<c>ai::game::GameQuery</c>; streets-transport.md §3.1,
/// §3.2). The ones that also read the net (a street on the cell, a flag that may be split) are <see cref="StreetNetSystem"/>'s.
/// A cell outside the map fails every predicate.
/// </summary>
public static class StreetRules
{
    /// <summary>
    /// <c>GameQuery::IsOwnedCellFree_AllowWater(cell, player, allowWater)</c> S 0052f340, the planner's validity test: a
    /// territory cell of the player (water only when allowed, never a border) without deposit 0x80 or footprint 0x100, and
    /// not blocked 0x1 unless water is allowed.
    /// </summary>
    public static bool IsOwnedCellFreeAllowWater(MapSystem map, MapPos cell, int player, bool allowWater)
    {
        if (!map.Query.IsPlayerTerritoryCell(cell, player, allowWater, false)) return false;
        uint bits = map.GridStateAt(cell);
        if (!allowWater && (bits & GridBits.Blocked) != 0) return false;
        return (bits & (GridBits.Deposit | GridBits.Building)) == 0;
    }

    /// <summary>
    /// <c>Map_IsShallowWaterCell</c> S 0052e550: <c>0 &lt; waterLevel − height(centre vertex) &lt;= maxDepth</c>
    /// (<c>cfg_setMaxWaterStreetWaterDepth</c>).
    /// </summary>
    public static bool IsShallowWaterCell(MapSystem map, MapPos cell, int maxDepth)
    {
        int depth = map.WaterLevel - map.HeightAt(cell.SampleVertex);
        return depth > 0 && depth <= maxDepth;
    }

    /// <summary>
    /// <c>GameQuery::IsHarborExitTransition(from, to)</c> S 0052e3c0, the endpoint test of a sea street: both cells in the map
    /// and the step goes harbour (0x2000) → exit (0x4000), exit → exit or exit → harbour.
    /// </summary>
    public static bool IsHarborExitTransition(MapSystem map, MapPos from, MapPos to)
    {
        if (!map.InMap(to) || !map.InMap(from)) return false;
        uint f = map.GridStateAt(from), t = map.GridStateAt(to);
        bool fromHarbour = (f & GridBits.Harbour) != 0, fromExit = (f & GridBits.HarbourExit) != 0;
        bool toHarbour = (t & GridBits.Harbour) != 0, toExit = (t & GridBits.HarbourExit) != 0;
        return (fromHarbour && toExit) || (fromExit && toExit) || (fromExit && toHarbour);
    }
}

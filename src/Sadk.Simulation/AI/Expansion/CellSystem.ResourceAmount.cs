using Core.Game.AI.Expansion;
using Core.Game.Map;

namespace Core.Game.AI;

/// <remarks>
/// <para>
/// The economy's read of the shared low-res resource map (ai-player.md §3.2 CellClearing, §3.9 foresters).
/// </para>
/// </remarks>
public sealed partial class CellSystem
{
    /// <summary>
    /// <c>CellSystem::GetResourceAmountForCell(cell, good)</c> S 0058a990 (read 2026-10-16): the low-res resource element at the
    /// AI cell's own coordinates (16 x 16 map cells), <see cref="ResourceMapElements.GetAmount"/> of the resource for the continent
    /// of the cell's centre and source kind 2 (resource objects on the map). A centre or element off the grids (a fault in the
    /// original) gives 0.
    /// </summary>
    public int GetResourceAmountForCell(AiCell cell, int resource)
    {
        var low = Player.System.LowResResourceMap;
        var map = Player.Map;
        if (!low.IsValid(cell.Pos) || !map.InMap(cell.Centre)) return 0;
        return low.At(cell.Pos).GetAmount(Player.System, resource, map.ContinentAt(cell.Centre), 2);
    }
}

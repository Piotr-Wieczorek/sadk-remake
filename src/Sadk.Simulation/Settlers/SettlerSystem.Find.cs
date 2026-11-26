using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <remarks>
/// <para>
/// The searches of the settler lists by cell that the map scripts' NPC bindings use (lua-runtime.md §3.6 "Settlers / NPCs").
/// </para>
/// </remarks>
public sealed partial class SettlerSystem
{
    /// <summary>
    /// <c>NSettlers::System::FindNpcAtCellWithProperty</c> S 00654390 [known]: the first NPC of the NPC list (creation order) whose
    /// movement cell is <paramref name="cell"/> and whose profession's id (<c>Settler::GetPropertyId</c> S 00656830, +0x58) is
    /// <paramref name="professionId"/>; null for none. The owner is the caller's test.
    /// </summary>
    public Npc? FindNpcAt(MapPos cell, int professionId)
    {
        foreach (var s in lists[(int)SettlerType.Npc])
            if (s is Npc npc && npc.Cell == cell && npc.Profession.Id == professionId) return npc;
        return null;
    }

    /// <summary>
    /// <c>NSettlers::System::FindNearestSettlerWithinRadius</c> S 00654720 [known]: the settler nearest to
    /// <paramref name="cell"/> by hex distance from its movement cell, at most <paramref name="radius"/> away, over the six lists
    /// in type order 0..5, each in creation order (<c>FindNearestSettlerInVector</c> S 00654550: only a strictly nearer one
    /// replaces the best, so the first found wins a tie); null for none.
    /// </summary>
    public Settler? FindNearest(MapPos cell, int radius)
    {
        Settler? best = null;
        int bestDistance = -1;
        foreach (var s in All)
        {
            int d = HexGrid.Distance(s.Cell, cell);
            if (d <= radius && (d < bestDistance || bestDistance == -1))
            {
                bestDistance = d;
                best = s;
            }
        }
        return best;
    }
}

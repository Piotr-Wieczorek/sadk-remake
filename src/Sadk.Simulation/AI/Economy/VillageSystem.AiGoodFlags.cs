using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The good-flag setter the computer player calls (ai-player.md §3.9 GoodsArrangement), beside the toggle of command 0x2001e.
/// </para>
/// </remarks>
public sealed partial class VillageSystem
{
    /// <summary>
    /// <c>Building_SetGoodFlagEnabled(building, good, enabled)</c> S 00557630: the flag of the good (after the second-carrier
    /// redirect of <c>GoodFlags::GetOrCreateFlag</c> S 00563980, <see cref="GoodFlagKey"/>; a missing entry is made) set to the
    /// value; disabling also runs the ordering component's re-sync (<c>OnGoodFlagChanged</c> S 00563f00), which does nothing
    /// while the building is a construction site. Unlike <see cref="ToggleGoodFlag"/> it sets rather than flips, and writing a
    /// disabled flag again still re-syncs.
    /// </summary>
    public void SetGoodFlag(Building b, RegistryEntry good, bool enabled)
    {
        var key = GoodFlagKey(b, good);
        bool changed = b.GoodFlags.GetValueOrDefault(key) != enabled || !b.GoodFlags.ContainsKey(key);
        b.GoodFlags[key] = enabled;
        if (changed) World.Emit(new GoodFlagChanged(b.Id, key, enabled));
        if (!enabled && b.Finished) KeepStock(b);
    }

    /// <summary>
    /// <c>NVillage::System::FindCompletedBuildingOfPlayerInList20</c> S 00558730: the first building of the depot list (+0x20,
    /// in list order) owned by the player and no longer a construction site; null for none.
    /// </summary>
    public Building? FindCompletedDepotOf(int player)
    {
        foreach (var b in DepotBuildings)
            if (b.Owner == player && b.Finished) return b;
        return null;
    }
}

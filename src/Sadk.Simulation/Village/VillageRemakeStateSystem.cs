using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// The buildings' state that the original does not save (its <c>VillageBuilding</c> record, <see cref="Building.Save"/>, ends
/// with <c>markedOutsideTerritory</c>), as an extension section of the remake (save-format.md §3.8): per building
/// <c>Hitpoints+0x10</c> <c>lastRegenTick</c> and, for a sacrifice building (working mode 9), <c>VillageSacrifice.freeTicket</c>
/// and <c>.targetPlayer</c> (quests-sacrifices-stats.md §7), so that a loaded game continues as the uninterrupted one. A save
/// without it (the original's) keeps the constructor's values, as the original's load does: <c>lastRegenTick</c> 0 makes the
/// first regeneration step due at once, the sacrifice has no free ticket and no target. The system has no tick of its own.
/// </summary>
[SimSystem(SystemId, After = "core.game.village", Before = "core.game.streetnet")]
[SaveSection(SavePart.Extension)]
public sealed class VillageRemakeStateSystem : SimSystem, ISaveSection
{
    /// <summary>
    /// The system's id, also the key of its extension section.
    /// </summary>
    public const string SystemId = "core.game.village.remakestate";

    VillageSystem? Village => World.TryGetSystem<VillageSystem>(out var village) ? village : null;

    /// <summary>
    /// The remake's record (tag <c>Remake Buildings</c> v0): the count, then per building in vector order its id,
    /// <c>lastRegenTick</c>, whether it is a sacrifice building and, when it is, the free ticket and the target player.
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Remake Buildings", 0);
        var buildings = Village?.Buildings ?? Array.Empty<Building>();
        w.Count(buildings.Count);
        foreach (var b in buildings)
        {
            w.Unique(b.Id);
            w.Int32(b.LastRegenTick);
            bool sacrifice = b.Definition.Production.WorkingMode == BuildingWorkingMode.Sacrifice;
            w.Bool(sacrifice);
            if (!sacrifice) continue;
            w.Bool(b.Sacrifice.FreeTicket);
            w.Int32(b.Sacrifice.TargetPlayer);
        }
    }

    public void Load(SaveReader r, SaveLoad load)
    {
        r.Section("Remake Buildings", 0);
        var village = Village;
        // the id record (12 + 8), the tick (4), the flag (4)
        for (int n = r.Count(28); n > 0; n--)
        {
            var id = r.Unique();
            int lastRegenTick = r.Int32();
            bool sacrifice = r.Bool();
            bool freeTicket = sacrifice && r.Bool();
            int targetPlayer = sacrifice ? r.Int32() : -1;
            if (village?.ById(id) is not { } b)
            {
                load.Warn($"the building {id} of the remake's building state is not in the village");
                continue;
            }
            b.LastRegenTick = lastRegenTick;
            if (!sacrifice) continue;
            b.Sacrifice.FreeTicket = freeTicket;
            b.Sacrifice.TargetPlayer = targetPlayer;
        }
    }
}

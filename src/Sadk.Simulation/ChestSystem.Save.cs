using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// The chests' section, the last of the logic part, after the sacrifices' (<c>GameFile_SaveLogic</c> S 005a9ec0 item 13;
/// quests-sacrifices-stats.md §7). [TODO] S 0052d200: the chest records are not ported (the system has none), so the
/// section always writes the empty table.
/// </summary>
[SaveSection(SavePart.Logic, After = "core.game.sacrifices")]
public sealed partial class ChestSystem : ISaveSection
{
    /// <summary>
    /// <c>LogicChestSystem::Save</c> S 0052d200: the tag <c>Logic ChestSystem</c> v1, initialised (<c>SetInitialized</c> at the
    /// set-up, <c>InitSubsystems</c> S 00527f70: 1), the chest count (0), enabled (1 from the constructor).
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Logic ChestSystem", 1);
        w.Bool(true);
        w.Count(0);
        w.Bool(true);
    }

    /// <summary>
    /// <c>LogicChestSystem::Load</c> S 0052d600: <c>enabled</c> from version 1. The chests of a save (<c>Logic Chest</c> v0:
    /// unique, cell, owner, content kind, kind 1 a good and its count else one value, the open progress; S 005393e0) are read
    /// and dropped with a warning.
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        int v = r.Section("Logic ChestSystem", 0, 1);
        r.Bool();
        int n = r.Count(48);
        for (int i = 0; i < n; i++)
        {
            r.Section("Logic Chest", 0);
            r.Unique();
            r.Cell();
            r.Int32();
            if (r.Int32() == 1) r.Bytes(8);
            else r.UInt32();
            r.Int32();
        }
        if (n > 0) load.Warn($"the save's {n} chests are not kept: the chests are not built");
        if (v >= 1) r.Bool();
    }
}

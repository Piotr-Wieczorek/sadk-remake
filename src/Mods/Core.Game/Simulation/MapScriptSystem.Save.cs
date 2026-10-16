using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// The map script's two sections, after the statistics' (<c>GameFile_SaveLogic</c> S 005a9ec0 items 10 and 11): the script's
/// value store (<c>GameScript</c>) and the quest table (<c>Logic Quests</c>, quests-sacrifices-stats.md §7). The remake's
/// script host and quest table are not built: the store is empty and the 40 slots are unused.
/// <para>
/// A gap against the original: in the victory modes other than 5 the original's victory code fills quest slot 0 at tick 0
/// (<c>!VictoryCond_&lt;mode&gt;</c>, visible) and keeps its text and flags for the local player (quests-sacrifices-stats.md
/// §3.1.4); the remake keeps no local-player state in the simulation (sim-boundary.md §10) and writes slot 0 unused.
/// </para>
/// </summary>
[SaveSection(SavePart.Logic, After = "core.game.statistics")]
public sealed partial class MapScriptSystem : ISaveSection
{
    /// <summary>
    /// The quest slots (<c>NLogic::Quests</c>, 40 of 0x58 bytes, S 00536200).
    /// </summary>
    public static int QuestSlots => 40;

    /// <summary>
    /// <c>GameScript_Store</c> S 005b0f30: the tag <c>GameScript</c> v0, the script thread's byte (<c>GameScript_InitMapScript</c>
    /// S 005b2720 sets it at every world build, with or without a script file: 1), the script path (empty: no script runs), the
    /// store's count (0). Then <c>NLogic::Quests::Store</c> S 00535ef0: the tag <c>Logic Quests</c> v3,
    /// initialised (<c>Quests::Reset</c> at the set-up sets it), the count 40, and each slot as <c>Quest::ctor</c> S 00536160
    /// leaves it (<c>Logic Quest</c> v5: kind 2, empty id, not finished, not failed, marker (−1, −1), empty text, not visible,
    /// start tick 0, text tick 0; <c>Quest::Store</c> S 00536000).
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("GameScript", 0);
        w.Bool(true);
        w.String("");
        w.Count(0);
        w.Section("Logic Quests", 3);
        w.Bool(true);
        w.Int32(QuestSlots);
        for (int i = 0; i < QuestSlots; i++)
        {
            w.Section("Logic Quest", 5);
            w.Int32(2);
            w.String("");
            w.Bool(false);
            w.Bool(false);
            w.Cell(MapPos.None);
            w.String("");
            w.Bool(false);
            w.UInt32(0);
            w.UInt32(0);
        }
    }

    /// <summary>
    /// The load of both (<c>GameScript</c> S 005b1fe0, <c>Quests::Load</c> S 00535f40 for version 3, <c>Quest::Load</c>
    /// S 00536090 for version 5): read and dropped; a store with values and quests other than the victory quest are reported,
    /// since nothing here keeps them.
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        r.Section("GameScript", 0);
        r.Bool();
        string path = r.String();
        int values = r.Count(8);
        for (int i = 0; i < values; i++)
        {
            r.String();
            r.Int32();
        }
        if (values > 0 || path.Length > 0) load.Warn($"the script store of '{path}' ({values} values) is not kept: the script host is not built");
        r.Section("Logic Quests", 3);
        r.Bool();
        int count = r.Int32();
        if (count < 0 || count > QuestSlots) throw r.Fail($"{count} quests; the table has {QuestSlots} slots");
        int used = 0;
        for (int i = 0; i < count; i++)
        {
            r.Section("Logic Quest", 5);
            int kind = r.Int32();
            r.String();
            r.Bool();
            r.Bool();
            r.Cell();
            r.String();
            r.Bool();
            r.UInt32();
            r.UInt32();
            if (kind != 2 && i > 0) used++;
        }
        if (used > 0) load.Warn($"{used} quests of the save are not kept: the quest table is not built");
    }
}

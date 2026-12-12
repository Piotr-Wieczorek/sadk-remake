using Core.Game.Victory;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <summary>
/// The map script's two sections, after the statistics' (<c>GameFile_SaveLogic</c> S 005a9ec0 items 10 and 11): the script's
/// value store (<c>GameScript</c>) and the quest table (<c>Logic Quests</c>, quests-sacrifices-stats.md §7), written from the
/// script host's save hook (<see cref="CaptureSection"/>) and given back to it (<see cref="RestoreSection"/>) in the post-load,
/// after the top-level chunk ran again (the <see cref="WorldBuildPhase.MapScript"/> phase) and before <c>onLoaded</c> (the
/// <see cref="WorldBuildPhase.Loaded"/> phase), as the original's load does (save-format.md §3.8).
/// </summary>
[SaveSection(SavePart.Logic, After = "core.game.statistics")]
public sealed partial class MapScriptSystem : ISaveSection
{
    GameScriptSection? loadedSection;

    /// <summary>
    /// <c>GameScript_Store</c> S 005b0f30: the tag <c>GameScript</c> v0, the script thread's flag (S 0088b314), the script path,
    /// the count and the entries in key order. Then <c>NLogic::Quests::Store</c> S 00535ef0: the tag <c>Logic Quests</c> v3, the
    /// initialised flag (<c>Quests::Reset</c> at the set-up sets it), the slot count, and each slot (<c>Quest::Store</c>
    /// S 00536000, <c>Logic Quest</c> v5) in the field order of <see cref="QuestSlotState"/>: kind, id, finished, failed, marker,
    /// text, visible, start tick, text tick.
    /// </summary>
    public void Save(SaveWriter w)
    {
        var section = CaptureSection();
        w.Section("GameScript", 0);
        w.Bool(section.EventsEnabled);
        w.String(section.ScriptPath);
        w.Count(section.Data.Count);
        foreach (var (key, value) in section.Data)
        {
            w.String(key);
            w.Int32(value);
        }
        w.Section("Logic Quests", 3);
        w.Bool(true);
        w.Int32(section.Quests.Count);
        foreach (var q in section.Quests)
        {
            w.Section("Logic Quest", 5);
            w.Int32(q.Kind);
            w.String(q.Id);
            w.Bool(q.Finished);
            w.Bool(q.Failed);
            w.Cell(q.Marker);
            w.String(q.Text);
            w.Bool(q.Visible);
            w.UInt32(unchecked((uint)q.StartTick));
            w.UInt32(unchecked((uint)q.TextChangedTick));
        }
        SaveCode(w);
    }

    /// <summary>
    /// The load of both (<c>GameScript_Load</c> S 005b2780, <c>Quests::Load</c> S 00535f40 for version 3, <c>Quest::Load</c>
    /// S 00536090 for version 5), kept for the post-load.
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        r.Section("GameScript", 0);
        bool events = r.Bool();
        string path = r.String();
        var data = new List<(string, int)>();
        for (int n = r.Count(8); n > 0; n--) data.Add((r.String(), r.Int32()));
        r.Section("Logic Quests", 3);
        r.Bool();
        int count = r.Int32();
        if (count < 0 || count > 0x1000) throw r.Fail($"{count} quests");
        var quests = new List<QuestSlotState>(count);
        for (int i = 0; i < count; i++)
        {
            r.Section("Logic Quest", 5);
            int kind = r.Int32();
            string id = r.String();
            bool finished = r.Bool(), failed = r.Bool();
            var marker = r.Cell();
            string text = r.String();
            bool visible = r.Bool();
            int start = unchecked((int)r.UInt32()), changed = unchecked((int)r.UInt32());
            quests.Add(new QuestSlotState(kind, id, finished, failed, marker, text, visible, start, changed));
        }
        loadedSection = new GameScriptSection(events, path, data, quests);
        LoadCodeState(r);
    }

    /// <summary>
    /// The store and the quest slots given back to the script host (<see cref="RestoreSection"/>, which announces the slots in
    /// use).
    /// </summary>
    public void PostLoad(SaveLoad load)
    {
        if (loadedSection is { } section) RestoreSection(section);
        loadedSection = null;
        RestoreCode(load);
    }

    /// <summary>
    /// The script-owned state for the full state hash, in the save's order (<c>GameScript_Store</c> S 005b0f30): the flag,
    /// the path, the store in key order, the quest slots, less what the victory condition's local outcome writes for this
    /// machine's player alone (<see cref="VictorySystem.LocalOutcome"/>). The original's net checksum takes none of it.
    /// Last the C# script's own (<see cref="WriteChecksum"/>).
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        w.Bool(EventsEnabled);
        w.String(ScriptPath);
        w.Int32(Data.Count);
        foreach (var (key, value) in Data)
        {
            w.String(key);
            w.Int32(value);
        }
        Quests.WriteState(w, World.TryGetSystem<VictorySystem>(out var victory) ? victory.LocalOutcome : LocalOutcomeWrites.None);
        WriteChecksum(w);
    }
}

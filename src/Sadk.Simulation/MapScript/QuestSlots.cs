using Core.Game.Victory;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <summary>
/// One quest slot (<c>NLogic::Quest</c>, 0x58 bytes; quests-sacrifices-stats.md §2.1, lua-runtime.md §2.5). The engine
/// interprets only <see cref="Kind"/>, <see cref="Finished"/> and <see cref="Failed"/>; the rest is data for the UI and the
/// script.
/// </summary>
[ModApi]
public sealed class QuestSlot
{
    /// <summary>
    /// The slot's index 0..39.
    /// </summary>
    public int Index { get; init; }

    /// <summary>
    /// +0x04: 0 main quest, 1 sub quest (any value but 0 and 2 counts as a sub quest), 2 unused.
    /// </summary>
    public int Kind { get; internal set; } = QuestSlots.Unused;

    /// <summary>
    /// +0x08: the quest's name, a text key.
    /// </summary>
    public string Id { get; internal set; } = "";

    /// <summary>
    /// +0x24.
    /// </summary>
    public bool Finished { get; internal set; }

    /// <summary>
    /// +0x25.
    /// </summary>
    public bool Failed { get; internal set; }

    /// <summary>
    /// +0x28: the marker's cell, (−1, −1) for none.
    /// </summary>
    public MapPos Marker { get; internal set; } = MapPos.None;

    /// <summary>
    /// +0x30: the progress text.
    /// </summary>
    public string Text { get; internal set; } = "";

    /// <summary>
    /// +0x4c: shown in the quest lines and the quest log.
    /// </summary>
    public bool Visible { get; internal set; }

    /// <summary>
    /// +0x50: the tick of the last text change.
    /// </summary>
    public int TextChangedTick { get; internal set; }

    /// <summary>
    /// +0x54: the tick the slot was filled.
    /// </summary>
    public int StartTick { get; internal set; }

    /// <summary>
    /// The slot is in use (<c>kind != 2</c>).
    /// </summary>
    public bool InUse => Kind != QuestSlots.Unused;

    /// <summary>
    /// The slot's state as the event carries it.
    /// </summary>
    public QuestChanged ToEvent() => new(Index, Kind, Id, Finished, Failed, Marker, Text, Visible, StartTick, TextChangedTick);
}

/// <summary>
/// The 40 quest slots (<c>NLogic::Quests</c> S 00536200, 0xdc8 bytes; quests-sacrifices-stats.md §2.1, §3.1.1): filled by map
/// scripts through <c>logic.q_*</c> and, in every win condition but 5, slot 0 by the victory code. Every change raises
/// <see cref="QuestChanged"/>. Saved with the map script's section (save-format.md §3.3 item 11).
/// </summary>
[ModApi]
public sealed class QuestSlots
{
    /// <summary>
    /// The number of slots (the bound of every <c>q_*</c> binding, <c>&lt; 0x28</c>, S 005b1670).
    /// </summary>
    public static int Count => 40;

    /// <summary>
    /// The kind of an unused slot.
    /// </summary>
    public static int Unused => 2;

    readonly QuestSlot[] slots = Enumerable.Range(0, Count).Select(i => new QuestSlot { Index = i }).ToArray();

    public QuestSlot this[int index] => slots[index];

    public IReadOnlyList<QuestSlot> All => slots;

    /// <summary>
    /// <c>initialized</c> (+0x04): set by <see cref="Reset"/>.
    /// </summary>
    public bool Initialized { get; private set; }

    /// <summary>
    /// Whether <paramref name="index"/> names a slot (<c>(unsigned) index &lt; 40</c>).
    /// </summary>
    public static bool IsSlot(int index) => (uint)index < (uint)Count;

    /// <summary>
    /// <c>Quests::Reset</c> S 005363f0 (from <c>InitSubsystems</c>): every used slot freed, then <see cref="Initialized"/> set.
    /// </summary>
    public void Reset()
    {
        foreach (var s in slots)
            if (s.InUse)
            {
                s.Kind = Unused;
                s.Id = "";
            }
        Initialized = true;
    }

    /// <summary>
    /// <c>Quests::SetQuest</c> S 00536430 → <c>Quest::Init</c> S 00536330: kind, id, both flags cleared, marker, visible, both tick
    /// stamps; the text is <b>not</b> cleared. No test of the index or the slot's kind (the bindings test them).
    /// </summary>
    public void SetQuest(int index, string id, int kind, MapPos marker, bool visible, int tick, World world)
    {
        var s = slots[index];
        s.Kind = kind;
        s.Id = id;
        s.Finished = false;
        s.Failed = false;
        s.Marker = marker;
        s.Visible = visible;
        s.StartTick = tick;
        s.TextChangedTick = tick;
        world.Emit(s.ToEvent());
    }

    /// <summary>
    /// <c>Quests::ClearQuestSlot</c> S 00536310: kind 2 and the id cleared; every other field keeps its value.
    /// </summary>
    public void Clear(int index, World world)
    {
        var s = slots[index];
        s.Kind = Unused;
        s.Id = "";
        world.Emit(s.ToEvent());
    }

    /// <summary>
    /// <c>Quest::SetText</c> S 00536390: only a different text is stored, with the tick of the change.
    /// </summary>
    public void SetText(int index, string text, int tick, World world)
    {
        var s = slots[index];
        if (s.Text == text) return;
        s.Text = text;
        s.TextChangedTick = tick;
        world.Emit(s.ToEvent());
    }

    /// <summary>
    /// Sets a flag field and raises the event when it changed (the victory code's <c>SetFinished</c> S 0053a730 and
    /// <c>SetFailed</c> S 0053a750, with the visibility).
    /// </summary>
    public void Set(int index, World world, bool? finished = null, bool? failed = null, bool? visible = null)
    {
        var s = slots[index];
        bool changed = false;
        if (finished is { } f && s.Finished != f) { s.Finished = f; changed = true; }
        if (failed is { } x && s.Failed != x) { s.Failed = x; changed = true; }
        if (visible is { } v && s.Visible != v) { s.Visible = v; changed = true; }
        if (changed) world.Emit(s.ToEvent());
    }

    /// <summary>
    /// The scenario victory's "hide all" S 00535fd0: every used slot invisible.
    /// </summary>
    public void HideAll(World world)
    {
        foreach (var s in slots)
            if (s.InUse) Set(s.Index, world, visible: false);
    }

    /// <summary>
    /// <c>ai::game::GameQuery::AreAllMainQuestsFinished</c> S 0052da20: no slot of kind 0 is unfinished (a table without main
    /// quests counts as finished).
    /// </summary>
    public bool AreAllMainQuestsFinished() => slots.All(s => s.Kind != 0 || s.Finished);

    /// <summary>
    /// <c>ai::game::GameQuery::IsAnyMainQuestFailed</c> S 0052da60: a slot of kind 0 has failed.
    /// </summary>
    public bool IsAnyMainQuestFailed() => slots.Any(s => s.Kind == 0 && s.Failed);

    /// <summary>
    /// The slots in the save's order (<c>Quest::Store</c> S 00536000): kind, id, finished, failed, marker, text, visible, start
    /// tick, text tick; without the values <paramref name="perMachine"/> names, which the local outcome of the victory
    /// condition writes for this machine's player alone.
    /// </summary>
    public void WriteState(ChecksumWriter w, LocalOutcomeWrites perMachine = LocalOutcomeWrites.None)
    {
        w.Bool(Initialized);
        foreach (var s in slots)
        {
            bool outcome = s.Index == 0 && (perMachine & LocalOutcomeWrites.VictoryQuest) != 0;
            w.Int32(s.Kind);
            w.String(s.Id);
            if (!outcome)
            {
                w.Bool(s.Finished);
                w.Bool(s.Failed);
            }
            w.Int32(s.Marker.X);
            w.Int32(s.Marker.Y);
            if (!outcome) w.String(s.Text);
            if (!outcome && (perMachine & LocalOutcomeWrites.QuestVisibility) == 0) w.Bool(s.Visible);
            w.Int32(s.StartTick);
            if (!outcome) w.Int32(s.TextChangedTick);
        }
    }
}

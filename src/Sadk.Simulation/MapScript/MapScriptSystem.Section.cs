using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <summary>
/// The map script's save section as data (save-format.md §3.3 items 10 and 11; lua-runtime.md §7): the event flag, the
/// script path, the <c>sd_</c> store in key order, and the 40 quest slots in the order <c>Quest::Store</c> S 00536000 writes them.
/// </summary>
/// <param name="EventsEnabled">Flag S 0088b314.</param>
/// <param name="ScriptPath">The script path (the loader reads it into a temporary and ignores it).</param>
/// <param name="Data">The store's entries in byte-wise key order.</param>
/// <param name="Quests">The 40 slots.</param>
public sealed record GameScriptSection(bool EventsEnabled, string ScriptPath, IReadOnlyList<(string Key, int Value)> Data,
    IReadOnlyList<QuestSlotState> Quests);

/// <summary>
/// One quest slot as <c>Quest::Store</c> S 00536000 writes it: kind, id, finished, failed, marker, text, visible, start tick,
/// text tick.
/// </summary>
public sealed record QuestSlotState(int Kind, string Id, bool Finished, bool Failed, MapPos Marker, string Text, bool Visible,
    int StartTick, int TextChangedTick);

/// <remarks>
/// <para>
/// The hook for the save (lua-runtime.md §7): GameScript_Store S 005b0f30 and GameScript_Load S 005b2780 as data. A load runs
/// the script's top-level chunk again (the MapScript build phase), then restores this section with the logic part, then
/// onLoaded (the Loaded phase); onStarted does not run again.
/// </para>
/// </remarks>
public sealed partial class MapScriptSystem
{
    /// <summary>
    /// The section as <c>GameScript_Store</c> S 005b0f30 writes it: flag, path, count, the entries in key order; then the quest
    /// slots.
    /// </summary>
    public GameScriptSection CaptureSection() => new(EventsEnabled, ScriptPath,
        Data.Select(kv => (kv.Key, kv.Value)).ToList(),
        Quests.All.Select(s => new QuestSlotState(s.Kind, s.Id, s.Finished, s.Failed, s.Marker, s.Text, s.Visible, s.StartTick, s.TextChangedTick)).ToList());

    /// <summary>
    /// <c>GameScript_Load</c> S 005b2780: the flag read into S 0088b314, the path ignored, every entry assigned with
    /// <c>store[key] = value</c>: the store is <b>not</b> emptied, so values the top-level chunk set under keys the save lacks
    /// survive. Then the quest slots, each replaced whole (<c>Quest::Load</c>), with a <see cref="QuestChanged"/> per slot in use.
    /// </summary>
    public void RestoreSection(GameScriptSection section)
    {
        EventsEnabled = section.EventsEnabled;
        foreach (var (key, value) in section.Data) Data[key] = value;
        for (int i = 0; i < QuestSlots.Count && i < section.Quests.Count; i++)
        {
            var q = section.Quests[i];
            var s = Quests[i];
            s.Kind = q.Kind;
            s.Id = q.Id;
            s.Finished = q.Finished;
            s.Failed = q.Failed;
            s.Marker = q.Marker;
            s.Text = q.Text;
            s.Visible = q.Visible;
            s.StartTick = q.StartTick;
            s.TextChangedTick = q.TextChangedTick;
            if (s.InUse) World.Emit(s.ToEvent());
        }
    }
}

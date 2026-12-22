namespace Sadk.Engine.Simulation;

/// <summary>
/// A quest slot changed (sim-boundary.md §5.1, players group; quests-sacrifices-stats.md §2.1): filled, freed, finished,
/// failed, reset, hidden or given a new progress text, by a map script's <c>logic.q_*</c> or by the victory code (slot 0).
/// It carries the slot's whole state after the change, so the quest panel and the quest log need no view.
/// </summary>
/// <param name="Slot">The slot 0..39.</param>
/// <param name="Kind">0 main quest, 1 (or any other value but 2) sub quest, 2 unused.</param>
/// <param name="Id">The quest's name: a text key of the map (<c>C01_Q01</c>) or of the game (<c>!VictoryCond_1</c>).</param>
/// <param name="Finished">The finished flag.</param>
/// <param name="Failed">The failed flag.</param>
/// <param name="Marker">The quest marker's cell, <see cref="MapPos.None"/> for none.</param>
/// <param name="Text">The progress text (a text key when it starts with <c>!</c>; <c>invalid</c> means none).</param>
/// <param name="Visible">Shown in the quest lines and the quest log.</param>
/// <param name="StartTick">The tick the slot was filled (<c>Quest +0x54</c>): the order of the quest lines and the quest log.</param>
/// <param name="TextTick">The tick of the last text change (<c>Quest +0x50</c>): a quest line changed in the last 10 ticks is
/// drawn active again.</param>
[ModApi]
public sealed record QuestChanged(int Slot, int Kind, string Id, bool Finished, bool Failed, MapPos Marker, string Text, bool Visible,
    int StartTick = 0, int TextTick = 0) : SimEvent;

/// <summary>
/// A presentation request of a map script (sim-boundary.md §5.1, script UI group; docs/remake/lua.md §6.1): the UI-only
/// <c>menu.*</c>, <c>ui.*</c> and <c>gfx.*</c> calls, which change no simulation state. The presentation of
/// <paramref name="Player"/> (−1: every human player) maps <paramref name="Function"/> to its handler; a headless run ignores
/// them. The arguments are the script's, converted as the original's binding converts them: integers and floats as
/// numbers, strings as strings, booleans as booleans, a missing argument as null.
/// </summary>
/// <param name="Player">The player the request is for, −1 for every human player.</param>
/// <param name="Function">The binding's full name (<c>menu.addCinematicPage</c>, <c>gfx.createParticel</c>).</param>
/// <param name="Args">The arguments.</param>
[ModApi]
public sealed record ScriptUi(int Player, string Function, IReadOnlyList<object?> Args) : SimEvent
{
    /// <summary>
    /// An argument as a string (numbers in the original's <c>%.14g</c>), empty for a missing one.
    /// </summary>
    public string Text(int i) => i < Args.Count ? Args[i] switch
    {
        null => "",
        double d => Lua.LuaNumbers.Format(d),
        int n => n.ToString(System.Globalization.CultureInfo.InvariantCulture),
        float f => Lua.LuaNumbers.Format(f),
        var o => Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture) ?? "",
    } : "";

    /// <summary>
    /// An argument as an integer (truncated), <paramref name="fallback"/> for a missing or non-numeric one, NaN included (a
    /// script's <c>0/0</c>); an infinity or a number out of range saturates (design-principles.md §5.4).
    /// </summary>
    public int Int(int i, int fallback = 0) => i < Args.Count ? Args[i] switch
    {
        double d => double.IsNaN(d) ? fallback : (int)Math.Truncate(d),
        int n => n,
        float f => float.IsNaN(f) ? fallback : (int)MathF.Truncate(f),
        _ => fallback,
    } : fallback;
}

/// <summary>
/// The map script's host reached a script call it does not provide yet, or a script error ended a callback: the first time
/// per binding name, for the reports (the original discards script errors, lua-runtime.md §3.4).
/// </summary>
/// <param name="Message">The report line.</param>
[ModApi]
public sealed record ScriptReport(string Message) : SimEvent;

/// <summary>
/// What the presentation and the runners read of the map script (<c>World.View&lt;IMapScriptView&gt;()</c>): whether one runs,
/// the <c>sd_</c> store, the host's reports, the error count and the quest slots in use.
/// </summary>
[ModApi]
[ReadModel.Asked]
public interface IMapScriptView
{
    /// <summary>
    /// A map script runs.
    /// </summary>
    bool HasScript { get; }

    /// <summary>
    /// The <c>sd_</c> store in byte-wise key order.
    /// </summary>
    IReadOnlyDictionary<string, int> ScriptData { get; }

    /// <summary>
    /// Script errors (each distinct message once) and the calls the remake does not provide yet (each once), in order.
    /// </summary>
    IReadOnlyList<string> Reports { get; }

    /// <summary>
    /// The Lua errors raised so far.
    /// </summary>
    int ErrorCount { get; }

    /// <summary>
    /// The quest slots in use (<c>QuestSlots</c>), in slot order, each as the <see cref="QuestChanged"/> its last change
    /// announced: what the quest log holds before the first tick record (a load's quests, the victory code's slot 0).
    /// </summary>
    IReadOnlyList<QuestChanged> Quests { get; }

    /// <summary>
    /// <c>Player::IsLocked(category, id)</c> S 005be970 of a player entry as the map script set it (<c>menu.lockBuilding</c>:
    /// category 0, building types; <c>menu.lockJob</c>: category 3, soldier goods; players-victory.md §3.10). False without
    /// a lock.
    /// </summary>
    bool IsLocked(int player, int category, int id) => false;
}

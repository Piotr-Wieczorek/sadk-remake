using Core.Game.Map;
using Core.Game.Victory;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <summary>
/// A quest of a map's script (<see cref="MapScript.AddQuest"/>): a line of the quest log for every human player of the match, with a
/// place to jump to. Quests are saved with the match; the script finds one again by its name (<see cref="MapScript.GetQuest"/>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class MapQuest
{
    readonly MapScriptSystem script;
    readonly int slot;

    internal MapQuest(MapScriptSystem script, int slot)
    {
        this.script = script;
        this.slot = slot;
        Name = script.Quests[slot].Id;
    }

    /// <summary>
    /// The quest's name: a text key of the map, or the text itself.
    /// </summary>
    public string Name { get; }

    QuestSlot Slot => script.Quests[slot] is { InUse: true } s && s.Id == Name ? s : throw new InvalidOperationException($"the quest \"{Name}\" was removed");

    /// <summary>
    /// A main quest, else a side quest.
    /// </summary>
    public bool IsMain => Slot.Kind == 0;

    /// <summary>
    /// The quest was finished (<see cref="Finish"/>).
    /// </summary>
    public bool IsFinished => Slot.Finished;

    /// <summary>
    /// The quest was failed (<see cref="Fail"/>).
    /// </summary>
    public bool IsFailed => Slot.Failed;

    /// <summary>
    /// Neither finished nor failed.
    /// </summary>
    public bool IsOpen => Slot is { Finished: false, Failed: false };

    /// <summary>
    /// The quest shows in the quest log.
    /// </summary>
    public bool IsVisible => Slot.Visible;

    /// <summary>
    /// The quest's place, <see cref="MapPos.None"/> without one.
    /// </summary>
    public MapPos Place => Slot.Marker;

    /// <summary>
    /// The progress beside the name, <c>"3/5"</c>; a text key when it starts with <c>!</c>.
    /// </summary>
    public string Progress
    {
        get => Slot.Text;
        set
        {
            _ = Slot;
            script.Quests.SetText(slot, value, script.World.Tick, script.World);
        }
    }

    /// <summary>
    /// The quest is done; with <paramref name="tell"/> the players get the message. A main quest decides the match only after
    /// <see cref="MapScript.DecideByQuests"/>.
    /// </summary>
    public void Finish(bool tell = true) => Set(tell, "!main quest finished", "!sub quest finished", finished: true);

    /// <summary>
    /// The quest failed; with <paramref name="tell"/> the players get the message.
    /// </summary>
    public void Fail(bool tell = true) => Set(tell, "!main quest failed", "!sub quest failed", failed: true);

    /// <summary>
    /// The quest is open again, neither finished nor failed; with <paramref name="tell"/> the players get the message of a new one.
    /// </summary>
    public void Reopen(bool tell = true) => Set(tell, "!New main quest", "!New sub quest", finished: false, failed: false);

    void Set(bool tell, string main, string side, bool? finished = null, bool? failed = null)
    {
        var s = Slot;
        script.Quests.Set(slot, script.World, finished: finished, failed: failed);
        if (tell) Tell(script, s, s.Kind == 0 ? main : side);
    }

    /// <summary>
    /// Takes the quest out of the quest log, where it may come back (<see cref="Show"/>).
    /// </summary>
    public void Hide() => script.Quests.Set(Slot.Index, script.World, visible: false);

    /// <summary>
    /// Puts a hidden quest into the quest log.
    /// </summary>
    public void Show() => script.Quests.Set(Slot.Index, script.World, visible: true);

    /// <summary>
    /// Ends the quest without an outcome; its place in the log is free again, and this object no longer stands for anything.
    /// </summary>
    public void Remove() => script.Quests.Clear(Slot.Index, script.World);

    /// <summary>
    /// A quest's message to every human player, with the quest's name, at its place (as <c>q_add</c> S 005b1670 and its kin send it to
    /// the local player; the same on every machine here).
    /// </summary>
    internal static void Tell(MapScriptSystem script, QuestSlot s, string key)
    {
        foreach (int player in script.HumanPlayers)
            script.World.Emit(new MessagePosted(player, key, LogicLibrary.QuestMessageType, s.Marker) { Args = new[] { s.Id } });
    }
}

public abstract partial class MapScript
{
    /// <summary>
    /// How many quests a map's script can have at one time: the original's 40 places of the quest log less the first, which is the
    /// match's own goal.
    /// </summary>
    public static int MostQuests => QuestSlots.Count - 1;

    /// <summary>
    /// A new quest in the quest log.
    /// </summary>
    /// <param name="name">its name, a text key of the map or the text itself; no other quest may have it</param>
    /// <param name="at">the place the log jumps to</param>
    /// <param name="main">a main quest, else a side quest</param>
    /// <param name="visible">whether it shows at once; a hidden one is shown by <see cref="MapQuest.Show"/></param>
    public MapQuest AddQuest(string name, MapPos? at = null, bool main = true, bool visible = true)
    {
        var quests = Script.Quests;
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("a quest needs a name");
        if (FindQuest(name) is not null) throw new ArgumentException($"there is a quest \"{name}\" already");
        for (int i = 1; i < QuestSlots.Count; i++)
        {
            if (quests[i].InUse) continue;
            // a slot used before keeps its text (Quest::Init S 00536330); a new quest of a C# script starts without one
            quests.SetText(i, "", World.Tick, World);
            quests.SetQuest(i, name, main ? 0 : 1, at ?? MapPos.None, visible, World.Tick, World);
            if (World.Tick != -1 && visible) MapQuest.Tell(Script, quests[i], main ? "!New main quest" : "!New sub quest");
            return new MapQuest(Script, i);
        }
        throw new InvalidOperationException($"the quest log holds {MostQuests} quests: remove a finished one first (GetQuest(…).Remove())");
    }

    /// <summary>
    /// The quest of a name, or null.
    /// </summary>
    public MapQuest? FindQuest(string name)
    {
        for (int i = 1; i < QuestSlots.Count; i++)
            if (Script.Quests[i] is { InUse: true } s && s.Id == name) return new MapQuest(Script, i);
        return null;
    }

    /// <summary>
    /// The quest of a name, which must be there.
    /// </summary>
    public MapQuest GetQuest(string name) =>
        FindQuest(name) ?? throw new ArgumentException($"there is no quest \"{name}\"{Nearest(name, Quests.Select(q => q.Name))}");

    /// <summary>
    /// The script's quests in the order of their places in the log's table.
    /// </summary>
    public IReadOnlyList<MapQuest> Quests =>
        Script.Quests.All.Where(s => s.InUse && s.Index > 0).Select(s => new MapQuest(Script, s.Index)).ToList();

    /// <summary>
    /// The main quests decide the match from now on, in place of the goal it was set up with: once all of them are finished the
    /// player of each machine has won, and a failed one has lost it (the original's scenario, <c>victory_setupQuests</c>
    /// S 005b1be0). For maps with one human player; in a match of several <see cref="Win"/> and <see cref="Lose"/> say who.
    /// </summary>
    public void DecideByQuests()
    {
        if (System<MapSystem>() is { } map) map.Info.WinCondition = WinConditions.Scenario;
    }
}

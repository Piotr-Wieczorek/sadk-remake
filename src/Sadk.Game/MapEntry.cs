using Godot;
using Sadk.Engine;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Text;
using Sadk.Game.Screens;

namespace Sadk.Game;

/// <summary>
/// Lets a mode in (docs/remake/map-editor.md §6.1, §6.3; assets.md §7.1): the host's side of <see cref="MapGate"/>. A mode of a map
/// waits for the player's answer about the map's code (<see cref="MapCodeOverlay"/>, over the mode that runs) and for the mod set
/// with the map's mods; a mode without one gets the player's own set back. Meanwhile its intent is kept here and emitted again.
/// <para>
/// The set is switched between two frames, outside the intent bus: nothing on the stack may hold an object of a mod while the
/// set unloads (mods.md §9.3).
/// </para>
/// </summary>
public sealed class MapEntry
{
    readonly Boot boot;
    readonly IntentBus bus;
    // the intent that waits, and the question about its map
    Intent? waiting;
    MapDecision? asked;
    // the set to load before the waiting intent goes on, and how many frames the notice is shown before
    MapModSet? next;
    int frames;
    bool unloaded;
    TimeSpan unloading;
    // what the set just switched to adds for its map: a set that still is not the right one is not switched to again
    string? switchedTo;

    public MapEntry(Boot boot, IntentBus bus, MapGate gate)
    {
        this.boot = boot;
        this.bus = bus;
        Gate = gate;
        bus.Gate = Admit;
    }

    public MapGate Gate { get; }

    /// <summary>
    /// A set is being switched: the bus waits until <see cref="Step"/> is done with it.
    /// </summary>
    public bool Busy => next is not null;

    bool Admit(string mode, MapUse? use, Intent intent)
    {
        asked = null;
        waiting = null;
        MapDecision decision;
        try { decision = Gate.Decide(use); }
        catch (Exception e) when (e is IOException or InvalidDataException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            // the package does not read: the mode reports it
            GD.PrintErr($"map: {use?.Map}: {e.Message}");
            return true;
        }
        bool again = decision.Step == MapStep.Switch && decision.Set.Key == switchedTo;
        if (!again) switchedTo = null;
        switch (decision.Step)
        {
            case MapStep.Ask:
                waiting = intent;
                asked = decision;
                bus.Emit(EngineIds.MapCode, IntentTable.Engine);
                return false;
            case MapStep.Refuse:
                foreach (var p in decision.Problems) GD.PrintErr($"map: {p}");
                Say("!engine.map.refused", decision.Set.Missing.Count > 0 ? decision.Set.Missing.Select(m => m.Text) : decision.Problems.Select(p => p.ToString()));
                return false;
            case MapStep.Switch when !again:
                waiting = intent;
                next = decision.Set;
                return false;
            case MapStep.Switch:
                GD.PrintErr($"map: {decision.Map.Path}: its mods are still not the loaded ones after the set was switched for it; entered as it is");
                return true;
            default:
                return true;
        }
    }

    /// <summary>
    /// What the open question is about; null when none is.
    /// </summary>
    public MapDecision? Question => asked;

    /// <summary>
    /// The player's answer: the mode that waits goes on, or with null stays out.
    /// </summary>
    public void Answer(MapAnswer? answer)
    {
        if (asked is not { } question || waiting is not { } intent) return;
        asked = null;
        waiting = null;
        if (answer is not { } given) return;
        if (!Gate.Answer(question, given)) GD.PrintErr($"cannot write {MapConsents.FileName}; the answer counts for this run");
        bus.Emit(intent);
    }

    /// <summary>
    /// One step of a switch, once a frame: the old set goes with everything it shows, a notice stands for two frames, the new set
    /// loads, the waiting intent goes on. A set that does not load gives the player's own back and says why.
    /// </summary>
    public void Step()
    {
        if (next is not { } set) return;
        if (!unloaded)
        {
            unloaded = true;
            frames = 0;
            var leaving = System.Diagnostics.Stopwatch.StartNew();
            GameMods.Unload();
            unloading = leaving.Elapsed;
            boot.Show(new MessageScreen(set.Key.Length > 0 ? "!engine.map.loadingmods" : "!engine.map.unloadingmods"));
            return;
        }
        if (++frames < 2) return;
        unloaded = false;
        next = null;
        var intent = waiting;
        waiting = null;
        var loading = System.Diagnostics.Stopwatch.StartNew();
        var errors = set.Key.Length > 0 ? GameMods.LoadForMap(set) : GameMods.Load(GameMods.PlayerSet);
        if (errors.Count == 0)
        {
            GD.Print($"map: the mod set switched {(set.Key.Length > 0 ? "for" : "back from")} a map: unloaded in {unloading.TotalMilliseconds:F0} ms, loaded in {loading.ElapsedMilliseconds} ms");
            switchedTo = set.Key;
            if (intent is not null) bus.StartInto(intent);
            return;
        }
        foreach (var e in errors) GD.PrintErr($"mods: {e}");
        if (set.Key.Length == 0 || GameMods.Load(GameMods.PlayerSet).Count > 0) GameMods.Load(Array.Empty<string>());
        bus.Emit(EngineIds.Start, IntentTable.Engine);
        Say("!engine.map.modsfailed", errors.Select(e => e.ToString()));
    }

    /// <summary>
    /// Once a frame without a switch, after the bus: what the old set handed over and nothing of the new one took goes
    /// (<see cref="SetHandover"/>).
    /// </summary>
    public void Settle() => Gate.Handover.Clear();

    void Say(string key, IEnumerable<string> problems) =>
        bus.Emit(EngineIds.Message, IntentTable.Engine, ("title", "!engine.map.title"), ("text", Locale.Format(key, string.Join("\n", problems))));
}

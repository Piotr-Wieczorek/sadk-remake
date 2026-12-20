using System.Diagnostics;
using Core.Game.Sacrifices;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <remarks>
/// <para>
/// The host of a map's C# script (<see cref="MapScript"/>; docs/remake/map-editor.md §6.2), at the places of the Lua script's: the
/// object made where the original runs the top-level chunk, its state given back where the original reads the script's section, then
/// the same callbacks at the same moments, each protected: an exception ends that callback, what it did stays, the match goes on, and
/// the first of its kind is reported with file and line.
/// </para>
/// <para>
/// The script's state (its <c>[Saved]</c> members and its triggers) is a tail of the logic part (<see cref="RecordTails"/>) and stands in
/// the lockstep checksum and the state hash; a match without a C# script writes none of it, so its saves and checksums are the same
/// bytes as before there were such scripts.
/// </para>
/// </remarks>
public sealed partial class MapScriptSystem
{
    const string CodeTail = "mapscript";

    readonly HashSet<Type> listened = new();
    MapScriptCode? compiled;
    MapScript? code;
    int codeErrors;

    /// <summary>
    /// The object of the map's C# script, null without one.
    /// </summary>
    public MapScript? Code => code;

    /// <summary>
    /// The state of the script as the save has it: the script's after the load (<see cref="RestoreCode"/>), or kept and saved again by a
    /// match that goes on without its script, so that a later load that lets it run goes on from there.
    /// </summary>
    byte[]? codeState;

    /// <summary>
    /// The slots people play, on whichever machine, in slot order.
    /// </summary>
    internal IReadOnlyList<int> HumanPlayers =>
        World.TryGetSystem<PlayerTable>(out var table)
            ? table.ActivePlayers.Where(p => p.Kind.Shared() == SlotKind.LocalHuman).Select(p => p.Index).ToList() : new List<int>();

    void LoadCode(MapScriptSource script)
    {
        source = script;
        var made = compiled = script.Code!;
        Guard("the constructor", () => code = (MapScript)made.Create());
        code?.Attach(this);
    }

    /// <summary>
    /// The state of the save into the script, after the world's own state: the members, then the triggers, whose methods are looked up.
    /// </summary>
    void RestoreCode(SaveLoad load)
    {
        if (code is not { } script) return;
        if (codeState is not { } state)
        {
            load.Warn("the save has no state of the map's C# script: it starts with its first values");
            return;
        }
        codeState = null;
        SavedFields.Load(script, new SaveReader(state, load.Registry), load);
        script.RestoreTriggers();
        script.RestoreLocks();
    }

    void SaveCode(SaveWriter w)
    {
        if (w.Tails is null) return;
        if (code is { } script) SavedFields.Save(script, w.Tail(CodeTail, 0));
        else if (codeState is { } kept) w.Tail(CodeTail, 0).Bytes(kept);
    }

    void LoadCodeState(SaveReader r)
    {
        if (r.Tails is not null && r.Tail(CodeTail, 0) is { } tail) codeState = tail.Bytes(tail.Remaining).ToArray();
    }

    /// <summary>
    /// The C# script's part of the lockstep checksum: which script it is and its saved state. Nothing without one.
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w)
    {
        if (compiled is null) return;
        w.String(compiled.Hash);
        if (code is { } script) SavedFields.WriteChecksum(script, w);
    }

    /// <summary>
    /// A callback of the script by the name the Lua script would have it under (<see cref="CallIfDefined"/>).
    /// </summary>
    bool CallCode(string name, object?[] args)
    {
        if (code is not { } script) return false;
        switch (name)
        {
            case "onStarted": return Guard(nameof(MapScript.OnStarted), script.OnStarted);
            case "onLoaded": return Guard(nameof(MapScript.OnLoaded), script.OnLoaded);
            case "onLogicTick":
                script.RunCinematicDone();
                script.RunTriggers(World.Tick);
                return Guard(nameof(MapScript.OnTick), script.OnTick);
            case "quest_cinematicDone": return Guard(nameof(MapScript.OnCinematicDone), script.OnCinematicDone);
            case "sacrifice_execute":
                return args is [int id] && World.TryGetSystem<SacrificeSystem>(out var sacrifices) && sacrifices.Definition(id)?.Definition is SacrificeDef sacrifice
                       && Guard(nameof(MapScript.OnSacrifice), () => script.OnSacrifice(sacrifice));
            default: return Guard(nameof(MapScript.OnInterface), () => script.OnInterface(name));
        }
    }

    /// <summary>
    /// Runs a piece of the script; false when it threw, which is reported once for its place.
    /// </summary>
    internal bool Guard(string callback, Action run)
    {
        try
        {
            run();
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            codeErrors++;
            string at = PlaceOf(e);
            ReportOnce($"code:{callback}:{at}:{e.GetType()}", $"{(at.Length > 0 ? at + ": " : "")}{callback}: {e.GetType().Name}: {e.Message}");
            return false;
        }
    }

    // the uppermost line of the script's own files an exception came through, as the compiler writes a place
    string PlaceOf(Exception e)
    {
        foreach (var frame in new StackTrace(e, fNeedFileInfo: true).GetFrames())
            if (compiled?.Owns(frame.GetMethod()?.Module.Assembly) == true && frame.GetFileName() is { Length: > 0 } file)
                return $"{file}({frame.GetFileLineNumber()})";
        return "";
    }

    /// <summary>
    /// The world tells this system of the events of a type from now on, once for all of the script's triggers.
    /// </summary>
    internal void Listen(Type type)
    {
        if (!listened.Add(type)) return;
        typeof(MapScriptSystem).GetMethod(nameof(ListenTo), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .MakeGenericMethod(type).Invoke(this, null);
    }

    void ListenTo<T>() where T : SimEvent => World.On<T>(this, e => code?.RunEvent(e, typeof(T)));
}

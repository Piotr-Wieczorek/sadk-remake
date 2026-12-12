using Sadk.Engine.Assets;
using Sadk.Engine.Intents;

namespace Sadk.Engine.Mods;

/// <summary>
/// The player's answer to the question before a map's code runs (docs/remake/map-editor.md §6.3).
/// </summary>
public enum MapAnswer
{
    /// <summary>
    /// The code is loaded, and the answer is remembered for its content hash.
    /// </summary>
    Allow,

    /// <summary>
    /// The map is entered without its code; asked again the next time it is entered from elsewhere.
    /// </summary>
    Without,
}

/// <summary>
/// What comes before a mode is entered (<see cref="MapGate.Decide"/>).
/// </summary>
public enum MapStep
{
    /// <summary>
    /// The mode is entered: the right mods are loaded and the player was asked if need be.
    /// </summary>
    Enter,

    /// <summary>
    /// The player is asked about the map's code first.
    /// </summary>
    Ask,

    /// <summary>
    /// Another mod set is loaded first (<see cref="MapDecision.Set"/>).
    /// </summary>
    Switch,

    /// <summary>
    /// The map cannot be entered; <see cref="MapDecision.Problems"/> say why.
    /// </summary>
    Refuse,
}

/// <summary>
/// <see cref="MapGate.Decide"/>'s result.
/// </summary>
/// <param name="Step">what comes next</param>
/// <param name="Map">what the map brings</param>
/// <param name="Set">the mod set for it, with its code or without</param>
/// <param name="Problems">the reasons of a refusal</param>
public sealed record MapDecision(MapStep Step, MapBrings Map, MapModSet Set, IReadOnlyList<Diagnostic> Problems);

/// <summary>
/// The map the game is in, as the player let it in: what a mode reads before it runs the map's code
/// (<c>ModContext.EnteredMap</c>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class MapAdmission
{
    /// <summary>
    /// The package's logical path; empty outside a map.
    /// </summary>
    public string Map { get; internal set; } = "";

    /// <summary>
    /// The map's C# scripts may run: the player allowed the code of the map's present content hash.
    /// </summary>
    public bool ScriptAllowed { get; internal set; }

    /// <summary>
    /// The map's code was declined: it is entered without its scripts and its mods with code.
    /// </summary>
    public bool CodeDeclined { get; internal set; }
}

/// <summary>
/// Decides what comes before a mode is entered (docs/remake/map-editor.md §6.1, §6.3; assets.md §7.1): a mode that shows or plays
/// a map (<see cref="IMapMode"/>) has the map's mods loaded and the player's word for its code; every other mode has the player's
/// own mods. The game's host asks, switches the set and comes back with the same intent until the step is
/// <see cref="MapStep.Enter"/>.
/// <para>
/// The question is asked when the map's code would run: for its mods with code in every mode of the map, for its scripts only in
/// a mode that runs them (<see cref="MapUse.RunsScript"/>). One answer covers both, per content hash
/// (<see cref="MapBrings.CodeHash"/>). An allowed hash is remembered (<see cref="MapConsents"/>); a declined one as long as the
/// modes entered are of that map, so a test play does not ask what the editor just asked.
/// </para>
/// </summary>
public sealed class MapGate
{
    readonly VirtualFileSystem vfs;
    readonly MapConsents consents;
    string? declined;

    public MapGate(VirtualFileSystem vfs, MapConsents consents)
    {
        this.vfs = vfs;
        this.consents = consents;
    }

    /// <summary>
    /// The answer taken instead of asking (an unattended run's <c>--map-code</c>); it is not remembered.
    /// </summary>
    public MapAnswer? Always { get; set; }

    /// <summary>
    /// The map the game is in.
    /// </summary>
    public MapAdmission Admission { get; } = new();

    /// <summary>
    /// What comes before the mode is entered.
    /// </summary>
    /// <param name="use">the map the mode enters, null for a mode without one</param>
    /// <param name="catalog">the player's mods</param>
    /// <param name="enabled">the ids of the player's set</param>
    /// <param name="loaded">the loaded set's <see cref="MapModSet.Key"/>, empty for the player's own set</param>
    public MapDecision Decide(MapUse? use, ModCatalog catalog, IReadOnlyList<string> enabled, string loaded)
    {
        var map = use is null ? MapBrings.None : MapBrings.Of(vfs, use.Map);
        var set = MapModSet.For(map, catalog, enabled, withCode: true);
        MapDecision Refused(MapModSet s) => new(MapStep.Refuse, map, s, map.Problems.Errors.Concat(s.Problems.Errors).ToList());
        if (map.Problems.HasErrors || set.Problems.HasErrors) return Refused(set);

        bool hasCode = set.Code.Count > 0 || map.Scripts.Count > 0;
        bool runs = set.Code.Count > 0 || use is { RunsScript: true } && map.Scripts.Count > 0;
        var hash = hasCode ? map.CodeHash(set.Code) : "";
        bool allowed = !hasCode || Always == MapAnswer.Allow || consents.Allows(hash);
        bool without = !allowed && (Always == MapAnswer.Without || declined == hash);
        if (runs && !allowed && !without) return new(MapStep.Ask, map, set, Array.Empty<Diagnostic>());
        if (without)
        {
            set = MapModSet.For(map, catalog, enabled, withCode: false);
            if (set.Problems.HasErrors) return Refused(set);
        }
        if (set.Key != loaded) return new(MapStep.Switch, map, set, Array.Empty<Diagnostic>());
        if (declined != hash) declined = null;
        Admission.Map = map.Path;
        Admission.ScriptAllowed = allowed && map.Scripts.Count > 0;
        Admission.CodeDeclined = without;
        return new(MapStep.Enter, map, set, Array.Empty<Diagnostic>());
    }

    /// <summary>
    /// The player's answer to an <see cref="MapStep.Ask"/>; false when it could not be written down and counts for this run only.
    /// </summary>
    public bool Answer(MapDecision asked, MapAnswer answer)
    {
        var hash = asked.Map.CodeHash(asked.Set.Code);
        if (answer == MapAnswer.Allow) return consents.Allow(hash, asked.Map.Name);
        declined = hash;
        return true;
    }
}

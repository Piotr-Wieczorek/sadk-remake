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
public sealed record MapDecision(MapStep Step, MapBrings Map, MapModSet Set, IReadOnlyList<Diagnostic> Problems)
{
    /// <summary>
    /// The map is not entered without its code (<see cref="MapUse.CodeRequired"/>): the question offers no
    /// <see cref="MapAnswer.Without"/>.
    /// </summary>
    public bool CodeRequired { get; init; }

    /// <summary>
    /// What the mode finds when it is entered (<see cref="MapStep.Enter"/>).
    /// </summary>
    internal (bool ScriptAllowed, bool Without, string Hash) Entered { get; init; }
}

/// <summary>
/// The player's mods and what is loaded, as the host knows them (<see cref="MapGate.Installed"/>).
/// </summary>
/// <param name="Catalog">every mod the game sees</param>
/// <param name="Enabled">the ids of the player's own set, which is loaded outside a map</param>
/// <param name="MapSet">what the loaded set holds for a map besides it (<see cref="MapModSet.Key"/>)</param>
public sealed record InstalledMods(ModCatalog Catalog, IReadOnlyList<string> Enabled, string MapSet)
{
    /// <summary>
    /// No mods.
    /// </summary>
    public static InstalledMods None { get; } = new(new ModCatalog(), Array.Empty<string>(), "");
}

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
/// <para>
/// A mod reads what maps bring and need through it (<see cref="ModContext.Maps"/>, <see cref="Look(string)"/>).
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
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
    /// What goes on into the next mod set when the host switches it for a map.
    /// </summary>
    public SetHandover Handover { get; } = new();

    /// <summary>
    /// The player's mods and the loaded set as they are now; the host sets it.
    /// </summary>
    public Func<InstalledMods> Installed { get; set; } = () => InstalledMods.None;

    /// <summary>
    /// What assetshare needs of the game (docs/remake/multiplayer.md §4); the game sets it, a run without rooms leaves it null.
    /// </summary>
    public AssetShareHome? Share { get; set; }

    /// <summary>
    /// What a map brings and needs of mods, with the player's mods as they are: what a screen says before the map is entered. Null when
    /// there is no such package or it does not read.
    /// </summary>
    public MapOutlook? Look(string map)
    {
        try
        {
            if (Sadk.Engine.Simulation.MatchMaps.Find(vfs, map) is not { } entry) return null;
            var stamp = (entry.Layer.Name, entry.Size, entry.ModifiedUtc);
            if (!looked.TryGetValue(entry.Path, out var known) || known.Stamp != stamp)
                looked[entry.Path] = known = (stamp, MapBrings.Of(vfs, entry.Path));
            return known.Map.Path.Length == 0 ? null : Look(known.Map);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or System.Xml.XmlException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// <see cref="Look(string)"/> for a map read already.
    /// </summary>
    public MapOutlook Look(MapBrings map)
    {
        var mods = Installed();
        return new MapOutlook(map, MapModSet.For(map, mods.Catalog, mods.Enabled, withCode: true), mods.Catalog);
    }

    // what the packages looked at bring, until their file changes
    readonly Dictionary<string, ((string, long, DateTime) Stamp, MapBrings Map)> looked = new(StringComparer.Ordinal);

    /// <summary>
    /// Whether the player allowed the code the map would run.
    /// </summary>
    public bool Allowed(MapBrings map)
    {
        var mods = Installed();
        var code = MapModSet.For(map, mods.Catalog, mods.Enabled, withCode: true).Code;
        return code.Count == 0 && map.Scripts.Count == 0 || consents.Allows(map.CodeHash(code));
    }

    /// <summary>
    /// Allows a map's code that is the player's own (docs/remake/map-editor.md §6.3): what they put into the map themselves is not asked
    /// about, on this computer with the mods it has now nor without them. False when it could not be written down.
    /// </summary>
    public bool AllowOwn(MapBrings map)
    {
        var mods = Installed();
        var code = MapModSet.For(map, mods.Catalog, mods.Enabled, withCode: true).Code;
        var all = map.Mods.Where(m => m.Source.HasCode).Select(m => m.Source).ToList();
        bool written = true;
        if (code.Count > 0 || map.Scripts.Count > 0) written &= consents.Allow(map.CodeHash(code), map.Name);
        if (all.Count != code.Count) written &= consents.Allow(map.CodeHash(all), map.Name);
        return written;
    }

    /// <summary>
    /// What comes before the mode is entered; with <see cref="MapStep.Enter"/> the game is in the map (<see cref="Admission"/>).
    /// </summary>
    /// <param name="use">the map the mode enters, null for a mode without one</param>
    public MapDecision Decide(MapUse? use)
    {
        var decision = Peek(use);
        if (decision.Step != MapStep.Enter) return decision;
        var (script, without, hash) = decision.Entered;
        if (declined != hash) declined = null;
        Admission.Map = decision.Map.Path;
        Admission.ScriptAllowed = script;
        Admission.CodeDeclined = without;
        return decision;
    }

    /// <summary>
    /// <see cref="Decide"/> without entering: what would come before the map, for a screen that says so or chooses its way.
    /// </summary>
    public MapDecision Peek(MapUse? use)
    {
        var (catalog, enabled, loaded) = Installed();
        var map = use is null ? MapBrings.None : MapBrings.Of(vfs, use.Map);
        var set = MapModSet.For(map, catalog, enabled, withCode: true, use?.Room);
        bool required = use is { CodeRequired: true };
        MapDecision Refused(MapModSet s) => new(MapStep.Refuse, map, s, map.Problems.Errors.Concat(s.Problems.Errors).ToList());
        if (map.Problems.HasErrors || set.Problems.HasErrors) return Refused(set);

        bool hasCode = set.Code.Count > 0 || map.Scripts.Count > 0;
        bool runs = set.Code.Count > 0 || use is { RunsScript: true } && map.Scripts.Count > 0;
        var hash = hasCode ? map.CodeHash(set.Code) : "";
        bool allowed = !hasCode || Always == MapAnswer.Allow || consents.Allows(hash);
        bool without = !allowed && !required && (Always == MapAnswer.Without || declined == hash);
        if (runs && !allowed && required && Always == MapAnswer.Without)
            return new(MapStep.Refuse, map, set, new[] { new Diagnostic("", DiagnosticSeverity.Error, map.Path, "its code was declined, and a game with other players needs it") }) { CodeRequired = true };
        if (runs && !allowed && !without) return new(MapStep.Ask, map, set, Array.Empty<Diagnostic>()) { CodeRequired = required };
        if (without)
        {
            set = MapModSet.For(map, catalog, enabled, withCode: false, use?.Room);
            if (set.Problems.HasErrors) return Refused(set);
        }
        if (set.Key != loaded) return new(MapStep.Switch, map, set, Array.Empty<Diagnostic>());
        return new(MapStep.Enter, map, set, Array.Empty<Diagnostic>()) { Entered = (allowed && map.Scripts.Count > 0, without, hash) };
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

/// <summary>
/// What assetshare needs of the game (docs/remake/multiplayer.md §4): where a player keeps the mods a room's host sent, how the game
/// takes received maps and mods in, and which mods a host sends.
/// </summary>
public sealed class AssetShareHome
{
    /// <summary>
    /// The game folder's <c>mods/</c>; received mods go to its <c>received/</c>.
    /// </summary>
    public required string ModsFolder { get; init; }

    /// <summary>
    /// Takes in what was received: the received maps' layer mounted again, the mod catalog read again.
    /// </summary>
    public required Action Refresh { get; init; }

    /// <summary>
    /// The mods of the loaded set: what a host sends of its match set.
    /// </summary>
    public required Func<IEnumerable<ModSource>> Loaded { get; init; }
}

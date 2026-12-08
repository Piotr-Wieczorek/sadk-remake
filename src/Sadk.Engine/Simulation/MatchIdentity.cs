namespace Sadk.Engine.Simulation;

/// <summary>
/// What a match ran with, as a save and a command log record it (docs/remake/mods.md §9.1, §10): the registry checksum
/// (mods.md §6.5), the match set (the simulation mods in load order, id and version), the systems of the tick (id and owner),
/// the game rules with their layers (<see cref="RuleSet.Record"/>), the startup settings with their values
/// (<see cref="Mods.ModSettings.Startup"/>) and, when a mod added or replaced one or one reads a match setting, the named
/// implementations (<see cref="NamedImplementations.Record"/>: the work behaviours, the stacks of pieces with their parameters),
/// the engine's version (<see cref="Sadk.Engine.Mods.EngineInfo.Version"/>)
/// and the match settings with their values (<see cref="Simulation.MatchSettings.Record"/>: a save's as they were when it was
/// made, a log's as the match started; a load or a replay takes them, the commands of the log change them). A load or replay compares it with the running mod set's (<see cref="Compare"/>) and
/// warns of every part that differs: the match goes on by the running set's code and data, which differs from the recorded
/// match from there on.
/// <para>
/// A part an older file does not record is null (the registry checksum empty) and is not compared. Equality of two identities
/// is <see cref="Compare"/> yielding nothing, not the record's <c>==</c> (whose lists compare by reference).
/// </para>
/// </summary>
public sealed record MatchIdentity
{
    /// <summary>
    /// The newest form <see cref="Write"/> writes: 3 with <see cref="EngineVersion"/> or <see cref="MatchSettings"/>, 2 with
    /// <see cref="Named"/> alone; without any of them, form 1, which ends after the startup settings.
    /// </summary>
    public const int FormatVersion = 3;

    /// <summary>
    /// The registry checksum of the mod set; empty when not recorded.
    /// </summary>
    public string RegistryChecksum { get; init; } = "";

    /// <summary>
    /// The match set: the mods whose content reaches the simulation, in load order, as id and version.
    /// </summary>
    public IReadOnlyList<(string Id, string Version)>? Mods { get; init; }

    /// <summary>
    /// The systems of the tick in their order, as id and owner: those the match made (a system a match setting switched off
    /// is not among them).
    /// </summary>
    public IReadOnlyList<(string Id, string Owner)>? Systems { get; init; }

    /// <summary>
    /// The game rules: each rule's name and layers, in name order (<see cref="RuleSet.Record"/>).
    /// </summary>
    public IReadOnlyList<(string Name, IReadOnlyList<RuleLayer> Layers)>? Rules { get; init; }

    /// <summary>
    /// The startup settings and their values, in name order.
    /// </summary>
    public IReadOnlyList<(string Name, string Value)>? StartupSettings { get; init; }

    /// <summary>
    /// The named implementations, <c>registry:name</c> and each name's stack as <c>owner:class[name=value,…]</c> joined by
    /// <c>&gt;</c>, bottom first, in name order (<see cref="NamedImplementations.Record"/>: the form of a rule's layers, the
    /// values of startup and match settings alike); null when the base game alone registered them, or not recorded (form 1).
    /// </summary>
    public IReadOnlyList<(string Name, string Implementation)>? Named { get; init; }

    /// <summary>
    /// The engine's version (<see cref="Sadk.Engine.Mods.EngineInfo.Version"/>); empty when not recorded (before form 3).
    /// </summary>
    public string EngineVersion { get; init; } = "";

    /// <summary>
    /// The match settings and their values, in name order (<see cref="Simulation.MatchSettings.Record"/>); null when not recorded
    /// (before form 3).
    /// </summary>
    public IReadOnlyList<(string Name, string Value)>? MatchSettings { get; init; }

    /// <summary>
    /// The identity of a mod set's simulation, the same on every machine that loads the set whatever its profile says: a match
    /// of the catalog with each match setting at its declared default (<see cref="Of(SimulationCatalog, Registry.Registry?, Simulation.MatchSettings)"/>).
    /// The join gate hashes it with the match settings' values left out (<c>NetSession.ContentHash</c>): a joiner takes the
    /// host's values, so what the profile of either holds does not part them. A world's (<see cref="World.Identity"/>) has its
    /// own match's parts.
    /// </summary>
    public static MatchIdentity Of(SimulationCatalog catalog, Registry.Registry? registry) =>
        Of(catalog, registry, catalog.MatchSettings(defaults: true));

    /// <summary>
    /// The identity of a match of the catalog that runs with <paramref name="settings"/>: the mod set's parts (the registry's
    /// checksum, the match set, the startup settings, the engine's version), the systems that match makes, its rules' layers
    /// (<see cref="RuleSet.ForMatch"/>), its named implementations (<see cref="NamedImplementations.ForMatch"/>) and the match
    /// settings with their values, as <see cref="World.Identity"/> has them for a world made with them (a replay compares a
    /// log with it before it makes the world).
    /// </summary>
    public static MatchIdentity Of(SimulationCatalog catalog, Registry.Registry? registry, MatchSettings settings) => OfSet(catalog, registry) with
    {
        Systems = catalog.Systems.Where(s => s.RunsWith(settings)).Select(s => (s.Id, s.Owner)).ToList(),
        Rules = catalog.Rules.ForMatch(settings).Record,
        Named = catalog.Named.ForMatch(settings).Record,
        MatchSettings = settings.Record,
    };

    /// <summary>
    /// The parts of the identity that are the mod set's in every match: the registry's checksum, the match set, the startup
    /// settings and the engine's version; the match's parts (systems, rules, named implementations, match settings) are left
    /// for the caller.
    /// </summary>
    internal static MatchIdentity OfSet(SimulationCatalog catalog, Registry.Registry? registry) => new()
    {
        RegistryChecksum = registry?.Checksum ?? "",
        Mods = catalog.MatchSet,
        StartupSettings = catalog.StartupSettings,
        EngineVersion = Sadk.Engine.Mods.EngineInfo.Version.ToString(),
    };

    /// <summary>
    /// The identity in the simulation's binary form: the form version, the registry checksum, then each part as its count plus
    /// one (0: not recorded) and its entries as strings; <see cref="Named"/> from form 2 on, <see cref="EngineVersion"/> and
    /// <see cref="MatchSettings"/> in form 3.
    /// </summary>
    public void Write(SimBinaryWriter w)
    {
        uint form = EngineVersion.Length > 0 || MatchSettings is not null ? 3u : Named is not null ? 2u : 1u;
        w.VarUInt(form);
        w.String(RegistryChecksum);
        WritePairs(w, Mods);
        WritePairs(w, Systems);
        if (Rules is null) w.VarUInt(0);
        else
        {
            w.VarUInt((ulong)Rules.Count + 1);
            foreach (var (name, layers) in Rules)
            {
                w.String(name);
                w.VarUInt((ulong)layers.Count);
                foreach (var l in layers) { w.String(l.Owner); w.String(l.Implementation); }
            }
        }
        WritePairs(w, StartupSettings);
        if (form >= 2) WritePairs(w, Named);
        if (form >= 3)
        {
            w.String(EngineVersion);
            WritePairs(w, MatchSettings);
        }
    }

    /// <summary>
    /// Reads what <see cref="Write"/> wrote; a form newer than this build's is an <c>InvalidDataException</c>.
    /// </summary>
    public static MatchIdentity Read(SimBinaryReader r)
    {
        ulong version = r.VarUInt();
        if (version is < 1 or > FormatVersion) throw r.Fail($"a match identity of form {version}; this build reads 1..{FormatVersion}");
        var checksum = r.String() ?? "";
        var mods = ReadPairs(r);
        var systems = ReadPairs(r);
        List<(string, IReadOnlyList<RuleLayer>)>? rules = null;
        if (Present(r) is int count)
        {
            rules = new(count);
            for (int i = 0; i < count; i++)
            {
                string name = r.String() ?? "";
                var layers = new RuleLayer[r.Count(2)];
                for (int k = 0; k < layers.Length; k++) layers[k] = new RuleLayer(r.String() ?? "", r.String() ?? "");
                rules.Add((name, layers));
            }
        }
        var startup = ReadPairs(r);
        var named = version >= 2 ? ReadPairs(r) : null;
        var engine = version >= 3 ? r.String() ?? "" : "";
        var match = version >= 3 ? ReadPairs(r) : null;
        return new MatchIdentity
        {
            RegistryChecksum = checksum, Mods = mods, Systems = systems, Rules = rules, StartupSettings = startup, Named = named,
            EngineVersion = engine, MatchSettings = match,
        };
    }

    static void WritePairs(SimBinaryWriter w, IReadOnlyList<(string, string)>? pairs)
    {
        if (pairs is null) { w.VarUInt(0); return; }
        w.VarUInt((ulong)pairs.Count + 1);
        foreach (var (a, b) in pairs) { w.String(a); w.String(b); }
    }

    /// <summary>
    /// A part's count plus one: null for 0 (not recorded); a count whose entries (two bytes at least) cannot fit is refused.
    /// </summary>
    static int? Present(SimBinaryReader r)
    {
        ulong n = r.VarUInt();
        if (n == 0) return null;
        if (n - 1 > (ulong)r.Remaining / 2) throw r.Fail($"a count of {n - 1} does not fit the {r.Remaining} bytes left");
        return (int)(n - 1);
    }

    static List<(string, string)>? ReadPairs(SimBinaryReader r)
    {
        if (Present(r) is not int count) return null;
        var pairs = new List<(string, string)>(count);
        for (int i = 0; i < count; i++) pairs.Add((r.String() ?? "", r.String() ?? ""));
        return pairs;
    }

    /// <summary>
    /// The warnings of a match recorded as this identity and continued with <paramref name="current"/>, one per part both
    /// record and that differs: the registry checksum, the mods, the systems, the rules, the startup settings, the named
    /// implementations, the engine's version, and the names of the match settings (not their values: a load and a replay
    /// take the recorded values, <see cref="World.MatchSettings"/>).
    /// <paramref name="what"/> names the record ("the save", "the log").
    /// </summary>
    public IReadOnlyList<string> Compare(MatchIdentity current, string what)
    {
        var warnings = new List<string>();
        if (RegistryChecksum.Length > 0 && current.RegistryChecksum.Length > 0 && RegistryChecksum != current.RegistryChecksum)
            warnings.Add($"{what}'s registry checksum {Short(RegistryChecksum)}… differs from this mod set's {Short(current.RegistryChecksum)}…");
        if (Mods is { } mods && current.Mods is { } now && !mods.SequenceEqual(now))
            warnings.Add($"{what} ran with the mods {List(mods, " ")}; this mod set's are {List(now, " ")}");
        if (Systems is { } systems && current.Systems is { } running && !systems.SequenceEqual(running))
        {
            var missing = systems.Select(s => s.Id).Except(running.Select(s => s.Id)).ToList();
            var added = running.Select(s => s.Id).Except(systems.Select(s => s.Id)).ToList();
            warnings.Add(missing.Count + added.Count == 0
                ? $"{what}'s systems run in another order or with other owners in this mod set"
                : $"{what}'s systems differ from this mod set's: {Ids(missing)} missing, {Ids(added)} added");
        }
        if (Rules is { } rules && current.Rules is { } by && !SameRules(rules, by) && RuleSet.FingerprintOf(rules) is var recorded)
            warnings.Add($"{what} ran by the rules {recorded}; this mod set's are {RuleSet.FingerprintOf(by)}");
        if (StartupSettings is { } startup && current.StartupSettings is { } values && !startup.SequenceEqual(values))
            warnings.Add($"{what} ran with the startup settings {List(startup, "=")}; this mod set's are {List(values, "=")}");
        if (Named is { } named && current.Named is { } registered && !named.SequenceEqual(registered))
            warnings.Add($"{what} ran with the named implementations {List(named, "=")}; this mod set's are {List(registered, "=")}");
        if (EngineVersion.Length > 0 && current.EngineVersion.Length > 0 && EngineVersion != current.EngineVersion)
            warnings.Add($"{what} was made by the engine {EngineVersion}; this one is {current.EngineVersion}");
        if (MatchSettings is { } match && current.MatchSettings is { } declared)
        {
            var unknown = match.Select(m => m.Name).Except(declared.Select(d => d.Name)).ToList();
            var unrecorded = declared.Select(d => d.Name).Except(match.Select(m => m.Name)).ToList();
            if (unknown.Count + unrecorded.Count > 0)
                warnings.Add($"{what}'s match settings differ from this mod set's: {Ids(unknown)} not declared here, {Ids(unrecorded)} not recorded (at their defaults)");
        }
        return warnings;
    }

    // the same rules: every rule both record has the same layers, and a rule only one side records runs its base
    // implementation alone there (one layer), the code it was made from, so a file written before the rule existed ran it too
    static bool SameRules(IReadOnlyList<(string Name, IReadOnlyList<RuleLayer> Layers)> recorded,
        IReadOnlyList<(string Name, IReadOnlyList<RuleLayer> Layers)> running)
    {
        var a = recorded.ToDictionary(r => r.Name, r => r.Layers);
        var b = running.ToDictionary(r => r.Name, r => r.Layers);
        foreach (var name in a.Keys.Union(b.Keys))
        {
            bool inA = a.TryGetValue(name, out var la), inB = b.TryGetValue(name, out var lb);
            if (inA && inB ? !la!.SequenceEqual(lb!) : (inA ? la! : lb!).Count > 1) return false;
        }
        return true;
    }

    static string Short(string checksum) => checksum[..Math.Min(16, checksum.Length)];

    static string List(IReadOnlyList<(string, string)> pairs, string between) =>
        pairs.Count == 0 ? "none" : string.Join(", ", pairs.Select(p => p.Item1 + between + p.Item2));

    static string Ids(IReadOnlyList<string> ids) => ids.Count == 0 ? "none" : string.Join(", ", ids);
}

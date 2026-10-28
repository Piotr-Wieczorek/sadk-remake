namespace Sadk.Engine.Simulation;

/// <summary>
/// What a match ran with, as a save and a command log record it (docs/remake/mods.md §9.1, §10): the registry checksum
/// (mods.md §6.5), the match set (the simulation mods in load order, id and version), the systems of the tick (id and owner),
/// the game rules with their layers (<see cref="RuleSet.Record"/>), the startup settings with their values
/// (<see cref="Mods.ModSettings.Startup"/>) and, when a mod added or replaced one, the named implementations
/// (<see cref="NamedImplementations.Record"/>: the work behaviours). A load or replay compares it with the running mod set's (<see cref="Compare"/>) and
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
    /// The newest form <see cref="Write"/> writes: 2 with <see cref="Named"/>; without it, form 1, which ends after the startup
    /// settings, so a match without named implementations of mods writes what it wrote before the part existed.
    /// </summary>
    public const int FormatVersion = 2;

    /// <summary>
    /// The registry checksum of the mod set; empty when not recorded.
    /// </summary>
    public string RegistryChecksum { get; init; } = "";

    /// <summary>
    /// The match set: the mods whose content reaches the simulation, in load order, as id and version.
    /// </summary>
    public IReadOnlyList<(string Id, string Version)>? Mods { get; init; }

    /// <summary>
    /// The systems of the tick in their order, as id and owner.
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
    /// The named implementations, <c>registry:name</c> and <c>owner:class</c> in name order (<see cref="NamedImplementations.Record"/>);
    /// null when the base game alone registered them, or not recorded (form 1).
    /// </summary>
    public IReadOnlyList<(string Name, string Implementation)>? Named { get; init; }

    /// <summary>
    /// The identity of a mod set's simulation: its catalog's match set, systems, rules, startup settings and named
    /// implementations, and the registry's checksum.
    /// </summary>
    public static MatchIdentity Of(SimulationCatalog catalog, Registry.Registry? registry) => new()
    {
        RegistryChecksum = registry?.Checksum ?? "",
        Mods = catalog.MatchSet,
        Systems = catalog.Systems.Select(s => (s.Id, s.Owner)).ToList(),
        Rules = catalog.Rules.Record,
        StartupSettings = catalog.StartupSettings,
        Named = catalog.Named.Record,
    };

    /// <summary>
    /// The identity in the simulation's binary form: the form version, the registry checksum, then each part as its count plus
    /// one (0: not recorded) and its entries as strings; <see cref="Named"/> only in form 2.
    /// </summary>
    public void Write(SimBinaryWriter w)
    {
        w.VarUInt(Named is null ? 1u : FormatVersion);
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
        if (Named is not null) WritePairs(w, Named);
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
        return new MatchIdentity
        {
            RegistryChecksum = checksum, Mods = mods, Systems = systems, Rules = rules, StartupSettings = startup, Named = named,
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
    /// implementations.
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

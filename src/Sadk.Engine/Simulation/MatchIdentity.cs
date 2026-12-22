namespace Sadk.Engine.Simulation;

/// <summary>
/// What a match ran with, as a save and a command log record it (docs/remake/mods.md §9.1, §10): the registry checksum
/// (mods.md §6.5), the match set (the simulation mods in load order, id and version), the systems of the tick (id and owner),
/// the game rules that go beyond the base game with their layers (<see cref="RuleSet.Record"/>), the startup settings with their
/// values (<see cref="Mods.ModSettings.Startup"/>) and, when a mod added, replaced or wrapped one or a match setting decides one,
/// the named implementations beyond the base game (<see cref="NamedImplementations.Record"/>: the stacks of pieces with their
/// parameters), the engine's version (<see cref="Sadk.Engine.Mods.EngineInfo.Version"/>)
/// and the match settings with their values (<see cref="Simulation.MatchSettings.Record"/>: a save's as they were when it was
/// made, a log's as the match started; a load or a replay takes them, the commands of the log change them), and, when there are
/// any, the content hashes of the match set's mods that are not built in (<see cref="ContentHashes"/>) and the Harmony patches
/// on simulation code (<see cref="Patches"/>, mod-surface.md §3.2 P8). A load or replay compares it with the running mod set's
/// (<see cref="Compare"/>) and warns of every part that differs: the match goes on by the running set's code and data, which
/// differs from the recorded match from there on.
/// <para>
/// The base game records nothing of its own rules and pieces (docs/remake/mod-api.md U4): a rule or a named piece whose layers are
/// all the base game's (<see cref="SimulationCatalog.BaseOwners"/>), none decided by a match setting, is left out, so the base game
/// opening one more changes no save's, log's or join hash's bytes.
/// </para>
/// <para>
/// A part an older file does not record is null (the registry checksum empty) and is not compared. Equality of two identities
/// is <see cref="Compare"/> yielding nothing, not the record's <c>==</c> (whose lists compare by reference).
/// </para>
/// </summary>
public sealed record MatchIdentity
{
    /// <summary>
    /// The newest form <see cref="Write"/> writes: 6 with <see cref="SlotSettings"/>, 5 with <see cref="MapScript"/>, 4 with
    /// <see cref="ContentHashes"/> or <see cref="Patches"/> (neither empty), 3 with <see cref="EngineVersion"/> or
    /// <see cref="MatchSettings"/>, 2 with <see cref="Named"/> alone; without any of them, form 1, which ends after the startup
    /// settings. The base game alone has none of the parts of form 4 and later and writes form 3, its bytes as before those parts
    /// existed.
    /// </summary>
    public const int FormatVersion = 6;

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
    /// The game rules beyond the base game: each recorded rule's name and layers, in name order (<see cref="RuleSet.Record"/>:
    /// a rule whose layers are the base game's alone is left out, docs/remake/mod-api.md U4); empty for the base game alone, null
    /// when not recorded. A file written before U4 lists every rule, the base game's too (<see cref="Compare"/> reads those as
    /// the base game's).
    /// </summary>
    public IReadOnlyList<(string Name, IReadOnlyList<RuleLayer> Layers)>? Rules { get; init; }

    /// <summary>
    /// The startup settings and their values, in name order.
    /// </summary>
    public IReadOnlyList<(string Name, string Value)>? StartupSettings { get; init; }

    /// <summary>
    /// The named implementations beyond the base game, <c>registry:name</c> and each name's stack as
    /// <c>owner:class[name=value,…]</c> joined by <c>&gt;</c>, bottom first, in name order (<see cref="NamedImplementations.Record"/>:
    /// the form of a rule's layers, the values of startup and match settings alike; a name whose stack is the base game's alone
    /// is left out, docs/remake/mod-api.md U4); null when there is none, or not recorded (form 1). A file written before U4 lists
    /// every name of the set once any is a mod's.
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
    /// The content hash of each mod of the match set that is not built in (docs/remake/mods.md §9.1,
    /// <see cref="SimulationCatalog.ContentHashes"/>), in load order, as id and hash: two remakes whose mods have the same id and
    /// version but other files differ here. Null when the match set has no such mod (the base game alone) or not recorded
    /// (before form 4).
    /// </summary>
    public IReadOnlyList<(string Id, string Hash)>? ContentHashes { get; init; }

    /// <summary>
    /// The Harmony patches on simulation code the match ran with (mod-surface.md §3.2 P8, <see cref="World.SimulationPatches"/>),
    /// as the patched method (<see cref="Sadk.Engine.Mods.ModPatches.TargetName"/>), the mod that patches it and the kind of
    /// patch (<see cref="Sadk.Engine.Mods.ModPatch.KindName"/>), in the order of target, owner and kind. Null when there is none,
    /// which a file of before form 4 cannot tell apart: <see cref="Compare"/> reads a missing part as none.
    /// </summary>
    public IReadOnlyList<(string Target, string Owner, string Kind)>? Patches { get; init; }

    /// <summary>
    /// The hash of the map's C# script the match ran (docs/remake/map-editor.md §6.2, <see cref="MatchMaps.HashOf(IEnumerable{MapScriptFile})"/>); null when
    /// it ran none, which a file of before form 5 cannot have.
    /// </summary>
    public string? MapScript { get; init; }

    /// <summary>
    /// The slot settings' values the match ran with that are not their defaults, as slot, setting and value, by slot, then name
    /// (<see cref="Simulation.MatchSettings.SlotRecord"/>: the set-up's <see cref="MatchSlot.Values"/>, which the save and the log
    /// keep with their set-up); null when every slot held the defaults, which a file of before form 6 cannot have.
    /// </summary>
    public IReadOnlyList<(int Slot, string Name, string Value)>? SlotSettings { get; init; }

    /// <summary>
    /// The <see cref="Patches"/> part of a patch list: null for none (so the identity keeps the form without it), else each
    /// patch's target, owner and kind in the list's order.
    /// </summary>
    public static IReadOnlyList<(string Target, string Owner, string Kind)>? PatchesOf(IReadOnlyList<Sadk.Engine.Mods.ModPatch> patches) =>
        patches.Count == 0 ? null : patches.Select(p => (p.Target, p.Owner, Sadk.Engine.Mods.ModPatch.KindName(p.Kind))).ToList();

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
    /// checksum, the match set, the startup settings, the engine's version, the mods' content hashes), the systems that match
    /// makes, its rules' layers (<see cref="RuleSet.ForMatch"/>), its named implementations
    /// (<see cref="NamedImplementations.ForMatch"/>), the match settings with their values and the set's patches on simulation
    /// code now (<see cref="SimulationCatalog.SimulationPatches"/>), as <see cref="World.Identity"/> has them for a world made
    /// with them now (a replay compares a log with it before it makes the world).
    /// </summary>
    public static MatchIdentity Of(SimulationCatalog catalog, Registry.Registry? registry, MatchSettings settings) => OfSet(catalog, registry) with
    {
        Systems = catalog.Systems.Where(s => s.RunsWith(settings)).Select(s => (s.Id, s.Owner)).ToList(),
        Rules = catalog.Rules.ForMatch(settings).Record,
        Named = catalog.Named.ForMatch(settings).Record,
        MatchSettings = settings.Record,
        Patches = PatchesOf(catalog.SimulationPatches()),
    };

    /// <summary>
    /// The parts of the identity that are the mod set's in every match: the registry's checksum, the match set, the startup
    /// settings, the engine's version and the mods' content hashes; the match's parts (systems, rules, named implementations,
    /// match settings, patches) are left for the caller.
    /// </summary>
    internal static MatchIdentity OfSet(SimulationCatalog catalog, Registry.Registry? registry) => new()
    {
        RegistryChecksum = registry?.Checksum ?? "",
        Mods = catalog.MatchSet,
        StartupSettings = catalog.StartupSettings,
        EngineVersion = Sadk.Engine.Mods.EngineInfo.Version.ToString(),
        ContentHashes = catalog.ContentHashes.Count > 0 ? catalog.ContentHashes : null,
    };

    /// <summary>
    /// The identity in the simulation's binary form: the form version, the registry checksum, then each part as its count plus
    /// one (0: not recorded) and its entries as strings; <see cref="Named"/> from form 2 on, <see cref="EngineVersion"/> and
    /// <see cref="MatchSettings"/> from form 3 on, <see cref="ContentHashes"/> and <see cref="Patches"/> (target, owner, kind)
    /// from form 4 on, which is written only when one of them has an entry, <see cref="MapScript"/> from form 5 on, written only
    /// with one, and <see cref="SlotSettings"/> (slot, name, value) in form 6, written only with an entry (<see cref="FormatVersion"/>).
    /// </summary>
    public void Write(SimBinaryWriter w)
    {
        uint form = SlotSettings is { Count: > 0 } ? 6u : MapScript is not null ? 5u : ContentHashes is { Count: > 0 } || Patches is { Count: > 0 } ? 4u
            : EngineVersion.Length > 0 || MatchSettings is not null ? 3u : Named is not null ? 2u : 1u;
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
        if (form >= 4)
        {
            WritePairs(w, ContentHashes);
            if (Patches is null) w.VarUInt(0);
            else
            {
                w.VarUInt((ulong)Patches.Count + 1);
                foreach (var (target, owner, kind) in Patches) { w.String(target); w.String(owner); w.String(kind); }
            }
        }
        if (form >= 5) w.String(MapScript);
        if (form >= 6)
        {
            w.VarUInt((ulong)SlotSettings!.Count + 1);
            foreach (var (slot, name, value) in SlotSettings) { w.VarInt(slot); w.String(name); w.String(value); }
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
        var hashes = version >= 4 ? ReadPairs(r) : null;
        List<(string, string, string)>? patches = null;
        if (version >= 4 && Present(r) is int patchCount)
        {
            patches = new(patchCount);
            for (int i = 0; i < patchCount; i++) patches.Add((r.String() ?? "", r.String() ?? "", r.String() ?? ""));
        }
        var script = version >= 5 ? r.String() : null;
        List<(int, string, string)>? slotSettings = null;
        if (version >= 6 && Present(r) is int slotCount)
        {
            slotSettings = new(slotCount);
            for (int i = 0; i < slotCount; i++) slotSettings.Add(((int)r.VarInt(), r.String() ?? "", r.String() ?? ""));
        }
        return new MatchIdentity
        {
            RegistryChecksum = checksum, Mods = mods, Systems = systems, Rules = rules, StartupSettings = startup, Named = named,
            EngineVersion = engine, MatchSettings = match, ContentHashes = hashes, Patches = patches,
            MapScript = script, SlotSettings = slotSettings,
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
    /// implementations, the engine's version, the names of the match settings (not their values: a load and a replay
    /// take the recorded values, <see cref="World.MatchSettings"/>) and the content hash of each mod both record one for. The
    /// patches on simulation code are compared whether recorded or not (a missing part is none): a match patched otherwise than
    /// it was recorded runs other code. The map's C# script is compared when both ran one: that a match goes on without its script
    /// is the world's to say (<see cref="World.BuildWarnings"/>). The slot settings' values are compared when both record them: a
    /// load and a replay take them from their set-up, and a name the running set does not declare the world names
    /// (<see cref="World.BuildWarnings"/>).
    /// <paramref name="what"/> names the record ("the save", "the log").
    /// <para>
    /// A rule or a named implementation only one side records is the same when it ran the base game's code there: its layers
    /// are all of <paramref name="baseOwners"/> (the running catalog's <see cref="SimulationCatalog.BaseOwners"/>), which a
    /// record of before docs/remake/mod-api.md U4 lists and a newer one leaves out. Without the base game's owners a rule only
    /// one side records is the same while it has one layer (the code a file written before the rule existed ran too), and the
    /// named implementations compare entry for entry.
    /// </para>
    /// </summary>
    public IReadOnlyList<string> Compare(MatchIdentity current, string what, IReadOnlySet<string>? baseOwners = null)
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
        if (Rules is { } rules && current.Rules is { } by && !SameRules(rules, by, baseOwners) && RuleSet.FingerprintOf(rules) is var recorded)
            warnings.Add($"{what} ran by the rules {(recorded.Length > 0 ? recorded : "of the base game alone")}; this mod set's are " +
                (RuleSet.FingerprintOf(by) is { Length: > 0 } byNow ? byNow : "the base game's alone"));
        if (StartupSettings is { } startup && current.StartupSettings is { } values && !startup.SequenceEqual(values))
            warnings.Add($"{what} ran with the startup settings {List(startup, "=")}; this mod set's are {List(values, "=")}");
        if (Named is { } named && current.Named is { } registered && !SameNamed(named, registered, baseOwners))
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
        if (ContentHashes is { } hashes && current.ContentHashes is { } files)
            foreach (var (id, hash) in hashes)
                if (files.FirstOrDefault(f => f.Id == id) is { Id: not null } theirs && theirs.Hash != hash)
                    warnings.Add($"{what} ran with other files of the mod {id} ({Short(hash)}…); this mod set's are {Short(theirs.Hash)}…");
        var patched = Patches ?? Array.Empty<(string, string, string)>();
        var patching = current.Patches ?? Array.Empty<(string, string, string)>();
        if (!patched.SequenceEqual(patching))
            warnings.Add($"{what} ran with the simulation patches {PatchList(patched)}; this mod set's are {PatchList(patching)}");
        if (MapScript is { } ran && current.MapScript is { } runs && ran != runs)
            warnings.Add($"{what} ran with another C# script of the map ({Short(ran)}…); the map's is {Short(runs)}… now");
        if (SlotSettings is { } slots && current.SlotSettings is { } taken && !slots.SequenceEqual(taken))
            warnings.Add($"{what} ran with the slot settings {SlotList(slots)}; this match has {SlotList(taken)}");
        return warnings;
    }

    /// <summary>
    /// The mods both have in another version or with other files (<see cref="ContentHashes"/>), each as its id and
    /// version, with the present one when that differs: what a player is told when a save runs on with other mods than it was made
    /// with. The hashes are in <see cref="Compare"/>'s lines, for the log.
    /// </summary>
    public IReadOnlyList<string> ChangedMods(MatchIdentity current)
    {
        var changed = new List<string>();
        foreach (var (id, version) in Mods ?? Array.Empty<(string, string)>())
        {
            if (current.Mods?.FirstOrDefault(m => m.Id == id) is not { Id: not null } now) continue;
            // the built-in mods are the engine's version, which every build changes
            if (ContentHashes?.FirstOrDefault(h => h.Id == id) is not { Id: not null } hash) continue;
            if (now.Version != version) changed.Add($"{id} {version} → {now.Version}");
            else if (current.ContentHashes?.FirstOrDefault(h => h.Id == id) is { Id: not null } other && other.Hash != hash.Hash)
                changed.Add($"{id} {version}");
        }
        return changed;
    }

    static string SlotList(IReadOnlyList<(int Slot, string Name, string Value)> values) =>
        values.Count == 0 ? "none" : string.Join(", ", values.Select(v => $"{v.Slot}:{v.Name}={v.Value}"));

    static string PatchList(IReadOnlyList<(string Target, string Owner, string Kind)> patches) =>
        patches.Count == 0 ? "none" : string.Join(", ", patches.Select(p => $"{p.Owner}: {p.Kind} {p.Target}"));

    // the same rules: every rule both record has the same layers, and a rule only one side records ran the base game's code
    // there (BaseAlone)
    static bool SameRules(IReadOnlyList<(string Name, IReadOnlyList<RuleLayer> Layers)> recorded,
        IReadOnlyList<(string Name, IReadOnlyList<RuleLayer> Layers)> running, IReadOnlySet<string>? baseOwners)
    {
        var a = recorded.ToDictionary(r => r.Name, r => r.Layers);
        var b = running.ToDictionary(r => r.Name, r => r.Layers);
        foreach (var name in a.Keys.Union(b.Keys))
        {
            bool inA = a.TryGetValue(name, out var la), inB = b.TryGetValue(name, out var lb);
            if (inA && inB ? !la!.SequenceEqual(lb!) : !BaseAlone((inA ? la! : lb!).Select(l => l.Owner).ToList(), baseOwners)) return false;
        }
        return true;
    }

    // the same named implementations: without the base game's owners entry for entry; with them every name both record has
    // the same stack, and a name only one side records ran the base game's classes alone there
    static bool SameNamed(IReadOnlyList<(string Name, string Implementation)> recorded, IReadOnlyList<(string Name, string Implementation)> running,
        IReadOnlySet<string>? baseOwners)
    {
        if (baseOwners is null) return recorded.SequenceEqual(running);
        var a = recorded.ToDictionary(r => r.Name, r => r.Implementation, StringComparer.Ordinal);
        var b = running.ToDictionary(r => r.Name, r => r.Implementation, StringComparer.Ordinal);
        foreach (var name in a.Keys.Union(b.Keys))
        {
            bool inA = a.TryGetValue(name, out var ia), inB = b.TryGetValue(name, out var ib);
            if (inA && inB ? ia != ib : !BaseAlone(OwnersOf(inA ? ia! : ib!), baseOwners)) return false;
        }
        return true;
    }

    // layers a record lists on one side only ran the base game's code there: all of them are the base game's owners' (a record
    // of before docs/remake/mod-api.md U4 lists such a rule or piece, a newer one leaves it out), or, without the owners, it is
    // one layer, the code a file written before the rule existed ran too
    static bool BaseAlone(List<string> owners, IReadOnlySet<string>? baseOwners) =>
        baseOwners is null ? owners.Count == 1 : owners.All(baseOwners.Contains);

    /// <summary>
    /// The owners of a named implementation's stack as <see cref="NamedImplementation.ToString"/> writes it
    /// (<c>owner:class[name=value,…]&gt;owner:class…</c>), bottom first: each layer's text up to its first <c>:</c>, the
    /// layers split at a <c>&gt;</c> outside a parameter list's brackets.
    /// </summary>
    static List<string> OwnersOf(string implementation)
    {
        var owners = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i <= implementation.Length; i++)
        {
            char c = i < implementation.Length ? implementation[i] : '>';
            if (c == '[') depth++;
            else if (c == ']' && depth > 0) depth--;
            else if (c == '>' && (depth == 0 || i == implementation.Length))
            {
                var layer = implementation[start..i];
                int colon = layer.IndexOf(':');
                owners.Add(colon < 0 ? layer : layer[..colon]);
                start = i + 1;
            }
        }
        return owners;
    }

    static string Short(string checksum) => checksum[..Math.Min(16, checksum.Length)];

    static string List(IReadOnlyList<(string, string)> pairs, string between) =>
        pairs.Count == 0 ? "none" : string.Join(", ", pairs.Select(p => p.Item1 + between + p.Item2));

    static string Ids(List<string> ids) => ids.Count == 0 ? "none" : string.Join(", ", ids);
}

using System.Reflection;

namespace Sadk.Engine.Simulation;

/// <summary>
/// The simulation code of one owner: the engine's assembly, or a mod's simulation assemblies; <c>Types</c>, when given,
/// instead of every type of <c>Code</c> (tests, a mod's chosen classes). <c>BuiltIn</c>: the base game built into the
/// engine (core.game), whose systems keep their own order and take the mods' systems between them.
/// </summary>
public sealed record SimulationSource(string Owner, IReadOnlyList<Assembly> Code, IReadOnlyList<Type>? Types = null, bool BuiltIn = false)
{
    public static SimulationSource Of(string owner, params Type[] types) => new(owner, Array.Empty<Assembly>(), types);
}

/// <summary>
/// What the simulation of a mod set is made of (docs/remake/sim-boundary.md §3, §7): the game commands, the systems of
/// the tick in their order, the game rules (<see cref="Rules"/>) and the named implementations (<see cref="Named"/>: the
/// placement rules, core.game's work behaviours), collected from the engine and from every loaded mod's simulation assemblies by
/// their attributes (<see cref="GameCommandAttribute"/>, <see cref="SimSystemAttribute"/>), as the intents are. It is rebuilt
/// whenever the mod set changes, and holds the mods' types, so it is dropped when the set unloads.
/// </summary>
public sealed class SimulationCatalog
{
    readonly Dictionary<WorldBuildPhase, IReadOnlyList<SystemType>> phases;

    SimulationCatalog(CommandRegistry commands, IReadOnlyList<SystemType> systems, Diagnostics diagnostics,
        Dictionary<WorldBuildPhase, IReadOnlyList<SystemType>> phases, RuleSet rules, NamedImplementations named,
        IReadOnlyList<(string Id, string Version)> matchSet, IReadOnlyList<(string Name, string Value)> startupSettings,
        IReadOnlyList<string> extendedBy, Mods.ModSettings? settings, IReadOnlyList<(string Id, string Hash)> contentHashes,
        IReadOnlyList<Type> grids, IReadOnlyDictionary<Type, IReadOnlyList<RuleParameter>> stateParameters)
    {
        this.settings = settings;
        StateParameters = stateParameters;
        Grids = grids;
        ContentHashes = contentHashes;
        ExtendedBy = extendedBy;
        Commands = commands;
        Systems = systems;
        Diagnostics = diagnostics;
        this.phases = phases;
        Rules = rules;
        Named = named;
        MatchSet = matchSet;
        StartupSettings = startupSettings;
    }

    /// <summary>
    /// The systems in the order a build phase calls them: the tick order with the moves of <see cref="BuildOrderAttribute"/>.
    /// </summary>
    public IReadOnlyList<SystemType> PhaseOrder(WorldBuildPhase phase) => phases.GetValueOrDefault(phase) ?? Systems;

    /// <summary>
    /// The setting properties of the component states of the set's simulation code (<see cref="ComponentState"/> classes with
    /// <see cref="StartupSettingAttribute"/>, <see cref="MatchSettingAttribute"/> or <see cref="SlotSettingAttribute"/> properties),
    /// by the state's class: the world's store sets them on every state its type makes (<see cref="ComponentStore"/>). A class
    /// without such a property is not in it.
    /// </summary>
    internal IReadOnlyDictionary<Type, IReadOnlyList<RuleParameter>> StateParameters { get; }

    public CommandRegistry Commands { get; }

    /// <summary>
    /// The classes that read older forms of the mods' saved state (<see cref="ISaveUpgrade"/>), in load order (within a source
    /// by full name).
    /// </summary>
    internal IReadOnlyList<(string Owner, Type Type)> SaveUpgrades { get; private init; } = Array.Empty<(string, Type)>();

    /// <summary>
    /// The grids the read model sends as patches (<see cref="ReadModel.PublishedGridAttribute"/>), in load order (within a
    /// source by full name); a world
    /// publishes one of each and its declared grid layers (<see cref="GridLayerStore.Published"/>).
    /// </summary>
    public IReadOnlyList<Type> Grids { get; }

    readonly Dictionary<Type, ICommandHandler> handlers = new();

    /// <summary>
    /// What runs a command of <paramref name="type"/> (<see cref="ICommandHandler"/>): the uppermost handler a mod registered
    /// under the command's id in <see cref="Named"/>, else the record's own (<see cref="CommandRecordHandler"/>). A world whose
    /// handlers read match settings asks its own (<see cref="World.Named"/>).
    /// </summary>
    public ICommandHandler HandlerOf(CommandType type)
    {
        lock (handlers)
        {
            if (!handlers.TryGetValue(type.Type, out var h))
                handlers[type.Type] = h = Named.TryGet<ICommandHandler>(CommandHandlers.Registry, type.Id, out var registered) ? registered : CommandRecordHandler.Instance;
            return h;
        }
    }

    /// <summary>
    /// The systems in the order they run every tick, those a match setting switches included (<see cref="SystemType.Switch"/>:
    /// a world whose match has the switch off leaves them out, <see cref="World.Systems"/>).
    /// </summary>
    public IReadOnlyList<SystemType> Systems { get; }

    /// <summary>
    /// The game rules of the set (docs/remake/mods.md §14, <see cref="SlotAttribute"/>), resolved once from the sources in load
    /// order and the startup settings that switch implementations.
    /// </summary>
    public RuleSet Rules { get; }

    /// <summary>
    /// The named implementations of the set (docs/remake/mods.md §14.1, <see cref="SlotAttribute.Pieces"/>; the placement rules,
    /// <see cref="PlacementRules.Registry"/>, and core.game's work behaviours), one registry per named contract, filled from the
    /// sources in load order, its match-switched classes as the settings' current values decide. Which names exist is the same
    /// in every match, so the load's checks of the definitions ask this set; a match runs by its own
    /// (<see cref="World.Named"/>, <see cref="NamedImplementations.ForMatch"/>).
    /// </summary>
    public NamedImplementations Named { get; }

    /// <summary>
    /// The owners whose code is the base game's: the engine's and the built-in mods' (<see cref="SimulationSource.BuiltIn"/>,
    /// core.game). A rule or a named piece whose layers are all theirs, none decided by a match setting, is left out of what a
    /// match records (<see cref="RuleSet.Record"/>, <see cref="NamedImplementations.Record"/>; docs/remake/mod-api.md U4), and a
    /// load or replay reads such a layer of an older record as the base game's (<see cref="MatchIdentity.Compare"/>).
    /// </summary>
    public IReadOnlySet<string> BaseOwners { get; private init; } = new HashSet<string>();

    /// <summary>
    /// The mod set's match set (docs/remake/mods.md §9.1, <c>ModSet.MatchSet</c>): the mods whose content reaches the simulation,
    /// in load order, as id and version; empty for a catalog built without a mod set.
    /// </summary>
    public IReadOnlyList<(string Id, string Version)> MatchSet { get; }

    /// <summary>
    /// The content hash of each mod of the match set that is not built in (docs/remake/mods.md §9.1, <c>ModSource.ContentHashOf</c>
    /// over the files the mod set loaded; for a mod that patches simulation code its client code too), in load order, as id and
    /// hash; empty for the base game alone and for a catalog built without a mod set. The match identity
    /// records it (<see cref="MatchIdentity.ContentHashes"/>), so the join refuses a peer whose mod of the same id and version
    /// has other files.
    /// </summary>
    public IReadOnlyList<(string Id, string Hash)> ContentHashes { get; }

    /// <summary>
    /// Where <see cref="SimulationPatches"/> reads the set's patches: the mod set's survey (<c>ModSet.SimulationPatches</c>),
    /// set when the set builds the catalog and cleared when it unloads; null for a catalog built without a mod set.
    /// </summary>
    public Func<IReadOnlyList<Mods.ModPatch>>? PatchSource { get; internal set; }

    /// <summary>
    /// The Harmony patches on simulation code that the set's mods hold now (mod-surface.md §3.2 P7, P8), taken again on each
    /// call, so a world made after a mod patched more takes those too; empty without a mod set or without such a patch.
    /// </summary>
    public IReadOnlyList<Mods.ModPatch> SimulationPatches() => PatchSource?.Invoke() ?? Array.Empty<Mods.ModPatch>();

    /// <summary>
    /// The mods of the match set that are not built in (<see cref="SimulationSource.BuiltIn"/>), in load order: a match of
    /// such a mod set runs a simulation the original's does not, and its saves are the remake's extended ones
    /// (<see cref="SaveGame.ExtendedFileExtension"/>). Empty for the base game alone and for mods that change only the
    /// presentation. A mod whose client code patches simulation code is in the match set (<c>ModSet.MatchSet</c>), so here too;
    /// a patch made after the load is the world's (<see cref="SaveGame.FileExtensionFor(World)"/>).
    /// </summary>
    public IReadOnlyList<string> ExtendedBy { get; }

    /// <summary>
    /// The mod set's startup settings and their values as the catalog was built (<see cref="Mods.ModSettings.Startup"/>).
    /// </summary>
    public IReadOnlyList<(string Name, string Value)> StartupSettings { get; }

    readonly Mods.ModSettings? settings;

    /// <summary>
    /// The mod set's match settings (<see cref="Simulation.MatchSettings"/>) with the values a new match starts with: the
    /// settings' current ones (the profile's, which the options set outside a match), or each one's declared default
    /// (<paramref name="defaults"/>: a save or a log that records none). A fresh object per call: a world owns its own.
    /// </summary>
    public MatchSettings MatchSettings(bool defaults = false) => Simulation.MatchSettings.From(settings, defaults);

    /// <summary>
    /// What kept the catalog from being complete (errors; a mod set with errors does not load) and what is worth a look
    /// (warnings), each with its owner.
    /// </summary>
    public Diagnostics Diagnostics { get; }

    /// <summary>
    /// The owner name of the engine's own commands and systems.
    /// </summary>
    public const string EngineOwner = EngineIds.Owner;

    /// <summary>
    /// The engine's assembly as a source.
    /// </summary>
    public static SimulationSource Engine => new(EngineOwner, new[] { typeof(SimulationCatalog).Assembly }, BuiltIn: true);

    /// <summary>
    /// The catalog of the engine and the given sources (in load order). <paramref name="settings"/> are the mod set's settings,
    /// which the switches of rules, named implementations and systems read (<see cref="RuleAttribute.Setting"/>,
    /// <see cref="NamedAttribute.Setting"/>, <see cref="SimSystemAttribute.Setting"/>) and the rules' and named
    /// implementations' parameters (<see cref="StartupSettingAttribute"/>, <see cref="MatchSettingAttribute"/>,
    /// <see cref="SlotSettingAttribute"/>). The settings the sources' own attributes declare are declared into them by the mod set's
    /// path (<see cref="Mods.ModSettings.DeclareMod(string, IEnumerable{Type}, IEnumerable{Mods.ISettingsStage})"/>, each class once:
    /// a mod set's settings hold them already), into new settings when none are given, so a catalog built without a mod set (the
    /// tests, the tools) runs its sources' settings at their declared defaults; a declaration that fails is an error of its
    /// source.
    /// <paramref name="matchSet"/> is the mod set's match set (<see cref="MatchSet"/>), <paramref name="contentHashes"/> the
    /// content hashes of its mods that are not built in (<see cref="ContentHashes"/>).
    /// </summary>
    public static SimulationCatalog Build(IEnumerable<SimulationSource> mods, Mods.ModSettings? settings = null,
        IReadOnlyList<(string Id, string Version)>? matchSet = null, IReadOnlyList<(string Id, string Hash)>? contentHashes = null)
    {
        var diagnostics = new Diagnostics();
        var commands = new CommandRegistry();
        var declared = new List<SystemType>();
        var grids = new List<Type>();
        var upgrades = new List<(string, Type)>();
        var ruleSources = new List<(string, IReadOnlyList<Type>)>();
        var stateParameters = new Dictionary<Type, IReadOnlyList<RuleParameter>>();
        var modStates = new ModStates.Check();
        var sourceList = mods.ToList();
        var sourceTypes = new[] { Engine }.Concat(sourceList).Select(source => (Source: source, Types:
            (source.Types ?? source.Code.SelectMany(a => AssemblyTypes.LoadableTypes(a, p => diagnostics.Error(source.Owner, p))))
                .OrderBy(t => t.FullName, StringComparer.Ordinal).ToList())).ToList();
        // a setting is declared once, by its attribute on the code that reads it (mods.md §6.2): the catalog declares its sources'
        // own as the mod set's settings stage does (ModSettings.DeclareMod), so a catalog built without a mod set's settings takes
        // them at their defaults; the mod set's settings hold them already, and a class declared once is not declared again
        settings ??= new Mods.ModSettings();
        foreach (var (source, types) in sourceTypes)
            try { settings.DeclareMod(source.Owner, types); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                diagnostics.Error(source.Owner, $"its settings: {e.Message}");
            }
        foreach (var (source, types) in sourceTypes)
        {
            ruleSources.Add((source.Owner, types));
            commands.Add(source.Owner, types, diagnostics);
            foreach (var t in types)
            {
                modStates.Add(source.Owner, t, diagnostics);
                if (t.IsDefined(typeof(ReadModel.PublishedGridAttribute), false))
                {
                    if (!typeof(ReadModel.PublishedGrid).IsAssignableFrom(t) || t.IsAbstract || t.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.EmptyTypes) is null)
                        diagnostics.Error(source.Owner, $"{t.FullName}: a [PublishedGrid] must be a concrete PublishedGrid with a constructor without parameters");
                    else grids.Add(t);
                }
                if (typeof(ISaveUpgrade).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false })
                {
                    if (t.GetConstructor(Type.EmptyTypes) is null)
                        diagnostics.Error(source.Owner, $"{t.FullName}: an ISaveUpgrade needs a public constructor without parameters");
                    else upgrades.Add((source.Owner, t));
                }
                // a component state's setting properties, set on each state its type makes
                if (typeof(ComponentState).IsAssignableFrom(t) && !t.IsAbstract
                    && SimulationSettings.RuleParameters(t, source.Owner, t.FullName ?? t.Name, settings, diagnostics, out var stateSettings)
                    && stateSettings.Count > 0)
                    stateParameters[t] = stateSettings;
                if (t.GetCustomAttribute<SimSystemAttribute>() is not { } s) continue;
                var where = t.FullName ?? t.Name;
                string? matchSwitch = null;
                if (s.Setting is { } setting)
                {
                    if (!SimulationSettings.RuleSwitch(setting, source.Owner, where, settings, diagnostics, out var on, out matchSwitch)) continue;
                    if (!on && matchSwitch is null) continue;
                }
                if (!SimulationSettings.RuleParameters(t, source.Owner, where, settings, diagnostics, out var parameters)) continue;
                if (!typeof(SimSystem).IsAssignableFrom(t) || t.IsAbstract) diagnostics.Error(source.Owner, $"{where}: a [SimSystem] must be a concrete SimSystem");
                else if (!s.Id.StartsWith(source.Owner + ".", StringComparison.Ordinal))
                    diagnostics.Error(source.Owner, $"{where} declares the system {s.Id}, which is outside its own namespace \"{source.Owner}.\"");
                else if (t.GetConstructor(Type.EmptyTypes) is null) diagnostics.Error(source.Owner, $"{s.Id}: {where} needs a public constructor without parameters");
                else if (declared.Find(d => d.Id == s.Id) is { } first) diagnostics.Error(source.Owner, $"declares the system {s.Id} a second time (first: {first.Type.FullName})");
                else if (s.Every < 1) diagnostics.Error(source.Owner, $"{s.Id}: {where} runs every {s.Every} ticks; a system's period (Every) is 1 or more");
                else if (s.Replaces is not null && (s.After is not null || s.Before is not null))
                    diagnostics.Error(source.Owner, $"the system {s.Id} replaces {s.Replaces} and takes its slot: it names no After or Before");
                else declared.Add(new SystemType(s.Id, source.Owner, t, s.After, s.Before)
                {
                    BuildOrders = t.GetCustomAttributes<BuildOrderAttribute>().ToList(),
                    Base = source.BuiltIn,
                    Replaces = s.Replaces,
                    Switch = matchSwitch,
                    Every = s.Every,
                    Parameters = parameters,
                });
            }
        }
        var ordered = Order(declared, diagnostics);
        var baseOwners = sourceTypes.Where(s => s.Source.BuiltIn).Select(s => s.Source.Owner).ToHashSet(StringComparer.Ordinal);
        var rules = RuleSet.Resolve(ruleSources, settings, diagnostics, baseOwners);
        var named = NamedImplementations.Resolve(ruleSources, diagnostics, settings,
            (registry, name) => registry == CommandHandlers.Registry && commands.TryGet(name, out _) ? CommandRecordHandler.Instance : null,
            baseOwners);
        if (named.Registry(CommandHandlers.Registry) is { } handlers)
            foreach (var (name, h) in handlers.Entries)
                if (!commands.TryGet(name, out _))
                    diagnostics.Error(h.Owner, $"{h.Type.FullName} handles the command {name}, which no loaded mod declares");
        GridLayerTypes.Check(named, grids, diagnostics);
        var extendedBy = (matchSet ?? Array.Empty<(string, string)>()).Select(m => m.Id).Where(id => !baseOwners.Contains(id)).ToList();
        return new SimulationCatalog(commands, ordered, diagnostics, PhaseOrders(ordered, diagnostics), rules, named,
            matchSet ?? Array.Empty<(string, string)>(), settings?.Startup().ToList() ?? new List<(string, string)>(), extendedBy, settings,
            contentHashes ?? Array.Empty<(string, string)>(), grids, stateParameters) { BaseOwners = baseOwners, SaveUpgrades = upgrades };
    }

    /// <summary>
    /// Each build phase's order: the tick order, then each move of a system (in tick order of the moving systems) applied
    /// in turn: the system is taken out and put right before or after the one it names.
    /// </summary>
    static Dictionary<WorldBuildPhase, IReadOnlyList<SystemType>> PhaseOrders(IReadOnlyList<SystemType> ordered, Diagnostics diagnostics)
    {
        var result = new Dictionary<WorldBuildPhase, IReadOnlyList<SystemType>>();
        foreach (var phase in Enum.GetValues<WorldBuildPhase>())
        {
            var list = ordered.ToList();
            foreach (var s in ordered)
                foreach (var move in s.BuildOrders.Where(m => m.Phase == phase))
                {
                    if ((move.After is null) == (move.Before is null))
                    {
                        diagnostics.Error(s.Owner, $"{s.Id}: a [BuildOrder({phase})] names exactly one of After and Before");
                        continue;
                    }
                    var name = move.After ?? move.Before!;
                    if (name == s.Id || list.FindIndex(x => x.Id == name) < 0)
                    {
                        diagnostics.Error(s.Owner, $"the system {s.Id} moves {(move.After is not null ? "after" : "before")} {name} in the build phase {phase}, which no loaded mod declares");
                        continue;
                    }
                    list.Remove(s);
                    int at = list.FindIndex(x => x.Id == name);
                    list.Insert(move.After is not null ? at + 1 : at, s);
                }
            result[phase] = list;
        }
        return result;
    }

    /// <summary>
    /// The tick's order (the binding architecture §7). The engine's and the built-in base game's systems first, in the one
    /// order their <c>After</c> and <c>Before</c> give (a choice they leave is taken by declaration order; a circle is an
    /// error). Then every mod's system in load order (within a mod by the type's full name), slotted in beside its anchor:
    /// with <c>After</c> right after that system (behind the mods' systems slotted there before it), with <c>Before</c>
    /// right before that one, with both right after the first, which must then run before the second; without either at
    /// the end of the tick. An anchor names a base system or one of a mod loaded earlier (or of the same mod, declared
    /// earlier).
    /// </summary>
    static IReadOnlyList<SystemType> Order(List<SystemType> systems, Diagnostics diagnostics)
    {
        var known = systems.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        bool ok = true;
        foreach (var s in systems)
        {
            foreach (var (name, after) in new[] { (s.After, true), (s.Before, false) })
                if (name is not null && !known.Contains(name))
                {
                    diagnostics.Error(s.Owner, $"the system {s.Id} runs {(after ? "after" : "before")} {name}, which no loaded mod declares");
                    ok = false;
                }
            if (s.Replaces is { } replaced && !known.Contains(replaced))
            {
                diagnostics.Error(s.Owner, $"the system {s.Id} replaces {replaced}, which no loaded mod declares");
                ok = false;
            }
            if (s.Base && s.Replaces is not null)
            {
                diagnostics.Error(s.Owner, $"the base system {s.Id} replaces {s.Replaces}: only a mod's system replaces one");
                ok = false;
            }
        }
        if (!ok) return Array.Empty<SystemType>();
        var order = BaseOrder(systems.Where(s => s.Base).ToList(), diagnostics);
        if (order is null) return Array.Empty<SystemType>();
        // the mods' systems slotted right after an anchor, so a later one goes behind them
        var slottedAfter = new Dictionary<string, List<SystemType>>(StringComparer.Ordinal);
        var replacedBy = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var s in ModInsertionOrder(systems.Where(s => !s.Base).ToList()))
        {
            int Position(string id) => order.FindIndex(x => x.Id == id);
            if (s.Replaces is { } replaced)
            {
                // its slot: right after the replaced system, which stays (state, saves) without its tick
                if (Position(replaced) < 0)
                {
                    diagnostics.Error(s.Owner, $"the system {s.Id} replaces {replaced}, a system of a mod loaded after it (or declared after it in its mod)");
                    return Array.Empty<SystemType>();
                }
                if (replacedBy.TryGetValue(replaced, out var first))
                {
                    diagnostics.Error(s.Owner, $"the system {s.Id} replaces {replaced}, which {first} replaces already: replace {first} instead");
                    return Array.Empty<SystemType>();
                }
                if (order[Position(replaced)].Switch is { } replacedSwitch)
                {
                    diagnostics.Error(s.Owner, $"the system {s.Id} replaces {replaced}, which the match setting {replacedSwitch} switches: replace a system every match has");
                    return Array.Empty<SystemType>();
                }
                replacedBy[replaced] = s.Id;
                order.Insert(Position(replaced) + 1, s);
                continue;
            }
            if (s.After is { } a && Position(a) < 0 || s.Before is { } b0 && Position(b0) < 0)
            {
                diagnostics.Error(s.Owner, $"the system {s.Id} names {(Position(s.After ?? "") < 0 ? s.After : s.Before)}, a system of a mod loaded after it (or declared after it in its mod): name a system that is already in place");
                return Array.Empty<SystemType>();
            }
            int at;
            if (s.After is { } anchor)
            {
                var behind = slottedAfter.TryGetValue(anchor, out var list) ? list : slottedAfter[anchor] = new List<SystemType>();
                at = behind.Select(x => Position(x.Id)).Append(Position(anchor)).Max() + 1;
                if (s.Before is { } before)
                {
                    if (Position(anchor) >= Position(before))
                    {
                        diagnostics.Error(s.Owner, $"the system {s.Id} runs after {anchor} and before {before}, but those run before and after each other the other way round");
                        return Array.Empty<SystemType>();
                    }
                    at = Math.Min(at, Position(before));
                }
                behind.Add(s);
            }
            else if (s.Before is { } before) at = Position(before);
            else at = order.Count;
            order.Insert(at, s);
        }
        // a replaced system keeps its place for the world's build and its saves; the replacement runs its tick
        for (int i = 0; i < order.Count; i++)
            if (replacedBy.TryGetValue(order[i].Id, out var by)) order[i] = order[i] with { ReplacedBy = by };
        return order;
    }

    // the mods' systems in load order, a mod's own in an order that places each system's anchors of the same mod before it
    // (the type's full name where that leaves a choice); a circle among them is left to the slotting, which refuses it
    static IEnumerable<SystemType> ModInsertionOrder(List<SystemType> systems)
    {
        foreach (var mod in systems.GroupBy(s => s.Owner))
        {
            var own = mod.ToList();
            var placed = new HashSet<string>(StringComparer.Ordinal);
            var ids = own.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
            bool Ready(SystemType s) => (s.After is not { } a || !ids.Contains(a) || placed.Contains(a))
                && (s.Before is not { } b || !ids.Contains(b) || placed.Contains(b));
            while (own.Count > 0)
            {
                var next = own.FirstOrDefault(Ready) ?? own[0];
                own.Remove(next);
                placed.Add(next.Id);
                yield return next;
            }
        }
    }

    // the base systems' one order (a choice their constraints leave by declaration order, a circle an error); a base system
    // may not name a mod's
    static List<SystemType>? BaseOrder(List<SystemType> systems, Diagnostics diagnostics)
    {
        var index = systems.Select((s, i) => (s.Id, i)).ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);
        var next = systems.Select(_ => new List<int>()).ToList();
        var incoming = new int[systems.Count];
        for (int i = 0; i < systems.Count; i++)
        {
            var s = systems[i];
            foreach (var (name, after) in new[] { (s.After, true), (s.Before, false) })
            {
                if (name is null) continue;
                if (!index.TryGetValue(name, out int other))
                {
                    diagnostics.Error(s.Owner, $"the base system {s.Id} runs {(after ? "after" : "before")} {name}, which is no base system");
                    return null;
                }
                if (after) { next[other].Add(i); incoming[i]++; }
                else { next[i].Add(other); incoming[other]++; }
            }
        }
        var order = new List<SystemType>();
        var ready = new SortedSet<int>(Enumerable.Range(0, systems.Count).Where(i => incoming[i] == 0));
        while (ready.Count > 0)
        {
            int n = ready.Min;
            ready.Remove(n);
            order.Add(systems[n]);
            foreach (int m in next[n])
                if (--incoming[m] == 0) ready.Add(m);
        }
        if (order.Count < systems.Count)
        {
            diagnostics.Error("", $"the systems {string.Join(", ", systems.Where(s => !order.Contains(s)).Select(s => s.Id))} run before and after each other");
            return null;
        }
        return order;
    }
}

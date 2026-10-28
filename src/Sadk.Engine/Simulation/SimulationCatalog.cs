using System.Reflection;

namespace Sadk.Engine.Simulation;

/// <summary>
/// The simulation code of one owner: the engine's assembly, or a mod's simulation assemblies; <c>Types</c>, when given,
/// instead of every type of <c>Code</c> (tests, a mod's chosen classes).
/// </summary>
public sealed record SimulationSource(string Owner, IReadOnlyList<Assembly> Code, IReadOnlyList<Type>? Types = null)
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
        IReadOnlyList<(string Id, string Version)> matchSet, IReadOnlyList<(string Name, string Value)> startupSettings)
    {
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

    public CommandRegistry Commands { get; }

    /// <summary>
    /// The systems in the order they run every tick.
    /// </summary>
    public IReadOnlyList<SystemType> Systems { get; }

    /// <summary>
    /// The game rules of the set (docs/remake/mods.md §14, <see cref="RuleAttribute"/>), resolved once from the sources in load
    /// order and the startup settings that switch implementations.
    /// </summary>
    public RuleSet Rules { get; }

    /// <summary>
    /// The named implementations of the set (docs/remake/mods.md §14.1, <see cref="NamedAttribute"/>; the placement rules,
    /// <see cref="PlacementRules.Registry"/>, and core.game's work behaviours), one registry per named contract, filled from the sources in load order.
    /// </summary>
    public NamedImplementations Named { get; }

    /// <summary>
    /// The mod set's match set (docs/remake/mods.md §9.1, <c>ModSet.MatchSet</c>): the mods whose content reaches the simulation,
    /// in load order, as id and version; empty for a catalog built without a mod set.
    /// </summary>
    public IReadOnlyList<(string Id, string Version)> MatchSet { get; }

    /// <summary>
    /// The mod set's startup settings and their values as the catalog was built (<see cref="Mods.ModSettings.Startup"/>).
    /// </summary>
    public IReadOnlyList<(string Name, string Value)> StartupSettings { get; }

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
    public static SimulationSource Engine => new(EngineOwner, new[] { typeof(SimulationCatalog).Assembly });

    /// <summary>
    /// The catalog of the engine and the given sources (in load order). <paramref name="settings"/> are the mod set's settings,
    /// which the switches of rules, named implementations and systems read (<see cref="RuleAttribute.Setting"/>,
    /// <see cref="NamedAttribute.Setting"/>, <see cref="SimSystemAttribute.Setting"/>) and the rules' and named
    /// implementations' parameters (<see cref="StartupSettingAttribute"/>); a source without either needs none.
    /// <paramref name="matchSet"/> is the mod set's match set (<see cref="MatchSet"/>).
    /// </summary>
    public static SimulationCatalog Build(IEnumerable<SimulationSource> mods, Mods.ModSettings? settings = null,
        IReadOnlyList<(string Id, string Version)>? matchSet = null)
    {
        var diagnostics = new Diagnostics();
        var commands = new CommandRegistry();
        var declared = new List<SystemType>();
        var ruleSources = new List<(string, IReadOnlyList<Type>)>();
        foreach (var source in new[] { Engine }.Concat(mods))
        {
            var types = (source.Types ?? source.Code.SelectMany(a => AssemblyTypes.LoadableTypes(a, p => diagnostics.Error(source.Owner, p))))
                .OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();
            ruleSources.Add((source.Owner, types));
            commands.Add(source.Owner, types, diagnostics);
            foreach (var t in types)
            {
                if (t.GetCustomAttribute<SimSystemAttribute>() is not { } s) continue;
                var where = t.FullName ?? t.Name;
                if (s.Setting is { } setting && !SimulationSettings.SwitchedOn(setting, source.Owner, where, settings, diagnostics)) continue;
                if (!typeof(SimSystem).IsAssignableFrom(t) || t.IsAbstract) diagnostics.Error(source.Owner, $"{where}: a [SimSystem] must be a concrete SimSystem");
                else if (!s.Id.StartsWith(source.Owner + ".", StringComparison.Ordinal))
                    diagnostics.Error(source.Owner, $"{where} declares the system {s.Id}, which is outside its own namespace \"{source.Owner}.\"");
                else if (t.GetConstructor(Type.EmptyTypes) is null) diagnostics.Error(source.Owner, $"{s.Id}: {where} needs a public constructor without parameters");
                else if (declared.Find(d => d.Id == s.Id) is { } first) diagnostics.Error(source.Owner, $"declares the system {s.Id} a second time (first: {first.Type.FullName})");
                else declared.Add(new SystemType(s.Id, source.Owner, t, s.After, s.Before)
                {
                    BuildOrders = t.GetCustomAttributes<BuildOrderAttribute>().ToList(),
                });
            }
        }
        var ordered = Order(declared, diagnostics);
        var rules = RuleSet.Resolve(ruleSources, settings, diagnostics);
        var named = NamedImplementations.Resolve(ruleSources, diagnostics, settings);
        return new SimulationCatalog(commands, ordered, diagnostics, PhaseOrders(ordered, diagnostics), rules, named,
            matchSet ?? Array.Empty<(string, string)>(), settings?.Startup().ToList() ?? new List<(string, string)>());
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
    /// The order the constraints give, a choice they leave taken by declaration order (the mods' load order, then the type's
    /// name); a circle is an error (the binding architecture §7).
    /// </summary>
    static IReadOnlyList<SystemType> Order(List<SystemType> systems, Diagnostics diagnostics)
    {
        var index = systems.Select((s, i) => (s.Id, i)).ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);
        var next = systems.Select(_ => new List<int>()).ToList();
        var incoming = new int[systems.Count];
        void Edge(int from, int to)
        {
            next[from].Add(to);
            incoming[to]++;
        }
        bool ok = true;
        for (int i = 0; i < systems.Count; i++)
        {
            var s = systems[i];
            foreach (var (name, after) in new[] { (s.After, true), (s.Before, false) })
            {
                if (name is null) continue;
                if (!index.TryGetValue(name, out int other))
                {
                    diagnostics.Error(s.Owner, $"the system {s.Id} runs {(after ? "after" : "before")} {name}, which no loaded mod declares");
                    ok = false;
                    continue;
                }
                if (after) Edge(other, i);
                else Edge(i, other);
            }
        }
        if (!ok) return Array.Empty<SystemType>();
        var order = new List<SystemType>();
        // where the constraints leave a choice, the system declared first runs first: the mods' load order, then the type's
        // full name within a mod (the list's order), the same on every peer of a match, so two mods that know nothing of
        // each other may put systems at the same place of the tick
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
            return Array.Empty<SystemType>();
        }
        return order;
    }
}

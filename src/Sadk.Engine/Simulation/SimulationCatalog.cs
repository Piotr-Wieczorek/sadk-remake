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
/// What the simulation of a mod set is made of (docs/remake/sim-boundary.md §3, §7): the game commands and the systems of
/// the tick in their order, collected from the engine and from every loaded mod's simulation assemblies by their
/// attributes (<see cref="GameCommandAttribute"/>, <see cref="SimSystemAttribute"/>), as the intents are. It is rebuilt
/// whenever the mod set changes, and holds the mods' types, so it is dropped when the set unloads.
/// </summary>
public sealed class SimulationCatalog
{
    SimulationCatalog(CommandRegistry commands, IReadOnlyList<SystemType> systems, IReadOnlyList<string> errors)
    {
        Commands = commands;
        Systems = systems;
        Errors = errors;
    }

    public CommandRegistry Commands { get; }

    /// <summary>
    /// The systems in the order they run every tick.
    /// </summary>
    public IReadOnlyList<SystemType> Systems { get; }

    /// <summary>
    /// What kept the catalog from being complete; a mod set with errors does not load.
    /// </summary>
    public IReadOnlyList<string> Errors { get; }

    /// <summary>
    /// The owner name of the engine's own commands and systems.
    /// </summary>
    public static string EngineOwner => "engine";

    /// <summary>
    /// The engine's assembly as a source.
    /// </summary>
    public static SimulationSource Engine => new(EngineOwner, new[] { typeof(SimulationCatalog).Assembly });

    /// <summary>
    /// The catalog of the engine and the given sources (in load order).
    /// </summary>
    public static SimulationCatalog Build(IEnumerable<SimulationSource> mods)
    {
        var errors = new List<string>();
        var commands = new CommandRegistry();
        var declared = new List<SystemType>();
        foreach (var source in new[] { Engine }.Concat(mods))
        {
            var types = (source.Types ?? source.Code.SelectMany(a => TypesOf(a, source.Owner, errors)))
                .OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();
            commands.Add(source.Owner, types, errors);
            foreach (var t in types)
            {
                if (t.GetCustomAttribute<SimSystemAttribute>() is not { } s) continue;
                var where = t.FullName ?? t.Name;
                if (!typeof(SimSystem).IsAssignableFrom(t) || t.IsAbstract) errors.Add($"[{source.Owner}] {where}: a [SimSystem] must be a concrete SimSystem");
                else if (!s.Id.StartsWith(source.Owner + ".", StringComparison.Ordinal))
                    errors.Add($"[{source.Owner}] {where} declares the system {s.Id}, which is outside its own namespace \"{source.Owner}.\"");
                else if (t.GetConstructor(Type.EmptyTypes) is null) errors.Add($"[{source.Owner}] {s.Id}: {where} needs a public constructor without parameters");
                else if (declared.Find(d => d.Id == s.Id) is { } first) errors.Add($"[{source.Owner}] declares the system {s.Id} a second time (first: {first.Type.FullName})");
                else declared.Add(new SystemType(s.Id, source.Owner, t, s.After, s.Before));
            }
        }
        var ordered = Order(declared, errors);
        return new SimulationCatalog(commands, ordered, errors);
    }

    static IEnumerable<Type> TypesOf(Assembly asm, string owner, List<string> errors)
    {
        try { return asm.GetTypes(); }
        catch (ReflectionTypeLoadException e)
        {
            errors.Add($"[{owner}] {asm.GetName().Name}: {e.LoaderExceptions.FirstOrDefault()?.Message}");
            return e.Types.OfType<Type>();
        }
    }

    /// <summary>
    /// The one order the constraints allow; an open pair or a circle is an error (the binding architecture §7).
    /// </summary>
    static IReadOnlyList<SystemType> Order(List<SystemType> systems, List<string> errors)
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
                    errors.Add($"[{s.Owner}] the system {s.Id} runs {(after ? "after" : "before")} {name}, which no loaded mod declares");
                    ok = false;
                    continue;
                }
                if (after) Edge(other, i);
                else Edge(i, other);
            }
        }
        if (!ok) return Array.Empty<SystemType>();
        var order = new List<SystemType>();
        var ready = Enumerable.Range(0, systems.Count).Where(i => incoming[i] == 0).ToList();
        while (ready.Count > 0)
        {
            if (ready.Count > 1)
            {
                errors.Add($"the order of the systems {string.Join(" and ", ready.Take(2).Select(i => systems[i].Id))} is open: " +
                           "a system needs After or Before so that every place in the tick is taken by one system");
                return Array.Empty<SystemType>();
            }
            int n = ready[0];
            ready.Clear();
            order.Add(systems[n]);
            foreach (int m in next[n])
                if (--incoming[m] == 0) ready.Add(m);
        }
        if (order.Count < systems.Count)
        {
            errors.Add($"the systems {string.Join(", ", systems.Where(s => !order.Contains(s)).Select(s => s.Id))} run before and after each other");
            return Array.Empty<SystemType>();
        }
        return order;
    }
}

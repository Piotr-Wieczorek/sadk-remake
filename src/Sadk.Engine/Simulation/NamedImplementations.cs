using System.Reflection;
using Sadk.Engine.Mods;

namespace Sadk.Engine.Simulation;

/// <summary>
/// Declares a contract whose implementations are registered by name (docs/remake/mods.md §14.1): an interface whose
/// implementations are classes with a <see cref="NamedAttribute"/> in the simulation assemblies, collected by the
/// <see cref="SimulationCatalog"/> into one <see cref="NamedRegistry{T}"/> per contract, the <paramref name="registry"/>
/// named here. Data names the implementation it wants (core.game's work behaviours: <c>BuildingDef.Production.Behaviour</c>);
/// a mod adds a name or replaces one by registering a class under it.
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class NamedContractAttribute(string registry) : Attribute
{
    /// <summary>
    /// The registry's key (<see cref="NamedImplementations.Registry"/>).
    /// </summary>
    public string Registry { get; } = registry;
}

/// <summary>
/// Registers the class under <paramref name="name"/> in the registry of the one named contract it implements
/// (<see cref="NamedContractAttribute"/>). A contract's own attribute derives from this one (core.game's
/// <c>[WorkBehaviour("work.mining")]</c>). The class is concrete and has a public constructor without parameters; the catalog
/// makes one object of it, which serves every match of the mod set, so it keeps no state of a match.
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public class NamedAttribute(string name) : Attribute
{
    public string Name { get; } = name;

    /// <summary>
    /// A bool <see cref="SettingScope.Startup"/> setting (a name without a dot is the mod's own) that switches the class, as
    /// <see cref="RuleAttribute.Setting"/> switches a rule: while it is false the class is not registered, and a name it
    /// replaces keeps the implementation of the mod before (<c>[PlacementRule("placement.nearWater", Setting = "wideShores")]</c>).
    /// </summary>
    public string? Setting { get; init; }
}

/// <summary>
/// One registration of a name: the contract's registry, the name, the mod that brought the class, the class and its object,
/// and the values of its startup-setting properties (<see cref="StartupSettingAttribute"/>, <c>[name=value,…]</c>; empty for
/// none).
/// </summary>
public sealed record NamedImplementation(string Registry, string Name, string Owner, Type Type, object Instance, string Parameters = "")
{
    /// <summary>
    /// <c>owner:class</c> with the parameters, as a match records it.
    /// </summary>
    public override string ToString() => $"{Owner}:{Type.FullName ?? Type.Name}{Parameters}";
}

/// <summary>
/// The named implementations of a mod set (<see cref="SimulationCatalog.Named"/>): per named contract a
/// <see cref="NamedRegistry{T}"/> of its registrations, filled owner by owner in load order (within an owner by class full
/// name), so a later mod's class under a name replaces an earlier one.
/// <para>
/// What a match records of them (<see cref="Record"/>: a save, a command log, <see cref="MatchIdentity.Named"/>) and the
/// part they add to the world's checksum (<see cref="WriteChecksum"/>) are there only when more than one mod registered:
/// a mod added or replaced a name. A set whose names all come from the base game (compatibility mode) records nothing,
/// and its saves and checksums stay the original's.
/// </para>
/// </summary>
[ModApi]
public sealed class NamedImplementations
{
    readonly Dictionary<string, NamedRegistry<NamedImplementation>> registries;

    NamedImplementations(Dictionary<string, NamedRegistry<NamedImplementation>> registries, IReadOnlyList<NamedImplementation> all)
    {
        this.registries = registries;
        if (all.Select(i => i.Owner).Distinct().Count() < 2) return;
        Record = registries.OrderBy(r => r.Key, StringComparer.Ordinal)
            .SelectMany(r => r.Value.Entries.Select(e => ($"{r.Key}:{e.Name}", e.Value.ToString()))).ToList();
        Fingerprint = string.Join(";", Record.Select(p => $"{p.Name}={p.Implementation}"));
    }

    /// <summary>
    /// A set without named implementations.
    /// </summary>
    public static NamedImplementations Empty { get; } = new(new(), Array.Empty<NamedImplementation>());

    /// <summary>
    /// The registry of a contract (<see cref="NamedContractAttribute.Registry"/>), or null when nothing registered in it.
    /// </summary>
    public NamedRegistry<NamedImplementation>? Registry(string registry) => registries.GetValueOrDefault(registry);

    /// <summary>
    /// Whether <paramref name="name"/> has an implementation in <paramref name="registry"/>.
    /// </summary>
    public bool Contains(string registry, string name) => Registry(registry)?.Contains(name) == true;

    /// <summary>
    /// The object registered last under <paramref name="name"/> in <paramref name="registry"/>, as its contract.
    /// </summary>
    public bool TryGet<T>(string registry, string name, out T implementation) where T : class
    {
        if (Registry(registry) is { } r && r.TryGet(name, out var found) && found.Instance is T t)
        {
            implementation = t;
            return true;
        }
        implementation = null!;
        return false;
    }

    /// <summary>
    /// Every name's active implementation as a match records it, <c>registry:name</c> and <c>owner:class</c> in name order;
    /// null when a single mod registered all of them.
    /// </summary>
    public IReadOnlyList<(string Name, string Implementation)>? Record { get; }

    /// <summary>
    /// <see cref="Record"/> as one line (<c>name=owner:class</c> joined by <c>;</c>), empty without a record.
    /// </summary>
    public string Fingerprint { get; } = "";

    /// <summary>
    /// The part of the world's checksum: the fingerprint when there is a <see cref="Record"/>, nothing otherwise.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        if (Record is not null) w.String(Fingerprint);
    }

    /// <summary>
    /// The named implementations of the given types, owner by owner in load order (within an owner by full name); a class
    /// whose switch (<see cref="NamedAttribute.Setting"/>) is off in <paramref name="settings"/> is left out, and its
    /// startup-setting properties (<see cref="StartupSettingAttribute"/>) are set right after its constructor. What is
    /// wrong is added to <paramref name="diagnostics"/> with the owner: a class without a name, one that is not concrete, implements no named contract
    /// or two, has no public constructor without parameters or whose constructor fails; a name an owner registers twice; two
    /// contracts of one registry; a switch that is no declared bool startup setting, a startup-setting property its setting
    /// does not fit.
    /// </summary>
    public static NamedImplementations Resolve(IEnumerable<(string Owner, IReadOnlyList<Type> Types)> sources, Diagnostics diagnostics,
        ModSettings? settings = null)
    {
        var registries = new Dictionary<string, NamedRegistry<NamedImplementation>>(StringComparer.Ordinal);
        var contracts = new Dictionary<string, Type>(StringComparer.Ordinal);
        var all = new List<NamedImplementation>();
        foreach (var (owner, types) in sources)
            foreach (var t in types.OrderBy(t => t.FullName, StringComparer.Ordinal))
            {
                if (t.GetCustomAttribute<NamedAttribute>(false) is not { } attribute) continue;
                var where = t.FullName ?? t.Name;
                if (string.IsNullOrEmpty(attribute.Name))
                {
                    diagnostics.Error(owner, $"a [{Short(attribute)}] class needs a name", where);
                    continue;
                }
                if (!t.IsClass || t.IsAbstract)
                {
                    diagnostics.Error(owner, $"a [{Short(attribute)}] class must be concrete", where);
                    continue;
                }
                var implemented = t.GetInterfaces().Where(i => i.GetCustomAttribute<NamedContractAttribute>(false) is not null).ToList();
                if (implemented.Count != 1)
                {
                    diagnostics.Error(owner, $"a [{Short(attribute)}] class implements exactly one named contract (one with [NamedContract]); it implements {implemented.Count}", where);
                    continue;
                }
                var registry = implemented[0].GetCustomAttribute<NamedContractAttribute>(false)!.Registry;
                if (contracts.TryGetValue(registry, out var known) && known != implemented[0])
                {
                    diagnostics.Error(owner, $"the registry {registry} is declared by {known.FullName} and by {implemented[0].FullName}", where);
                    continue;
                }
                contracts[registry] = implemented[0];
                if (attribute.Setting is { } setting && !SimulationSettings.SwitchedOn(setting, owner, where, settings, diagnostics)) continue;
                if (all.Find(i => i.Registry == registry && i.Name == attribute.Name && i.Owner == owner) is { } twice)
                {
                    diagnostics.Error(owner, $"{where} registers {attribute.Name} in {registry}, which {twice.Type.FullName} of the same mod registers");
                    continue;
                }
                if (t.GetConstructor(Type.EmptyTypes) is not { } constructor)
                {
                    diagnostics.Error(owner, $"a [{Short(attribute)}] class needs a public constructor without parameters", where);
                    continue;
                }
                object instance;
                try { instance = constructor.Invoke(null); }
                catch (TargetInvocationException e)
                {
                    diagnostics.Error(owner, $"its constructor failed: {e.InnerException?.Message ?? e.Message}", where);
                    continue;
                }
                if (!SimulationSettings.Apply(instance, owner, where, settings, diagnostics, out var parameters)) continue;
                var implementation = new NamedImplementation(registry, attribute.Name, owner, t, instance, parameters);
                if (!registries.TryGetValue(registry, out var r)) registries[registry] = r = new NamedRegistry<NamedImplementation>();
                r.Register(attribute.Name, implementation);
                all.Add(implementation);
            }
        return new NamedImplementations(registries, all);
    }

    static string Short(Attribute a) => a.GetType().Name is var n && n.EndsWith("Attribute", StringComparison.Ordinal) ? n[..^9] : a.GetType().Name;
}

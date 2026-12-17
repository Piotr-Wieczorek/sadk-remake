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
/// <c>[WorkBehaviour("work.mining")]</c>). The class is concrete; the catalog makes one object of it, which serves every
/// match of the mod set, so it keeps no state of a match. As a game rule's implementation does
/// (<see cref="RuleAttribute"/>), its public constructor decides how it stands to the one registered under the name before
/// it: a constructor that takes the contract <b>wraps</b> it (it gets that object, to call or not: core.game's base classes
/// pass it on as <c>Below</c>, so a step a mod does not change runs the mod's below), a constructor without parameters
/// <b>replaces</b> it. Mods stack in load order.
/// <code><![CDATA[
/// [Ferry(NavyNames.Ferry)]
/// public sealed class Patrols(IShipFerry below) : ShipFerry(below)   // wraps core.game's ferry, or a mod's before it
/// {
///     protected override bool NeedsRoute(in FerryContext c, int state) => state != Patrolling && base.NeedsRoute(c, state);
/// }
/// ]]></code>
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public class NamedAttribute(string name) : Attribute
{
    public string Name { get; } = name;

    /// <summary>
    /// A setting of type bool (a name without a dot is the mod's own) that switches the class, as
    /// <see cref="RuleAttribute.Setting"/> switches a rule: while it is false the class is not registered, and a name it
    /// replaces keeps the implementation of the mod before (<c>[PlacementRule("placement.nearWater", Setting = "wideShores")]</c>).
    /// <para>
    /// A <see cref="SettingScope.Startup"/> setting decides once, when the mod set's pieces are resolved. A
    /// <see cref="SettingScope.Match"/> setting decides for each match, when its world is made
    /// (<see cref="NamedImplementations.ForMatch"/>, fixed for the match): a match with it off has the class out of the name's
    /// stack, so something must be registered under the name before it (a mod's class, or the command's own handler). A
    /// class's parameters are settings too (<see cref="StartupSettingAttribute"/>, <see cref="MatchSettingAttribute"/>).
    /// </para>
    /// </summary>
    public string? Setting { get; init; }
}

/// <summary>
/// One registration of a name: the contract's registry, the name, the mod that brought the class, the class and its object,
/// the values of its setting properties (<see cref="StartupSettingAttribute"/>, <see cref="MatchSettingAttribute"/>,
/// <c>[name=value,…]</c> in property name order; empty for none), and the registration it wraps (<see cref="NamedAttribute"/>;
/// null for one that replaces or comes first).
/// </summary>
public sealed record NamedImplementation(string Registry, string Name, string Owner, Type Type, object Instance, string Parameters = "",
    NamedImplementation? Below = null)
{
    /// <summary>
    /// <c>owner:class</c> with the parameters, as a match records it, after the registrations it wraps
    /// (<c>owner:class&gt;owner:class</c>, as a rule's layers).
    /// </summary>
    public override string ToString() => (Below is null ? "" : Below + ">") + $"{Owner}:{Type.FullName ?? Type.Name}{Parameters}";
}

/// <summary>
/// The named implementations of a mod set (<see cref="SimulationCatalog.Named"/>) or of a match (<see cref="World.Named"/>):
/// per named contract a <see cref="NamedRegistry{T}"/> of its registrations, filled owner by owner in load order (within an
/// owner by class full name), so a later mod's class under a name replaces or wraps an earlier one.
/// <para>
/// A set whose classes read match settings (a switch or a parameter of <see cref="SettingScope.Match"/>) is made again for
/// each world (<see cref="ForMatch"/>) with the world's <see cref="MatchSettings"/>, fixed for the match: a name whose stack
/// holds such a class gets new objects of every class of its stack for that world, a switch that is off leaves its class out
/// of that match's stack, a parameter is set when the class is made. The stacks no match setting touches keep the set's
/// objects. One object serves one match or more, so a piece keeps no state of a match.
/// </para>
/// <para>
/// What a match records of them (<see cref="Record"/>: a save, a command log, <see cref="MatchIdentity.Named"/>) and the
/// part they add to the world's checksum (<see cref="WriteChecksum"/>) are there only when more than one mod registered (a
/// mod added or replaced a name) or a class of the match reads a match setting. A set whose names all come from the base game
/// (compatibility mode) records nothing, and its saves and checksums stay the original's; so does a match whose every
/// switched class is off, as long as no other class of a mod is registered.
/// </para>
/// </summary>
[ModApi]
public sealed class NamedImplementations
{
    readonly Dictionary<string, NamedRegistry<NamedImplementation>> registries = new(StringComparer.Ordinal);
    readonly SlotSet slots;

    NamedImplementations(SlotSet slots)
    {
        this.slots = slots;
        bool matchBoundRuns = false;
        var owners = new HashSet<string>(StringComparer.Ordinal);
        var made = new Dictionary<SlotSet.Made, NamedImplementation>(ReferenceEqualityComparer.Instance);
        NamedImplementation Of(SlotSet.Made m) =>
            made.TryGetValue(m, out var known) ? known
            : made[m] = new NamedImplementation(m.Layer.Registry, m.Layer.Name, m.Layer.Owner, m.Layer.Type, m.Instance, m.Parameters,
                m.Below is null ? null : Of(m.Below));
        foreach (var m in slots.MadeLayers)
        {
            if (m is null) continue;
            if (!registries.TryGetValue(m.Layer.Registry, out var r)) registries[m.Layer.Registry] = r = new NamedRegistry<NamedImplementation>();
            r.Register(m.Layer.Name, Of(m));
            matchBoundRuns |= m.Layer.MatchBound;
            owners.Add(m.Layer.Owner);
        }
        if (!matchBoundRuns && owners.Count < 2) return;
        Record = registries.OrderBy(r => r.Key, StringComparer.Ordinal)
            .SelectMany(r => r.Value.Entries.Select(e => ($"{r.Key}:{e.Name}", e.Value.ToString()))).ToList();
        Fingerprint = string.Join(";", Record.Select(p => $"{p.Name}={p.Implementation}"));
    }

    /// <summary>
    /// A set without named implementations.
    /// </summary>
    public static NamedImplementations Empty { get; } = new(SlotSet.Empty);

    /// <summary>
    /// The registry of a contract (<see cref="NamedContractAttribute.Registry"/>), or null when nothing registered in it.
    /// </summary>
    public NamedRegistry<NamedImplementation>? Registry(string registry) => registries.GetValueOrDefault(registry);

    /// <summary>
    /// Whether <paramref name="name"/> has an implementation in <paramref name="registry"/>.
    /// </summary>
    public bool Contains(string registry, string name) => slots.Top(registry, name) is not null;

    /// <summary>
    /// The object registered last under <paramref name="name"/> in <paramref name="registry"/>, as its contract (a dictionary
    /// lookup: fetch it once and keep it where a call is made often).
    /// </summary>
    public bool TryGet<T>(string registry, string name, out T implementation) where T : class
    {
        if (slots.Top(registry, name)?.Instance is T t)
        {
            implementation = t;
            return true;
        }
        implementation = null!;
        return false;
    }

    /// <summary>
    /// Every name's active implementation as a match records it, <c>registry:name</c> and <c>owner:class</c> (with its
    /// parameters, after the registrations it wraps) in name order; null when a single mod registered all of them and none
    /// reads a match setting.
    /// </summary>
    public IReadOnlyList<(string Name, string Implementation)>? Record { get; }

    /// <summary>
    /// <see cref="Record"/> as one line (<c>name=owner:class</c> joined by <c>;</c>), empty without a record.
    /// </summary>
    public string Fingerprint { get; } = "";

    /// <summary>
    /// The match settings that the classes read as switches or parameters (full names): they enter the checksum through
    /// <see cref="Fingerprint"/>, not by their values (<see cref="MatchSettings"/>).
    /// </summary>
    public IReadOnlySet<string> MatchBound => slots.MatchBound;

    /// <summary>
    /// The part of the world's checksum: the fingerprint when there is a <see cref="Record"/>, nothing otherwise.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        if (Record is not null) w.String(Fingerprint);
    }

    /// <summary>
    /// The set for a world with <paramref name="settings"/>: this one when no class reads a match setting, else one in which
    /// every name whose stack holds such a class has new objects of its stack, made with the switches and parameters of
    /// <paramref name="settings"/>; the other names keep this set's objects.
    /// </summary>
    public NamedImplementations ForMatch(MatchSettings settings) => MatchBound.Count == 0 ? this : new NamedImplementations(slots.ForMatch(settings));

    /// <summary>
    /// The named implementations of the given types, owner by owner in load order (within an owner by full name). A class
    /// whose switch (<see cref="NamedAttribute.Setting"/>) is a startup setting that is off in <paramref name="settings"/> is
    /// left out; one switched by a match setting is in the set's recipe, and in this set's stacks while the setting's current
    /// value (the profile's) is on (<see cref="ForMatch"/> binds a world's). Its setting properties
    /// (<see cref="StartupSettingAttribute"/>, <see cref="MatchSettingAttribute"/>) are set right after its constructor. A class
    /// whose constructor takes the contract is made with the object registered under its name before it (it wraps it; the
    /// first one of a name with no class registered gets <paramref name="baseOf"/>'s piece for the registry and name when it
    /// gives one: a command's own handler); one with a constructor without parameters replaces it; one with both wraps when
    /// something is below it, else replaces. What is wrong is added to <paramref name="diagnostics"/> with the owner: a class
    /// without a name, one that is not concrete, implements no named contract or two, has neither constructor, wraps a name
    /// nothing is registered under before it, is switched by a match setting while nothing is registered under its name before
    /// it, or whose constructor fails; a name an owner registers twice; two contracts of one registry; a switch that is no
    /// declared bool startup or match setting, a setting property its setting does not fit.
    /// </summary>
    public static NamedImplementations Resolve(IEnumerable<(string Owner, IReadOnlyList<Type> Types)> sources, Diagnostics diagnostics,
        ModSettings? settings = null, Func<string, string, object?>? baseOf = null) =>
        new(SlotSet.Resolve(NamedKind.Instance, sources, settings, diagnostics, baseOf));

    /// <summary>
    /// The named implementations' kind of slot: <see cref="NamedAttribute"/> (or a contract's own attribute derived from it)
    /// on the class, <see cref="NamedContractAttribute"/> on the contract, one slot per registry and name, one class per owner
    /// and name.
    /// </summary>
    sealed class NamedKind : SlotDiscovery
    {
        public static NamedKind Instance { get; } = new();

        public override bool Marks(Type t, out Attribute attribute)
        {
            attribute = t.GetCustomAttribute<NamedAttribute>(false)!;
            return attribute is not null;
        }

        public override string? KeyOf(Type contract) => contract.GetCustomAttribute<NamedContractAttribute>(false)?.Registry;

        public override (string Registry, string Name) Slot(string key, Attribute attribute) => (key, ((NamedAttribute)attribute).Name);

        public override string? Setting(Attribute attribute) => ((NamedAttribute)attribute).Setting;

        public override bool OneClassPerOwner => true;

        public override bool CheckName(string owner, string where, Attribute attribute, Diagnostics diagnostics)
        {
            if (!string.IsNullOrEmpty(((NamedAttribute)attribute).Name)) return true;
            diagnostics.Error(owner, $"a [{Short(attribute)}] class needs a name", where);
            return false;
        }

        public override string NotConcrete(Attribute attribute) => $"a [{Short(attribute)}] class must be concrete";

        public override string NotOneContract(Attribute attribute, int count) =>
            $"a [{Short(attribute)}] class implements exactly one named contract (one with [NamedContract]); it implements {count}";

        public override string TwoContracts(string key, Type known, Type contract) =>
            $"the registry {key} is declared by {known.FullName} and by {contract.FullName}";

        public override string Twice(string where, string registry, string name, Type first) =>
            $"{where} registers {name} in {registry}, which {first.FullName} of the same mod registers";

        public override string NoConstructor(Attribute attribute, Type contract) =>
            $"a [{Short(attribute)}] class needs a public constructor that takes {contract.Name} (it wraps the one before it) or none (it replaces it)";

        public override void WrapsNothing(Diagnostics diagnostics, string owner, string where, string registry, string name) =>
            diagnostics.Error(owner, $"it wraps {name} in {registry}, but nothing is registered under that name before it (name the mod that registers it among the dependencies)", where);

        public override string SwitchedOverNothing(string where, string registry, string name, string matchSwitch) =>
            $"it is switched by the match setting {matchSwitch}, but nothing is registered under {name} in {registry} before it: a match with it off would have none";

        static string Short(Attribute a) => a.GetType().Name is var n && n.EndsWith("Attribute", StringComparison.Ordinal) ? n[..^9] : a.GetType().Name;
    }
}

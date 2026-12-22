using System.Reflection;
using Sadk.Engine.Mods;

namespace Sadk.Engine.Simulation;

/// <summary>
/// The deprecated name of <see cref="SlotAttribute"/> on a piece registry's interface
/// (<c>[Slot("registry", Pieces = true)]</c>): it declares the same registry and keeps working in this version; a mod that
/// uses it is named at the start (<see cref="DeprecatedNames"/>).
/// </summary>
[ModApi]
[Obsolete(DeprecatedNames.PieceContract, DiagnosticId = DeprecatedNames.DiagnosticId)]
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class NamedContractAttribute(string registry) : Attribute
{
    /// <summary>
    /// The registry's key (<see cref="NamedImplementations.Registry"/>).
    /// </summary>
    public string Registry { get; } = registry;
}

/// <summary>
/// The deprecated name of <see cref="SlotImplementationAttribute"/> on a piece (<c>[SlotImplementation("name")]</c>), and
/// the base of the contracts' own deprecated attributes (core.game's <c>[WorkBehaviour("work.mining")]</c>): the same
/// thing, working in this version; a mod that uses it is named at the start (<see cref="DeprecatedNames"/>).
/// </summary>
[ModApi]
[Obsolete(DeprecatedNames.PieceImplementation, DiagnosticId = DeprecatedNames.DiagnosticId)]
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public class NamedAttribute(string name) : Attribute
{
    public string Name { get; } = name;

    /// <summary>
    /// The switch, as <see cref="SlotImplementationAttribute.Setting"/>.
    /// </summary>
    public string? Setting { get; init; }
}

/// <summary>
/// One registration of a name: the contract's registry, the name, the mod that brought the class, the class and its object,
/// the values of its setting properties (<see cref="StartupSettingAttribute"/>, <see cref="MatchSettingAttribute"/>,
/// <c>[name=value,…]</c> in property name order; empty for none), and the registration it wraps (<see cref="SlotImplementationAttribute"/>;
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
/// What a match records of them (<see cref="Record"/>: a save, a command log, <see cref="MatchIdentity.Named"/>) are the names
/// whose stack goes beyond the base game: a mod's class is in it (a mod added, replaced or wrapped a name), or a class the
/// match decides by a match setting (docs/remake/mod-api.md U4). A name whose stack is the base game's alone (the engine's and
/// the built-in mods' classes, <see cref="SimulationCatalog.BaseOwners"/>) is not recorded, so the base game opening another
/// piece changes no save or log; a set whose names all come from the base game records nothing, and so does a match whose
/// every switched class is off while no other class of a mod is registered. The part they add to the world's checksum
/// (<see cref="WriteChecksum"/>) is there only when more than one mod registered or a class of the match reads a match
/// setting, and then lists every name: [TODO] U4 for the checksum, a piece the base game opens changes a modded match's
/// checks (docs/known-bugs.md "The base game's rules in a modded match's checksum").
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
        var made = new Dictionary<SlotSet.Made, NamedImplementation>(ReferenceEqualityComparer.Instance);
        NamedImplementation Of(SlotSet.Made m) =>
            made.TryGetValue(m, out var known) ? known
            : made[m] = new NamedImplementation(m.Layer.Registry, m.Layer.Name, m.Layer.Owner, m.Layer.Type, m.Instance, m.Parameters,
                m.Below is null ? null : Of(m.Below));
        bool matchBoundRuns = false;
        var owners = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in slots.MadeLayers)
        {
            if (m is null) continue;
            if (!registries.TryGetValue(m.Layer.Registry, out var r)) registries[m.Layer.Registry] = r = new NamedRegistry<NamedImplementation>();
            r.Register(m.Layer.Name, Of(m));
            matchBoundRuns |= m.Layer.MatchBound;
            owners.Add(m.Layer.Owner);
        }
        var all = registries.OrderBy(r => r.Key, StringComparer.Ordinal)
            .SelectMany(r => r.Value.Entries.Select(e => (Slot: (r.Key, e.Name), Name: $"{r.Key}:{e.Name}", Implementation: e.Value.ToString()))).ToList();
        var record = all.Where(e => slots.Recorded(slots.Top(e.Slot.Key, e.Slot.Name)!)).Select(e => (e.Name, e.Implementation)).ToList();
        if (record.Count > 0) Record = record;
        if (matchBoundRuns || owners.Count >= 2)
        {
            checksummed = true;
            Fingerprint = string.Join(";", all.Select(p => $"{p.Name}={p.Implementation}"));
        }
    }

    readonly bool checksummed;

    /// <summary>
    /// A set without named implementations.
    /// </summary>
    public static NamedImplementations Empty { get; } = new(SlotSet.Empty);

    /// <summary>
    /// The registry of a contract (<see cref="SlotAttribute.Name"/> of a slot with <see cref="SlotAttribute.Pieces"/>), or null when nothing registered in it.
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
    /// The active implementation of every name whose stack goes beyond the base game (a mod's class, or one a match setting
    /// decides) as a match records it, <c>registry:name</c> and <c>owner:class</c> (with its parameters, after the
    /// registrations it wraps), in name order; null when there is none (every name is the base game's alone).
    /// </summary>
    public IReadOnlyList<(string Name, string Implementation)>? Record { get; }

    /// <summary>
    /// The checksum's part (<see cref="WriteChecksum"/>): every name's active implementation, <c>registry:name=owner:class</c>
    /// joined by <c>;</c> in name order, while more than one mod registered or a class of the match reads a match setting;
    /// empty otherwise. What a match records is <see cref="Record"/>, the names beyond the base game.
    /// </summary>
    public string Fingerprint { get; } = "";

    /// <summary>
    /// The match settings that the classes read as switches or parameters (full names): they enter the checksum through
    /// <see cref="Fingerprint"/>, not by their values (<see cref="MatchSettings"/>).
    /// </summary>
    public IReadOnlySet<string> MatchBound => slots.MatchBound;

    /// <summary>
    /// The part of the world's checksum: <see cref="Fingerprint"/> while more than one mod registered or a class of the match
    /// reads a match setting, nothing otherwise.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        if (checksummed) w.String(Fingerprint);
    }

    /// <summary>
    /// The set for a world with <paramref name="settings"/>: this one when no class reads a match setting, else one in which
    /// every name whose stack holds such a class has new objects of its stack, made with the switches and parameters of
    /// <paramref name="settings"/>; the other names keep this set's objects.
    /// </summary>
    public NamedImplementations ForMatch(MatchSettings settings) => MatchBound.Count == 0 ? this : new NamedImplementations(slots.ForMatch(settings));

    /// <summary>
    /// The named implementations of the given types, owner by owner in load order (within an owner by full name). A class
    /// whose switch (<see cref="SlotImplementationAttribute.Setting"/>) is a startup setting that is off in <paramref name="settings"/> is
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
    /// declared bool startup or match setting, a setting property its setting does not fit. No owner is the base game's: every
    /// name is recorded (the overload with the base game's owners leaves theirs out).
    /// </summary>
    public static NamedImplementations Resolve(IEnumerable<(string Owner, IReadOnlyList<Type> Types)> sources, Diagnostics diagnostics,
        ModSettings? settings = null, Func<string, string, object?>? baseOf = null) =>
        new(SlotSet.Resolve(NamedKind.Instance, sources, settings, diagnostics, baseOf));

    /// <summary>
    /// The resolve of the overload without them, with the owners whose classes are the base game's (<paramref name="baseOwners"/>,
    /// <see cref="SimulationCatalog.BaseOwners"/>): a name whose stack holds only their classes, none decided by a match
    /// setting, is left out of <see cref="Record"/> (docs/remake/mod-api.md U4).
    /// </summary>
    public static NamedImplementations Resolve(IEnumerable<(string Owner, IReadOnlyList<Type> Types)> sources, Diagnostics diagnostics,
        ModSettings? settings, Func<string, string, object?>? baseOf, IReadOnlySet<string> baseOwners) =>
        new(SlotSet.Resolve(NamedKind.Instance, sources, settings, diagnostics, baseOf, baseOwners));

    /// <summary>
    /// The pieces' kind of slot: <see cref="SlotImplementationAttribute"/> with a name on the class, <see cref="SlotAttribute"/>
    /// with <see cref="SlotAttribute.Pieces"/> on the contract, or their deprecated names; one slot per registry and name, one
    /// class per owner and name.
    /// </summary>
    sealed class NamedKind : SlotDiscovery
    {
        public static NamedKind Instance { get; } = new();

        public override bool Marks(Type t, out Attribute attribute)
        {
            attribute = SlotSpelling.PieceMark(t)!;
            return attribute is not null;
        }

        public override string? KeyOf(Type contract) => SlotSpelling.PieceRegistry(contract);

        public override (string Registry, string Name) Slot(string key, Attribute attribute) => (key, SlotSpelling.NameOf(attribute)!);

        public override string? Setting(Attribute attribute) => SlotSpelling.SettingOf(attribute);

        public override bool OneClassPerOwner => true;

        public override bool CheckName(string owner, string where, Type t, Attribute attribute, Diagnostics diagnostics)
        {
            if (!string.IsNullOrEmpty(SlotSpelling.NameOf(attribute))) return true;
            diagnostics.Error(owner, attribute is SlotImplementationAttribute
                ? "a [SlotImplementation] class of a piece registry needs a name" : $"a [{Short(attribute)}] class needs a name", where);
            return false;
        }

        public override string NotConcrete(Attribute attribute) => $"a [{Short(attribute)}] class must be concrete";

        public override string NotOneContract(Attribute attribute, int count) => attribute is SlotImplementationAttribute
            ? $"a [SlotImplementation] implements exactly one slot interface (one with [Slot]); it implements {count}"
            : $"a [{Short(attribute)}] class implements exactly one named contract (one with [NamedContract]); it implements {count}";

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

        static string Short(Attribute a) => SlotSpelling.Short(a);
    }
}

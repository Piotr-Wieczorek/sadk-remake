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
    /// <summary>
    /// One class under a name as the resolution accepted it: what is needed to make it again for another match. <c>Wraps</c>
    /// is the constructor that takes the contract when the class wraps (something is registered under the name before it, or
    /// <c>BasePiece</c>, a command's own handler, lies below), else null and <c>Replaces</c> the one without parameters;
    /// <c>Switch</c> is its match setting switch, or null.
    /// </summary>
    sealed record Piece(string Registry, string Name, string Owner, Type Type, ConstructorInfo? Wraps, ConstructorInfo? Replaces,
        object? BasePiece, string? Switch, IReadOnlyList<RuleParameter> Parameters)
    {
        /// <summary>
        /// Whether a match setting decides the class: its switch, or a parameter.
        /// </summary>
        public bool MatchBound => Switch is not null || Parameters.Any(p => p.Scope == SettingScope.Match);
    }

    readonly Dictionary<string, NamedRegistry<NamedImplementation>> registries = new(StringComparer.Ordinal);
    readonly IReadOnlyList<Piece> pieces;

    /// <summary>
    /// <c>pieces[i]</c>'s registration in this set, or null while its switch is off.
    /// </summary>
    readonly IReadOnlyList<NamedImplementation?> made;

    /// <summary>
    /// The names (<c>registry</c>, <c>name</c>) whose stack holds a class that a match setting decides.
    /// </summary>
    readonly HashSet<(string, string)> boundNames;

    NamedImplementations(IReadOnlyList<Piece> pieces, IReadOnlyList<NamedImplementation?> made)
    {
        this.pieces = pieces;
        this.made = made;
        boundNames = pieces.Where(p => p.MatchBound).Select(p => (p.Registry, p.Name)).ToHashSet();
        MatchBound = pieces.SelectMany(p => p.Parameters.Where(q => q.Scope == SettingScope.Match).Select(q => q.Setting).Append(p.Switch))
            .OfType<string>().ToHashSet(StringComparer.Ordinal);
        bool matchBoundRuns = false;
        for (int i = 0; i < made.Count; i++)
        {
            if (made[i] is not { } m) continue;
            if (!registries.TryGetValue(m.Registry, out var r)) registries[m.Registry] = r = new NamedRegistry<NamedImplementation>();
            r.Register(m.Name, m);
            matchBoundRuns |= pieces[i].MatchBound;
        }
        if (!matchBoundRuns && made.OfType<NamedImplementation>().Select(i => i.Owner).Distinct().Count() < 2) return;
        Record = registries.OrderBy(r => r.Key, StringComparer.Ordinal)
            .SelectMany(r => r.Value.Entries.Select(e => ($"{r.Key}:{e.Name}", e.Value.ToString()))).ToList();
        Fingerprint = string.Join(";", Record.Select(p => $"{p.Name}={p.Implementation}"));
    }

    /// <summary>
    /// A set without named implementations.
    /// </summary>
    public static NamedImplementations Empty { get; } = new(Array.Empty<Piece>(), Array.Empty<NamedImplementation?>());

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
    public IReadOnlySet<string> MatchBound { get; }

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
    public NamedImplementations ForMatch(MatchSettings settings)
    {
        if (MatchBound.Count == 0) return this;
        var stacked = new NamedImplementation?[pieces.Count];
        var top = new Dictionary<(string, string), NamedImplementation>();
        for (int i = 0; i < pieces.Count; i++)
        {
            var key = (pieces[i].Registry, pieces[i].Name);
            stacked[i] = boundNames.Contains(key) ? Make(pieces[i], top.GetValueOrDefault(key), settings) : made[i];
            if (stacked[i] is { } m) top[key] = m;
        }
        return new NamedImplementations(pieces, stacked);
    }

    /// <summary>
    /// Makes <paramref name="piece"/>'s object over <paramref name="below"/> (the name's uppermost registration before it in
    /// this match, or null) with the values of <paramref name="settings"/>: null when its switch is off there.
    /// </summary>
    static NamedImplementation? Make(Piece piece, NamedImplementation? below, MatchSettings settings)
    {
        if (piece.Switch is { } s && !settings.Get<bool>(s)) return null;
        var instance = piece.Wraps is not null ? piece.Wraps.Invoke(new[] { below?.Instance ?? piece.BasePiece }) : piece.Replaces!.Invoke(null);
        foreach (var p in piece.Parameters) p.Property.SetValue(instance, p.Value(settings));
        return new NamedImplementation(piece.Registry, piece.Name, piece.Owner, piece.Type, instance,
            RuleParameter.Suffix(piece.Parameters, settings), piece.Wraps is not null ? below : null);
    }

    /// <summary>
    /// The named implementations of the given types, owner by owner in load order (within an owner by full name). A class
    /// whose switch (<see cref="NamedAttribute.Setting"/>) is a startup setting that is off in <paramref name="settings"/> is
    /// left out; one switched by a match setting is in the set's recipe, and in this set's stacks while the setting's current
    /// value (the profile's) is on (<see cref="ForMatch"/> binds a world's). Its setting properties
    /// (<see cref="StartupSettingAttribute"/>, <see cref="MatchSettingAttribute"/>) are set right after its constructor. A class
    /// whose constructor takes the contract is made with the object registered under its name before it (it wraps it; the
    /// first one of a name with no class registered gets <paramref name="baseOf"/>'s piece for the registry and name when it
    /// gives one: a command's own handler); one with a constructor without parameters replaces it. What is wrong is added to
    /// <paramref name="diagnostics"/> with the owner: a class without a name, one that is not concrete, implements no named
    /// contract or two, has neither constructor, wraps a name nothing is registered under before it, is switched by a match
    /// setting while nothing is registered under its name before it, or whose constructor fails; a name an owner registers
    /// twice; two contracts of one registry; a switch that is no declared bool startup or match setting, a setting property
    /// its setting does not fit.
    /// </summary>
    public static NamedImplementations Resolve(IEnumerable<(string Owner, IReadOnlyList<Type> Types)> sources, Diagnostics diagnostics,
        ModSettings? settings = null, Func<string, string, object?>? baseOf = null)
    {
        var values = MatchSettings.From(settings);
        var contracts = new Dictionary<string, Type>(StringComparer.Ordinal);
        var pieces = new List<Piece>();
        var made = new List<NamedImplementation?>();
        var top = new Dictionary<(string, string), NamedImplementation>();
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
                string? matchSwitch = null;
                if (attribute.Setting is { } setting)
                {
                    if (!SimulationSettings.RuleSwitch(setting, owner, where, settings, diagnostics, out var on, out matchSwitch)) continue;
                    if (!on && matchSwitch is null) continue;
                }
                if (pieces.Find(p => p.Registry == registry && p.Name == attribute.Name && p.Owner == owner) is { } twice)
                {
                    diagnostics.Error(owner, $"{where} registers {attribute.Name} in {registry}, which {twice.Type.FullName} of the same mod registers");
                    continue;
                }
                var wrapping = t.GetConstructor(new[] { implemented[0] });
                var replacing = t.GetConstructor(Type.EmptyTypes);
                // the piece under a name's first class in a match (a command's own handler), and whether a class of the name
                // comes before this one (by induction one that every match has: a match-switched class needs one below it)
                object? basePiece = baseOf?.Invoke(registry, attribute.Name);
                bool hasBelow = basePiece is not null || pieces.Exists(p => p.Registry == registry && p.Name == attribute.Name);
                if (wrapping is null && replacing is null)
                {
                    diagnostics.Error(owner, $"a [{Short(attribute)}] class needs a public constructor that takes {implemented[0].Name} (it wraps the one before it) or none (it replaces it)", where);
                    continue;
                }
                if (wrapping is not null && !hasBelow && replacing is null)
                {
                    diagnostics.Error(owner, $"it wraps {attribute.Name} in {registry}, but nothing is registered under that name before it (name the mod that registers it among the dependencies)", where);
                    continue;
                }
                if (matchSwitch is not null && !hasBelow)
                {
                    diagnostics.Error(owner, $"it is switched by the match setting {matchSwitch}, but nothing is registered under {attribute.Name} in {registry} before it: a match with it off would have none", where);
                    continue;
                }
                if (!SimulationSettings.RuleParameters(t, owner, where, settings, diagnostics, out var parameters)) continue;
                bool wraps = wrapping is not null && hasBelow;
                var piece = new Piece(registry, attribute.Name, owner, t, wraps ? wrapping : null, wraps ? null : replacing, basePiece, matchSwitch, parameters);
                var key = (registry, attribute.Name);
                NamedImplementation? implementation;
                try { implementation = Make(piece, top.GetValueOrDefault(key), values); }
                catch (TargetInvocationException e)
                {
                    diagnostics.Error(owner, $"its constructor failed: {e.InnerException?.Message ?? e.Message}", where);
                    continue;
                }
                pieces.Add(piece);
                made.Add(implementation);
                if (implementation is not null) top[key] = implementation;
            }
        return new NamedImplementations(pieces, made);
    }

    static string Short(Attribute a) => a.GetType().Name is var n && n.EndsWith("Attribute", StringComparison.Ordinal) ? n[..^9] : a.GetType().Name;
}

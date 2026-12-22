using System.Reflection;
using Sadk.Engine.Mods;

namespace Sadk.Engine.Simulation;

/// <summary>
/// The one resolver of named slots (docs/remake/mods.md §14), behind <see cref="RuleSet"/> (game rules: a slot per rule
/// name) and <see cref="NamedImplementations"/> (named implementations: a slot per registry and name). It discovers the
/// implementing classes owner by owner in load order (within an owner by full name), reads their switch and parameters, decides
/// whether each wraps or replaces what is below it, makes the objects, and makes them again for a match whose settings decide
/// them (<see cref="ForMatch"/>). The two views turn its stacks into their records, fingerprints and lookups; what differs
/// between them (the attribute, the contract's key, the diagnostics' words, the rule's warning of a silenced default) is
/// the <see cref="SlotDiscovery"/>.
/// <para>
/// <b>Wrap or replace.</b> A class whose public constructor takes the contract wraps the stack below it when something is
/// registered under its slot before it (an accepted class, or the slot's base piece); a class with a public constructor
/// without parameters replaces it. A class with both wraps when something is below, else replaces (the maintainer's
/// decision 2 of the mod API review, 2026-12-17); a class that only wraps, with nothing below, is an error.
/// </para>
/// </summary>
internal sealed class SlotSet
{
    /// <summary>
    /// One class under a slot as the resolution accepted it: what is needed to make it again for another match.
    /// <c>Wraps</c> is the constructor that takes the contract when the class wraps, else null and <c>Replaces</c> the one
    /// without parameters; <c>BasePiece</c> the object below the slot's first class (a command's own handler), or null;
    /// <c>Switch</c> its match setting switch, or null.
    /// </summary>
    internal sealed record Layer(string Registry, string Name, string Owner, Type Type, Type Contract, ConstructorInfo? Wraps,
        ConstructorInfo? Replaces, object? BasePiece, string? Switch, IReadOnlyList<RuleParameter> Parameters)
    {
        /// <summary>
        /// Whether the match decides the class: its switch, or a parameter of a match or a slot setting.
        /// </summary>
        public bool MatchBound => Switch is not null || Parameters.Any(p => p.MatchBound);

        public (string, string) Slot => (Registry, Name);
    }

    /// <summary>
    /// A layer made for a set or a match: its object, the values of its parameters as recorded (<c>[name=value,…]</c>, empty
    /// for none) and the made layer it wraps (null when it replaces or is the slot's first).
    /// </summary>
    internal sealed record Made(Layer Layer, object Instance, string Parameters, Made? Below)
    {
        /// <summary>
        /// <c>owner:class</c> with the parameters.
        /// </summary>
        public string Label => $"{Layer.Owner}:{Layer.Type.FullName ?? Layer.Type.Name}{Parameters}";
    }

    readonly HashSet<(string, string)> boundSlots;

    SlotSet(IReadOnlyList<Layer> layers, IReadOnlyList<Made?> made, MatchSettings values, IReadOnlySet<string> baseOwners)
    {
        Layers = layers;
        this.made = made;
        Values = values;
        BaseOwners = baseOwners;
        boundSlots = new HashSet<(string, string)>();
        var bound = new HashSet<string>(StringComparer.Ordinal);
        foreach (var l in layers)
        {
            if (!l.MatchBound) continue;
            boundSlots.Add(l.Slot);
            if (l.Switch is { } s) bound.Add(s);
            foreach (var p in l.Parameters)
                if (p.MatchBound) bound.Add(p.Setting);
        }
        MatchBound = bound;
        foreach (var m in made)
            if (m is not null) tops[m.Layer.Slot] = m;
    }

    readonly IReadOnlyList<Made?> made;
    readonly Dictionary<(string, string), Made> tops = new();

    /// <summary>
    /// The accepted classes in resolve order.
    /// </summary>
    public IReadOnlyList<Layer> Layers { get; }

    /// <summary>
    /// <c>Layers[i]</c> as made in this set, or null while its switch is off.
    /// </summary>
    public IReadOnlyList<Made?> MadeLayers => made;

    /// <summary>
    /// The match settings whose values the set's layers were made with.
    /// </summary>
    public MatchSettings Values { get; }

    /// <summary>
    /// The match and slot settings that the classes read as switches or parameters (full names).
    /// </summary>
    public IReadOnlySet<string> MatchBound { get; }

    /// <summary>
    /// The uppermost made layer of a slot, or null (a dictionary lookup).
    /// </summary>
    public Made? Top(string registry, string name) => tops.GetValueOrDefault((registry, name));

    /// <summary>
    /// The owners whose classes are the base game's (the engine and the built-in mods, <see cref="SimulationSource.BuiltIn"/>):
    /// a slot whose chain holds only their classes, none of them decided by a match setting, is left out of what a match
    /// records (<see cref="Recorded"/>; docs/remake/mod-api.md U4). Empty when the resolve was given none: then every slot is
    /// recorded.
    /// </summary>
    public IReadOnlySet<string> BaseOwners { get; }

    /// <summary>
    /// Whether a match records the chain that <paramref name="top"/> reaches (itself and the layers it wraps, down to the first
    /// replacement): a layer of an owner beyond the base game is in it, or a layer the match decides (its switch or a parameter
    /// of a match or a slot setting, <see cref="Layer.MatchBound"/>). A chain of the base game's classes alone records nothing,
    /// so the base game opening a rule or a piece changes no save's or log's bytes.
    /// </summary>
    public bool Recorded(Made top)
    {
        for (var m = top; m is not null; m = m.Below)
            if (m.Layer.MatchBound || !BaseOwners.Contains(m.Layer.Owner)) return true;
        return false;
    }

    static readonly IReadOnlySet<string> NoOwners = new HashSet<string>();

    public static SlotSet Empty { get; } = new(Array.Empty<Layer>(), Array.Empty<Made?>(), MatchSettings.From(null), NoOwners);

    /// <summary>
    /// The set for a world with <paramref name="settings"/>: this one when no class reads a match setting, else one in which
    /// every slot whose stack holds such a class has new objects of its stack, made with the switches and parameters of
    /// <paramref name="settings"/>; the other slots keep this set's objects.
    /// </summary>
    public SlotSet ForMatch(MatchSettings settings)
    {
        if (MatchBound.Count == 0) return this;
        var stacked = new Made?[Layers.Count];
        var top = new Dictionary<(string, string), Made>();
        for (int i = 0; i < Layers.Count; i++)
        {
            var slot = Layers[i].Slot;
            stacked[i] = boundSlots.Contains(slot) ? Make(Layers[i], top.GetValueOrDefault(slot), settings) : made[i];
            if (stacked[i] is { } m) top[slot] = m;
        }
        return new SlotSet(Layers, stacked, settings, BaseOwners);
    }

    /// <summary>
    /// Makes <paramref name="layer"/>'s object over <paramref name="below"/> (the slot's uppermost made layer before it, or
    /// null) with the values of <paramref name="settings"/>: null when its switch is off there.
    /// </summary>
    static Made? Make(Layer layer, Made? below, MatchSettings settings)
    {
        if (layer.Switch is { } s && !settings.Get<bool>(s)) return null;
        var instance = layer.Wraps is not null ? layer.Wraps.Invoke(new[] { below?.Instance ?? layer.BasePiece }) : layer.Replaces!.Invoke(null);
        foreach (var p in layer.Parameters) p.Property.SetValue(instance, p.Value(settings));
        return new Made(layer, instance, RuleParameter.Suffix(layer.Parameters, settings), layer.Wraps is not null ? below : null);
    }

    /// <summary>
    /// Resolves the classes of <paramref name="kind"/> among the given types, owner by owner in load order (within an owner by
    /// full name). A class whose switch is a startup setting that is off in <paramref name="settings"/> is left out; one
    /// switched by a match setting is in the set's recipe, and in this set's stacks while the setting's current value (the
    /// profile's) is on (<see cref="ForMatch"/> binds a world's). Its setting properties are set right after its constructor.
    /// What is wrong is added to <paramref name="diagnostics"/> with the owner, in the words of <paramref name="kind"/>.
    /// <paramref name="baseOwners"/> are the base game's owners (<see cref="BaseOwners"/>), none when not given.
    /// </summary>
    public static SlotSet Resolve(SlotDiscovery kind, IEnumerable<(string Owner, IReadOnlyList<Type> Types)> sources, ModSettings? settings,
        Diagnostics diagnostics, Func<string, string, object?>? baseOf = null, IReadOnlySet<string>? baseOwners = null)
    {
        var values = MatchSettings.From(settings);
        var contracts = new Dictionary<string, Type>(StringComparer.Ordinal);
        var layers = new List<Layer>();
        var made = new List<Made?>();
        var top = new Dictionary<(string, string), Made>();
        // the accepted layers per slot, for "something below" and the kind's checks over the layers below
        var accepted = new Dictionary<(string, string), List<Layer>>();
        foreach (var (owner, types) in sources)
            foreach (var t in types.OrderBy(t => t.FullName, StringComparer.Ordinal))
            {
                if (!kind.Marks(t, out var attribute)) continue;
                var where = t.FullName ?? t.Name;
                if (!kind.CheckName(owner, where, t, attribute, diagnostics)) continue;
                if (!t.IsClass || t.IsAbstract)
                {
                    diagnostics.Error(owner, kind.NotConcrete(attribute), where);
                    continue;
                }
                var implemented = t.GetInterfaces().Where(i => kind.KeyOf(i) is not null).ToList();
                if (implemented.Count != 1)
                {
                    diagnostics.Error(owner, kind.NotOneContract(attribute, implemented.Count), where);
                    continue;
                }
                var contract = implemented[0];
                var key = kind.KeyOf(contract)!;
                if (contracts.TryGetValue(key, out var known) && known != contract)
                {
                    diagnostics.Error(owner, kind.TwoContracts(key, known, contract), where);
                    continue;
                }
                contracts[key] = contract;
                var (registry, name) = kind.Slot(key, attribute);
                string? matchSwitch = null;
                if (kind.Setting(attribute) is { } setting)
                {
                    if (!SimulationSettings.RuleSwitch(setting, owner, where, settings, diagnostics, out var on, out matchSwitch)) continue;
                    if (!on && matchSwitch is null) continue;
                }
                var below = accepted.GetValueOrDefault((registry, name));
                if (kind.OneClassPerOwner && below?.Find(l => l.Owner == owner) is { } twice)
                {
                    diagnostics.Error(owner, kind.Twice(where, registry, name, twice.Type));
                    continue;
                }
                var wrapping = t.GetConstructor(new[] { contract });
                var replacing = t.GetConstructor(Type.EmptyTypes);
                // the piece under a slot's first class in a match (a command's own handler), and whether a class of the slot
                // comes before this one (by induction one that every match has: a match-switched class needs one below it)
                var basePiece = baseOf?.Invoke(registry, name);
                bool hasBelow = basePiece is not null || below is { Count: > 0 };
                if (wrapping is null && replacing is null)
                {
                    diagnostics.Error(owner, kind.NoConstructor(attribute, contract), where);
                    continue;
                }
                if (wrapping is not null && !hasBelow && replacing is null)
                {
                    kind.WrapsNothing(diagnostics, owner, where, registry, name);
                    continue;
                }
                if (matchSwitch is not null && !hasBelow)
                {
                    diagnostics.Error(owner, kind.SwitchedOverNothing(where, registry, name, matchSwitch), where);
                    continue;
                }
                if (!SimulationSettings.RuleParameters(t, owner, where, settings, diagnostics, out var parameters)) continue;
                bool wraps = wrapping is not null && hasBelow;
                var layer = new Layer(registry, name, owner, t, contract, wraps ? wrapping : null, wraps ? null : replacing, basePiece, matchSwitch, parameters);
                Made? m;
                try { m = Make(layer, top.GetValueOrDefault(layer.Slot), values); }
                catch (TargetInvocationException e)
                {
                    diagnostics.Error(owner, $"its constructor failed: {e.InnerException?.Message ?? e.Message}", where);
                    continue;
                }
                if (wraps) kind.Accepted(owner, layer, below, diagnostics);
                layers.Add(layer);
                made.Add(m);
                (below ?? (accepted[layer.Slot] = new List<Layer>())).Add(layer);
                if (m is not null) top[layer.Slot] = m;
            }
        return new SlotSet(layers, made, values, baseOwners ?? NoOwners);
    }
}

/// <summary>
/// What tells one kind of slot from another for <see cref="SlotSet"/>: the attribute that marks an implementing class, the key
/// a contract declares (a rule's name, a registry), the slot a class fills, and the words of the diagnostics. The base game's
/// two kinds are <see cref="RuleSet"/>'s (a <see cref="SlotAttribute"/> that is a rule) and
/// <see cref="NamedImplementations"/>'s (one with <see cref="SlotAttribute.Pieces"/>); both read the deprecated names too
/// (<see cref="SlotSpelling"/>).
/// </summary>
internal abstract class SlotDiscovery
{
    /// <summary>
    /// Whether <paramref name="t"/> carries the kind's implementation attribute, and that attribute.
    /// </summary>
    public abstract bool Marks(Type t, out Attribute attribute);

    /// <summary>
    /// The key a contract declares (a rule's name, a registry), or null for an interface that is no contract of the kind.
    /// </summary>
    public abstract string? KeyOf(Type contract);

    /// <summary>
    /// The slot (<c>registry</c>, <c>name</c>) a class marked with <paramref name="attribute"/> fills under the contract key.
    /// </summary>
    public abstract (string Registry, string Name) Slot(string key, Attribute attribute);

    public abstract string? Setting(Attribute attribute);

    /// <summary>
    /// A class registers once per owner and slot (named implementations), or stacks over its owner's own (rules).
    /// </summary>
    public abstract bool OneClassPerOwner { get; }

    public virtual bool CheckName(string owner, string where, Type t, Attribute attribute, Diagnostics diagnostics) => true;

    public abstract string NotConcrete(Attribute attribute);

    public abstract string NotOneContract(Attribute attribute, int count);

    public abstract string TwoContracts(string key, Type known, Type contract);

    public virtual string Twice(string where, string registry, string name, Type first) => "";

    public abstract string NoConstructor(Attribute attribute, Type contract);

    public abstract void WrapsNothing(Diagnostics diagnostics, string owner, string where, string registry, string name);

    public abstract string SwitchedOverNothing(string where, string registry, string name, string matchSwitch);

    /// <summary>
    /// Called for a wrapping class once it is accepted, with the layers accepted below it in its slot.
    /// </summary>
    public virtual void Accepted(string owner, SlotSet.Layer layer, IReadOnlyList<SlotSet.Layer>? below, Diagnostics diagnostics) { }
}

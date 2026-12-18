using System.Reflection;
using Sadk.Engine.Mods;

namespace Sadk.Engine.Simulation;

/// <summary>
/// Declares a game rule (docs/remake/mods.md §14): one decision of the simulation that a mod may replace or wrap, written as
/// a small interface. The interface is the rule's contract, <see cref="Name"/> its key (<c>area.decision</c> for the base
/// game's rules, which the engine declares; <c>&lt;mod id&gt;.…</c> for a mod's own). An implementation is a class with
/// <see cref="RuleAttribute"/> in a simulation assembly.
/// <para>
/// A rule is a pure function of its query: it reads nothing of the match but what the query passes (definitions are
/// immutable after the freeze), keeps no state of a match and draws no random number, so the rule set of a mod set
/// serves every match of it, the presentation may evaluate a rule as the simulation does, and the simulation thread
/// (sim-boundary.md §4.3) needs no lock for it.
/// </para>
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class GameRuleAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>
/// An implementation of a game rule (<see cref="GameRuleAttribute"/>): the class implements exactly one rule interface and is
/// found, as systems and commands are, in the simulation assemblies of the engine and of every mod (<see cref="SimulationCatalog"/>).
/// Its public constructor takes nothing, which <b>replaces</b> the implementation before it, or the rule's interface, which
/// <b>wraps</b> it: the constructor gets the implementation the mods before it resolved to, to call or not (a class with both
/// wraps when an implementation is below it, else replaces). The mod load order
/// decides the stacking (within a mod, the classes' full names). A wrapper derives from the rule's layer class
/// (<see cref="StackedRule{TRule}"/>), which passes every member it does not override down:
/// <code><![CDATA[
/// [Rule(Setting = "doubleEverything")]          // only while the mod's startup setting "doubleEverything" is true
/// public sealed class Twice(IProductAmountRule below) : ProductAmountLayer(below)
/// {
///     public override int Amount(in ProductAmountQuery q) => base.Amount(q) * 2;
/// }
/// ]]></code>
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class RuleAttribute : Attribute
{
    /// <summary>
    /// A setting of type bool (mods.md §6.2; a name without a dot is the mod's own) that switches the implementation: while
    /// it is false the implementation is left out, as if the mod had none.
    /// <para>
    /// A <see cref="SettingScope.Startup"/> setting decides once, when the mod set's rules are resolved: it is part of the mod
    /// set (the host's values win in multiplayer), so every machine resolves the same rules. A <see cref="SettingScope.Match"/>
    /// setting decides for each match, when its world is made (<see cref="MatchSettings"/>, fixed for the match; a change in
    /// the options applies from the next match): a match with it off has the layer out of its chain, so an implementation
    /// must exist below it (a wrapper, or a replacement of an implementation before it). A rule's parameters are settings too (<see cref="StartupSettingAttribute"/>,
    /// <see cref="MatchSettingAttribute"/>).
    /// </para>
    /// </summary>
    public string? Setting { get; init; }
}

/// <summary>
/// One layer of a resolved rule: the mod that brought the implementation and the implementation's class (full name), with
/// the values of its setting properties (<see cref="StartupSettingAttribute"/>, <see cref="MatchSettingAttribute"/>,
/// <c>[name=value,…]</c> in property name order) when it has any.
/// </summary>
public sealed record RuleLayer(string Owner, string Implementation)
{
    public override string ToString() => $"{Owner}:{Implementation}";
}

/// <summary>
/// A rule as a match runs it: its name, contract, the layers from the first implementation to the last (the active one,
/// which wraps or replaced those below it), and the active object.
/// </summary>
public sealed class ResolvedRule
{
    internal ResolvedRule(string name, Type contract, object implementation)
    {
        Name = name;
        Contract = contract;
        Implementation = implementation;
    }

    public string Name { get; }
    public Type Contract { get; }

    /// <summary>
    /// The implementations from the bottom (the first registered, the base game's) to the active one at the top. A
    /// replacing implementation ends the chain below it: only the layers it can still reach are listed. A layer whose switch
    /// (<see cref="RuleAttribute.Setting"/>) is off is not in the chain.
    /// </summary>
    public IReadOnlyList<RuleLayer> Layers { get; internal init; } = Array.Empty<RuleLayer>();

    /// <summary>
    /// The rule runs only its first implementation (the one registered first, usually the base game's): no layer of the set
    /// or match wraps or replaces it.
    /// </summary>
    public bool IsBase { get; internal init; }

    public object Implementation { get; }

    /// <summary>
    /// The rule's layers as one line: <c>name=owner:class&gt;owner:class</c>.
    /// </summary>
    public override string ToString() => $"{Name}={string.Join(">", Layers)}";
}

/// <summary>
/// The game rules of a mod set (docs/remake/mods.md §14; <see cref="SimulationCatalog.Rules"/>): every declared rule resolved
/// once, when the set's simulation code is collected, from its implementations in load order and the startup settings that
/// switch them. A system asks for a rule once (<see cref="Get{T}"/>, typically when the world starts) and calls the object
/// it got: a call is one interface call, nothing is looked up per call.
/// <para>
/// A rule set whose layers read match settings (a switch or a parameter of <see cref="SettingScope.Match"/>) is made again
/// for each world (<see cref="ForMatch"/>) with the world's <see cref="MatchSettings"/>, which are fixed for the match: a
/// switch that is off leaves its layer out of that match's chain, a parameter is set when the layer is made. A set without
/// such layers serves every match of its mod set.
/// </para>
/// <para>
/// The rule set is part of what a match records: a save and a command log name every rule's layers, a replay or load warns
/// when its own differ, and when any rule has more than one layer, or a layer of the match reads a match setting (a rule's
/// only layer too), the fingerprint of the layers with their values enters the world's own part of the state hash, which the
/// check of net tick 0 carries (<see cref="World.ComputeNetTickCheck"/>), so peers of different rules or values part at the first
/// net tick. A set whose every rule runs a single implementation that reads no match setting (the base game with its match
/// settings off) adds nothing to it.
/// </para>
/// </summary>
[ModApi]
public sealed class RuleSet
{
    readonly SlotSet slots;
    readonly Dictionary<Type, ResolvedRule> byContract;
    readonly Dictionary<string, ResolvedRule> byName;

    RuleSet(SlotSet slots)
    {
        this.slots = slots;
        var rules = new List<ResolvedRule>();
        bool layered = false, bound = false;
        foreach (var name in slots.Layers.Select(l => l.Name).Distinct().Order(StringComparer.Ordinal))
        {
            var top = slots.Top(RuleKind.Registry, name)!;
            // the chain the top reaches, bottom first: a replacing layer ends it below
            var chain = new List<SlotSet.Made>();
            for (var m = top; m is not null; m = m.Below) chain.Add(m);
            chain.Reverse();
            var rule = new ResolvedRule(name, top.Layer.Contract, top.Instance)
            {
                Layers = chain.Select(m => new RuleLayer(m.Layer.Owner, (m.Layer.Type.FullName ?? m.Layer.Type.Name) + m.Parameters)).ToList(),
                IsBase = chain.Count == 1 && ReferenceEquals(top.Layer, slots.Layers.First(l => l.Name == name)),
            };
            rules.Add(rule);
            layered |= chain.Count > 1;
            bound |= chain.Exists(m => m.Layer.MatchBound);
        }
        Rules = rules;
        Layered = layered;
        matchBoundRuns = bound;
        Fingerprint = string.Join(";", Rules.Select(r => r.ToString()));
        byContract = rules.ToDictionary(r => r.Contract);
        byName = rules.ToDictionary(r => r.Name, StringComparer.Ordinal);
    }

    /// <summary>
    /// A set without rules (a catalog without simulation mods).
    /// </summary>
    public static RuleSet Empty { get; } = new(SlotSet.Empty);

    /// <summary>
    /// The resolved rules in name order (ordinal).
    /// </summary>
    public IReadOnlyList<ResolvedRule> Rules { get; }

    /// <summary>
    /// Some rule runs more than one layer: a mod changes a rule another mod implements.
    /// </summary>
    public bool Layered { get; }

    /// <summary>
    /// Every rule's layers (<see cref="ResolvedRule.Layers"/>) in name order, as one line
    /// (<c>name=owner:class&gt;owner:class</c> joined by <c>;</c>).
    /// </summary>
    public string Fingerprint { get; }

    /// <summary>
    /// The match settings that the layers read as switches or parameters (full names): they enter the checksum through
    /// <see cref="Fingerprint"/> (<see cref="WriteChecksum"/>), not by their values (<see cref="MatchSettings"/>).
    /// </summary>
    public IReadOnlySet<string> MatchBound => slots.MatchBound;

    /// <summary>
    /// A layer of the chains reads a match setting (a switch that is on, or a parameter), so the values of the match are in
    /// <see cref="Fingerprint"/>, and nowhere else in the checksum.
    /// </summary>
    readonly bool matchBoundRuns;

    /// <summary>
    /// The set for a world with <paramref name="settings"/>: this one when no layer reads a match setting, else one whose
    /// rules with such a layer are stacked again with their switches and parameters bound to <paramref name="settings"/>
    /// (the other rules keep this set's objects: a rule keeps no state).
    /// </summary>
    public RuleSet ForMatch(MatchSettings settings) => MatchBound.Count == 0 ? this : new RuleSet(slots.ForMatch(settings));

    /// <summary>
    /// The active implementation of the rule whose contract is <typeparamref name="T"/>; a <c>KeyNotFoundException</c> naming the
    /// rule when no mod of the set implements it.
    /// </summary>
    public T Get<T>() where T : class =>
        TryGet<T>(out var rule) ? rule
        : throw new KeyNotFoundException($"no mod of the set implements the rule {NameOf(typeof(T)) ?? typeof(T).FullName}");

    public bool TryGet<T>(out T rule) where T : class
    {
        if (byContract.TryGetValue(typeof(T), out var r))
        {
            rule = (T)r.Implementation;
            return true;
        }
        rule = null!;
        return false;
    }

    /// <summary>
    /// The handle of the rule whose contract is <typeparamref name="T"/> (<see cref="RuleSlot{T}"/>): fetched once, typically
    /// when a system starts, and kept in a field; a call through <see cref="RuleSlot{T}.Top"/> is one interface call. A
    /// <c>KeyNotFoundException</c> naming the rule when no mod of the set implements it.
    /// </summary>
    public RuleSlot<T> Slot<T>() where T : class =>
        byContract.TryGetValue(typeof(T), out var r) ? new RuleSlot<T>(r.Name, (T)r.Implementation, r.IsBase)
        : throw new KeyNotFoundException($"no mod of the set implements the rule {NameOf(typeof(T)) ?? typeof(T).FullName}");

    /// <summary>
    /// The resolved rule of a name, or null.
    /// </summary>
    public ResolvedRule? Find(string name) => byName.GetValueOrDefault(name);

    /// <summary>
    /// The layers of every rule as a match records them (a save, a command log): name and layers (switched ones included),
    /// in name order.
    /// </summary>
    public IReadOnlyList<(string Name, IReadOnlyList<RuleLayer> Layers)> Record => Rules.Select(r => (r.Name, r.Layers)).ToList();

    /// <summary>
    /// The fingerprint of a recorded rule set (<see cref="Record"/>), comparable with <see cref="Fingerprint"/> while every
    /// switched layer runs.
    /// </summary>
    public static string FingerprintOf(IEnumerable<(string Name, IReadOnlyList<RuleLayer> Layers)> record) =>
        string.Join(";", record.OrderBy(r => r.Name, StringComparer.Ordinal).Select(r => $"{r.Name}={string.Join(">", r.Layers)}"));

    /// <summary>
    /// The rule set's part of the world's checksum: the fingerprint of the layers when <see cref="Layered"/> or when a layer
    /// of the chains reads a match setting (whose value is left out of the match settings' own part, the world's
    /// <see cref="MatchSettings.WriteChecksum"/>), nothing otherwise.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        if (Layered || matchBoundRuns) w.String(Fingerprint);
    }

    /// <summary>
    /// The rule name a contract declares (<see cref="GameRuleAttribute"/>), or null.
    /// </summary>
    public static string? NameOf(Type contract) => contract.IsInterface ? contract.GetCustomAttribute<GameRuleAttribute>(false)?.Name : null;

    /// <summary>
    /// Resolves the rules of the given types, owner by owner in load order (within an owner by full name): every class with
    /// <see cref="RuleAttribute"/> whose switch (<see cref="RuleAttribute.Setting"/>) is on, or is a match setting, becomes
    /// the rule's new top layer, replacing or wrapping the one below (a class with both constructors wraps when a layer is
    /// below it, else replaces). What is wrong is added to <paramref name="diagnostics"/> with the owner: a class that
    /// implements no rule interface or two, a constructor of another shape, a wrapper with nothing below it, a switch that is
    /// not a declared bool startup or match setting, a match switch with nothing below to fall back to or on an interface it
    /// cannot stand for, a setting property its setting does not fit, two contracts of one name. The match settings' values are
    /// <paramref name="settings"/>' current ones (<see cref="ForMatch"/> binds a world's).
    /// </summary>
    public static RuleSet Resolve(IEnumerable<(string Owner, IReadOnlyList<Type> Types)> sources, ModSettings? settings, Diagnostics diagnostics) =>
        new(SlotSet.Resolve(RuleKind.Instance, sources, settings, diagnostics));

    /// <summary>
    /// The game rules' kind of slot: <see cref="RuleAttribute"/> on the class, <see cref="GameRuleAttribute"/> on the contract,
    /// one slot per rule name, a mod's classes stacking over its own; a wrapping layer that leaves a member to the interface's
    /// default while a layer below answers it is warned of.
    /// </summary>
    sealed class RuleKind : SlotDiscovery
    {
        public const string Registry = "";

        public static RuleKind Instance { get; } = new();

        public override bool Marks(Type t, out Attribute attribute)
        {
            attribute = t.GetCustomAttribute<RuleAttribute>(false)!;
            return attribute is not null;
        }

        public override string? KeyOf(Type contract) => NameOf(contract);

        public override (string Registry, string Name) Slot(string key, Attribute attribute) => (Registry, key);

        public override string? Setting(Attribute attribute) => ((RuleAttribute)attribute).Setting;

        public override bool OneClassPerOwner => false;

        public override string NotConcrete(Attribute attribute) => "a [Rule] must be a concrete class";

        public override string NotOneContract(Attribute attribute, int count) =>
            $"a [Rule] implements exactly one rule interface (one with [GameRule]); it implements {count}";

        public override string TwoContracts(string key, Type known, Type contract) =>
            $"the rule {key} is declared by {known.FullName} and by {contract.FullName}";

        public override string NoConstructor(Attribute attribute, Type contract) =>
            $"a [Rule] needs a public constructor without parameters (it replaces) or with one {contract.Name} (it wraps)";

        public override void WrapsNothing(Diagnostics diagnostics, string owner, string where, string registry, string name) =>
            diagnostics.Error(owner, $"{where} wraps the rule {name}, which no mod before it implements");

        public override string SwitchedOverNothing(string where, string registry, string name, string matchSwitch) =>
            $"{where} is switched by the match setting {matchSwitch}, but no mod before it implements the rule {name}: a match with it off would have none";

        public override void Accepted(string owner, SlotSet.Layer layer, IReadOnlyList<SlotSet.Layer>? below, Diagnostics diagnostics) =>
            WarnOfSilencedDefaults(owner, layer.Type, layer.Contract, layer.Name, below, diagnostics);
    }

    /// <summary>
    /// Warns, as <paramref name="owner"/>'s, of each member of the rule <paramref name="name"/> that the wrapping layer
    /// <paramref name="layer"/> leaves to the interface's default body while a layer below it (<paramref name="below"/>, the
    /// rule's accepted layers bottom first, down to the nearest replacement) answers it: the default runs on this layer and never
    /// asks below, so the answer below is silenced (a member added to a rule later, mod-surface.md §3.1 P2). A layer derived
    /// from the rule's layer class (<see cref="StackedRule{TRule}"/>) answers every member by asking below and never warns.
    /// The warning names the nearest such layer below; it holds whether a match switch takes either layer out.
    /// </summary>
    static void WarnOfSilencedDefaults(string owner, Type layer, Type contract, string name, IReadOnlyList<SlotSet.Layer>? below,
        Diagnostics diagnostics)
    {
        if (below is null) return;
        foreach (var member in DefaultedMembers(layer, contract))
            for (int i = below.Count - 1; i >= 0; i--)
            {
                var spec = below[i];
                if (!DefaultedMembers(spec.Type, contract).Contains(member))
                {
                    diagnostics.Warning(owner,
                        $"leaves {name}.{member.Name} to the interface's default; {spec.Owner}:{spec.Type.FullName} below answers it, " +
                        $"which this layer silences: derive the layer from the rule's layer class, or answer {member.Name}",
                        layer.FullName);
                    break;
                }
                if (spec.Replaces is not null) break;
            }
    }

    /// <summary>
    /// The members of <paramref name="contract"/> for which <paramref name="implementation"/> runs the interface's default body
    /// (its interface map leads to the interface itself).
    /// </summary>
    static List<MethodInfo> DefaultedMembers(Type implementation, Type contract)
    {
        var map = implementation.GetInterfaceMap(contract);
        var defaulted = new List<MethodInfo>();
        for (int i = 0; i < map.InterfaceMethods.Length; i++)
            if (map.TargetMethods[i].DeclaringType == contract) defaulted.Add(map.InterfaceMethods[i]);
        return defaulted;
    }
}

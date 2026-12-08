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
/// <b>wraps</b> it: the constructor gets the implementation the mods before it resolved to, to call or not. The mod load order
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
    public IReadOnlyList<RuleLayer> Layers { get; internal set; } = Array.Empty<RuleLayer>();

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
/// only layer too), the fingerprint of the layers with their values enters the world's checksum
/// (<see cref="World.ComputeChecksum"/>), so peers of different rules or values part at the first net tick. A set whose
/// every rule runs a single implementation that reads no match setting (the base game, compatibility mode, or refined with
/// every fix switched off) adds nothing, and its checksum stays the original's.
/// </para>
/// </summary>
[ModApi]
public sealed class RuleSet
{
    /// <summary>
    /// One implementation of a rule as the resolution accepted it: what is needed to stack it again for another world.
    /// </summary>
    sealed record LayerSpec(string Owner, Type Type, ConstructorInfo? Wraps, ConstructorInfo? Replaces, string? Switch,
        IReadOnlyList<RuleParameter> Parameters);

    sealed record Recipe(string Name, Type Contract, List<LayerSpec> Layers);

    sealed record BuiltLayer(LayerSpec Spec, object Instance);

    readonly IReadOnlyList<Recipe> recipes;
    readonly Dictionary<string, List<BuiltLayer>> built;
    readonly MatchSettings values;
    readonly Dictionary<Type, ResolvedRule> byContract;

    RuleSet(IReadOnlyList<Recipe> recipes, IReadOnlyList<ResolvedRule> rules, Dictionary<string, List<BuiltLayer>> built, MatchSettings values)
    {
        this.recipes = recipes;
        this.built = built;
        this.values = values;
        Rules = rules;
        byContract = rules.ToDictionary(r => r.Contract);
        MatchBound = recipes.SelectMany(r => r.Layers)
            .SelectMany(l => l.Parameters.Where(p => p.Scope == SettingScope.Match).Select(p => p.Setting).Append(l.Switch))
            .OfType<string>().ToHashSet(StringComparer.Ordinal);
        Describe();
    }

    /// <summary>
    /// A set without rules (a catalog without simulation mods).
    /// </summary>
    public static RuleSet Empty { get; } = new(Array.Empty<Recipe>(), Array.Empty<ResolvedRule>(), new(), MatchSettings.From(null));

    /// <summary>
    /// The resolved rules in name order (ordinal).
    /// </summary>
    public IReadOnlyList<ResolvedRule> Rules { get; }

    /// <summary>
    /// Some rule runs more than one layer: a mod changes a rule another mod implements.
    /// </summary>
    public bool Layered { get; private set; }

    /// <summary>
    /// Every rule's layers (<see cref="ResolvedRule.Layers"/>) in name order, as one line
    /// (<c>name=owner:class&gt;owner:class</c> joined by <c>;</c>).
    /// </summary>
    public string Fingerprint { get; private set; } = "";

    /// <summary>
    /// The match settings that the layers read as switches or parameters (full names): they enter the checksum through
    /// <see cref="Fingerprint"/> (<see cref="WriteChecksum"/>), not by their values (<see cref="MatchSettings"/>).
    /// </summary>
    public IReadOnlySet<string> MatchBound { get; }

    /// <summary>
    /// A layer of the chains reads a match setting (a switch that is on, or a parameter), so the values of the match are in
    /// <see cref="Fingerprint"/>, and nowhere else in the checksum.
    /// </summary>
    bool matchBoundRuns;

    /// <summary>
    /// The set for a world with <paramref name="settings"/>: this one when no layer reads a match setting, else the rules
    /// stacked again with their switches and parameters bound to <paramref name="settings"/>.
    /// </summary>
    public RuleSet ForMatch(MatchSettings settings)
    {
        if (MatchBound.Count == 0) return this;
        var stacked = new Dictionary<string, List<BuiltLayer>>(StringComparer.Ordinal);
        var rules = new List<ResolvedRule>();
        foreach (var recipe in recipes)
        {
            object? top = null;
            var layers = stacked[recipe.Name] = new List<BuiltLayer>();
            foreach (var spec in recipe.Layers) top = Stack(spec, top, settings, layers);
            rules.Add(new ResolvedRule(recipe.Name, recipe.Contract, top!));
        }
        return new RuleSet(recipes, rules, stacked, settings);
    }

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
    /// The resolved rule of a name, or null.
    /// </summary>
    public ResolvedRule? Find(string name) => Rules.FirstOrDefault(r => r.Name == name);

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
    /// Every rule's <see cref="ResolvedRule.Layers"/>, <see cref="Layered"/> and <see cref="Fingerprint"/> from the layers made,
    /// and whether a layer of the chains reads a match setting (a layer under a replacement is out of its chain).
    /// </summary>
    void Describe()
    {
        bool layered = false, bound = false;
        foreach (var rule in Rules)
        {
            var layers = new List<RuleLayer>();
            bool ruleBound = false;
            foreach (var layer in built[rule.Name])
            {
                if (layer.Spec.Replaces is not null) { layers.Clear(); ruleBound = false; }
                layers.Add(new RuleLayer(layer.Spec.Owner, (layer.Spec.Type.FullName ?? layer.Spec.Type.Name) + Suffix(layer)));
                ruleBound |= layer.Spec.Switch is not null || layer.Spec.Parameters.Any(p => p.Scope == SettingScope.Match);
            }
            rule.Layers = layers;
            layered |= layers.Count > 1;
            bound |= ruleBound;
        }
        Layered = layered;
        matchBoundRuns = bound;
        Fingerprint = string.Join(";", Rules.Select(r => r.ToString()));
    }

    string Suffix(BuiltLayer layer) =>
        layer.Spec.Parameters.Count == 0 ? ""
        : $"[{string.Join(",", layer.Spec.Parameters.Select(p => $"{p.Label}={Settings.SettingValue.Format(p.Scope == SettingScope.Match ? values.Value(p.Setting) : p.StartupValue!)}"))}]";

    /// <summary>
    /// Makes the layer of <paramref name="spec"/> over <paramref name="below"/> (the constructor and the parameters) and returns
    /// what the rule's next layer or the systems call: <paramref name="below"/> itself when the layer's match setting switches
    /// it off for this match, as a startup switch leaves a layer out of the set.
    /// </summary>
    static object Stack(LayerSpec spec, object? below, MatchSettings settings, List<BuiltLayer> layers)
    {
        if (spec.Switch is { } s && !settings.Get<bool>(s)) return below!;
        var instance = spec.Wraps is not null ? spec.Wraps.Invoke(new[] { below }) : spec.Replaces!.Invoke(null);
        foreach (var p in spec.Parameters)
            p.Property.SetValue(instance, p.Scope == SettingScope.Match ? settings.Value(p.Setting) : p.StartupValue);
        layers.Add(new BuiltLayer(spec, instance));
        return instance;
    }

    /// <summary>
    /// Resolves the rules of the given types, owner by owner in load order (within an owner by full name): every class with
    /// <see cref="RuleAttribute"/> whose switch (<see cref="RuleAttribute.Setting"/>) is on, or is a match setting, becomes
    /// the rule's new top layer, replacing or wrapping the one below. What is wrong is added to <paramref name="diagnostics"/>
    /// with the owner: a class that implements no rule interface or two, a constructor of another shape, a wrapper with
    /// nothing below it, a switch that is not a declared bool startup or match setting, a match switch with nothing below to
    /// fall back to or on an interface it cannot stand for, a setting property its setting does not fit, two contracts of one
    /// name. The match settings' values are <paramref name="settings"/>' current ones (<see cref="ForMatch"/> binds a world's).
    /// </summary>
    public static RuleSet Resolve(IEnumerable<(string Owner, IReadOnlyList<Type> Types)> sources, ModSettings? settings, Diagnostics diagnostics)
    {
        var values = MatchSettings.From(settings);
        var contracts = new Dictionary<string, Type>(StringComparer.Ordinal);
        var top = new Dictionary<string, object>(StringComparer.Ordinal);
        var specs = new Dictionary<string, List<LayerSpec>>(StringComparer.Ordinal);
        var built = new Dictionary<string, List<BuiltLayer>>(StringComparer.Ordinal);
        foreach (var (owner, types) in sources)
            foreach (var t in types.OrderBy(t => t.FullName, StringComparer.Ordinal))
            {
                if (t.GetCustomAttribute<RuleAttribute>(false) is not { } attribute) continue;
                var where = t.FullName ?? t.Name;
                if (!t.IsClass || t.IsAbstract)
                {
                    diagnostics.Error(owner, "a [Rule] must be a concrete class", where);
                    continue;
                }
                var implemented = t.GetInterfaces().Where(i => NameOf(i) is not null).ToList();
                if (implemented.Count != 1)
                {
                    diagnostics.Error(owner, $"a [Rule] implements exactly one rule interface (one with [GameRule]); it implements {implemented.Count}", where);
                    continue;
                }
                var contract = implemented[0];
                var name = NameOf(contract)!;
                if (contracts.TryGetValue(name, out var known) && known != contract)
                {
                    diagnostics.Error(owner, $"the rule {name} is declared by {known.FullName} and by {contract.FullName}", where);
                    continue;
                }
                contracts[name] = contract;
                string? matchSwitch = null;
                if (attribute.Setting is { } setting)
                {
                    if (!SimulationSettings.RuleSwitch(setting, owner, where, settings, diagnostics, out var on, out matchSwitch)) continue;
                    if (!on && matchSwitch is null) continue;
                }
                var wraps = t.GetConstructor(new[] { contract });
                var replaces = wraps is null ? t.GetConstructor(Type.EmptyTypes) : null;
                if (wraps is null && replaces is null)
                {
                    diagnostics.Error(owner, $"a [Rule] needs a public constructor without parameters (it replaces) or with one {contract.Name} (it wraps)", where);
                    continue;
                }
                top.TryGetValue(name, out var below);
                if (wraps is not null && below is null)
                {
                    diagnostics.Error(owner, $"{where} wraps the rule {name}, which no mod before it implements");
                    continue;
                }
                if (matchSwitch is not null && below is null)
                {
                    diagnostics.Error(owner, $"{where} is switched by the match setting {matchSwitch}, but no mod before it implements the rule {name}: a match with it off would have none", where);
                    continue;
                }
                if (!SimulationSettings.RuleParameters(t, owner, where, settings, diagnostics, out var parameters)) continue;
                var spec = new LayerSpec(owner, t, wraps, replaces, matchSwitch, parameters);
                var layers = built.GetValueOrDefault(name) ?? new List<BuiltLayer>();
                object next;
                try { next = Stack(spec, below, values, layers); }
                catch (TargetInvocationException e)
                {
                    diagnostics.Error(owner, $"its constructor failed: {e.InnerException?.Message ?? e.Message}", where);
                    continue;
                }
                if (wraps is not null) WarnOfSilencedDefaults(owner, t, contract, name, specs.GetValueOrDefault(name), diagnostics);
                top[name] = next;
                built[name] = layers;
                (specs.TryGetValue(name, out var list) ? list : specs[name] = new List<LayerSpec>()).Add(spec);
            }
        var names = top.Keys.OrderBy(n => n, StringComparer.Ordinal).ToList();
        return new RuleSet(names.Select(n => new Recipe(n, contracts[n], specs[n])).ToList(),
            names.Select(n => new ResolvedRule(n, contracts[n], top[n])).ToList(), built, values);
    }

    /// <summary>
    /// Warns, as <paramref name="owner"/>'s, of each member of the rule <paramref name="name"/> that the wrapping layer
    /// <paramref name="layer"/> leaves to the interface's default body while a layer below it (<paramref name="below"/>, the
    /// rule's accepted layers bottom first, down to the nearest replacement) answers it: the default runs on this layer and never
    /// asks below, so the answer below is silenced (a member added to a rule later, mod-surface.md §3.1 P2). A layer derived
    /// from the rule's layer class (<see cref="StackedRule{TRule}"/>) answers every member by asking below and never warns.
    /// The warning names the nearest such layer below; it holds whether a match switch takes either layer out.
    /// </summary>
    static void WarnOfSilencedDefaults(string owner, Type layer, Type contract, string name, IReadOnlyList<LayerSpec>? below,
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

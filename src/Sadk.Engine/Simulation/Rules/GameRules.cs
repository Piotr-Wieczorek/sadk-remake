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
/// decides the stacking (within a mod, the classes' full names).
/// <code><![CDATA[
/// [Rule(Setting = "doubleEverything")]          // only while the mod's startup setting "doubleEverything" is true
/// public sealed class Twice(IProductAmountRule previous) : IProductAmountRule
/// {
///     public int Amount(in ProductAmountQuery q) => previous.Amount(q) * 2;
/// }
/// ]]></code>
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class RuleAttribute : Attribute
{
    /// <summary>
    /// A <see cref="SettingScope.Startup"/> setting of type bool (mods.md §6.2; a name without a dot is the mod's own) that
    /// switches the implementation: while it is false the implementation is left out, as if the mod had none. Startup
    /// settings are part of the mod set (the host's values win in multiplayer), so every machine resolves the same rules.
    /// </summary>
    public string? Setting { get; init; }
}

/// <summary>
/// One layer of a resolved rule: the mod that brought the implementation and the implementation's class (full name).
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
    internal ResolvedRule(string name, Type contract, IReadOnlyList<RuleLayer> layers, object implementation)
    {
        Name = name;
        Contract = contract;
        Layers = layers;
        Implementation = implementation;
    }

    public string Name { get; }
    public Type Contract { get; }

    /// <summary>
    /// The implementations from the bottom (the first registered, the base game's) to the active one at the top. A
    /// replacing implementation ends the chain below it: only the layers it can still reach are listed.
    /// </summary>
    public IReadOnlyList<RuleLayer> Layers { get; }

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
/// The rule set is part of what a match records: a save and a command log name every rule's layers, a replay or load warns
/// when its own differ, and when any rule has more than one layer the set's fingerprint enters the world's checksum
/// (<see cref="World.ComputeChecksum"/>), so peers of different rules part at the first net tick. A set whose every rule has
/// a single implementation (the base game, compatibility mode) adds nothing, and its checksum stays the original's.
/// </para>
/// </summary>
[ModApi]
public sealed class RuleSet
{
    readonly Dictionary<Type, ResolvedRule> byContract;

    RuleSet(IReadOnlyList<ResolvedRule> rules)
    {
        Rules = rules;
        byContract = rules.ToDictionary(r => r.Contract);
        Layered = rules.Any(r => r.Layers.Count > 1);
        Fingerprint = string.Join(";", rules.Select(r => r.ToString()));
    }

    /// <summary>
    /// A set without rules (a catalog without simulation mods).
    /// </summary>
    public static RuleSet Empty { get; } = new(Array.Empty<ResolvedRule>());

    /// <summary>
    /// The resolved rules in name order (ordinal).
    /// </summary>
    public IReadOnlyList<ResolvedRule> Rules { get; }

    /// <summary>
    /// Some rule has more than one layer: a mod changed a rule another mod implements.
    /// </summary>
    public bool Layered { get; }

    /// <summary>
    /// Every rule's layers in name order, as one line (<see cref="ResolvedRule.ToString"/> joined by <c>;</c>).
    /// </summary>
    public string Fingerprint { get; }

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
    /// The layers of every rule as a match records them (a save, a command log): name and layers, in name order.
    /// </summary>
    public IReadOnlyList<(string Name, IReadOnlyList<RuleLayer> Layers)> Record => Rules.Select(r => (r.Name, r.Layers)).ToList();

    /// <summary>
    /// The fingerprint of a recorded rule set (<see cref="Record"/>), comparable with <see cref="Fingerprint"/>.
    /// </summary>
    public static string FingerprintOf(IEnumerable<(string Name, IReadOnlyList<RuleLayer> Layers)> record) =>
        string.Join(";", record.OrderBy(r => r.Name, StringComparer.Ordinal).Select(r => $"{r.Name}={string.Join(">", r.Layers)}"));

    /// <summary>
    /// The rule set's part of the world's checksum: the fingerprint when <see cref="Layered"/>, nothing otherwise.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        if (Layered) w.String(Fingerprint);
    }

    /// <summary>
    /// The rule name a contract declares (<see cref="GameRuleAttribute"/>), or null.
    /// </summary>
    public static string? NameOf(Type contract) => contract.IsInterface ? contract.GetCustomAttribute<GameRuleAttribute>(false)?.Name : null;

    /// <summary>
    /// Resolves the rules of the given types, owner by owner in load order (within an owner by full name): every class with
    /// <see cref="RuleAttribute"/> whose switch (<see cref="RuleAttribute.Setting"/>) is on becomes the rule's new top
    /// layer, replacing or wrapping the one below. What is wrong is added to <paramref name="diagnostics"/> with the owner: a class
    /// that implements no rule interface or two, a constructor of another shape, a wrapper with nothing below it, a setting
    /// that is not a declared bool startup setting, two contracts of one name.
    /// </summary>
    public static RuleSet Resolve(IEnumerable<(string Owner, IReadOnlyList<Type> Types)> sources, ModSettings? settings, Diagnostics diagnostics)
    {
        var contracts = new Dictionary<string, Type>(StringComparer.Ordinal);
        var top = new Dictionary<string, (object Implementation, List<RuleLayer> Layers)>(StringComparer.Ordinal);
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
                if (attribute.Setting is { } setting && !SwitchedOn(setting, owner, where, settings, diagnostics)) continue;
                var wraps = t.GetConstructor(new[] { contract });
                var replaces = t.GetConstructor(Type.EmptyTypes);
                if (wraps is null && replaces is null)
                {
                    diagnostics.Error(owner, $"a [Rule] needs a public constructor without parameters (it replaces) or with one {contract.Name} (it wraps)", where);
                    continue;
                }
                top.TryGetValue(name, out var below);
                if (wraps is not null && below.Implementation is null)
                {
                    diagnostics.Error(owner, $"{where} wraps the rule {name}, which no mod before it implements");
                    continue;
                }
                object implementation;
                try { implementation = wraps is not null ? wraps.Invoke(new[] { below.Implementation }) : replaces!.Invoke(null); }
                catch (TargetInvocationException e)
                {
                    diagnostics.Error(owner, $"its constructor failed: {e.InnerException?.Message ?? e.Message}", where);
                    continue;
                }
                var layers = wraps is not null ? new List<RuleLayer>(below.Layers) : new List<RuleLayer>();
                layers.Add(new RuleLayer(owner, t.FullName ?? t.Name));
                top[name] = (implementation, layers);
            }
        return new RuleSet(top.OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new ResolvedRule(kv.Key, contracts[kv.Key], kv.Value.Layers, kv.Value.Implementation)).ToList());
    }

    static bool SwitchedOn(string setting, string owner, string where, ModSettings? settings, Diagnostics diagnostics)
    {
        var full = setting.Contains('.') ? setting : $"{owner}.{setting}";
        var declaration = settings?.Declarations.FirstOrDefault(d => d.Name == full);
        if (declaration is not { Scope: SettingScope.Startup, Default: bool })
        {
            diagnostics.Error(owner, $"its switch {full} is no declared bool startup setting", where);
            return false;
        }
        return settings!.Get<bool>(full);
    }
}

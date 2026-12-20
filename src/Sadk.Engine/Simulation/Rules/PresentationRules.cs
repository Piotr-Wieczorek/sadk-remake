using Sadk.Engine.Mods;

namespace Sadk.Engine.Simulation;

/// <summary>
/// The presentation rules of a mod set (docs/remake/mod-api.md M2; <see cref="SlotAttribute.Presentation"/>): every declared
/// presentation rule resolved once, when the set loads, from the implementations in the mods' client assemblies in load order
/// and the startup settings that switch them, by the resolver of the simulation's rules (<see cref="RuleSet"/>): the same
/// attributes, the two constructors (a class with both wraps when something is below it, else replaces), the generated layer
/// classes and the same diagnostics. A presentation part fetches a rule once (<see cref="Slot{T}"/>, when it is built for the
/// set) and calls the object it got: a call is one interface call.
/// <para>
/// It is never recorded: no match identity, save, command log, checksum or state hash holds it, and no simulation code asks
/// it (sim-boundary.md §4.2), so two machines of one match may run different presentation rules. Its switches and parameters
/// are startup settings, read when the set loads; a match setting is refused, because the set's rules serve every match and
/// every screen of it. The set's rules are <c>ModSet.PresentationRules</c>, also a service of the set
/// (<c>ModContext.Services</c>).
/// </para>
/// <code><![CDATA[
/// [SlotImplementation]                                    // in a mod's client assembly
/// public sealed class Closer(IAudibleRule below) : AudibleLayer(below)
/// {
///     public override bool Audible(in AudibleQuery q) => base.Audible(q) && q.Listener.DistanceTo(q.Position) < 200;
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public sealed class PresentationRules
{
    readonly Dictionary<Type, ResolvedRule> byContract;
    readonly Dictionary<string, ResolvedRule> byName;

    PresentationRules(SlotSet slots)
    {
        Rules = RuleSet.Chains(slots, out _, out _);
        Fingerprint = string.Join(";", Rules.Select(r => r.ToString()));
        byContract = Rules.ToDictionary(r => r.Contract);
        byName = Rules.ToDictionary(r => r.Name, StringComparer.Ordinal);
    }

    /// <summary>
    /// No presentation rules (a set without client code, a tool).
    /// </summary>
    public static PresentationRules Empty { get; } = new(SlotSet.Empty);

    /// <summary>
    /// The resolved rules in name order (ordinal), each with its layers from the first implementation to the active one.
    /// </summary>
    public IReadOnlyList<ResolvedRule> Rules { get; }

    /// <summary>
    /// Every rule's layers as one line (<c>name=owner:class&gt;owner:class</c> joined by <c>;</c>), for a log or a test: never
    /// part of a match's record.
    /// </summary>
    public string Fingerprint { get; }

    /// <summary>
    /// The active implementation of the rule whose contract is <typeparamref name="T"/>; a <c>KeyNotFoundException</c> naming the
    /// rule when no mod of the set implements it.
    /// </summary>
    public T Get<T>() where T : class =>
        TryGet<T>(out var rule) ? rule
        : throw new KeyNotFoundException($"no mod of the set implements the presentation rule {NameOf(typeof(T)) ?? typeof(T).FullName}");

    /// <summary>
    /// The active implementation of the rule whose contract is <typeparamref name="T"/>, false when no mod of the set implements it.
    /// </summary>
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
    /// The handle of the rule whose contract is <typeparamref name="T"/> (<see cref="RuleSlot{T}"/>): fetched once and kept in a
    /// field. A <c>KeyNotFoundException</c> naming the rule when no mod of the set implements it.
    /// </summary>
    public RuleSlot<T> Slot<T>() where T : class =>
        byContract.TryGetValue(typeof(T), out var r) ? new RuleSlot<T>(r.Name, (T)r.Implementation, r.IsBase)
        : throw new KeyNotFoundException($"no mod of the set implements the presentation rule {NameOf(typeof(T)) ?? typeof(T).FullName}");

    /// <summary>
    /// The resolved rule of a name, or null.
    /// </summary>
    public ResolvedRule? Find(string name) => byName.GetValueOrDefault(name);

    /// <summary>
    /// The name of the presentation rule a contract declares (<see cref="SlotAttribute"/> with
    /// <see cref="SlotAttribute.Presentation"/>), or null.
    /// </summary>
    public static string? NameOf(Type contract) => SlotSpelling.PresentationRuleName(contract);

    /// <summary>
    /// Resolves the presentation rules of the given types (a mod's client code each), owner by owner in load order (within an
    /// owner by full name), as <see cref="RuleSet.Resolve"/> resolves the simulation's: every class with
    /// <see cref="SlotImplementationAttribute"/> on a presentation rule's interface whose switch is on becomes the rule's new top
    /// layer, replacing or wrapping the one below. What is wrong is added to <paramref name="diagnostics"/> with the owner, in
    /// the words of the simulation's rules; a switch or a parameter that is a match setting is an error.
    /// </summary>
    public static PresentationRules Resolve(IEnumerable<(string Owner, IReadOnlyList<Type> Types)> sources, ModSettings? settings,
        Diagnostics diagnostics)
    {
        var slots = SlotSet.Resolve(RuleSet.RuleKind.Presentation, sources, settings, diagnostics);
        foreach (var layer in slots.Layers.Where(l => l.MatchBound))
            diagnostics.Error(layer.Owner,
                $"{layer.Type.FullName} reads the match setting {layer.Switch ?? layer.Parameters.First(p => p.Scope == SettingScope.Match).Setting}: "
                + $"the presentation rule {layer.Name} is resolved once for the mod set; switch it by a startup setting", layer.Type.FullName);
        return new PresentationRules(slots);
    }
}

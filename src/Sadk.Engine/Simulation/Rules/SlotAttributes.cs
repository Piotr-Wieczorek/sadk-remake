using System.Reflection;

namespace Sadk.Engine.Simulation;

/// <summary>
/// Declares a slot (docs/remake/mods.md §14): a name bound to a contract interface, whose implementations are the classes
/// with <see cref="SlotImplementationAttribute"/> in the simulation assemblies of the engine and of every mod
/// (<see cref="SimulationCatalog"/>). The interface is the contract; what <paramref name="name"/> means depends on the kind
/// of registry the slot is:
/// <list type="bullet">
/// <item><b>A rule</b> (the default): one decision of the simulation that a mod may replace or wrap. The registry holds one
/// name, the slot's (<c>area.decision</c> for the engine's and the base game's, <c>&lt;mod id&gt;.…</c> for a mod's own), and
/// an implementation gives none. A rule is a pure function of its query: it reads nothing of the match but what the query
/// passes (definitions are immutable after the freeze), keeps no state of a match and draws no random number, so the rule
/// set of a mod set serves every match of it, the presentation may evaluate a rule as the simulation does, and the
/// simulation thread (sim-boundary.md §4.3) needs no lock for it. The rules of a mod set are its <see cref="RuleSet"/>.</item>
/// <item><b>A piece registry</b> (<see cref="Pieces"/>): many implementations, each registered under a name of its own
/// (<c>work.mining</c>, <c>work.mySalt</c>) in the registry <paramref name="name"/>, chosen by data (a
/// <see cref="Content.SlotUse"/> on a definition, <see cref="Content.SlotOfAttribute"/>) or used by name. A mod adds a name
/// or replaces or wraps one by registering a class under it. The pieces of a mod set are its
/// <see cref="NamedImplementations"/>.</item>
/// </list>
/// <code><![CDATA[
/// [Slot("village.productAmount")]                 // a rule
/// public interface IProductAmountRule { int Amount(in ProductAmountQuery q); }
///
/// [Slot("workBehaviour", Pieces = true)]          // a registry of pieces
/// public interface IWorkBehaviour : ISlotUseCheck { … }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class SlotAttribute(string name) : Attribute
{
    /// <summary>
    /// A rule's name, or the key of a piece registry (<see cref="NamedImplementations.Registry"/>).
    /// </summary>
    public string Name { get; } = name;

    /// <summary>
    /// The slot is a registry of pieces: its implementations are registered each under its own name
    /// (<see cref="SlotImplementationAttribute.Name"/>). False: the slot is a rule.
    /// </summary>
    public bool Pieces { get; init; }

    /// <summary>
    /// The slot is a <b>presentation rule</b> (docs/remake/mod-api.md M2): a decision of the presentation (what is audible,
    /// which track plays next) that a mod replaces or wraps by name as it does a simulation rule, with the same attribute on
    /// its class, the same two constructors, the same switches and a generated layer class. Its contract is declared in a
    /// presentation assembly and its implementations are classes of the mods' client assemblies; it is resolved once per mod
    /// set into the set's <see cref="PresentationRules"/>, never into a simulation catalog, so it is part of no match
    /// identity, save, checksum or state hash, and no simulation code asks it. A presentation slot is a rule:
    /// <see cref="Pieces"/> is not read with it.
    /// <code><![CDATA[
    /// [Slot("audio.audible", Presentation = true)]
    /// public interface IAudibleRule { bool Audible(in AudibleQuery query); }
    /// ]]></code>
    /// </summary>
    public bool Presentation { get; init; }
}

/// <summary>
/// An implementation of a slot (<see cref="SlotAttribute"/>): a concrete class that implements exactly one slot interface,
/// found, as systems and commands are, in the simulation assemblies of the engine and of every mod
/// (<see cref="SimulationCatalog"/>); a presentation rule's (<see cref="SlotAttribute.Presentation"/>) in the mods' client
/// assemblies (<see cref="PresentationRules"/>). A rule's implementation gives no name; a piece gives the name it registers under in its
/// contract's registry. One object of the class serves every match of the mod set (or one match, when a match setting
/// decides it), so it keeps no state of a match.
/// <para>
/// Its public constructor decides how it stands to the implementation before it under the same name: a constructor that
/// takes the contract <b>wraps</b> it (it gets the object the mods before it resolved to, to call or not), a constructor
/// without parameters <b>replaces</b> it; a class with both wraps when something is below it, else replaces. The mod load
/// order decides the stacking (within a mod, the classes' full names). A wrapper derives from the slot's layer class
/// (<see cref="Layer{TContract}"/>: a rule's generated <c>…Layer</c>, a piece's base class over
/// <see cref="StackedPiece{TSelf, TContract}"/>), which passes every member it does not override down:
/// </para>
/// <code><![CDATA[
/// [SlotImplementation(Setting = "doubleEverything")]     // a rule's layer, while the mod's setting "doubleEverything" is true
/// public sealed class Twice(IProductAmountRule below) : ProductAmountLayer(below)
/// {
///     public override int Amount(in ProductAmountQuery q) => base.Amount(q) * 2;
/// }
///
/// [SlotImplementation(NavyNames.Ferry)]                  // a piece over core.game's ferry, or a mod's before it
/// public sealed class Patrols(IShipFerry below) : ShipFerry(below)
/// {
///     protected override bool NeedsRoute(in FerryContext c, int state) => state != Patrolling && base.NeedsRoute(c, state);
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SlotImplementationAttribute : Attribute
{
    /// <summary>
    /// A rule's implementation.
    /// </summary>
    public SlotImplementationAttribute() { }

    /// <summary>
    /// A piece registered under <paramref name="name"/> in its contract's registry.
    /// </summary>
    public SlotImplementationAttribute(string name) => Name = name;

    /// <summary>
    /// The name a piece registers under; null for a rule's implementation.
    /// </summary>
    public string? Name { get; }

    /// <summary>
    /// A setting of type bool (mods.md §6.2; a name without a dot is the mod's own) that switches the implementation: while
    /// it is false the implementation is left out, as if the mod had none, and a name it replaces keeps the implementation
    /// of the mod before.
    /// <para>
    /// A <see cref="Mods.SettingScope.Startup"/> setting decides once, when the mod set's slots are resolved: it is part of
    /// the mod set (the host's values win in multiplayer), so every machine resolves the same. A
    /// <see cref="Mods.SettingScope.Match"/> setting decides for each match, when its world is made (<see cref="MatchSettings"/>,
    /// fixed for the match; a change in the options applies from the next match): a match with it off has the class out of
    /// its stack, so an implementation must exist below it (a mod's class before it, or a command's own handler). An
    /// implementation's parameters are settings too (<see cref="StartupSettingAttribute"/>, <see cref="MatchSettingAttribute"/>).
    /// </para>
    /// </summary>
    public string? Setting { get; init; }
}

/// <summary>
/// Reads the slot attributes of a type in both spellings: <see cref="SlotAttribute"/> and
/// <see cref="SlotImplementationAttribute"/>, and their deprecated names (<see cref="GameRuleAttribute"/>,
/// <see cref="RuleAttribute"/>, <see cref="NamedContractAttribute"/>, <see cref="NamedAttribute"/> and the attributes derived
/// from it), which mean the same and are reported at the start (<see cref="Mods.DeprecatedNames"/>).
/// </summary>
#pragma warning disable SADK0005 // the deprecated names are read here
internal static class SlotSpelling
{
    /// <summary>
    /// The name of the rule <paramref name="contract"/> declares, or null for a type that declares none.
    /// </summary>
    public static string? RuleName(Type contract)
    {
        if (!contract.IsInterface) return null;
        if (contract.GetCustomAttribute<SlotAttribute>(false) is { } slot) return slot.Pieces || slot.Presentation ? null : slot.Name;
        return contract.GetCustomAttribute<GameRuleAttribute>(false)?.Name;
    }

    /// <summary>
    /// The key of the piece registry <paramref name="contract"/> declares, or null for a type that declares none.
    /// </summary>
    public static string? PieceRegistry(Type contract)
    {
        if (!contract.IsInterface) return null;
        if (contract.GetCustomAttribute<SlotAttribute>(false) is { } slot) return slot.Pieces && !slot.Presentation ? slot.Name : null;
        return contract.GetCustomAttribute<NamedContractAttribute>(false)?.Registry;
    }

    /// <summary>
    /// The name of the presentation rule <paramref name="contract"/> declares (<see cref="SlotAttribute.Presentation"/>), or
    /// null for a type that declares none.
    /// </summary>
    public static string? PresentationRuleName(Type contract)
    {
        if (!contract.IsInterface) return null;
        return contract.GetCustomAttribute<SlotAttribute>(false) is { Presentation: true } slot ? slot.Name : null;
    }

    /// <summary>
    /// How many simulation rule interfaces, piece registries' interfaces and presentation rule interfaces <paramref name="t"/>
    /// implements.
    /// </summary>
    public static (int Rules, int Pieces, int Presentation) Contracts(Type t)
    {
        int rules = 0, pieces = 0, presentation = 0;
        foreach (var i in t.GetInterfaces())
            if (RuleName(i) is not null) rules++;
            else if (PieceRegistry(i) is not null) pieces++;
            else if (PresentationRuleName(i) is not null) presentation++;
        return (rules, pieces, presentation);
    }

    /// <summary>
    /// The attribute that marks <paramref name="t"/> as a rule's implementation: <see cref="RuleAttribute"/>, or
    /// <see cref="SlotImplementationAttribute"/> on a class that implements a rule interface or no slot interface at all (one
    /// that implements piece registries' interfaces only is a piece, <see cref="PieceMark"/>; one that implements presentation
    /// rules only is a presentation rule's, <see cref="PresentationMark"/>; one that implements no slot interface is reported as
    /// a rule's).
    /// </summary>
    public static Attribute? RuleMark(Type t)
    {
        if (t.GetCustomAttribute<RuleAttribute>(false) is { } rule) return rule;
        if (t.GetCustomAttribute<SlotImplementationAttribute>(false) is not { } slot) return null;
        var (rules, pieces, presentation) = Contracts(t);
        return rules == 0 && (pieces > 0 || presentation > 0) ? null : slot;
    }

    /// <summary>
    /// The attribute that marks <paramref name="t"/> as a piece: <see cref="NamedAttribute"/> (or one derived from it), or
    /// <see cref="SlotImplementationAttribute"/> on a class that implements piece registries' interfaces and no rule's.
    /// </summary>
    public static Attribute? PieceMark(Type t)
    {
        if (t.GetCustomAttribute<NamedAttribute>(false) is { } named) return named;
        if (t.GetCustomAttribute<SlotImplementationAttribute>(false) is not { } slot) return null;
        var (rules, pieces, _) = Contracts(t);
        return pieces > 0 && rules == 0 ? slot : null;
    }

    /// <summary>
    /// The attribute that marks <paramref name="t"/> as a presentation rule's implementation: <see cref="SlotImplementationAttribute"/>
    /// on a class that implements a presentation rule's interface (<see cref="SlotAttribute.Presentation"/>) and no simulation
    /// rule's or piece registry's.
    /// </summary>
    public static SlotImplementationAttribute? PresentationMark(Type t)
    {
        if (t.GetCustomAttribute<SlotImplementationAttribute>(false) is not { } slot) return null;
        var (rules, pieces, presentation) = Contracts(t);
        return presentation > 0 && rules == 0 && pieces == 0 ? slot : null;
    }

    /// <summary>
    /// The name a piece's attribute gives.
    /// </summary>
    public static string? NameOf(Attribute mark) => mark is SlotImplementationAttribute slot ? slot.Name : (mark as NamedAttribute)?.Name;

    /// <summary>
    /// The switch an implementation's attribute names, or null.
    /// </summary>
    public static string? SettingOf(Attribute mark) => mark switch
    {
        SlotImplementationAttribute slot => slot.Setting,
        RuleAttribute rule => rule.Setting,
        NamedAttribute named => named.Setting,
        _ => null,
    };

    /// <summary>
    /// The attribute's name as code writes it (<c>SlotImplementation</c>, <c>WorkBehaviour</c>).
    /// </summary>
    public static string Short(Attribute a) => a.GetType().Name is var n && n.EndsWith("Attribute", StringComparison.Ordinal) ? n[..^9] : a.GetType().Name;
}
#pragma warning restore SADK0005

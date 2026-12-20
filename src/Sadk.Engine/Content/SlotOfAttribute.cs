namespace Sadk.Engine.Content;

/// <summary>
/// Names the piece registry (<see cref="Simulation.SlotAttribute"/> with <c>Pieces = true</c>) a definition's member
/// chooses from (docs/remake/mods.md §14.1): on a <see cref="SlotUse"/>, a list of them (<c>DefList&lt;SlotUse&gt;</c>,
/// <see cref="UseList"/>) or a <c>string</c> that is a bare name, of a definition, of one of its sections or of an attached
/// section. When a mod set loads, one checker (<see cref="Simulation.SlotUses.Check"/>) walks every definition of every
/// kind and reports, for each such member, a name no mod of the set registers, a name listed twice
/// (<see cref="Unique"/>) and what the registered piece finds wrong with the use
/// (<see cref="Simulation.ISlotUseCheck.CheckParameters"/>); a use without a name (an empty <see cref="SlotUse"/>, an empty
/// string) chooses nothing and is not checked. A mod's own definition type marks its members the same way:
/// <code><![CDATA[
/// public sealed class ShrineDef : Def
/// {
///     [SlotOf("mymod.blessing", What = "blessing")]
///     public DefList<SlotUse> Blessings { get; } = new();
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class SlotOfAttribute(string registry) : Attribute
{
    /// <summary>
    /// The registry's key (<see cref="Simulation.NamedImplementations.Registry"/>).
    /// </summary>
    public string Registry { get; } = registry;

    /// <summary>
    /// What a piece of the registry is called in the load's errors (<c>placement rule</c>); the registry's key when not given.
    /// </summary>
    public string? What { get; init; }

    /// <summary>
    /// A name may be listed once per definition; a second listing is the error <c>the {what} {name} is listed twice</c>.
    /// </summary>
    public bool Unique { get; init; }

    /// <summary>
    /// The error for a name no mod of the set registers, when the default <c>unknown {what} '{name}'</c> does not say it
    /// well: a text in which <c>{name}</c> stands for the name, <c>{what}</c> for <see cref="What"/> and <c>{at}</c> for
    /// where the use was written (<c> (file:line)</c>, empty when unknown).
    /// </summary>
    public string? Unknown { get; init; }

    /// <summary>
    /// The error for a problem the piece finds in a use, when the default <c>{what} {use}: {problem}</c> does not say it
    /// well: a text in which <c>{problem}</c> stands for the problem, <c>{name}</c> for the name, <c>{use}</c> for the use
    /// with its parameters (<see cref="SlotUse.ToString"/>) and <c>{what}</c> for <see cref="What"/>.
    /// </summary>
    public string? Problem { get; init; }
}

/// <summary>
/// The keys of the piece registries that the engine's definition types name (<see cref="SlotOfAttribute"/>) without
/// declaring their contracts: the contracts, the base pieces and their names are the base game's (core.game's
/// <c>IWorkBehaviour</c> and <c>WorkBehaviourNames</c>, <c>ISacrificeEffect</c>, <c>IAiTask</c>, <c>IAiOrderOwner</c>,
/// <c>ISettlerClass</c>, <c>IProductionCycle</c>).
/// </summary>
[ModApi(Since = "0.4")]
public static class SlotRegistries
{
    /// <summary>The work behaviours (<see cref="ProductionSection.Behaviour"/>).</summary>
    public const string WorkBehaviour = "workBehaviour";

    /// <summary>The production cycles (<see cref="ProductionSection.Cycle"/>).</summary>
    public const string ProductionCycle = "productionCycle";

    /// <summary>The sacrifice effects (<see cref="SacrificeDef.NamedEffects"/>).</summary>
    public const string SacrificeEffect = "sacrificeEffect";

    /// <summary>The computer players' tasks (<see cref="AiProfileDef.Tasks"/>).</summary>
    public const string AiTask = "aiTask";

    /// <summary>The computer players' order owners (<see cref="AiProfileDef.OrderOwners"/>).</summary>
    public const string AiOrderOwner = "aiOrderOwner";

    /// <summary>The settler classes (<see cref="GoodDef.SettlerClass"/>).</summary>
    public const string SettlerClass = "settlerClass";
}

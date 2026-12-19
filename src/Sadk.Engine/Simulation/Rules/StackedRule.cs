namespace Sadk.Engine.Simulation;

/// <summary>
/// The base of every game rule's layer class (docs/remake/mod-surface.md §3.1 P2), a <see cref="Layer{TContract}"/>: each rule
/// (<see cref="SlotAttribute"/>) has one abstract class beside its contract, named after it without the leading <c>I</c>
/// and the trailing <c>Rule</c> (<c>ProductAmountLayer</c> for <see cref="IProductAmountRule"/>), whose members are virtual and
/// ask the layer below. The slots' source generator (<c>Sadk.Slots.Generator</c>, in the SDK's <c>analyzers/</c>) writes it
/// for every rule interface of an assembly that references it, unless the assembly writes a class of that name itself. A mod's
/// layer derives from it, takes the rule's interface in its constructor and passes it on, and overrides the members it changes;
/// <c>base.Member(query)</c> is the answer below:
/// <code><![CDATA[
/// [SlotImplementation]
/// public sealed class Twice(IProductAmountRule below) : ProductAmountLayer(below)
/// {
///     public override int Amount(in ProductAmountQuery q) => base.Amount(q) * 2;
/// }
/// ]]></code>
/// <para>
/// Why a class and not the interface: a rule grows by a member with a default body (a default interface member over the old
/// members, decision 5 of mod-surface.md §7). A layer that implements the interface itself gets that default, which runs on the
/// layer and never asks below, so a mod below that answers the new member is cut off without a word. The layer class gains
/// the member as a virtual that asks below, so a layer derived from it passes the new member down without a rebuild.
/// <see cref="RuleSet.Resolve"/> warns of a layer that leaves a member to the default while a layer below answers it.
/// </para>
/// </summary>
/// <typeparam name="TRule">the rule's interface</typeparam>
[ModApi]
public abstract class StackedRule<TRule> : Layer<TRule> where TRule : class
{
    /// <summary>
    /// A layer over <paramref name="below"/>, the implementation the mods before it resolved the rule to (its
    /// <see cref="Layer{TContract}.Below"/>).
    /// </summary>
    protected StackedRule(TRule below) : base(below ?? throw new ArgumentNullException(nameof(below))) { }
}

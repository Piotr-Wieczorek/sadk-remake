namespace Sadk.Engine.Simulation;

/// <summary>
/// The base of a named implementation that mods stack (<see cref="SlotImplementationAttribute"/>; docs/remake/mods.md §14), a
/// <see cref="Layer{TContract}"/> with steps: core.game's
/// overridable base classes (the ferry, the street carrier, the return depot, the sacrifice effects, the garrison policy)
/// derive from it, so a mod's class that wraps the one registered before it (its constructor takes the contract and passes
/// it on) changes only the steps it overrides and keeps those of every mod below it.
/// <para>
/// Each overridable step of the base class runs the piece below (<see cref="Lower"/>, through <see cref="Below"/> for the
/// contract's own members) when there is one, else the base game's code, which calls its steps on <see cref="Top"/>, the
/// uppermost piece of the stack. So <c>base.Step(...)</c> in a mod's override goes one piece down, and the base game's code
/// at the bottom sees every piece's overrides, as a chain of hooks where each calls the next.
/// </para>
/// <code><![CDATA[
/// [SlotImplementation(TransportNames.ReturnDepot)]
/// public sealed class NoWoodToTheCastle(IReturnDepot below) : ReturnDepotChooser(below)
/// {
///     protected override bool Accepts(in ReturnDepotContext c, Building depot) =>
///         !(IsCastle(depot) && IsWood(c.Package)) && base.Accepts(c, depot);   // and whatever the mods below refuse
/// }
/// ]]></code>
/// </summary>
/// <typeparam name="TSelf">the base class itself (core.game's <c>ShipFerry</c>)</typeparam>
/// <typeparam name="TContract">its named contract (<c>IShipFerry</c>)</typeparam>
[ModApi]
public abstract class StackedPiece<TSelf, TContract> : Layer<TContract> where TSelf : StackedPiece<TSelf, TContract> where TContract : class
{
    TSelf? top;

    /// <summary>
    /// A piece at the bottom of its stack: the base game's, or a mod's that replaces the name.
    /// </summary>
    protected StackedPiece() { }

    /// <summary>
    /// A piece over <paramref name="below"/>, the one registered under the name before it; the pieces below it take it as
    /// their <see cref="Top"/>.
    /// </summary>
    protected StackedPiece(TContract below) : base(below)
    {
        Lower = below as TSelf;
        for (var p = Lower; p is not null; p = p.Lower) p.top = (TSelf)this;
    }

    /// <summary>
    /// The piece below this one, as the contract; null at the bottom.
    /// </summary>
    protected new TContract? Below => base.Below;

    /// <summary>
    /// The piece below this one as the base class (its steps), null at the bottom or when the piece below implements the
    /// contract without the base class (then only the contract's members reach it).
    /// </summary>
    protected TSelf? Lower { get; }

    /// <summary>
    /// The uppermost piece of the stack (this one when nothing wraps it): the base game's code calls its steps on it.
    /// </summary>
    protected TSelf Top => top ?? (TSelf)this;

    /// <summary>
    /// The uppermost piece of the stack that is a <typeparamref name="T"/> (this one at least), for the steps a subclass of
    /// the base class adds (core.game's <c>DestroyShipsEffect.Sinks</c>): a piece above it that does not derive from it
    /// leaves them to it.
    /// </summary>
    protected T TopmostOf<T>() where T : class
    {
        for (var p = Top; p is not null; p = p.Lower)
            if (p is T t) return t;
        return (this as T)!;
    }

    /// <summary>
    /// The nearest piece below this one that is a <typeparamref name="T"/>, or null: where a subclass's own step goes on.
    /// </summary>
    protected T? NextBelowOf<T>() where T : class
    {
        for (var p = Lower; p is not null; p = p.Lower)
            if (p is T t) return t;
        return null;
    }
}

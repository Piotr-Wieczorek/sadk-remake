namespace Sadk.Engine.Simulation;

/// <summary>
/// The one base of a layer in a slot's stack (docs/remake/mods.md §14): a class that stands over the implementation registered
/// below it and keeps it as <see cref="Below"/>, to ask or not. Its three kinds derive from it and keep their names:
/// <see cref="StackedRule{TRule}"/> (a game rule's layer, with a generated layer class per rule),
/// <see cref="StackedPiece{TSelf, TContract}"/> (a named piece with steps: <c>Lower</c>, <c>Top</c>, <c>TopmostOf</c>,
/// <c>NextBelowOf</c>) and <see cref="CommandHandler{T}"/> (a command's handler).
/// </summary>
/// <typeparam name="TContract">the slot's contract interface</typeparam>
[ModApi(Since = "0.3")]
public abstract class Layer<TContract> where TContract : class
{
    /// <summary>
    /// A layer at the bottom of its stack (a piece that replaces, or comes first); <see cref="Below"/> is null.
    /// </summary>
    protected Layer() => Below = null!;

    /// <summary>
    /// A layer over <paramref name="below"/>, the implementation registered under the slot before it.
    /// </summary>
    protected Layer(TContract below) => Below = below;

    /// <summary>
    /// The implementation below this layer: what the slot answered before it (null only for a piece at the bottom of its
    /// stack, which <see cref="StackedPiece{TSelf, TContract}.Below"/> says).
    /// </summary>
    protected TContract Below { get; }
}

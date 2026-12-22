namespace Sadk.Engine.Simulation.ReadModel;

/// <summary>
/// The way a view of the simulation reaches the main thread (docs/remake/mod-api.md §5.3; docs/remake/sim-boundary.md §4.4): every
/// marked view and query interface carries <see cref="StreamedAttribute"/>, <see cref="AskedAttribute"/> (both where the drawing
/// takes some of its values from the records and the interface asks for the rest) or <see cref="SimulationOnlyAttribute"/>, and
/// <c>Repository/ViewRouteTests</c> fails on one that carries none. A view a mod's code on the main thread reads is streamed or
/// asked; nothing is read there by any other way.
/// </summary>
[ModApi(Since = "0.4")]
public abstract class ViewRouteAttribute : Attribute
{
    private protected ViewRouteAttribute() { }
}

/// <summary>
/// The view's values the main thread keeps come with the tick records: change events (a <see cref="SimEvent"/> type), the
/// motion samples (<see cref="MotionSample"/>) or the grid patches (<see cref="GridPatch"/>), each named in
/// <see cref="By"/>. The drawing keeps its own copy from them and reads nothing of the world (pattern 3, sim-boundary.md §4.4); a
/// mod's own values stream through the read model's generator (<c>[Stream]</c>).
/// </summary>
[ModApi(Since = "0.4")]
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class StreamedAttribute(params Type[] by) : ViewRouteAttribute
{
    /// <summary>
    /// What carries the view's values: event types, <see cref="MotionSample"/>, <see cref="GridPatch"/>.
    /// </summary>
    public IReadOnlyList<Type> By { get; } = by;
}

/// <summary>
/// The interface reads the view in a question (<see cref="IWorldQuery{TResult}"/>, a function marked
/// <see cref="ReadsWorldAttribute"/>): the thread that holds the world answers it between two ticks and hands over plain data
/// (sim-boundary.md §4.4, "The interface's reads"). A one-shot question for a click or a panel that opens, a standing one for
/// what is shown every frame.
/// </summary>
[ModApi(Since = "0.4")]
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class AskedAttribute : ViewRouteAttribute;

/// <summary>
/// Only the simulation's own code reads the view (systems, rules, pieces, commands, in-tick handlers): no question of the
/// interface reads it and no record carries it. A view the interface or a mod's main-thread code reads is never simulation-only;
/// <c>Repository/ClientBoundaryTests</c> fails on an interface read of one.
/// </summary>
[ModApi(Since = "0.4")]
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class SimulationOnlyAttribute : ViewRouteAttribute;

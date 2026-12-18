namespace Sadk.Engine.Simulation.ReadModel;

/// <summary>
/// Marks code of the presentation that reads the live world (docs/remake/sim-boundary.md §4.4, "The interface's reads"): it
/// runs on the thread that holds the world, between two ticks, as part of a query's answer
/// (<see cref="IWorldQuery{TResult}.Answer"/>), never on the main thread while a match's simulation runs on its own thread.
/// A type so marked is such code in all its members; a method, constructor or property alone where the rest of its type is the
/// interface's. On a property, field or parameter of a function type it says that the function given there is called on
/// that thread (an action's availability, a box's keep test). What such code returns is plain data of its own: no view and
/// nothing that refers into the world.
/// <para>
/// The mark states the rule and lets the repository's test keep it (<c>ClientBoundaryTests.TheInterfaceReadsNoLiveWorld</c>): in
/// the base game's presentation, a view of the world is named only in a query, in marked code and in a function handed over
/// as a question, and marked code is called only from such places. It changes nothing at run time: there the facade
/// (<see cref="ShownWorld"/>) and the world's thread guard refuse a live read.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface | AttributeTargets.Method
                | AttributeTargets.Constructor | AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter,
                Inherited = false)]
public sealed class ReadsWorldAttribute : Attribute
{
}

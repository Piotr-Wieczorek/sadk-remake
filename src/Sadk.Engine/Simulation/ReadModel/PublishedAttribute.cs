namespace Sadk.Engine.Simulation.ReadModel;

/// <summary>
/// Opts a view interface into the read model (docs/remake/sim-boundary.md §4.4): the read model's source generator
/// (<c>Sadk.ReadModel.Generator</c>, shipped in the SDK's <c>analyzers/</c>) writes, in the assembly that declares the interface,
/// a snapshot class that implements it (<c>FooViewSnapshot</c> for <c>IFooView</c>, a <see cref="FrameSnapshot"/>) with its copy
/// code, and a publisher (<c>FooViewPublisher</c>, a <see cref="ViewPublisher{TView, TSnapshot}"/> marked
/// <see cref="ViewPublisherAttribute"/>) that the simulation catalog finds as it finds systems.
/// <para>
/// With <see cref="Kinds"/> the interface is an entity view, published for every entity of those kinds that offers it; without,
/// a system view, published from <see cref="IWorldView.View{TView}"/>. Every property of the interface and of its base
/// interfaces is copied: values and <see cref="SharedWithFramesAttribute"/> types as they are, collections into a
/// <see cref="ViewList{T}"/> of the snapshot's, published interfaces into a snapshot of their own. A method whose every
/// parameter is an <c>int</c> marked <see cref="PublishedOverAttribute"/> is copied as a table. Any other member with
/// parameters, a setter, an event or a type the generator cannot copy is a compile error (<c>SADKRM001</c> to
/// <c>SADKRM005</c>), unless the snapshot's own <c>partial</c> class implements it; such a part copies what it needs in
/// <c>partial void CopyMore(TView live)</c>. A question that is no state belongs in a query (<see cref="IWorldQuery{TResult}"/>).
/// </para>
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class PublishedAttribute : Attribute
{
    /// <summary>
    /// A system view, or with <paramref name="kinds"/> an entity view of those entity kinds (<see cref="EntityKind.Name"/>).
    /// </summary>
    public PublishedAttribute(params string[] kinds) => Kinds = kinds;

    /// <summary>
    /// The entity kinds whose entities are published with this view; empty for a system view.
    /// </summary>
    public IReadOnlyList<string> Kinds { get; }

    /// <summary>
    /// Whether the generator writes a publisher; false for a view only another snapshot or the frame copies (a nested view,
    /// <see cref="ISessionView"/>).
    /// </summary>
    public bool Publisher { get; init; } = true;
}

/// <summary>
/// On an <c>int</c> parameter of a published view's method: the parameter runs over <c>0 .. property − 1</c>, where the
/// property is an <c>int</c> property of the same interface (<c>[PublishedOver(nameof(Slots))] int slot</c>). The snapshot
/// keeps the method's answer for every value (every combination for several parameters) and answers only inside that range.
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
public sealed class PublishedOverAttribute(string count) : Attribute
{
    /// <summary>
    /// The name of the <c>int</c> property that bounds the parameter.
    /// </summary>
    public string Count { get; } = count;
}

/// <summary>
/// The instances of the type never change once made, or not for the match (registry entries, frozen definitions): a published
/// frame holds the simulation's reference instead of a copy. On a base class or interface it holds for every type derived from it.
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface | AttributeTargets.Struct, Inherited = true)]
public sealed class SharedWithFramesAttribute : Attribute;

/// <summary>
/// Marks a <see cref="ViewPublisher"/> for the simulation catalog (<see cref="SimulationCatalog.Publishers"/>): found in every
/// simulation assembly as systems are, and dropped with the mod set. The generator marks the publishers it writes; a
/// hand-written one carries it too.
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ViewPublisherAttribute : Attribute;

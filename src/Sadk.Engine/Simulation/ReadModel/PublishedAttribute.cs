namespace Sadk.Engine.Simulation.ReadModel;

/// <summary>
/// The deprecation of the view publication (0.4.0, docs/remake/mod-api.md §5.8 q4): frames carry the standing answers and the
/// session values, the drawing takes the change streams and the interface asks questions, so nothing publishes a view.
/// </summary>
[ModApi(Since = "0.4")]
public static class PublicationDeprecation
{
    /// <summary>
    /// The compiler diagnostic (<c>docs/development.md</c> "Versions").
    /// </summary>
    public const string DiagnosticId = "SADK0008";

    /// <summary>
    /// The message of the deprecated attributes.
    /// </summary>
    public const string Message = "views are no longer published: stream what the drawing needs ([Stream]) and ask the rest (IWorldQuery); the attribute does nothing and goes in a future version";
}

/// <summary>
/// Once opted a view interface into the frames' snapshots (the view publication, retired in 0.4.0): it does nothing. What the
/// main thread reads of a view comes with the tick records (<see cref="StreamAttribute"/>, events) or is asked
/// (<see cref="IWorldQuery{TResult}"/>, docs/remake/sim-boundary.md §4.4).
/// </summary>
[ModApi]
[Obsolete(PublicationDeprecation.Message, DiagnosticId = PublicationDeprecation.DiagnosticId)]
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class PublishedAttribute : Attribute
{
    /// <summary>
    /// A system view, or with <paramref name="kinds"/> an entity view of those entity kinds: no effect.
    /// </summary>
    public PublishedAttribute(params string[] kinds) => Kinds = kinds;

    /// <summary>
    /// The entity kinds it named.
    /// </summary>
    public IReadOnlyList<string> Kinds { get; }

    /// <summary>
    /// Whether a publisher was written: no effect.
    /// </summary>
    public bool Publisher { get; init; } = true;
}

/// <summary>
/// Once bounded a published view's table parameter (the view publication, retired in 0.4.0): it does nothing.
/// </summary>
[ModApi]
[Obsolete(PublicationDeprecation.Message, DiagnosticId = PublicationDeprecation.DiagnosticId)]
[AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
public sealed class PublishedOverAttribute(string count) : Attribute
{
    /// <summary>
    /// The name of the <c>int</c> property it named.
    /// </summary>
    public string Count { get; } = count;
}

/// <summary>
/// The instances of the type never change once made, or not for the match (registry entries, frozen definitions): a change
/// stream's values may hold the simulation's reference instead of a copy (<see cref="StreamAttribute"/>). On a base class or
/// interface it holds for every type derived from it.
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface | AttributeTargets.Struct, Inherited = true)]
public sealed class SharedWithFramesAttribute : Attribute;

namespace Sadk.Engine.Simulation.ReadModel;

#pragma warning disable SADK0008 // the retired publication's own types

/// <summary>
/// Once a snapshot of a published view in a frame (the view publication, retired in 0.4.0; docs/remake/mod-api.md §5.3): no
/// frame holds one now. Kept for this version so a mod's code compiles, with the deprecation's warning.
/// </summary>
[ModApi]
[Obsolete(PublicationDeprecation.Message, DiagnosticId = PublicationDeprecation.DiagnosticId)]
public abstract class FrameSnapshot
{
    /// <summary>
    /// Once checked that the snapshot's frame was still the main thread's: does nothing.
    /// </summary>
    protected void CheckFrame() { }
}

/// <summary>
/// Once a view's publisher into the frames (the view publication, retired in 0.4.0): the simulation catalog no longer collects
/// one and no frame is filled by one. Kept for this version so a mod's code compiles, with the deprecation's warning.
/// </summary>
[ModApi]
[Obsolete(PublicationDeprecation.Message, DiagnosticId = PublicationDeprecation.DiagnosticId)]
public abstract class ViewPublisher
{
    private protected ViewPublisher(Type view, Type snapshot, IReadOnlyList<string> kinds)
    {
        View = view;
        Snapshot = snapshot;
        Kinds = kinds.Select(k => new EntityKind(k)).ToArray();
    }

    /// <summary>
    /// The view interface it named.
    /// </summary>
    public Type View { get; }

    /// <summary>
    /// The snapshot class it named.
    /// </summary>
    public Type Snapshot { get; }

    /// <summary>
    /// The entity kinds it named; empty for a system view.
    /// </summary>
    public IReadOnlyList<EntityKind> Kinds { get; }

    /// <summary>
    /// A new snapshot of its class.
    /// </summary>
    public abstract FrameSnapshot Create();

    public override string ToString() => $"{GetType().Name} ({View.Name}{(Kinds.Count > 0 ? " of " + string.Join(", ", Kinds.Select(k => k.Name)) : "")})";
}

/// <summary>
/// <see cref="ViewPublisher"/> of one view and its snapshot class (retired in 0.4.0: never called).
/// </summary>
[ModApi]
[Obsolete(PublicationDeprecation.Message, DiagnosticId = PublicationDeprecation.DiagnosticId)]
public abstract class ViewPublisher<TView, TSnapshot> : ViewPublisher
    where TView : class
    where TSnapshot : FrameSnapshot, TView, new()
{
    /// <summary>
    /// A publisher of a system view, or with <paramref name="kinds"/> of an entity view.
    /// </summary>
    protected ViewPublisher(params string[] kinds) : base(typeof(TView), typeof(TSnapshot), kinds) { }

    /// <summary>
    /// Once copied the live view into a snapshot: never called now.
    /// </summary>
    public abstract void Copy(TView live, TSnapshot into);

    public sealed override FrameSnapshot Create() => new TSnapshot();
}

/// <summary>
/// Once marked a <see cref="ViewPublisher"/> for the simulation catalog (retired in 0.4.0): the catalog no longer looks for it.
/// </summary>
[ModApi]
[Obsolete(PublicationDeprecation.Message, DiagnosticId = PublicationDeprecation.DiagnosticId)]
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ViewPublisherAttribute : Attribute;

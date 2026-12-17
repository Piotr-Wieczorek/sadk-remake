namespace Sadk.Engine.Simulation.ReadModel;

/// <summary>
/// What copies one view into a published frame (docs/remake/sim-boundary.md §4.4): on the thread that holds the world, at a tick
/// boundary, without allocating once the frame's snapshots exist. An entity view's publisher (<see cref="Kinds"/> not empty) copies
/// every entity of its kinds that offers <see cref="View"/>; a system view's copies <see cref="IWorldView.View{TView}"/>. The
/// read model's generator writes one per <see cref="PublishedAttribute"/> interface; the catalog finds them by
/// <see cref="ViewPublisherAttribute"/> (<see cref="SimulationCatalog.Publishers"/>), one instance per world.
/// </summary>
[ModApi]
public abstract class ViewPublisher
{
    private protected ViewPublisher(Type view, Type snapshot, IReadOnlyList<string> kinds)
    {
        View = view;
        Snapshot = snapshot;
        Kinds = kinds.Select(k => new EntityKind(k)).ToArray();
    }

    /// <summary>
    /// The view interface it publishes.
    /// </summary>
    public Type View { get; }

    /// <summary>
    /// The snapshot class, which implements <see cref="View"/>.
    /// </summary>
    public Type Snapshot { get; }

    /// <summary>
    /// The entity kinds it publishes; empty for a system view.
    /// </summary>
    public IReadOnlyList<EntityKind> Kinds { get; }

    /// <summary>
    /// A new, empty snapshot.
    /// </summary>
    public abstract FrameSnapshot Create();

    /// <summary>
    /// The system view of the live world, null when no system offers it.
    /// </summary>
    internal abstract object? LiveView(IWorldView live);

    /// <summary>
    /// Copies the live view into the snapshot.
    /// </summary>
    internal abstract void CopyLive(object live, FrameSnapshot into);

    /// <summary>
    /// The entity's live view, null when the entity does not offer <see cref="View"/>.
    /// </summary>
    internal abstract object? LiveEntity(IWorldView live, EntityId id);

    public override string ToString() => $"{GetType().Name} ({View.Name}{(Kinds.Count > 0 ? " of " + string.Join(", ", Kinds.Select(k => k.Name)) : "")})";
}

/// <summary>
/// A publisher of <typeparamref name="TView"/> into <typeparamref name="TSnapshot"/>: <see cref="Copy"/> refills the snapshot's
/// values and lists in place.
/// </summary>
[ModApi]
public abstract class ViewPublisher<TView, TSnapshot> : ViewPublisher
    where TView : class
    where TSnapshot : FrameSnapshot, TView, new()
{
    /// <summary>
    /// A system view's publisher, or with <paramref name="kinds"/> an entity view's (<see cref="EntityKind.Name"/>).
    /// </summary>
    protected ViewPublisher(params string[] kinds) : base(typeof(TView), typeof(TSnapshot), kinds) { }

    /// <summary>
    /// Copies the live view into the snapshot, reusing the snapshot's lists; on the thread that holds the world, at a tick
    /// boundary. It may not change the world, draw a random number or take an id.
    /// </summary>
    public abstract void Copy(TView live, TSnapshot into);

    public sealed override FrameSnapshot Create() => new TSnapshot();

    internal sealed override object? LiveView(IWorldView live) => live.View<TView>();

    internal sealed override void CopyLive(object live, FrameSnapshot into) => Copy((TView)live, (TSnapshot)into);

    internal sealed override object? LiveEntity(IWorldView live, EntityId id) => live.TryGet<TView>(id, out var view) ? view : null;
}

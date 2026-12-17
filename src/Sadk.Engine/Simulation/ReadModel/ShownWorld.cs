namespace Sadk.Engine.Simulation.ReadModel;

/// <summary>
/// The world as the presentation reads it (docs/remake/sim-boundary.md §4.4): what <c>ISimHost.World</c>, the match context's
/// <c>World</c> and the feeds' target return. It forwards each read, per view, to the main thread's published frame
/// (<see cref="Frame"/>) when a frame is shown and the view's group has been switched over (<see cref="SwitchOver(Type)"/>,
/// <see cref="SwitchOver(EntityKind)"/>), else to the live world, which the main thread may read while it holds the world at the
/// handoff (§4.3). Where no simulation thread runs (headless runs, tests, <c>thread=false</c>, the map editor's still world) no
/// frame is shown and every read is live.
/// <para>
/// Routed: <see cref="View{TView}"/> and <see cref="TryGet{TView}"/> by the view type, <see cref="Query"/> by the entity kind,
/// <see cref="Tick"/> and <see cref="Session"/> with <see cref="ISessionView"/>; <see cref="Map"/> to the grid mirror once the
/// host mirrors the grids (<see cref="ShowGrids"/>: the copy the records' grid patches keep current), else live. Always live: the
/// match's fixed values (setup, rules, match settings, registry).
/// </para>
/// </summary>
[ModApi]
public sealed class ShownWorld : IWorldView
{
    readonly IWorldView live;
    readonly HashSet<Type> views = new();
    readonly HashSet<EntityKind> kinds = new();
    // the views and kinds switched over, for the thread that publishes (it reads no set)
    volatile int routes;
    WorldFrame? frame;
    GridMirror? grids;

    public ShownWorld(IWorldView live) => this.live = live;

    /// <summary>
    /// The published frame the reads may go to; null: every read is live. Set by the tick driver when the main thread takes a
    /// frame (<see cref="Show"/>).
    /// </summary>
    public IWorldFrame? Frame => frame;

    /// <summary>
    /// The tick driver shows a frame (the main thread's front frame), or none.
    /// </summary>
    public void Show(WorldFrame? shown) => frame = shown;

    /// <summary>
    /// The grid mirror <see cref="Map"/> reads, null: the live map. Set by the tick driver when it mirrors the grids.
    /// </summary>
    public GridMirror? Grids => grids;

    /// <summary>
    /// From now on <see cref="Map"/> reads <paramref name="mirror"/> (kept current by the records' grid patches), or the live map
    /// again (null).
    /// </summary>
    public void ShowGrids(GridMirror? mirror) => grids = mirror;

    /// <summary>
    /// From now on reads of <paramref name="view"/> go to the frame whenever one is shown and publishes it.
    /// </summary>
    public void SwitchOver(Type view)
    {
        if (views.Add(view)) routes++;
    }

    /// <summary>
    /// From now on <see cref="Query"/> of <paramref name="kind"/> goes to the frame whenever one is shown and publishes the kind.
    /// </summary>
    public void SwitchOver(EntityKind kind)
    {
        if (kinds.Add(kind)) routes++;
    }

    /// <summary>
    /// Reads of <paramref name="view"/> are live again.
    /// </summary>
    public void SwitchBack(Type view)
    {
        if (views.Remove(view)) routes--;
    }

    /// <summary>
    /// Whether any view or entity kind is switched over: until one is, nothing reads a frame, so the game publishes none (a
    /// publication walks every published view of the live world).
    /// </summary>
    public bool RoutesAny => routes > 0;

    /// <summary>
    /// Whether a read of <paramref name="view"/> goes to the frame now.
    /// </summary>
    public bool Routes(Type view) => frame is { } f && views.Contains(view) && f.Publishes(view);

    bool RoutesKind(EntityKind kind) => frame is { } f && kinds.Contains(kind) && f.PublishesKind(kind);

    public int Tick => Routes(typeof(ISessionView)) ? frame!.Tick : live.Tick;

    public ISessionView Session => Routes(typeof(ISessionView)) ? frame!.Session : live.Session;

    public RuleSet Rules => live.Rules;

    public MatchSettings MatchSettings => live.MatchSettings;

    public IMapView? Map => grids ?? live.Map;

    public MatchSetup Setup => live.Setup;

    public Registry.Registry? Registry => live.Registry;

    public T? Config<T>(string key) where T : Registry.Def => live.Config<T>(key);

    public TView? View<TView>() where TView : class => Routes(typeof(TView)) ? frame!.View<TView>() : live.View<TView>();

    public bool TryGet<TView>(EntityId id, out TView view) where TView : class =>
        Routes(typeof(TView)) ? frame!.TryGet(id, out view) : live.TryGet(id, out view);

    public void Query(EntityKind kind, GridRect cells, List<EntityId> into)
    {
        if (RoutesKind(kind)) frame!.Query(kind, cells, into);
        else live.Query(kind, cells, into);
    }

    /// <summary>
    /// A standing query's answer: the shown frame's (of its tick), or, without a frame or before the query's first publication,
    /// answered against the live world now (the caller holds it at the handoff).
    /// </summary>
    public TResult Answer<TResult>(StandingQuery<TResult> query) =>
        frame is { } f && f.TryAnswer(query, out var answer) ? answer : query.Query.Answer(live);
}

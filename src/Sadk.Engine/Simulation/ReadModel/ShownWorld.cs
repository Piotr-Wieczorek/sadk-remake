namespace Sadk.Engine.Simulation.ReadModel;

/// <summary>
/// The world as the presentation reads it (docs/remake/sim-boundary.md §4.4): what <c>ISimHost.World</c>, the match context's
/// <c>World</c> and the feeds' target return.
/// <para>
/// While a match's simulation runs on its own thread the main thread reads nothing of the live world
/// (<see cref="Sealed"/>): this facade then answers the match's fixed values (setup, rules, match settings, registry), the
/// grids from the grid mirror (<see cref="Map"/>, <see cref="ShowGrids"/>: the copy the records' grid patches keep), the
/// shown tick and session values (<see cref="Tick"/>, <see cref="Session"/>), the views and entity kinds that are published
/// and switched over (<see cref="SwitchOver(Type)"/>, <see cref="SwitchOver(EntityKind)"/>) from the shown frame
/// (<see cref="Frame"/>), and the standing queries' answers (<see cref="TryAnswer{TResult}"/>). Every other read
/// (<see cref="View{TView}"/>, <see cref="TryGet{TView}"/>, <see cref="Query"/>) throws and names what to do: ask a query
/// (<c>ISimHost.Ask</c>, <c>ISimHost.Watch</c>), which the simulation's thread answers between two ticks.
/// </para>
/// <para>
/// Where no simulation thread runs (headless runs, tests, <c>thread=false</c>, the map editor's still world, a match's set-up
/// and teardown) the facade is not sealed and every read that no frame answers is live.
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
    Type[] routedViews = Array.Empty<Type>();
    EntityKind[] routedKinds = Array.Empty<EntityKind>();
    readonly ShownSession session = new();
    int shownTick;
    volatile bool isSealed;

    public ShownWorld(IWorldView live) => this.live = live;

    /// <summary>
    /// Whether the live world is closed to this facade's readers: a simulation thread runs the world, so the main thread
    /// reads only what is published to it. Set by the tick driver when its thread starts and cleared when it has stopped.
    /// </summary>
    public bool Sealed => isSealed;

    /// <summary>
    /// The tick driver closes the live world to the facade's readers (its simulation thread starts) or opens it again (the
    /// thread has stopped); <paramref name="tick"/> and <paramref name="session"/> are what <see cref="Tick"/> and
    /// <see cref="Session"/> answer while it is closed, until the driver shows newer ones (<see cref="ShowTick(int, ISessionView)"/>).
    /// </summary>
    public void Seal(bool closed, int tick, ISessionView session)
    {
        ShowTick(tick, session);
        isSealed = closed;
    }

    /// <summary>
    /// The tick and the session values the main thread shows now (the newest tick record it took), which a sealed facade
    /// answers. Set by the tick driver on the main thread.
    /// </summary>
    public void ShowTick(int tick, ISessionView values)
    {
        shownTick = tick;
        session.GameSpeed = values.GameSpeed;
        session.NetTickLength = values.NetTickLength;
    }

    /// <summary>
    /// <see cref="ShowTick(int, ISessionView)"/> with the session values given one by one.
    /// </summary>
    public void ShowTick(int tick, int gameSpeed, int netTickLength)
    {
        shownTick = tick;
        session.GameSpeed = gameSpeed;
        session.NetTickLength = netTickLength;
    }

    sealed class ShownSession : ISessionView
    {
        public int GameSpeed { get; set; } = 1;
        public int NetTickLength { get; set; } = 1;
        public int TicksPerNetTick => NetTickLength * GameSpeed;
    }

    InvalidOperationException LiveRead(string what) => new(
        $"the main thread read the live world ({what}) while the match's simulation runs on its own thread. Ask a query instead: " +
        "ISimHost.Ask or MatchContext.Ask for a read made once, ISimHost.Watch for one shown every frame; the grids are in Map, " +
        "the match's fixed values in Setup, Rules, MatchSettings and Registry, what happened in the match's events " +
        "(docs/remake/sim-boundary.md §4.4, src/Sdk/api/breaking.md 0.4.0)");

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
        if (!views.Add(view)) return;
        routedViews = views.ToArray();
        routes++;
    }

    /// <summary>
    /// From now on <see cref="Query"/> of <paramref name="kind"/> goes to the frame whenever one is shown and publishes the kind.
    /// </summary>
    public void SwitchOver(EntityKind kind)
    {
        if (!kinds.Add(kind)) return;
        routedKinds = kinds.ToArray();
        routes++;
    }

    /// <summary>
    /// Reads of <paramref name="view"/> are live again.
    /// </summary>
    public void SwitchBack(Type view)
    {
        if (!views.Remove(view)) return;
        routedViews = views.ToArray();
        routes--;
    }

    /// <summary>
    /// The views switched over, as the thread that publishes reads them (a list replaced whole on every change): a publication
    /// fills only these and the kinds of <see cref="RoutedKinds"/>, so what nothing reads costs nothing.
    /// </summary>
    public IReadOnlyList<Type> RoutedViews => Volatile.Read(ref routedViews);

    /// <summary>
    /// The entity kinds switched over (<see cref="RoutedViews"/>).
    /// </summary>
    public IReadOnlyList<EntityKind> RoutedKinds => Volatile.Read(ref routedKinds);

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

    public int Tick => isSealed ? shownTick : live.Tick;

    public ISessionView Session => isSealed ? session : live.Session;

    public RuleSet Rules => live.Rules;

    /// <summary>
    /// The live world's declared event interest (<see cref="World.Interest"/>), which any thread may use while the simulation
    /// runs: the main thread's handlers declare the types they want made (docs/remake/mod-api.md M5); null for a view that is
    /// no world.
    /// </summary>
    [ModApi(Since = "0.4")]
    public EventInterest? Interest => (live as World)?.Interest;

    public MatchSettings MatchSettings => live.MatchSettings;

    public IMapView? Map => grids ?? (isSealed ? throw LiveRead("Map, before the grids are mirrored") : live.Map);

    public MatchSetup Setup => live.Setup;

    public Registry.Registry? Registry => live.Registry;

    public T? Config<T>(string key) where T : Registry.Def => live.Config<T>(key);

    public TView? View<TView>() where TView : class =>
        Routes(typeof(TView)) ? frame!.View<TView>() : isSealed ? throw LiveRead($"View<{typeof(TView).Name}>") : live.View<TView>();

    public bool TryGet<TView>(EntityId id, out TView view) where TView : class =>
        Routes(typeof(TView)) ? frame!.TryGet(id, out view) : isSealed ? throw LiveRead($"TryGet<{typeof(TView).Name}>") : live.TryGet(id, out view);

    public void Query(EntityKind kind, GridRect cells, List<EntityId> into)
    {
        if (RoutesKind(kind)) frame!.Query(kind, cells, into);
        else if (isSealed) throw LiveRead($"Query of {kind}");
        else live.Query(kind, cells, into);
    }

    /// <summary>
    /// A standing query's answer for the frame shown now: the shown frame's (of its tick); where no simulation thread runs
    /// and no frame holds it, the answer against the live world at once. False while the simulation's thread has not answered
    /// the query yet (it was watched after the shown frame was made: its first answer comes with the next frame).
    /// </summary>
    public bool TryAnswer<TResult>(StandingQuery<TResult> query, out TResult answer)
    {
        if (frame is { } f && f.TryAnswer(query, out answer)) return true;
        if (isSealed)
        {
            answer = default!;
            return false;
        }
        answer = query.AnswerAtOnce(live);
        return true;
    }

    /// <summary>
    /// <see cref="TryAnswer{TResult}"/>, with the default of <typeparamref name="TResult"/> for a query not answered yet.
    /// </summary>
    public TResult Answer<TResult>(StandingQuery<TResult> query) => TryAnswer(query, out var answer) ? answer : default!;
}

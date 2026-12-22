namespace Sadk.Engine.Simulation.ReadModel;

/// <summary>
/// The world as the presentation reads it (docs/remake/sim-boundary.md §4.4): what <c>IMatchHost.World</c>, the match context's
/// <c>World</c> and the feeds' target return. Its wiring (sealing it, the tick, frame and grids it shows) is its maker's
/// alone, the tick driver's, through the <see cref="ShownWorldControl"/> made with it: a reader cannot unseal it.
/// <para>
/// While a match's simulation runs on its own thread the main thread reads nothing of the live world
/// (<see cref="Sealed"/>): this facade then answers the match's fixed values (setup, rules, match settings, registry), the
/// grids from the grid mirror (<see cref="Map"/>, <see cref="Grids"/>: the copy the records' grid patches keep), the
/// shown tick and session values (<see cref="Tick"/>, <see cref="Session"/>), and the standing queries' answers of the shown
/// frame (<see cref="Frame"/>, <see cref="TryAnswer{TResult}"/>). Every other read (<see cref="View{TView}"/>,
/// <see cref="TryGet{TView}"/>, <see cref="Query"/>) throws and names what to do: ask a query (<c>MatchContext.Ask</c>,
/// <c>MatchContext.Watch</c>), which the simulation's thread answers between two ticks.
/// </para>
/// <para>
/// Where no simulation thread runs (headless runs, tests, <c>thread=false</c>, the map editor's still world, a match's set-up
/// and teardown) the facade is not sealed and every read is live.
/// </para>
/// </summary>
[ModApi]
public sealed class ShownWorld : IWorldView
{
    readonly IWorldView live;
    WorldFrame? frame;
    GridMirror? grids;
    readonly ShownSession session = new();
    int shownTick;
    volatile bool isSealed;

    internal ShownWorld(IWorldView live) => this.live = live;

    /// <summary>
    /// Whether the live world is closed to this facade's readers: a simulation thread runs the world, so the main thread
    /// reads only what is published to it. Set by the tick driver when its thread starts and cleared when it has stopped.
    /// </summary>
    public bool Sealed => isSealed;

    // ShownWorldControl.Seal
    internal void Seal(bool closed, int tick, ISessionView session)
    {
        ShowTick(tick, session);
        isSealed = closed;
    }

    // ShownWorldControl.ShowTick
    internal void ShowTick(int tick, ISessionView values)
    {
        shownTick = tick;
        session.GameSpeed = values.GameSpeed;
        session.NetTickLength = values.NetTickLength;
    }

    internal void ShowTick(int tick, int gameSpeed, int netTickLength)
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
        "MatchContext.Ask for a read made once, MatchContext.Watch for one shown every frame; the grids are in Map, " +
        "the match's fixed values in Setup, Rules, MatchSettings and Registry, what happened in the match's events " +
        "(docs/remake/sim-boundary.md §4.4, src/Sdk/api/breaking.md 0.4.0)");

    /// <summary>
    /// The published frame whose standing answers the facade gives (<see cref="TryAnswer{TResult}"/>); null before the first.
    /// Set by the tick driver when the main thread takes a frame (<see cref="ShownWorldControl.Show"/>).
    /// </summary>
    public IWorldFrame? Frame => frame;

    internal void Show(WorldFrame? shown) => frame = shown;

    /// <summary>
    /// The grid mirror <see cref="Map"/> reads, null: the live map. Set by the tick driver when it mirrors the grids.
    /// </summary>
    public GridMirror? Grids => grids;

    internal void ShowGrids(GridMirror? mirror) => grids = mirror;

    /// <summary>
    /// Empty: no view is routed to a frame (the view publication, retired in 0.4.0).
    /// </summary>
    [Obsolete(PublicationDeprecation.Message, DiagnosticId = PublicationDeprecation.DiagnosticId)]
    public IReadOnlyList<Type> RoutedViews => Array.Empty<Type>();

    /// <summary>
    /// Empty: no entity kind is routed to a frame (the view publication, retired in 0.4.0).
    /// </summary>
    [Obsolete(PublicationDeprecation.Message, DiagnosticId = PublicationDeprecation.DiagnosticId)]
    public IReadOnlyList<EntityKind> RoutedKinds => Array.Empty<EntityKind>();

    /// <summary>
    /// False: no view is routed to a frame (the view publication, retired in 0.4.0).
    /// </summary>
    [Obsolete(PublicationDeprecation.Message, DiagnosticId = PublicationDeprecation.DiagnosticId)]
    public bool RoutesAny => false;

    /// <summary>
    /// False: no view is routed to a frame (the view publication, retired in 0.4.0).
    /// </summary>
    [Obsolete(PublicationDeprecation.Message, DiagnosticId = PublicationDeprecation.DiagnosticId)]
    public bool Routes(Type view) => false;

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
        isSealed ? throw LiveRead($"View<{typeof(TView).Name}>") : live.View<TView>();

    public bool TryGet<TView>(EntityId id, out TView view) where TView : class =>
        isSealed ? throw LiveRead($"TryGet<{typeof(TView).Name}>") : live.TryGet(id, out view);

    public void Query(EntityKind kind, GridRect cells, List<EntityId> into)
    {
        if (isSealed) throw LiveRead($"Query of {kind}");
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

/// <summary>
/// The wiring of a <see cref="ShownWorld"/> (docs/remake/mod-api.md §5.2): made with the facade by the tick driver, which alone
/// holds it, so the readers given the facade cannot unseal it or change what it shows. Not on the supported surface.
/// </summary>
public sealed class ShownWorldControl
{
    /// <summary>
    /// The facade over <paramref name="live"/> and its wiring.
    /// </summary>
    public ShownWorldControl(IWorldView live) => Shown = new ShownWorld(live);

    /// <summary>
    /// The facade this object wires.
    /// </summary>
    public ShownWorld Shown { get; }

    /// <summary>
    /// The tick driver closes the live world to the facade's readers (its simulation thread starts) or opens it again (the
    /// thread has stopped); <paramref name="tick"/> and <paramref name="session"/> are what <see cref="ShownWorld.Tick"/> and
    /// <see cref="ShownWorld.Session"/> answer while it is closed, until the driver shows newer ones
    /// (<see cref="ShowTick(int, ISessionView)"/>).
    /// </summary>
    public void Seal(bool closed, int tick, ISessionView session) => Shown.Seal(closed, tick, session);

    /// <summary>
    /// The tick and the session values the main thread shows now (the newest tick record it took), which a sealed facade
    /// answers. Set by the tick driver on the main thread.
    /// </summary>
    public void ShowTick(int tick, ISessionView values) => Shown.ShowTick(tick, values);

    /// <summary>
    /// <see cref="ShowTick(int, ISessionView)"/> with the session values given one by one.
    /// </summary>
    public void ShowTick(int tick, int gameSpeed, int netTickLength) => Shown.ShowTick(tick, gameSpeed, netTickLength);

    /// <summary>
    /// The tick driver shows a frame (the main thread's front frame), or none.
    /// </summary>
    public void Show(WorldFrame? shown) => Shown.Show(shown);

    /// <summary>
    /// From now on <see cref="ShownWorld.Map"/> reads <paramref name="mirror"/> (kept current by the records' grid patches), or
    /// the live map again (null).
    /// </summary>
    public void ShowGrids(GridMirror? mirror) => Shown.ShowGrids(mirror);
}

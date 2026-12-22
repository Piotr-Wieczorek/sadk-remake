namespace Sadk.Engine.Simulation.ReadModel;

/// <summary>
/// What the main thread reads of a published frame beyond <see cref="IWorldView"/> (docs/remake/sim-boundary.md §4.4): its
/// generation and the standing queries' answers at its tick.
/// </summary>
[ModApi]
public interface IWorldFrame : IWorldView
{
    /// <summary>
    /// False: a frame publishes no view (the view publication, retired in 0.4.0).
    /// </summary>
    [Obsolete(PublicationDeprecation.Message, DiagnosticId = PublicationDeprecation.DiagnosticId)]
    bool Publishes(Type view) => false;

    /// <summary>
    /// The publication this frame holds, counted from 1 for each of the three frames; 0 before its first fill.
    /// </summary>
    long Generation { get; }

    /// <summary>
    /// The answer of a standing query at this frame's tick; false when the query was registered after the frame was filled.
    /// </summary>
    bool TryAnswer<TResult>(StandingQuery<TResult> query, out TResult answer);
}

/// <summary>
/// One of the three frames of a publication (<see cref="FramePublication"/>; docs/remake/sim-boundary.md §4.4): the answers of
/// the standing queries and the session values at one tick, filled in place at a tick boundary by the thread that holds the
/// world, then read by the main thread while it is the front frame. It holds no view of the world: the drawing takes the tick
/// records (the events, the change streams, the motion samples, the grid patches) and the interface asks questions
/// (<see cref="IWorldQuery{TResult}"/>), so <see cref="View{TView}"/> answers null, <see cref="TryGet{TView}"/> false and
/// <see cref="Query"/> nothing. The match's fixed values (setup, rules, match settings, registry) are the live world's;
/// <see cref="Map"/> is null (the grids travel as <see cref="GridPatch"/>es).
/// </summary>
[ModApi]
public sealed class WorldFrame : IWorldFrame
{
    readonly FrameSession session = new();
    IWorldView? fixedValues;
    volatile bool front;

    // the session values at the frame's tick, copied from the live world's
    sealed class FrameSession : ISessionView
    {
        public int GameSpeed { get; set; } = 1;
        public int NetTickLength { get; set; } = 1;
        public int TicksPerNetTick { get; set; } = 1;

        public void CopyFrom(ISessionView live)
        {
            GameSpeed = live.GameSpeed;
            NetTickLength = live.NetTickLength;
            TicksPerNetTick = live.TicksPerNetTick;
        }
    }

    internal WorldFrame(int index, bool fenced)
    {
        Index = index;
        Fenced = fenced;
    }

    /// <summary>
    /// The frame's place among the publication's three (0..2): the slot of its standing queries' answers.
    /// </summary>
    public int Index { get; }

    public long Generation { get; private set; }

    /// <summary>
    /// Whether the main thread holds this frame (the publication's front frame).
    /// </summary>
    public bool IsFront
    {
        get => front;
        internal set => front = value;
    }

    /// <summary>
    /// Whether the queries answered into it are fenced (no random draw, no id taken): debug builds and tests.
    /// </summary>
    public bool Fenced { get; }

    public int Tick { get; private set; } = -1;

    public ISessionView Session => session;

    public RuleSet Rules => Fixed.Rules;

    public MatchSettings MatchSettings => Fixed.MatchSettings;

    public MatchSetup Setup => Fixed.Setup;

    public Registry.Registry? Registry => Fixed.Registry;

    public T? Config<T>(string key) where T : Registry.Def => Content.BaseKinds.ConfigOf<T>(Registry, key);

    /// <summary>
    /// Null: the grids are not in a frame (they travel as <see cref="GridPatch"/>es in the tick records).
    /// </summary>
    public IMapView? Map => null;

    IWorldView Fixed => fixedValues ?? throw new InvalidOperationException("the frame has not been filled yet");

    /// <summary>
    /// Null: a frame holds no view (the records carry what the drawing needs, a question reads the rest).
    /// </summary>
    public TView? View<TView>() where TView : class => null;

    /// <summary>
    /// False: a frame holds no entity.
    /// </summary>
    public bool TryGet<TView>(EntityId id, out TView view) where TView : class
    {
        view = null!;
        return false;
    }

    /// <summary>
    /// Nothing: a frame holds no entity.
    /// </summary>
    public void Query(EntityKind kind, GridRect cells, List<EntityId> into) { }

    public bool TryAnswer<TResult>(StandingQuery<TResult> query, out TResult answer) => query.TryAnswerOf(this, out answer);

    /// <summary>
    /// False: a frame publishes no view (the view publication, retired in 0.4.0).
    /// </summary>
    [Obsolete(PublicationDeprecation.Message, DiagnosticId = PublicationDeprecation.DiagnosticId)]
    public bool Publishes(Type view) => false;

    /// <summary>
    /// False: a frame holds no entity (the view publication, retired in 0.4.0).
    /// </summary>
    [Obsolete(PublicationDeprecation.Message, DiagnosticId = PublicationDeprecation.DiagnosticId)]
    public bool PublishesKind(EntityKind kind) => false;

    /// <summary>
    /// Fills the frame from the live world: the tick and the session values (the standing queries' answers are the
    /// publication's, <see cref="FramePublication.Publish"/>). On the thread that holds the world, at a tick boundary, while the
    /// main thread does not hold this frame; allocates nothing.
    /// </summary>
    internal void Fill(IWorldView live)
    {
        Generation++;
        Tick = live.Tick;
        fixedValues ??= live;
        session.CopyFrom(live.Session);
    }

    public override string ToString() => $"frame {Index}, generation {Generation}, tick {Tick}";
}

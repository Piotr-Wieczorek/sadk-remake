namespace Sadk.Engine.Simulation.ReadModel;

/// <summary>
/// What the main thread reads of a published frame beyond <see cref="IWorldView"/> (docs/remake/sim-boundary.md §4.4).
/// </summary>
[ModApi]
public interface IWorldFrame : IWorldView
{
    /// <summary>
    /// The publication this frame holds, counted from 1 for each of the three frames; 0 before its first fill.
    /// </summary>
    long Generation { get; }

    /// <summary>
    /// Whether the frame publishes <paramref name="view"/> (a publisher of the catalog's copies it, or the frame's own session).
    /// </summary>
    bool Publishes(Type view);

    /// <summary>
    /// The answer of a standing query at this frame's tick; false when the query was registered after the frame was filled.
    /// </summary>
    bool TryAnswer<TResult>(StandingQuery<TResult> query, out TResult answer);
}

/// <summary>
/// One of the three frames of a publication (<see cref="FramePublication"/>; docs/remake/sim-boundary.md §4.4): the views the
/// catalog's publishers copy, filled in place at a tick boundary by the thread that holds the world, then read by the main thread
/// while it is the front frame. It answers <see cref="IWorldView"/> from its snapshots: <see cref="IWorldView.View{TView}"/> from
/// the system views, <see cref="IWorldView.TryGet{TView}"/> and <see cref="IWorldView.Query"/> from the entities of the published
/// kinds (ordered by id), the session from its own copy, and the match's fixed values (setup, rules, match settings, registry)
/// as the live world's. The map's grids are not in a frame: they travel as patches in the tick records (<see cref="GridPatch"/>);
/// <see cref="Map"/> is null.
/// </summary>
[ModApi]
public sealed class WorldFrame : IWorldFrame
{
    readonly PublisherSet publishers;
    readonly SessionViewSnapshot session = new();
    readonly Dictionary<Type, FrameSnapshot?> systemViews = new();
    // per entity publisher: its snapshots by entity id, and the snapshots its entities left (reused by the next fill)
    readonly Dictionary<EntityId, FrameSnapshot>[] entities;
    readonly Stack<FrameSnapshot>[] spare;
    // per published kind: its entities' ids in ascending order and their cells
    readonly Dictionary<EntityKind, KindTable> kinds = new();
    IWorldView? fixedValues;
    volatile bool front;

    internal sealed class KindTable
    {
        public readonly List<EntityId> Ids = new();
        public readonly List<MapPos> Cells = new();
    }

    internal WorldFrame(int index, PublisherSet publishers, bool fenced)
    {
        Index = index;
        this.publishers = publishers;
        Fenced = fenced;
        entities = new Dictionary<EntityId, FrameSnapshot>[publishers.Entities.Count];
        spare = new Stack<FrameSnapshot>[publishers.Entities.Count];
        for (int i = 0; i < entities.Length; i++)
        {
            entities[i] = new Dictionary<EntityId, FrameSnapshot>();
            spare[i] = new Stack<FrameSnapshot>();
        }
        foreach (var kind in publishers.Kinds) kinds[kind] = new KindTable();
        foreach (var p in publishers.Systems) systemViews[p.View] = null;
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
    /// Whether reads are fenced (<see cref="FrameSnapshot"/>): debug builds and tests.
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

    public bool Publishes(Type view)
    {
        if (view == typeof(ISessionView) || filledViews.Contains(view)) return true;
        // an entity view some filled publisher's snapshots offer (a base interface among them)
        foreach (int i in publishers.EntityIndexesOf(view))
            if (filledEntities[i]) return true;
        return false;
    }

    public TView? View<TView>() where TView : class =>
        systemViews.TryGetValue(typeof(TView), out var s) ? (TView?)(object?)s : null;

    public bool TryGet<TView>(EntityId id, out TView view) where TView : class
    {
        foreach (int i in publishers.EntityIndexesOf(typeof(TView)))
            if (entities[i].TryGetValue(id, out var s))
            {
                view = (TView)(object)s;
                return true;
            }
        view = null!;
        return false;
    }

    public void Query(EntityKind kind, GridRect cells, List<EntityId> into)
    {
        if (!kinds.TryGetValue(kind, out var table)) return;
        for (int i = 0; i < table.Ids.Count; i++)
            if (cells.Contains(table.Cells[i])) into.Add(table.Ids[i]);
    }

    /// <summary>
    /// Whether the frame publishes the entities of <paramref name="kind"/> (some entity publisher names it).
    /// </summary>
    public bool PublishesKind(EntityKind kind) => filledKinds.Contains(kind);

    public bool TryAnswer<TResult>(StandingQuery<TResult> query, out TResult answer) => query.TryAnswerOf(this, out answer);

    /// <summary>
    /// Refills the frame from the live world: on the thread that holds it, at a tick boundary, while the main thread does not
    /// hold this frame. Allocates only for entities and list elements beyond what the frame held before.
    /// </summary>
    // what this generation holds: the views and kinds the fill was asked for (all of the publishers', or those switched over)
    readonly HashSet<Type> filledViews = new();
    readonly HashSet<EntityKind> filledKinds = new();
    bool[] filledEntities = Array.Empty<bool>();

    /// <summary>
    /// Fills the frame from the live world: the tick, the session values and, of the publishers' views and entity kinds, those
    /// in <paramref name="views"/> and <paramref name="kindsWanted"/> (the ones switched over, <see cref="ShownWorld.RoutedViews"/>;
    /// null: all of them). What is not asked for is not walked, so a publication costs what its readers read, not the world.
    /// </summary>
    internal void Fill(IWorldView live, List<EntityId> scratch, IReadOnlyList<Type>? views = null, IReadOnlyList<EntityKind>? kindsWanted = null)
    {
        Generation++;
        Tick = live.Tick;
        fixedValues ??= live;
        session.CopyFrom(live.Session);
        session.Stamp(this);
        filledViews.Clear();
        filledKinds.Clear();
        if (filledEntities.Length != entities.Length) filledEntities = new bool[entities.Length];
        for (int i = 0; i < filledEntities.Length; i++) filledEntities[i] = WantedEntity(views, publishers.Entities[i]);
        // walked by index: a foreach over the lists' interfaces would make an enumerator per fill
        for (int i = 0; i < publishers.Systems.Count; i++)
        {
            var p = publishers.Systems[i];
            if (!Wanted(views, p.View)) continue;
            filledViews.Add(p.View);
            var view = p.LiveView(live);
            if (view is null)
            {
                systemViews[p.View] = null;
                continue;
            }
            var s = systemViews[p.View] ?? p.Create();
            p.CopyLive(view, s);
            s.Stamp(this);
            systemViews[p.View] = s;
        }
        // the kinds asked for, and those of the entity views asked for
        if (kindsWanted is null && views is null)
            foreach (var kind in kinds.Keys) filledKinds.Add(kind);
        else
        {
            if (kindsWanted is not null)
                for (int i = 0; i < kindsWanted.Count; i++)
                    if (kinds.ContainsKey(kindsWanted[i])) filledKinds.Add(kindsWanted[i]);
            for (int i = 0; i < publishers.Entities.Count; i++)
            {
                if (!filledEntities[i]) continue;
                var p = publishers.Entities[i];
                for (int k = 0; k < p.Kinds.Count; k++) filledKinds.Add(p.Kinds[k]);
            }
        }
        if (filledKinds.Count == 0) return;
        var all = AllCells(live);
        foreach (var kind in filledKinds)
        {
            var table = kinds[kind];
            table.Ids.Clear();
            table.Cells.Clear();
            scratch.Clear();
            live.Query(kind, all, scratch);
            foreach (var id in scratch)
            {
                if (!live.TryGet<IEntityView>(id, out var e)) continue;
                table.Ids.Add(id);
                table.Cells.Add(e.Cell);
            }
        }
        for (int i = 0; i < entities.Length; i++)
            if (filledEntities[i]) FillEntities(i, live);
    }

    // an entity publisher is wanted when a view asked for is one its snapshots offer (its own view or a base interface)
    static bool WantedEntity(IReadOnlyList<Type>? views, ViewPublisher publisher)
    {
        if (views is null) return true;
        for (int i = 0; i < views.Count; i++)
            if (views[i].IsAssignableFrom(publisher.Snapshot)) return true;
        return false;
    }

    static bool Wanted(IReadOnlyList<Type>? views, Type view)
    {
        if (views is null) return true;
        for (int i = 0; i < views.Count; i++)
            if (views[i] == view) return true;
        return false;
    }

    void FillEntities(int index, IWorldView live)
    {
        var p = publishers.Entities[index];
        var map = entities[index];
        for (int k = 0; k < p.Kinds.Count; k++)
        {
            var table = kinds[p.Kinds[k]];
            foreach (var id in table.Ids)
            {
                if (p.LiveEntity(live, id) is not { } view) continue;
                if (!map.TryGetValue(id, out var s))
                {
                    s = spare[index].Count > 0 ? spare[index].Pop() : p.Create();
                    map[id] = s;
                }
                p.CopyLive(view, s);
                s.Stamp(this);
            }
        }
        // the entities that left: their snapshots wait for the next new ones (removing while walking is allowed)
        foreach (var (id, s) in map)
            if (s.FilledFor != this || !IsCurrent(s))
            {
                map.Remove(id);
                spare[index].Push(s);
            }
    }

    bool IsCurrent(FrameSnapshot s) => s.StampedFor(Generation);

    // every cell a query may ask for: the map's (and the row and column around it), or every cell without a map
    static GridRect AllCells(IWorldView live) =>
        live.Map is { } m ? new GridRect(-1, -1, m.Width, m.Height) : new GridRect(int.MinValue, int.MinValue, int.MaxValue, int.MaxValue);

    public override string ToString() => $"frame {Index}, generation {Generation}, tick {Tick}";
}

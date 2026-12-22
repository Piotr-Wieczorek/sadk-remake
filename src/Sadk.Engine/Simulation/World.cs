using System.Collections.Concurrent;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Formats.Map;

namespace Sadk.Engine.Simulation;

/// <summary>
/// What the presentation may read of a world (docs/remake/sim-boundary.md §6.1): read-only views, valid between two
/// advances of the tick driver. Systems offer views by implementing view interfaces; the map is one of them, and the
/// systems that hold entities answer the entity lookups.
/// </summary>
[ModApi]
[ReadModel.Asked]
public interface IWorldView
{
    /// <summary>
    /// The last executed logic tick; -1 before tick 0.
    /// </summary>
    int Tick { get; }

    ISessionView Session { get; }

    /// <summary>
    /// The game rules the match runs by (<see cref="RuleSet"/>, docs/remake/mods.md §14): rules are pure functions of their
    /// queries, so the presentation may evaluate one where it shows what the simulation decides (the farm's sacrifice buff of
    /// <c>S2CG::Building::Update</c> S 006abcf0 asks <see cref="IProductAmountRule"/>).
    /// </summary>
    RuleSet Rules { get; }

    /// <summary>
    /// The match settings the match runs with (<see cref="Simulation.MatchSettings"/>), fixed for the match.
    /// </summary>
    MatchSettings MatchSettings { get; }

    /// <summary>
    /// The map's grids; null for a world without a map system.
    /// </summary>
    IMapView? Map { get; }

    /// <summary>
    /// The first system (in tick order) that offers the view, or null.
    /// </summary>
    TView? View<TView>() where TView : class;

    /// <summary>
    /// An entity's view: the entity with this id that a system holds (systems asked in tick order), if it offers
    /// <c>TView</c>.
    /// </summary>
    bool TryGet<TView>(EntityId id, out TView view) where TView : class;

    /// <summary>
    /// The ids of the entities of a kind whose cell lies in a rectangle, ordered by id.
    /// </summary>
    void Query(EntityKind kind, GridRect cells, List<EntityId> into);

    /// <summary>
    /// The match's setup (map type, network, slots): fixed for the world's life.
    /// </summary>
    MatchSetup Setup { get; }

    /// <summary>
    /// The registry the world was built from (the game's data, fixed for the match); null for a world without one.
    /// </summary>
    Registry.Registry? Registry { get; }

    /// <summary>
    /// A configuration record of the registry (kind <see cref="Content.BaseKinds.Config"/>) as <typeparamref name="T"/>; null
    /// without a registry, without the entry or when the entry is of another type. Read-only data: the caller chooses its
    /// fallback.
    /// </summary>
    T? Config<T>(string key) where T : Registry.Def;
}

/// <summary>
/// The simulation's state of one match (docs/remake/sim-boundary.md §2, §3; logic-core.md §2.1): the tick counter, the
/// systems of the tick in their fixed order, the simulation random generator, the unique id counter, the session values,
/// the map-update batch and the events of the running tick. It is a function of its setup, its inputs (the registry and
/// the map) and the commands it executed: it reads no frame time, wall time, local player, camera or language, and runs
/// the same with or without a presentation.
/// <para>
/// The constructor builds the world (<c>nGame::System::BuildWorld</c> S 00784d40): the set-up (<see cref="SimSystem.Start"/>,
/// with one map-update bracket closed first so the batch rests at 1), then, from a map, the map-update batch opened,
/// <see cref="WorldBuildBegin"/>, the map's logic record (unique id counter, running flag, timing, tick counter, read as
/// <c>NLogic::System::Load</c> S 00527d60 does), the build phases of <see cref="WorldBuildPhase"/> up to
/// <see cref="WorldBuildPhase.InitAfterMapLoad"/>, <see cref="WorldBuildEnd"/>, the batch closed, then
/// <see cref="WorldBuildPhase.Started"/> (a new game) and <see cref="WorldBuildPhase.Loaded"/>. A world without a map emits
/// only the begin and end events. What the build emitted stays with the world until the tick driver takes it.
/// </para>
/// <para>
/// The tick driver (<c>Sadk.Session.SimHost</c>) runs it: <see cref="BeginTick"/> (the counter), the commands due at the tick
/// (<see cref="Execute"/>), <see cref="UpdateSystems"/>, then it takes the tick's events (<see cref="TakeEvents"/>).
/// </para>
/// </summary>
[ModApi]
public sealed partial class World : IWorldView
{
    readonly SimSystem[] systems;
    // the declarations of systems, in the same order: the catalog's that this match makes (SystemType.Switch)
    readonly SystemType[] systemTypes;
    // per system whether its Update runs (false for a system another took the slot of, SimSystemAttribute.Replaces)
    readonly bool[] ticks;

    /// <summary>
    /// <c>systems[i]</c>'s period in ticks (<see cref="SimSystemAttribute.Every"/>).
    /// </summary>
    readonly int[] periods;
    // the match settings whose values enter the checksum through the rules', the pieces' and the switched systems' parts
    readonly IReadOnlySet<string> matchBound;

    /// <summary>
    /// The systems that hold entities, in tick order: the ones <see cref="TryGet{TView}"/> and <see cref="Query"/> ask.
    /// Entity ids come from one counter (<see cref="Ids"/>) for every system, so an id does not name its system.
    /// </summary>
    readonly IEntityProvider[] providers;

    /// <summary>
    /// <see cref="View{TView}"/>'s answer per view type, found on the first question: the systems are fixed once the world
    /// is made. Concurrent: the presentation and the simulation may ask from different threads.
    /// </summary>
    readonly ConcurrentDictionary<Type, object?> views = new();
    readonly Dictionary<string, SimSystem> byId = new(StringComparer.Ordinal);
    readonly List<SimEvent> events = new();
    readonly EventDispatcher eventHandlers = new();
    int deliveredEvents;   // events[..deliveredEvents] have gone to the handlers (On)

    readonly List<string> warnings = new();

    /// <summary>
    /// A world without a map (tests, the debug world).
    /// </summary>
    public World(SimulationCatalog catalog, MatchSetup setup) : this(catalog, setup, null) { }

    public World(SimulationCatalog catalog, MatchSetup setup, WorldInputs? inputs)
    {
        if (catalog.Diagnostics.HasErrors) throw new InvalidOperationException($"the simulation catalog has errors: {catalog.Diagnostics.Errors.First()}");
        var map = inputs?.Map;
        if (setup.Map is not null && map is null) throw new ArgumentException($"the setup names the map {setup.Map.Path}, but no map was given", nameof(inputs));
        if (setup.Map is null && map is not null) throw new ArgumentException("a map was given, but the setup names none (a replay could not find it)", nameof(inputs));
        if (map is not null && setup.Players.Count > 0) throw new ArgumentException("a world from a map takes its players from the setup's slots, not from Players", nameof(setup));
        if (map is not null && inputs?.Registry is null) throw new ArgumentException("a world from a map needs the registry", nameof(inputs));
        Catalog = catalog;
        // the map's C# script: a match started without it goes on without it
        bool runsScript = inputs?.Script?.Code is not null && (inputs.Save is null || setup.RunsMapScript);
        if (setup.RunsMapScript && !runsScript)
            warnings.Add("the match was started with the map's C# script, which does not run now (it was declined, or the map has none any more): the match goes on without it, and its state stays in the saves");
        else if (inputs?.Script?.Code is not null && !runsScript)
            warnings.Add("the match was started without the map's C# script: it goes on without it");
        mapScript = runsScript ? inputs!.Script!.Code!.Hash : null;
        Setup = setup.RunsMapScript == runsScript ? setup : setup with { RunsMapScript = runsScript };
        Registry = inputs?.Registry;
        Random = new SimRandom(setup.RandomSeed);
        Ids = new UniqueIds();
        Session = new SessionState(this, setup);
        // the match settings: a save's or a log's recorded values over the declared defaults (one of before match settings
        // records none and starts with the defaults), else the settings' values as the match is set up
        var recorded = inputs?.Save is { } save ? save.Identity?.MatchSettings ?? Array.Empty<(string, string)>() : inputs?.MatchSettings;
        MatchSettings = catalog.MatchSettings(defaults: recorded is not null);
        if (recorded is not null)
            foreach (var problem in MatchSettings.Apply(recorded)) warnings.Add(problem);
        // the slot settings' values: the set-up's (a save's and a log's are their set-up's), each slot holding only the values its
        // kind takes (MatchSlot.Applicable: a computer's setting on a slot that is no computer's, which an older room or save may
        // carry, is left out of the match's set-up, its identity and its saves, without a warning)
        if (Setup.Slots.Select(s => s.Applicable(MatchSettings.SlotDeclaration)).ToArray() is var applicable
            && !applicable.SequenceEqual(Setup.Slots))
            Setup = Setup with { Slots = applicable };
        foreach (var problem in MatchSettings.TakeSlots(Setup.Slots, Registry)) warnings.Add(problem);
        Rules = catalog.Rules.ForMatch(MatchSettings);
        Named = catalog.Named.ForMatch(MatchSettings);
        // the set's patches on simulation code now: those its mods made after the load too (mod-surface.md §3.2 P8)
        SimulationPatches = catalog.SimulationPatches();
        patchFingerprint = string.Join(";", SimulationPatches.Select(p => $"{p.Target}={p.Owner}:{Mods.ModPatch.KindName(p.Kind)}"));
        matchBound = Rules.MatchBound.Concat(Named.MatchBound).Concat(catalog.Systems.Select(s => s.Switch).OfType<string>())
            .ToHashSet(StringComparer.Ordinal);
        MapBatch = new MapUpdateBatch(this);
        Streams = new StreamSet(this);
        // the systems this match makes (a match setting's switch leaves one out), in the catalog's order; one whose slot a
        // system took ticks again when that system is left out
        systemTypes = catalog.Systems.Where(s => s.RunsWith(MatchSettings)).ToArray();
        var madeIds = systemTypes.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var made = new SimSystem[systemTypes.Length];
        int count = 0;
        try
        {
            for (; count < made.Length; count++)
            {
                made[count] = systemTypes[count].Create(MatchSettings);
                made[count].Attach(this, systemTypes[count].Id);
            }
            systems = made;
            ticks = systemTypes.Select(s => s.ReplacedBy is null || !madeIds.Contains(s.ReplacedBy)).ToArray();
            periods = systemTypes.Select(s => s.Every).ToArray();
            for (int i = 0; i < systems.Length; i++) byId[systemTypes[i].Id] = systems[i];
            providers = CapabilityArray<IEntityProvider>();
            Components = new ComponentStore(this);
            GridLayers = new GridLayerStore(this);
            inputMap = map;
            loading = inputs?.Save;
            Build(map, inputs?.Script);
            Components.AfterBuild(events, warnings);
        }
        catch
        {
            // a world that is not made is dropped: the systems made so far are told (Drop), and the build's failure is what
            // the caller sees
            Dropped = true;
            DropSystems(made, count, rethrow: false);
            throw;
        }
        deliveredEvents = events.Count;   // the build's events go to the presentation only (On)
        BuiltTick = Tick;
    }

    /// <summary>
    /// Whether the world was let go (<see cref="Drop"/>): no tick runs on it any more.
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool Dropped { get; private set; }

    /// <summary>
    /// The world's owner lets it go (docs/remake/mod-api.md M4): every system's <see cref="SimSystem.OnWorldDropped"/> is called
    /// once, in the reverse of the tick order (a system before the ones it was placed after), on the calling thread, between two
    /// ticks; from then on no tick runs on the world (<see cref="BeginTick"/> throws). A second call does nothing. The owner is
    /// the tick driver that runs the world (<c>SimHost.Dispose</c>, after its simulation thread has stopped), or whoever made a
    /// world no driver took; a world whose constructor fails drops the systems it made before the failure is thrown. Every
    /// system gets its call even when one throws; then the failure is thrown (several as an <c>AggregateException</c>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public void Drop()
    {
        CheckThread();
        if (Dropped) return;
        Dropped = true;
        DropSystems(systems, systems.Length, rethrow: true);
    }

    // OnWorldDropped of the first count systems, the last first; their failures thrown after every call when rethrow is set
    static void DropSystems(SimSystem[] made, int count, bool rethrow)
    {
        List<Exception>? failed = null;
        for (int i = count - 1; i >= 0; i--)
        {
            try { made[i].OnWorldDropped(); }
            catch (Exception e) { (failed ??= new()).Add(new InvalidOperationException($"{made[i].Id}: OnWorldDropped failed: {e.Message}", e)); }
        }
        if (!rethrow || failed is null) return;
        if (failed.Count == 1) throw failed[0];
        throw new AggregateException("systems failed when their world was dropped", failed);
    }

    public SimulationCatalog Catalog { get; }

    /// <summary>
    /// What the match was set up with; <see cref="MatchSetup.RunsMapScript"/> says whether the map's C# script runs in this world.
    /// </summary>
    public MatchSetup Setup { get; }

    // the hash of the map's C# script the match runs, null without one
    readonly string? mapScript;

    /// <summary>
    /// The game rules of the world's mod set (<see cref="SimulationCatalog.Rules"/>), resolved before the match with the world's
    /// <see cref="MatchSettings"/> (<see cref="RuleSet.ForMatch"/>: a match setting's switch puts a layer in the chain or leaves
    /// it out, a match setting's parameter is set): a system takes the rule it calls once
    /// (<c>World.Rules.Get&lt;IProductAmountRule&gt;()</c>) and keeps it.
    /// </summary>
    public RuleSet Rules { get; }

    /// <summary>
    /// The values of the mod set's match settings in this match (docs/remake/mods.md §6.2): simulation state, saved, logged and
    /// checksummed; fixed for the match.
    /// </summary>
    public MatchSettings MatchSettings { get; }

    /// <summary>
    /// The named implementations of the world's mod set (<see cref="SimulationCatalog.Named"/>), resolved before the match with
    /// the world's <see cref="MatchSettings"/> (<see cref="NamedImplementations.ForMatch"/>: a match setting's switch puts a
    /// class in its name's stack or leaves it out, a match setting's parameter is set). Simulation code asks this set, never the
    /// catalog's (<c>World.Named.TryGet&lt;IProductionCycle&gt;(…)</c>), and keeps what it got for the match.
    /// </summary>
    public NamedImplementations Named { get; }

    /// <summary>
    /// The Harmony patches on simulation code the world runs with (mod-surface.md §3.2 P8): the mod set's when the world was
    /// made (<see cref="SimulationCatalog.SimulationPatches"/>, which surveys them again, so a patch a mod made after the load is
    /// here too), in the order of target, owner and kind; empty for the base game. A world loaded from a save takes the running
    /// set's, as it takes its rules, and the load warns when the save's differ (<see cref="MatchIdentity.Compare"/>). They are in
    /// the identity (<see cref="MatchIdentity.Patches"/>) and the checksum.
    /// </summary>
    public IReadOnlyList<Mods.ModPatch> SimulationPatches { get; }

    // SimulationPatches as one line, target=owner:kind joined by ';' (the form of the rules' fingerprint): the checksum's part
    readonly string patchFingerprint;

    /// <summary>
    /// What the world runs with, as a save and a command log record it (<see cref="MatchIdentity.Of(SimulationCatalog, Registry.Registry?)"/>:
    /// its catalog and its registry, its systems, its rules' layers, its named implementations, its match settings as they
    /// are now and its patches on simulation code).
    /// </summary>
    public MatchIdentity Identity => MatchIdentity.OfSet(Catalog, Registry) with
    {
        Systems = systemTypes.Select(s => (s.Id, s.Owner)).ToList(),
        Rules = Rules.Record,
        Named = Named.Record,
        MatchSettings = MatchSettings.Record,
        Patches = MatchIdentity.PatchesOf(SimulationPatches),
        MapScript = mapScript,
        SlotSettings = MatchSettings.SlotRecord is { Count: > 0 } slots ? slots : null,
    };

    /// <summary>
    /// The registry the world's types come from; null for a world built without one (a world without a map may).
    /// </summary>
    public Registry.Registry? Registry { get; }

    /// <summary>
    /// A configuration record of the registry (kind <see cref="Content.BaseKinds.Config"/>, e.g.
    /// <see cref="Content.BaseKinds.GameConfigKey"/>) as <typeparamref name="T"/>; null without a registry, without the entry or
    /// when the entry is of another type. Callers choose their fallback (the record's constructor defaults, usually).
    /// </summary>
    public T? Config<T>(string key) where T : Registry.Def => Content.BaseKinds.ConfigOf<T>(Registry, key);

    /// <summary>
    /// The logic tick counter: -1 before tick 0, raised by one before each tick, so the first tick is tick 0
    /// (<c>NLogic::System</c> +0x88, logic-core.md §3.1). A world from a map takes the map's stored counter (−1 in every
    /// shipped map).
    /// </summary>
    public int Tick { get; private set; } = -1;

    /// <summary>
    /// The tick counter when the build ended: a tick driver starts a world only at it. During the build it is already the tick
    /// the build ends at (−1, or a save's tick from its map part on), so that a system reading the game time during the build
    /// (a computer player activated at the start reads <c>nextTickTime</c>) counts its ticks from the right start.
    /// </summary>
    public int BuiltTick { get; private set; } = -1;

    /// <summary>
    /// The logic system's <c>running</c> flag (+0x04): set by the set-up, then the map's stored value. It gates the map's
    /// elevation batch (<see cref="MapUpdateBatch"/>).
    /// </summary>
    public bool Running { get; private set; }

    /// <summary>
    /// The timing the world starts with (<see cref="LogicClock"/>). A save between two ticks takes <see cref="CurrentClock"/>,
    /// not this one: its <c>nextTickTime</c> is simulation state.
    /// </summary>
    public LogicClock StartClock { get; private set; }

    /// <summary>
    /// The timing between two ticks as a save stores it (<see cref="Save(LogicClock, IMessageArchive)"/>): the start clock with
    /// <c>nextTickTime</c> (<c>GameSystem+0x78</c>, logic-core.md §3.1) advanced by the f32 tick interval (<c>cfg GameSpeed</c>)
    /// once for every tick run since the world was built, in float32 as the original's loop adds it after each tick; the
    /// computer players' clock and the catapults' stamps read that sum, so a world loaded from the save continues them. The
    /// frame delta and the accumulated time are the start clock's (the tick driver keeps its own, <c>SimHost.CurrentLogicClock</c>).
    /// </summary>
    public LogicClock CurrentClock
    {
        get
        {
            float next = StartClock.NextTickTime, interval = (Config<Content.GameConfigDef>(Content.BaseKinds.GameConfigKey) ?? new Content.GameConfigDef()).GameSpeed;
            for (int t = BuiltTick; t < Tick; t++) next += interval;
            return StartClock with { NextTickTime = next };
        }
    }

    public SimRandom Random { get; }
    public UniqueIds Ids { get; }
    public SessionState Session { get; }
    ISessionView IWorldView.Session => Session;

    /// <summary>
    /// The bracket that collects the map's dirty areas (<c>NLogic::System</c> +0x44).
    /// </summary>
    public MapUpdateBatch MapBatch { get; }

    /// <summary>
    /// What the build worked around, in order (<see cref="WorldBuild.Warn"/>).
    /// </summary>
    public IReadOnlyList<string> BuildWarnings => warnings;

    internal void AddBuildWarning(string message) => warnings.Add(message);

    readonly List<string> runWarnings = new();
    readonly HashSet<string> runWarningKeys = new(StringComparer.Ordinal);

    /// <summary>
    /// What the running simulation worked around (<see cref="WarnOnce"/>), each kind once per world, in order: a state the
    /// original would have looped or crashed on, met as "not found". No state of the match: neither saved nor hashed.
    /// </summary>
    [ModApi(Since = "0.3")]
    public IReadOnlyList<string> RunWarnings
    {
        get { lock (runWarnings) return runWarnings.ToArray(); }
    }

    /// <summary>
    /// Records <paramref name="message"/> (<see cref="RunWarnings"/>, and the standard error) the first time a warning of
    /// <paramref name="key"/> comes in this world; whether it was the first.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool WarnOnce(string key, string message)
    {
        lock (runWarnings)
        {
            if (!runWarningKeys.Add(key)) return false;
            runWarnings.Add(message);
        }
        Console.Error.WriteLine($"simulation: {message}");
        return true;
    }

    /// <summary>
    /// The systems in tick order.
    /// </summary>
    public IReadOnlyList<SimSystem> Systems => systems;

    /// <summary>
    /// The system of a class; an <c>InvalidOperationException</c> when the mod set has none.
    /// </summary>
    public T System<T>() where T : SimSystem =>
        TryGetSystem<T>(out var s) ? s : throw new InvalidOperationException($"the world has no {typeof(T).Name} (its mod is not loaded)");

    volatile int guardThread;

    /// <summary>
    /// The thread guard (docs/remake/sim-boundary.md §4.3, §10): with a managed thread id set, the world's entry points
    /// (its systems, views, entities, queries, commands, ticks and events) throw on every other thread. The tick driver
    /// that runs the ticks on a thread of its own pins it to that thread for as long as the thread runs (in debug builds and
    /// tests, with its fences), so a use of the live world from any other thread throws, the driver's own main-thread code
    /// included: what the main thread wants of the world it asks of that thread. 0 lets every thread in.
    /// </summary>
    public void GuardThread(int managedThreadId) => guardThread = managedThreadId;

    /// <summary>
    /// The managed thread id the guard lets in, 0 for any (<see cref="GuardThread"/>).
    /// </summary>
    public int GuardedThread => guardThread;

    void CheckThread()
    {
        int owner = guardThread;
        if (owner == 0) return;
        int current = Environment.CurrentManagedThreadId;
        if (owner != current)
            throw new InvalidOperationException($"thread guard: the world was used on thread {current} while the simulation's thread {owner} runs it (tick {Tick}); the presentation reads the tick records and asks queries (sim-boundary.md §4.3, §4.4)");
    }

    public bool TryGetSystem<T>(out T system) where T : SimSystem
    {
        CheckThread();
        // asked all over a tick: one dictionary lookup after the first question, as for a view
        system = (T)views.GetOrAdd(typeof(T), static (_, all) => FirstOf<T>(all), systems)!;
        return system is not null;
    }

    /// <summary>
    /// The system with a declared id, or null.
    /// </summary>
    public SimSystem? SystemById(string id) => byId.GetValueOrDefault(id);

    /// <summary>
    /// The first system in tick order that offers the view, or null; one dictionary lookup after the first question.
    /// </summary>
    public TView? View<TView>() where TView : class
    {
        CheckThread();
        return (TView?)views.GetOrAdd(typeof(TView), static (_, all) => FirstOf<TView>(all), systems);
    }

    static object? FirstOf<TView>(SimSystem[] all) where TView : class
    {
        foreach (var s in all)
            if (s is TView v) return v;
        return null;
    }

    public IMapView? Map => View<IMapView>();

    public bool TryGet<TView>(EntityId id, out TView view) where TView : class
    {
        CheckThread();
        foreach (var p in providers)
            if (p.TryGetEntity(id, out var e) && e is TView v)
            {
                view = v;
                return true;
            }
        view = null!;
        return false;
    }

    public void Query(EntityKind kind, GridRect cells, List<EntityId> into)
    {
        CheckThread();
        int start = into.Count;
        foreach (var p in providers) p.Query(kind, cells, into);
        into.Sort(start, into.Count - start, Comparer<EntityId>.Default);
    }

    /// <summary>
    /// The motion samples of the entities that moved or changed since the last call (sim-boundary.md §6.2): every
    /// <see cref="IMotionSource"/> system in tick order. The tick driver calls it after each tick.
    /// </summary>
    public void CollectMotion(List<MotionSample> into)
    {
        foreach (var s in systems)
        {
            if (s is IMotionSource m) m.CollectMotion(into);
            if (s is IRenderInputSource r) r.AnnounceMarkedRenderInputs();
        }
        // the change streams the world drives (Streams), after the systems' own, in their sources' order
        if (Streams.AnyDriven)
        {
            Streams.AnnounceMarked();
            if (CheckRenderInputMarks) Streams.CheckMarks();
        }
    }

    /// <summary>
    /// The match's change streams (docs/remake/mod-api.md §5.3): an announcer per stream, bound to the system that is its
    /// source when the world is built (<see cref="IStreamSource{T}"/>). The world drives a source that does not announce
    /// itself after every tick (<see cref="CollectMotion"/>), at the end of its build and after a gap's commands
    /// (<see cref="AnnounceRenderInputs"/>). Presentation bookkeeping: neither saved nor in the state hash.
    /// </summary>
    [ModApi(Since = "0.4")]
    public StreamSet Streams { get; }

    /// <summary>
    /// The announcer of the stream <typeparamref name="T"/> (<see cref="Streams"/>); a system that announces itself holds it
    /// from its <see cref="SimSystem.Start"/>, a driven source marks through it.
    /// </summary>
    [ModApi(Since = "0.4")]
    public StreamAnnouncer<T> Stream<T>() where T : struct, IStreamValues<T> => Streams.Of<T>();

    /// <summary>
    /// A check for tests and debugging (sim-boundary.md §4.4, "The world's drawing from the change stream"): after each tick's
    /// collection (<see cref="CollectMotion"/>), every system that compares only its marked entities
    /// (<see cref="IRenderInputSource.AnnounceMarkedRenderInputs"/>, <see cref="IMotionSource"/>) compares the others as well and
    /// throws an <see cref="InvalidOperationException"/> naming the entity and the value when one differs from what it announced
    /// last: a source of its inputs written without a mark. Off by default; it doubles the collection's work. Presentation
    /// bookkeeping: neither saved nor in the state hash.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool CheckRenderInputMarks { get; set; }

    /// <summary>
    /// What the presentation draws besides the motion, announced where it changed (sim-boundary.md §4.4): every
    /// <see cref="IRenderInputSource"/> system in tick order. <see cref="CollectMotion"/> does it after each tick; the build does
    /// it once at its end, so the build's record carries the state the first frame draws (a new game's and a loaded save's).
    /// </summary>
    public void AnnounceRenderInputs()
    {
        foreach (var s in systems)
            if (s is IRenderInputSource r) r.AnnounceRenderInputs();
        Streams.AnnounceAll();
    }

    /// <summary>
    /// Appends an event to the running tick's (or, between ticks, the running gap's, or the build's) list.
    /// </summary>
    public void Emit(SimEvent e)
    {
        CheckThread();
        events.Add(e ?? throw new ArgumentNullException(nameof(e)));
    }

    /// <summary>
    /// <paramref name="handler"/> receives every event of the type <typeparamref name="T"/>, and of every type derived from it
    /// (a handler of <see cref="EntityRemoved"/> also gets a <see cref="BuildingRemoved"/>; <see cref="EventDispatcher"/> has
    /// the rule), that the world emits from its first tick on: a command's events right after the command
    /// (<see cref="Execute"/>, in a tick or in the gap before one), a system's events right after its
    /// <see cref="SimSystem.Update"/> returns and before the next system runs (<see cref="UpdateSystems"/>), in the order they
    /// were emitted; one event's handlers in the order they subscribed, whatever type each asked for. A handler may change the
    /// world: it runs between systems, never inside one. The events it emits are delivered in the same pass. Subscribe in
    /// <see cref="SimSystem.Start"/> (<see cref="SimSystem.On{T}"/>), which runs in the system order for a new world and a
    /// loaded one alike, so the order of the handlers is the order of their systems; the subscription lives as long as the
    /// world, or until the result is disposed. The events the build emits (a map's or a save's buildings) reach no handler.
    /// A world without handlers updates exactly as before, and a delivery allocates nothing.
    /// <para>
    /// A handler runs where the ticks run: in a match, on the simulation's own thread while the frame is drawn
    /// (sim-boundary.md §4.3). It may change the world but no Godot object; what it wants shown it emits as an event, which
    /// the match hands to its main-thread handlers after the tick (core.game's <c>MatchContext.Events</c>).
    /// </para>
    /// <para>
    /// A subscription is not saved: it is made again in <see cref="SimSystem.Start"/> after a load. A handler that is
    /// disposed and subscribed by a rule of the match must follow saved state, so every peer and a loaded world have the same
    /// handlers in the same order.
    /// </para>
    /// </summary>
    /// <param name="owner">the subscribing system</param>
    /// <param name="handler">the reaction</param>
    /// <returns>the subscription; dispose it to stop</returns>
    [ModApi]
    public IEventSubscription On<T>(SimSystem owner, Action<T> handler) where T : SimEvent
        => eventHandlers.On(handler, owner);

    /// <summary>
    /// The world's event handlers (<see cref="On{T}"/>), for diagnostics and tools: who listens to what, in which order.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IReadOnlyList<IEventSubscription> EventSubscriptions => eventHandlers.Subscriptions;

    /// <summary>
    /// The event types something outside the world's handlers wants made (<see cref="EventInterest"/>): the main thread's
    /// handlers, a record consumer, a tool or a test declare them here, from any thread.
    /// </summary>
    [ModApi(Since = "0.4")]
    public EventInterest Interest { get; } = new();

    /// <summary>
    /// Whether an event of <typeparamref name="T"/> would reach anyone (docs/remake/mod-api.md M5, "Moments made while wanted"):
    /// a handler of the world for it or a base type of it (<see cref="On{T}"/>, the delivery rule), or a declared interest
    /// (<see cref="Interest"/>). A moment that happens often makes its event only while it is wanted:
    /// <code><![CDATA[
    /// if (World.Wants<GoodDelivered>()) World.Emit(new GoodDelivered(...));
    /// ]]></code>
    /// The answer is kept per type until a subscription or an interest changes: a question is a dictionary read and allocates
    /// nothing after the type's first.
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool Wants<T>() where T : SimEvent => Wants(typeof(T));

    /// <summary>
    /// <see cref="Wants{T}"/> for the runtime type <paramref name="type"/>.
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool Wants(Type type)
    {
        CheckThread();
        if (eventHandlers.IsEmpty && Interest.IsEmpty) return false;
        int handlersVersion = eventHandlers.Version, interestVersion = Interest.Version;
        if (handlersVersion != wantedHandlers || interestVersion != wantedInterest)
        {
            wanted.Clear();
            (wantedHandlers, wantedInterest) = (handlersVersion, interestVersion);
        }
        if (!wanted.TryGetValue(type, out bool w)) wanted[type] = w = eventHandlers.HasHandlers(type) || Interest.Wants(type);
        return w;
    }

    // Wants' answers per type, valid while the dispatcher's and the interest's versions are these
    readonly Dictionary<Type, bool> wanted = new();
    int wantedHandlers = -1, wantedInterest = -1;

    /// <summary>
    /// The events emitted since the last delivery to their handlers (<see cref="On{T}"/>), in emission order.
    /// </summary>
    void DeliverEvents()
    {
        if (Components.Active)
        {
            // the components follow the entities: made before an event's handlers run, dropped after them
            for (; deliveredEvents < events.Count; deliveredEvents++)
            {
                var e = events[deliveredEvents];
                Components.BeforeHandlers(e);
                eventHandlers.Dispatch(e);
                Components.AfterHandlers(e);
            }
            return;
        }
        if (eventHandlers.IsEmpty)
        {
            deliveredEvents = events.Count;
            return;
        }
        for (; deliveredEvents < events.Count; deliveredEvents++) eventHandlers.Dispatch(events[deliveredEvents]);
    }

    /// <summary>
    /// The state mods keep on the world's entities, its players and the world itself (docs/remake/mods.md §14.2): made,
    /// ticked, saved, hashed and dropped with their holder by the store.
    /// </summary>
    [ModApi(Since = "0.4")]
    public ComponentStore Components { get; }

    /// <summary>
    /// The map's grid layers by name (docs/remake/mod-api.md M7): the map's own grids and the layers the mod set declares
    /// (<see cref="IGridLayerType"/>), whose values the store keeps, saves, hashes and publishes as grid patches.
    /// </summary>
    [ModApi(Since = "0.4")]
    public GridLayerStore GridLayers { get; }

    /// <summary>
    /// Builds the world: <c>NLogic::System::SetUp</c> S 005280a0, then, with a map, <c>Game_LoadWorldFromDescriptor</c>
    /// S 005ac770 as the build phases in their order. [TODO] S 005280a0, S 005ac770: completeness not audited.
    /// </summary>
    void Build(S2mMap? map, MapScriptSource? script)
    {
        // NLogic::System::SetUp S 005280a0: the generator is set up (the constructor's), one map-update bracket is closed,
        // InitSubsystems, running = 1
        MapBatch.End();
        foreach (var s in systems) s.Start(Setup);
        Streams.Start(systems);
        Running = true;
        if (map is null)
        {
            Emit(new WorldBuildBegin(null, 0, 0));
            Emit(new WorldBuildEnd());
            return;
        }
        FindSectionOwners(map);
        // Game_LoadWorldFromDescriptor S 005ac770
        bool newGame = MatchSetup.IsNewGameType(Setup.MapType);
        var build = new WorldBuild(this, map, newGame, script);
        MapBatch.Begin();
        Emit(new WorldBuildBegin(map.Info.Name, map.Width, map.Height));
        LoadLogic(map);
        Run(WorldBuildPhase.LoadMap, build);
        GridLayers.EnsureSized();   // the declared grid layers take the map's size (nothing without one)
        GridLayers.ReadMapSections(id => ReadableSection(map, id), AddBuildWarning);   // and the map's planes of them
        Run(WorldBuildPhase.MapScript, build);
        LoadSaveLogic(build);
        Run(WorldBuildPhase.PostLoad, build);
        if (newGame) Run(WorldBuildPhase.NewGame, build);
        Run(WorldBuildPhase.InitAfterMapLoad, build);
        EndLoad();
        Emit(new WorldBuildEnd());
        MapBatch.End();
        if (newGame || Setup.MapType == MapTypes.CampaignA2m) Run(WorldBuildPhase.Started, build);
        Run(WorldBuildPhase.Loaded, build);
        // what the first frame draws besides the entities themselves (the goods' holders, the buildings' flags, ...)
        AnnounceRenderInputs();
    }

    void Run(WorldBuildPhase phase, WorldBuild build)
    {
        foreach (var type in Catalog.PhaseOrder(phase))
        {
            if (!byId.TryGetValue(type.Id, out var system)) continue;   // switched off for this match
            PostLoadSection(system, phase);
            system.Build(phase, build);
            AfterPostLoadSection(system, phase);
        }
    }

    /// <summary>
    /// The map's <c>LogicSystem</c> record (map-format.md §4.3): the unique id counter, <c>running</c>, the three timing
    /// floats with the load rule, the tick counter.
    /// </summary>
    void LoadLogic(S2mMap map)
    {
        Ids.Load(unchecked((ulong)map.UidCounter));
        Running = map.Running;
        float accumulated = map.AccumulatedTime;
        if (map.NextTickTime <= accumulated) accumulated = (float)(map.NextTickTime - 0.01);
        StartClock = new LogicClock(map.FrameDelta, map.NextTickTime, accumulated);
        Tick = unchecked((int)map.TickCounter);
        BuiltTick = Tick;
    }

    /// <summary>
    /// Step 1 of a tick: the counter goes up.
    /// </summary>
    public void BeginTick()
    {
        CheckThread();
        if (Dropped) throw new InvalidOperationException("the world was dropped by its owner (World.Drop): no tick runs on it any more");
        Tick++;
    }

    /// <summary>
    /// The systems' updates, in their order, each followed by the delivery of its events to their handlers
    /// (<see cref="On{T}"/>).
    /// </summary>
    public void UpdateSystems()
    {
        CheckThread();
        DeliverEvents();   // anything emitted outside a system or command since the last delivery
        bool measure = MeasureSystems;
        if (measure)
        {
            if (systemTimes.Length != systems.Length) systemTimes = new long[systems.Length];
            Array.Clear(systemTimes);
        }
        for (int i = 0; i < systems.Length; i++)
        {
            if (!ticks[i] || periods[i] > 1 && Tick % periods[i] != 0) continue;
            long start = measure ? global::System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            systems[i].Update();
            DeliverEvents();
            if (measure) systemTimes[i] = global::System.Diagnostics.Stopwatch.GetTimestamp() - start;
        }
        // the components no system owns, after the last system (ComponentStore); nothing while none ticks
        if (Components.Tick()) DeliverEvents();
    }

    long[] systemTimes = Array.Empty<long>();

    /// <summary>
    /// A diagnostic: while on, <see cref="UpdateSystems"/> keeps the time of each system's update with the delivery of its
    /// events in <see cref="SystemTimes"/> (where a slow tick's time went; headless <c>world --slow=&lt;ms&gt;</c>). Off, it
    /// costs a flag test a tick.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool MeasureSystems { get; set; }

    /// <summary>
    /// The time of each system's update in the last tick, in <see cref="T:System.Diagnostics.Stopwatch"/> ticks, by the order of
    /// <see cref="Systems"/> (0 for a system that did not run); filled while <see cref="MeasureSystems"/> is on.
    /// </summary>
    [ModApi(Since = "0.3")]
    public IReadOnlyList<long> SystemTimes => systemTimes;

    /// <summary>
    /// Validates and executes a command from <c>sender</c> (a player index, -1 for the session) through its handler
    /// (<see cref="HandlerOf"/>: a mod's, else the record's own) and emits <see cref="CommandResolved"/>, then
    /// delivers the events it emitted to their handlers (<see cref="On{T}"/>), whether the command runs in a tick or in the gap
    /// before one. A refused command changes nothing.
    /// </summary>
    public CommandResult Execute(IGameCommand command, int sender)
    {
        CheckThread();
        var type = Catalog.Commands.Of(command);
        var ctx = new CommandContext(this, sender);
        var handler = HandlerOf(type);
        var result = handler.Validate(command, ctx);
        if (result.Accepted) handler.Execute(command, ctx);
        Emit(new CommandResolved(sender, type.Id, result));
        DeliverEvents();
        return result;
    }

    readonly Dictionary<Type, ICommandHandler> handlers = new();

    /// <summary>
    /// What runs a command of <paramref name="type"/> in this match: the catalog's answer (<see cref="SimulationCatalog.HandlerOf"/>)
    /// while the match runs the catalog's named implementations, else the uppermost handler of the match's own
    /// (<see cref="Named"/>) under the command's id, or the record's own (<see cref="CommandRecordHandler"/>).
    /// </summary>
    public ICommandHandler HandlerOf(CommandType type)
    {
        if (ReferenceEquals(Named, Catalog.Named)) return Catalog.HandlerOf(type);
        lock (handlers)
        {
            if (!handlers.TryGetValue(type.Type, out var h))
                handlers[type.Type] = h = Named.TryGet<ICommandHandler>(CommandHandlers.Registry, type.Id, out var registered) ? registered : CommandRecordHandler.Instance;
            return h;
        }
    }

    /// <summary>
    /// The events emitted since the last call, in emission order.
    /// </summary>
    public SimEvent[] TakeEvents()
    {
        CheckThread();
        if (events.Count == 0) return Array.Empty<SimEvent>();
        var a = events.ToArray();
        events.Clear();
        deliveredEvents = 0;
        return a;
    }

    /// <summary>
    /// The parts of the lockstep's check (<see cref="ComputeNetTickCheck"/>, docs/remake/multiplayer.md §6), in the order of their
    /// turns: first <c>world</c>, the world's own values (<see cref="WriteHead"/>), then, in a match that declares grid layers,
    /// <c>world.grids</c> (<see cref="GridLayerStore.CheckPart"/>, in pieces by the map's area), then every system of the match by its id in
    /// ordinal order, a mod's as any other; a system whose state comes in pieces (<see cref="SimSystem.StatePieces"/>) has a part per
    /// piece, <c>&lt;id&gt;/0</c>, <c>&lt;id&gt;/1</c>, .. The order is the ids', not the tick's or the catalog's, so it is the same
    /// on every peer whatever order the mods were registered in; it is fixed for the match (the systems and their pieces are).
    /// </summary>
    public IReadOnlyList<string> CheckParts => checkParts ??= BuildCheckParts();

    // the parts in their turns; per part its system (null for the world's own values and the declared grid layers), its piece
    // (-1: the system's whole state, or the world's own values) and the number of pieces
    string[]? checkParts;
    (SimSystem? System, int Piece, int Pieces)[]? checkOwners;

    string[] BuildCheckParts()
    {
        var parts = new List<string> { HeadPart };
        var owners = new List<(SimSystem?, int, int)> { (null, -1, 1) };
        // the declared grid layers (GridLayerStore), in pieces by the map's area: no part while the match declares none
        if (GridLayers.Active)
        {
            int layerPieces = GridLayers.Pieces;
            for (int k = 0; k < layerPieces; k++)
            {
                parts.Add(layerPieces == 1 ? GridLayerStore.CheckPart : $"{GridLayerStore.CheckPart}/{k}");
                owners.Add((null, k, layerPieces));
            }
        }
        foreach (var s in systems.OrderBy(s => s.Id, StringComparer.Ordinal))
        {
            int pieces = s.StatePieces;
            if (pieces < 1) throw new InvalidOperationException($"system {s.Id} gives its state in {pieces} pieces; at least one");
            if (pieces == 1)
            {
                parts.Add(s.Id);
                owners.Add((s, -1, 1));
                continue;
            }
            for (int k = 0; k < pieces; k++)
            {
                parts.Add($"{s.Id}/{k}");
                owners.Add((s, k, pieces));
            }
        }
        checkOwners = owners.ToArray();
        return parts.ToArray();
    }

    /// <summary>
    /// The name of the world's own part of the check and of <see cref="ComputeStateHashes"/>.
    /// </summary>
    public const string HeadPart = "world";

    /// <summary>
    /// The check of a net tick (docs/remake/multiplayer.md §6), taken by the tick driver when net tick <paramref name="netTick"/>
    /// begins (after the boundary's commands, before the tick's systems, sim-boundary.md §4.1): the random generator's state, the
    /// unique id counter and the state hash of the part whose turn it is, <c>netTick mod N</c> of the <c>N</c>
    /// <see cref="CheckParts"/>. The original transmits its checksum of nine systems' records every net tick
    /// (<c>nGame::System::ComputeChecksum</c> S 00784080, logic-core.md §3.6); the remake hashes one part a net tick, so what a net
    /// tick costs is the generator, the counter and one part (the slowest a fraction of a millisecond on a late six-player save),
    /// and a difference in a part is seen within <c>N</c> net ticks, in the generator or the counter mostly at once.
    /// </summary>
    public NetTickCheck ComputeNetTickCheck(int netTick)
    {
        int part = (int)((uint)netTick % (uint)CheckParts.Count);
        return new NetTickCheck(Random.State, Ids.Next, part, ComputePartHash(part));
    }

    /// <summary>
    /// The state hash of one part of the check (<see cref="CheckParts"/>): the world's own values (<see cref="WriteHead"/>), a
    /// system's <see cref="SimSystem.WriteState"/> with its <c>[Saved]</c> members (the value <see cref="ComputeStateHashes"/> gives
    /// the system), or one piece of a system's state (<see cref="SimSystem.WriteStatePiece"/>, the <c>[Saved]</c> members with
    /// piece 0).
    /// </summary>
    public uint ComputePartHash(int part)
    {
        if ((uint)part >= (uint)CheckParts.Count) throw new ArgumentOutOfRangeException(nameof(part), part, $"the check has {CheckParts.Count} parts");
        var w = Interlocked.Exchange(ref partWriter, null) ?? new ChecksumWriter();
        w.Reset();
        switch (checkOwners![part])
        {
            case (null, < 0, _):
                WriteHead(w);
                break;
            case (null, var piece, var pieces):
                GridLayers.WritePiece(piece, pieces, w);
                break;
            case ({ } system, < 0, _):
                WriteSystemState(system, w);
                break;
            case ({ } system, var piece, var pieces):
                system.WriteStatePiece(piece, pieces, w);
                if (piece == 0 && SavedFields.Has(system.GetType())) SavedFields.WriteChecksum(system, w);
                break;
        }
        uint value = w.Value;
        partWriter = w;
        return value;
    }

    // the writer of the parts' hashes, reused from one net tick to the next (taken out while in use, so a hash computed meanwhile
    // makes its own)
    ChecksumWriter? partWriter;

    /// <summary>
    /// The world's own part: the tick, the random generator (state and seed), the session's speed and net tick length, the unique id
    /// counter, what the match's mods and settings add (<see cref="WriteMatchChecksum"/>), and the components no system owns
    /// (<see cref="ComponentStore"/>; nothing while there is none).
    /// </summary>
    void WriteHead(ChecksumWriter w)
    {
        w.Int32(Tick);
        Random.WriteChecksum(w);
        Session.WriteChecksum(w);
        Ids.WriteChecksum(w);
        WriteMatchChecksum(w);
        Components.Write(w, state: true);
    }

    /// <summary>
    /// A system's state: its <see cref="SimSystem.WriteState"/>, then its <c>[Saved]</c> members.
    /// </summary>
    static void WriteSystemState(SimSystem s, ChecksumWriter w)
    {
        s.WriteState(w);
        if (SavedFields.Has(s.GetType())) SavedFields.WriteChecksum(s, w);
    }

    /// <summary>
    /// What the match's mods and settings add to the checksum and the state hash: the rule set's fingerprint
    /// (<see cref="RuleSet.WriteChecksum"/>), the match settings that no layer, piece or system switch reads, by their values
    /// (<see cref="MatchSettings"/>), the named implementations' fingerprint (<see cref="NamedImplementations.WriteChecksum"/>),
    /// the id of every system a match setting switched on, in tick order, the fingerprint of the patches on simulation code
    /// (<see cref="SimulationPatches"/>, <c>target=owner:kind</c> joined by <c>;</c>) when there are any, then the slot settings'
    /// values that are not their defaults (<see cref="Simulation.MatchSettings.SlotRecord"/>). Nothing for the base game alone.
    /// </summary>
    void WriteMatchChecksum(ChecksumWriter w)
    {
        Rules.WriteChecksum(w);
        MatchSettings.WriteChecksum(w, matchBound);
        Named.WriteChecksum(w);
        foreach (var type in systemTypes)
            if (type.Switch is not null) w.String(type.Id);
        if (SimulationPatches.Count > 0) w.String(patchFingerprint);
        MatchSettings.WriteSlotChecksum(w);
    }

    /// <summary>
    /// The hash of the whole state in one value (sim-boundary.md §10, the state fence; a replay's end, the tests' determinism
    /// checks): the tick, the random generator, the session's values, what the match's mods and settings add, every system's
    /// <see cref="SimSystem.WriteState"/> with its <c>[Saved]</c> members in tick order (the map's grids and entities included), then
    /// the unique id counter, the components no system owns and the declared grid layers (<see cref="GridLayers"/>: nothing while
    /// the match declares none). <see cref="ComputeStateHashes"/> gives the same state per part.
    /// </summary>
    public uint ComputeStateHash()
    {
        var w = new ChecksumWriter();
        w.Int32(Tick);
        Random.WriteChecksum(w);
        Session.WriteChecksum(w);
        WriteMatchChecksum(w);
        foreach (var s in systems) WriteSystemState(s, w);
        Ids.WriteChecksum(w);
        Components.Write(w, state: true);
        GridLayers.Write(w);
        return w.Value;
    }
}

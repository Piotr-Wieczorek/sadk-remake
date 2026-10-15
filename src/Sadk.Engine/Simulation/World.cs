namespace Sadk.Engine.Simulation;

/// <summary>
/// What the presentation may read of a world (docs/remake/sim-boundary.md §6.1): read-only views, valid between two
/// advances of the tick driver. Systems offer views by implementing view interfaces; the map, the players and the
/// entities come as such views with the world build.
/// </summary>
public interface IWorldView
{
    /// <summary>
    /// The last executed logic tick; -1 before tick 0.
    /// </summary>
    int Tick { get; }

    ISessionView Session { get; }

    /// <summary>
    /// The first system (in tick order) that offers the view, or null.
    /// </summary>
    TView? View<TView>() where TView : class;
}

/// <summary>
/// The simulation's state of one match (docs/remake/sim-boundary.md §2, §3; logic-core.md §2.1): the tick counter, the
/// systems of the tick in their fixed order, the simulation random generator, the unique id counter, the session values
/// and the events of the running tick. It is a function of its setup and the commands it executed: it reads no frame
/// time, wall time, local player, camera or language, and runs the same with or without a presentation.
/// <para>
/// The tick driver (<c>Sadk.Session.SimHost</c>) runs it: <see cref="BeginTick"/> (the counter), the commands due at the tick
/// (<see cref="Execute"/>), <see cref="UpdateSystems"/>, then it takes the tick's events (<see cref="TakeEvents"/>).
/// </para>
/// </summary>
public sealed class World : IWorldView
{
    readonly SimSystem[] systems;
    readonly List<SimEvent> events = new();

    public World(SimulationCatalog catalog, MatchSetup setup)
    {
        if (catalog.Errors.Count > 0) throw new InvalidOperationException($"the simulation catalog has errors: {catalog.Errors[0]}");
        Catalog = catalog;
        Setup = setup;
        Random = new SimRandom(setup.RandomSeed);
        Ids = new UniqueIds();
        Session = new SessionState(this, setup);
        systems = catalog.Systems.Select(s => s.Create()).ToArray();
        for (int i = 0; i < systems.Length; i++) systems[i].Attach(this, catalog.Systems[i].Id);
        foreach (var s in systems) s.Start(setup);
    }

    public SimulationCatalog Catalog { get; }
    public MatchSetup Setup { get; }

    /// <summary>
    /// The logic tick counter: -1 before tick 0, raised by one before each tick, so the first tick is tick 0
    /// (<c>NLogic::System</c> +0x88, logic-core.md §3.1).
    /// </summary>
    public int Tick { get; private set; } = -1;

    public SimRandom Random { get; }
    public UniqueIds Ids { get; }
    public SessionState Session { get; }
    ISessionView IWorldView.Session => Session;

    /// <summary>
    /// The systems in tick order.
    /// </summary>
    public IReadOnlyList<SimSystem> Systems => systems;

    /// <summary>
    /// The system of a class; an <c>InvalidOperationException</c> when the mod set has none.
    /// </summary>
    public T System<T>() where T : SimSystem =>
        TryGetSystem<T>(out var s) ? s : throw new InvalidOperationException($"the world has no {typeof(T).Name} (its mod is not loaded)");

    public bool TryGetSystem<T>(out T system) where T : SimSystem
    {
        foreach (var s in systems)
            if (s is T t) { system = t; return true; }
        system = null!;
        return false;
    }

    public TView? View<TView>() where TView : class
    {
        foreach (var s in systems)
            if (s is TView v) return v;
        return null;
    }

    /// <summary>
    /// Appends an event to the running tick's (or, between ticks, the running gap's) list.
    /// </summary>
    public void Emit(SimEvent e) => events.Add(e ?? throw new ArgumentNullException(nameof(e)));

    /// <summary>
    /// Step 1 of a tick: the counter goes up.
    /// </summary>
    public void BeginTick() => Tick++;

    /// <summary>
    /// The systems' updates, in their order.
    /// </summary>
    public void UpdateSystems()
    {
        foreach (var s in systems) s.Update();
    }

    /// <summary>
    /// Validates and executes a command from <c>sender</c> (a player index, -1 for the session) and emits
    /// <see cref="CommandResolved"/>. A refused command changes nothing.
    /// </summary>
    public CommandResult Execute(IGameCommand command, int sender)
    {
        var type = Catalog.Commands.Of(command);
        var ctx = new CommandContext(this, sender);
        var result = command.Validate(ctx);
        if (result.Accepted) command.Execute(ctx);
        Emit(new CommandResolved(sender, type.Id, result));
        return result;
    }

    /// <summary>
    /// The events emitted since the last call, in emission order.
    /// </summary>
    public SimEvent[] TakeEvents()
    {
        if (events.Count == 0) return Array.Empty<SimEvent>();
        var a = events.ToArray();
        events.Clear();
        return a;
    }

    /// <summary>
    /// The default checksum of the state (sim-boundary.md §4.1, a hook of the tick driver): the tick, the random
    /// generator, the session values, every system in tick order, the unique id counter, as a CRC-32
    /// (<see cref="ChecksumWriter"/>).
    /// </summary>
    public uint ComputeChecksum()
    {
        var w = new ChecksumWriter();
        w.Int32(Tick);
        Random.WriteChecksum(w);
        Session.WriteChecksum(w);
        foreach (var s in systems) s.WriteChecksum(w);
        Ids.WriteChecksum(w);
        return w.Value;
    }
}

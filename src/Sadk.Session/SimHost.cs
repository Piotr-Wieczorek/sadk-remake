using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Sadk.Session;

/// <summary>
/// What the presentation sees of the tick driver (docs/remake/sim-boundary.md §4.1): the clock, the world's read-only
/// views (valid between two advances), the way in for the local player's commands, and the advance per frame.
/// </summary>
public interface ISimHost
{
    SimClock Clock { get; }

    /// <summary>
    /// The world's views as the presentation reads them (<see cref="ShownWorld"/>, sim-boundary.md §4.4): the published frame
    /// for the views switched over while one is shown, else the live world, which is valid between two calls of
    /// <see cref="Advance"/> only, and, when the ticks run on a thread of their own, only on the main thread between
    /// <see cref="EndDraw"/> and <see cref="BeginDraw"/> (sim-boundary.md §4.3).
    /// </summary>
    IWorldView World { get; }

    /// <summary>
    /// A query answered with every publication of the read model (sim-boundary.md §4.4); read it with
    /// <see cref="ShownWorld.Answer{TResult}"/>, dispose it to stop.
    /// </summary>
    StandingQuery<TResult> Watch<TResult>(IWorldQuery<TResult> query);

    /// <summary>
    /// A query answered once between two ticks and handed over with a later frame (at once where no simulation thread runs).
    /// </summary>
    QueryTicket<TResult> Ask<TResult>(IWorldQuery<TResult> query);

    /// <summary>
    /// The milliseconds the read model's publications took, summed (the <c>stats=true</c> line's <c>publish</c>).
    /// </summary>
    double PublishTotalMs { get; }

    /// <summary>
    /// The milliseconds the simulation's ticks took on the thread that ran them, summed (the performance display's
    /// milliseconds per tick).
    /// </summary>
    double TickTotalMs { get; }

    NetTickState Net { get; }

    /// <summary>
    /// The session has no other machines (offline, a replay): the original's network role 0, where the pause and the
    /// offline cheats are allowed (<see cref="ICommandTransport.Local"/>).
    /// </summary>
    bool Local { get; }

    /// <summary>
    /// The commands the match knows (the base game's and the mods'): what the presentation looks up to make and offer a
    /// command, so it never reaches into the world for it.
    /// </summary>
    CommandRegistry Commands { get; }

    /// <summary>
    /// A command of the local player. While the session hangs it is dropped (game-commands.md §3.1) unless <c>force</c> is
    /// set (the session's own commands). A command the transport hands back for the gap between ticks (offline) runs at
    /// once, inside this call, as the original runs it inside the interface call; its events are published with the next
    /// advance.
    /// </summary>
    SubmitResult Submit(IGameCommand command, bool force = false);

    /// <summary>
    /// One frame: <c>simSeconds</c> is the presentation's scaled step (Godot's process delta, which the game speed scales),
    /// <c>realSeconds</c> the unscaled one. Runs 0..n ticks, or, with the ticks on a thread of their own, hands over the
    /// ticks that ran while the last frame was drawn and keeps the frame's time for <see cref="BeginDraw"/>.
    /// </summary>
    FrameTicks Advance(double simSeconds, double realSeconds);

    /// <summary>
    /// The frame's drawing begins (Godot's <c>RenderingServer.FramePreDraw</c>): a host that runs its ticks on a thread of its
    /// own adds the frame's time and lets that thread run the due ticks while the frame is drawn; the world is that
    /// thread's until <see cref="EndDraw"/>. A host that runs them in <see cref="Advance"/> does nothing.
    /// </summary>
    void BeginDraw();

    /// <summary>
    /// The frame's drawing ended (<c>RenderingServer.FramePostDraw</c>): the simulation thread stops at the next tick boundary
    /// and the world is the main thread's again; the due ticks that did not run are owed to the next drawing
    /// (<see cref="FrameTicks.Owed"/>). Returns the milliseconds it waited for the tick that ran.
    /// </summary>
    double EndDraw();
}

/// <summary>
/// How a tick driver runs. Only <see cref="TickInterval"/> has no default: it is data (the registry's <c>GameConfig</c>,
/// <see cref="For(ModSet, int)"/>).
/// </summary>
public sealed record SimHostOptions
{
    /// <summary>
    /// Simulation seconds per logic tick: <c>GameConfig.GameSpeed</c> (<c>cfg_setGameSpeed</c>, default 0.1, S 00555780).
    /// </summary>
    public required double TickInterval { get; init; }

    /// <summary>
    /// A frame whose scaled time exceeds this counts as one tick interval (<c>NLogic::System::Update</c> S 00527070:
    /// 5.0 s, compared after the speed is applied, logic-core.md §3.1). With the ticks on a thread of their own it also bounds
    /// the time owed by ticks that did not run in their drawing (<see cref="SimHost.EndDraw"/>): the remake's own rule.
    /// </summary>
    public double MaxFrameSeconds { get; init; } = 5.0;

    /// <summary>
    /// Real seconds without a tick after which the session hangs (<c>IsGameHanging</c> S 00408860, constant S 007d435c).
    /// </summary>
    public double HangSeconds { get; init; } = 2.0;

    /// <summary>
    /// The player index of this machine's player: the sender of <see cref="SimHost.Submit"/>.
    /// </summary>
    public int LocalPlayer { get; init; }

    /// <summary>
    /// The machine watches <see cref="LocalPlayer"/> rather than plays it (no local human in the match: the free game's first row
    /// given to a computer, a match of computers alone): <see cref="SimHost.Submit"/> sends only the commands a watcher may send
    /// (<see cref="GameCommandAttribute.Watcher"/>: the game speed, a cinematic's end, the debug commands) and drops every other.
    /// The remake's own.
    /// </summary>
    public bool Watching { get; init; }

    /// <summary>
    /// The checksum taken at every net tick boundary (sim-boundary.md §4.1); null: <see cref="World.ComputeChecksum"/>.
    /// A compatibility checksum in the original's order and field rules (logic-core.md §3.6) plugs in here.
    /// </summary>
    public Func<World, uint>? Checksum { get; init; }

    /// <summary>
    /// The random and id fences (sim-boundary.md §10): between two ticks, nothing but a command may draw from the
    /// simulation generator or take an id. On in debug builds and tests.
    /// </summary>
#if DEBUG
    public bool Fences { get; init; } = true;
#else
    public bool Fences { get; init; }
#endif

    /// <summary>
    /// The options of a loaded mod set: the tick interval from its registry.
    /// </summary>
    public static SimHostOptions For(ModSet set, int localPlayer = 0) => For(set.Registry, localPlayer);

    /// <summary>
    /// The same from a mod's context (a mode or overlay that runs a world).
    /// </summary>
    public static SimHostOptions For(ModContext ctx, int localPlayer = 0) => For(ctx.Registry, localPlayer);

    static SimHostOptions For(Sadk.Engine.Registry.Registry registry, int localPlayer) => new()
    {
        TickInterval = registry.Get<GameConfigDef>(BaseKinds.Config, BaseKinds.GameConfigKey).GameSpeed,
        LocalPlayer = localPlayer,
    };
}

/// <summary>
/// The tick driver: the game server in the process (docs/remake/sim-boundary.md §3, §4). It runs a <see cref="World"/> with
/// the original's clock (logic-core.md §3.1): fed the presentation's scaled frame time, it accumulates it and runs one
/// logic tick per tick interval that is due, all of them in the same frame (catch-up without a cap); a frame over
/// <see cref="SimHostOptions.MaxFrameSeconds"/> counts as one interval; when the transport's gate refuses a due tick the
/// accumulator goes back to one interval before it, so no backlog builds up. Frame timing decides only when a tick runs;
/// what it computes depends on the world and its commands alone.
/// <para>
/// Every tick: the counter; on the tick that closes a net tick (<c>S = netTickLength × gameSpeed</c> logic ticks, the
/// original's model also offline, where the length is 1) the transport's commands for that boundary, then the checksum and
/// the transport's exchange; then the systems in their order. Commands the transport hands over between ticks (offline)
/// run between two ticks with the previous tick's counter: as soon as they are submitted (the original's
/// <c>QueueGameCommand</c> S 00408b10 dispatches them inside the interface call), else before the next tick. Every command
/// that runs goes into <see cref="Log"/> with its tick and phase, every checksum with its net tick, so a replay
/// (<see cref="ReplayTransport"/>) runs the same session again.
/// </para>
/// <para>
/// An offline pause feeds no simulation seconds and the real ones (the original sets its speed scale to 0 and keeps its
/// frame loop running): no tick is due, commands still run at once, and after <see cref="SimHostOptions.HangSeconds"/>
/// of real time the session hangs and drops them (logic-core.md §3.1, §3.2).
/// </para>
/// <para>
/// In a match the ticks run on a thread of their own while the frame is drawn (<see cref="StartThread"/>, SimHost.Thread.cs;
/// sim-boundary.md §4.3); headless runs, replays and tests run them in the caller's frame, with the same results.
/// </para>
/// </summary>
public sealed partial class SimHost : ISimHost
{
    readonly World world;
    readonly ICommandTransport transport;
    readonly SimHostOptions options;
    readonly Func<World, uint> checksum;
    readonly List<TickRecord> published = new();
    readonly List<MotionSample> motion = new();
    readonly List<ScheduledCommand> due = new();
    TickRecord? built;
    bool advancing;
    double now, simDelta, realDelta, realNow;

    /// <summary>
    /// When the next tick is due (<c>NLogic::System</c> +0x78, logic-core.md §3.1): the world's start value plus the float32
    /// tick interval added in float32 once per tick, as the original's loop adds it (S 00527070). It is the sum the save stores
    /// and the simulation reads (<c>VillageSystem.NextTickTime</c>), so the driver, the presentation's logic clock and a loaded
    /// world see one time. The accumulated time <see cref="now"/> stays a double: the original's float32 accumulator loses
    /// frame time once a match has run for hours, and it decides only when a tick fires, never what it computes.
    /// </summary>
    float nextTickTime;
    double? lastTickReal;
    int netTick, subTick;
    bool stalled;
    long fenceDraws;
    ulong fenceIds;

    public SimHost(World world, ICommandTransport transport, SimHostOptions options) : this(world, transport, options, null) { }

    /// <summary>
    /// A driver for a world loaded from the host's save in a running network match (a resync, docs/remake/multiplayer.md §5): it goes
    /// on from the host's net tick and sub-tick (<paramref name="at"/>, where the host's world stood when it saved), the transport is
    /// running and is not started again, and the log begins at the loaded tick (a resynced player's replay is not whole; the host's
    /// is).
    /// </summary>
    public static SimHost Resume(World world, ICommandTransport transport, SimHostOptions options, NetTickState at)
    {
        if (world.Tick != at.Tick) throw new ArgumentException($"the world stands at tick {world.Tick}, the host's at {at.Tick}", nameof(at));
        return new SimHost(world, transport, options, at);
    }

    SimHost(World world, ICommandTransport transport, SimHostOptions options, NetTickState? resume)
    {
        if (!(options.TickInterval > 0)) throw new ArgumentOutOfRangeException(nameof(options), options.TickInterval, "the tick interval must be above 0");
        if (world.Tick != world.BuiltTick) throw new ArgumentException("the world has run ticks already; a loaded world comes with the save format", nameof(world));
        this.world = world;
        // the logic system's timing as the world was built (zero, or a map's values with the load rule)
        now = world.StartClock.AccumulatedTime;
        nextTickTime = world.StartClock.NextTickTime;
        this.transport = transport;
        this.options = options;
        checksum = options.Checksum ?? (w => w.ComputeChecksum());
        Log = new CommandLog(world.Setup) { Identity = world.Identity };
        shown = new ShownWorld(world);
        publication = new FramePublication(world, PublisherSet.Of(world.Catalog), options.Fences);
        patcher = new GridPatcher(world.Catalog.Grids.Select(t => (PublishedGrid)Activator.CreateInstance(t, nonPublic: true)!));
        // what the world's build emitted is published with the first frame
        var events = world.TakeEvents();
        if (events.Length > 0) built = new TickRecord(-1, true, events, null, 0);
        if (resume is { } at)
        {
            netTick = at.NetTick;
            subTick = at.SubTick;
            Fence();
            return;
        }
        // the match start: the checksum of the world as built opens net tick 0 (StartGame 0x30005,
        // SendEventUserChecksum(0), logic-core.md §3.2)
        uint start = checksum(world);
        Log.Checksums.Add(new LoggedChecksum(0, world.Tick, start));
        transport.Start(State, start);
        Fence();
    }

    public World World => world;
    IWorldView ISimHost.World => shown;
    public ICommandTransport Transport => transport;
    public SimHostOptions Options => options;

    /// <summary>
    /// The session so far: the commands that ran and the checksums (<see cref="FinishLog"/> adds the end).
    /// </summary>
    public CommandLog Log { get; }

    public NetTickState Net => State;

    public bool Local => transport.Local;
    public CommandRegistry Commands => world.Catalog.Commands;

    NetTickState State => new(world.Tick, netTick, subTick, world.Session.TicksPerNetTick);

    /// <summary>
    /// The clock of the ticks the presentation shows: the driver's own while it runs the ticks in the caller's frame; with the
    /// ticks on a thread of their own (<see cref="StartThread"/>) the one taken when the frame took its records, before the
    /// frame's time was added, so the shown ticks and the interpolation factor stay a pair; its hang state is the current one.
    /// </summary>
    public SimClock Clock => threaded ? shownClock with { Hang = Hang, TimeScale = TimeScaleOver(shownClock.GameSpeed) } : LiveClock;

    SimClock LiveClock => new(world.Tick, options.TickInterval, nextTickTime, now, simDelta, realDelta,
        TimeScaleOver(world.Session.GameSpeed), world.Session.GameSpeed, stalled, Hang);

    /// <summary>
    /// The original's hang test (<c>IsGameHanging</c> S 00408860): a reason of the transport's, no tick yet, or no tick for
    /// longer than the threshold in real time.
    /// </summary>
    public HangState Hang
    {
        get
        {
            if (transport.Hang is { } reason) return new HangState(HangReason.Transport, reason);
            if (lastTickReal is not { } last) return new HangState(HangReason.NotStarted);
            if (realNow - last > options.HangSeconds) return new HangState(HangReason.NoTick, transport.Waiting);
            return HangState.None;
        }
    }

    public SubmitResult Submit(IGameCommand command, bool force = false)
    {
        TakeWorld();
        return SubmitHere(command, force);
    }

    // a command of the local player, by the thread that holds the world
    SubmitResult SubmitHere(IGameCommand command, bool force)
    {
        var type = world.Catalog.Commands.Of(command);
        if (options.Watching && !type.Watcher) return SubmitResult.Dropped($"{type.Id}: this machine watches player {options.LocalPlayer}, it does not play it");
        if (!force && Hang is { IsHanging: true } hang) return SubmitResult.Dropped(hang.ToString());
        var result = transport.Submit(options.LocalPlayer, command);
        // offline: at once, between two ticks (not while a tick or gap runs: then it waits for the next gap)
        if (result.Queued && !advancing) RunGap(publish: false);
        return result;
    }

    /// <summary>
    /// One rendered frame: the frame-to-tick conversion of <c>NLogic::System::Update</c> S 00527070 (logic-core.md §3.1), with
    /// the commands due between ticks run in the gaps. [TODO] S 00527070: completeness not audited.
    /// </summary>
    public FrameTicks Advance(double simSeconds, double realSeconds)
    {
        if (threaded) return AdvanceThreaded(simSeconds, realSeconds);
        BeginBatch(simSeconds, realSeconds);
        RunDue();
        return Publish(batchTicks);
    }

    double frameDelta, frameStart;
    int batchTicks;

    /// <summary>
    /// The first half of a frame's advance: the real time, the gap's commands published, the scaled frame time added to the
    /// accumulator (one interval for a frame over the clamp).
    /// </summary>
    void BeginBatch(double simSeconds, double realSeconds)
    {
        if (!(simSeconds > 0)) simSeconds = 0;
        realDelta = realSeconds > 0 ? realSeconds : 0;
        realNow += realDelta;
        Begin();
        RunGap(publish: true);
        // the original's frame (logic-core.md §3.1): the scaled frame time, one interval for a frame over the clamp
        frameDelta = simSeconds > options.MaxFrameSeconds ? options.TickInterval : simSeconds;
        frameStart = now;
        now += frameDelta;
        // the time owed by ticks a drawing left (SimHost.Thread.cs) is kept up to the clamp; beyond it the game slows (the
        // remake's own rule; the synchronous driver never owes, its frame is clamped below it)
        double over = now - nextTickTime - options.MaxFrameSeconds;
        if (over > 0)
        {
            now -= over;
            frameDelta -= over;
        }
        batchTicks = 0;
    }

    /// <summary>
    /// The second half: every tick that is due, the gap's commands between two, until the transport's gate refuses one.
    /// </summary>
    void RunDue()
    {
        while (nextTickTime <= now)
        {
            // the main thread wants the world: the due ticks are owed to the next drawing (SimHost.Thread.cs)
            if (Yields) break;
            if (batchTicks > 0) RunGap(publish: true);
            if (HoldsForSave() || !transport.CanAdvance(State))
            {
                // the lockstep gate: back to one interval before the due time; the frame's delta may become 0 or negative
                now = nextTickTime - options.TickInterval;
                frameDelta = now - frameStart;
                stalled = true;
                break;
            }
            RunTick();
            nextTickTime += (float)options.TickInterval;
            batchTicks++;
        }
        simDelta = frameDelta;
    }

    /// <summary>
    /// Whether an advance, step or flush is running (a command submitted then waits for the next gap).
    /// </summary>
    public bool Advancing => advancing;

    /// <summary>
    /// Runs <c>count</c> ticks now, whatever the clock says (headless runs, replays, tests); stops early when the
    /// transport's gate refuses one. Commands due between ticks run before each.
    /// </summary>
    public FrameTicks Step(int count = 1)
    {
        if (threaded) throw new InvalidOperationException("Step runs ticks in the caller's frame; stop the simulation thread first");
        simDelta = realDelta = 0;
        Begin();
        int ticks = 0;
        for (; ticks < count; ticks++)
        {
            RunGap(publish: true);
            if (HoldsForSave() || !transport.CanAdvance(State)) { stalled = true; break; }
            now = Math.Max(now, nextTickTime);
            RunTick();
            nextTickTime += (float)options.TickInterval;
        }
        return Publish(ticks);
    }

    /// <summary>
    /// Runs the commands due before the next tick without running it.
    /// </summary>
    public FrameTicks Flush()
    {
        if (threaded) throw new InvalidOperationException("Flush runs in the caller's frame; stop the simulation thread first");
        Begin();
        RunGap(publish: true);
        return Publish(0);
    }

    /// <summary>
    /// The log with its end: the last tick and the world's checksum now.
    /// </summary>
    public CommandLog FinishLog()
    {
        TakeWorld();
        Log.EndTick = world.Tick;
        Log.EndChecksum = checksum(world);
        return Log;
    }

    void Begin()
    {
        advancing = true;
        published.Clear();
        RecycleMotion();
        stalled = false;
        if (built is not null)
        {
            published.Add(built);
            built = null;
        }
        patcher.Recycle();
        transport.Pump(State);
    }

    FrameTicks Publish(int ticks)
    {
        advancing = false;
        DropLocalTimeScaleOnSpeedChange(published);
        for (int i = 0; i < published.Count - 1; i++) published[i].MoreFollow = true;
        MirrorRecords(published);
        return new(published.Count == 0 ? Array.Empty<TickRecord>() : published.ToArray(), ticks, stalled, Owed);
    }

    /// <summary>
    /// The ticks due but not run: owed by a drawing that ended before them (SimHost.Thread.cs); 0 for the synchronous driver,
    /// which runs every due tick.
    /// </summary>
    public int Owed => nextTickTime <= now ? (int)Math.Min(int.MaxValue, Math.Floor((now - nextTickTime) / options.TickInterval) + 1) : 0;

    /// <summary>
    /// The commands due between two ticks. Their events stay with the world until the gap is published (by an advance),
    /// so the commands of one gap, submitted one by one, make one record.
    /// </summary>
    void RunGap(bool publish)
    {
        due.Clear();
        transport.TakeGapCommands(State, due);
        if (due.Count > 0)
        {
            CheckFences();
            foreach (var c in due) Execute(c, CommandPhase.BetweenTicks);
            // what the commands changed of the drawn state reaches the presentation with the gap's record, not a tick later
            world.AnnounceRenderInputs();
            Fence();
            worldVersion++;
        }
        if (!publish) return;
        var events = world.TakeEvents();
        if (events.Length > 0) published.Add(new TickRecord(world.Tick, true, events, null, netTick) { Grids = PatchesOf(events) });
    }

    long tickTime;

    /// <inheritdoc/>
    public double TickTotalMs => System.Diagnostics.Stopwatch.GetElapsedTime(0, Interlocked.Read(ref tickTime)).TotalMilliseconds;

    void RunTick()
    {
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        try { RunTickTimed(); }
        finally { Interlocked.Add(ref tickTime, System.Diagnostics.Stopwatch.GetTimestamp() - began); }
    }

    void RunTickTimed()
    {
        CheckFences();
        world.BeginTick();
        lastTickReal = realNow;
        uint? sum = null;
        // the original's AdvanceNetTick, right after the counter and before the systems (logic-core.md §3.2, §4.2)
        int s = world.Session.TicksPerNetTick;
        if (++subTick >= s)
        {
            subTick = 0;
            due.Clear();
            transport.TakeBoundaryCommands(State, due);
            foreach (var c in due) Execute(c, CommandPhase.NetTickBoundary);
            netTick++;
            // after the boundary's commands, before the tick's systems (logic-core.md §3.6)
            sum = checksum(world);
            Log.Checksums.Add(new LoggedChecksum(netTick, world.Tick, sum.Value));
            transport.EndNetTick(State, sum.Value);
        }
        world.UpdateSystems();
        Log.EndTick = world.Tick;
        Fence();
        worldVersion++;
        motion.Clear();
        world.CollectMotion(motion);
        var events = world.TakeEvents();
        published.Add(new TickRecord(world.Tick, false, events, sum, netTick, MotionOfTick()) { Grids = PatchesOf(events) });
    }

    void Execute(ScheduledCommand c, CommandPhase phase)
    {
        Log.Commands.Add(new LoggedCommand(world.Tick, phase, c.Sender, c.Command));
        world.Execute(c.Command, c.Sender);
    }

    void Fence()
    {
        fenceDraws = world.Random.Draws;
        fenceIds = world.Ids.Next;
    }

    void CheckFences()
    {
        if (!options.Fences) return;
        if (world.Random.Draws != fenceDraws)
            throw new InvalidOperationException($"random fence: {world.Random.Draws - fenceDraws} draws from the simulation generator after tick {world.Tick} outside a tick or command (sim-boundary.md §10)");
        if (world.Ids.Next != fenceIds)
            throw new InvalidOperationException($"id fence: {world.Ids.Next - fenceIds} unique ids taken after tick {world.Tick} outside a tick or command (sim-boundary.md §10)");
    }
}

using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Sadk.Session;

/// <summary>
/// What a match part sees of the match's tick driver (docs/remake/mod-api.md §5.2; sim-boundary.md §4.1, §4.4): the clock of
/// the ticks shown, the world as the main thread may read it, whether the session is local, its net tick, the match's
/// commands and pieces, the way in for the local player's commands, and the world's questions. Nothing here advances, pauses
/// or holds the ticks: that is the driver's (<see cref="ISimHost"/>, the game screen's node). What a part needs beyond it (a
/// save, the local time scale, the command log) is the match's service <c>IMatchDriver</c> (core.game's
/// <c>MatchContext.Services</c>).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public interface IMatchHost
{
    /// <summary>
    /// The clock of the ticks the presentation shows (<see cref="SimClock"/>): the tick, the tick interval, the time scale,
    /// the game speed and the hang.
    /// </summary>
    SimClock Clock { get; }

    /// <summary>
    /// The world as the main thread may read it (<see cref="ShownWorld"/>, sim-boundary.md §4.4): while the ticks run on a
    /// thread of their own it answers the match's fixed values, the grid mirror (<c>Map</c>), the shown tick and session
    /// values and refuses every read of the live world; without that thread it is the live world between two advances.
    /// </summary>
    IWorldView World { get; }

    /// <summary>
    /// A query answered with every publication of the read model (sim-boundary.md §4.4); read it with
    /// <see cref="TryAnswer{TResult}"/>, dispose it to stop.
    /// </summary>
    StandingQuery<TResult> Watch<TResult>(IWorldQuery<TResult> query);

    /// <summary>
    /// A standing query's answer for the frame shown now (<see cref="ShownWorld.TryAnswer{TResult}"/>): false while the
    /// simulation's thread has not answered it yet; at once where no simulation thread runs.
    /// </summary>
    bool TryAnswer<TResult>(StandingQuery<TResult> query, out TResult answer);

    /// <summary>
    /// A query answered once between two ticks and handed over with a later frame (at once where no simulation thread runs).
    /// </summary>
    QueryTicket<TResult> Ask<TResult>(IWorldQuery<TResult> query);

    /// <summary>
    /// Whether the ticks run on a thread of their own: the questions are then answered with the frame after they were asked
    /// (docs/remake/sim-boundary.md §4.4), at once otherwise.
    /// </summary>
    bool Threaded => false;

    /// <summary>
    /// The net tick state after the last tick shown (the net tick, the sub-tick, the ticks per net tick).
    /// </summary>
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
    /// The match's pieces (<see cref="World.Named"/>, fixed for the match): the kinds the presentation resolves as the
    /// simulation does (the building buffs' effects, the plots' looks).
    /// </summary>
    NamedImplementations Named { get; }

    /// <summary>
    /// A command of the local player. While the session hangs it is dropped (game-commands.md §3.1). A command the transport
    /// hands back for the gap between ticks (offline) runs at once, inside this call, as the original runs it inside the
    /// interface call; its events reach the match with the next frame. With the ticks on a thread of their own the command is
    /// posted to that thread, which submits it between two ticks (sim-boundary.md §4.3): the result then tells what the main
    /// thread knows (the watcher's rule, the hang as last shown).
    /// </summary>
    SubmitResult Submit(IGameCommand command);
}

/// <summary>
/// The tick driver as the game screen's node drives it (docs/remake/sim-boundary.md §4.1): what a match part sees
/// (<see cref="IMatchHost"/>) and the advance per frame, the pause, the hold, the session's own forced commands and the
/// driver's timings. Only the driver's code holds it (the match's view and session, <c>SimDriver</c>); a match part has the
/// <see cref="IMatchHost"/>.
/// </summary>
public interface ISimHost : IMatchHost
{
    /// <summary>
    /// The milliseconds the read model's publications took, summed (the <c>stats=true</c> line's <c>publish</c>).
    /// </summary>
    double PublishTotalMs { get; }

    /// <summary>
    /// The milliseconds the simulation's ticks took on the thread that ran them, summed (the performance display's
    /// milliseconds per tick).
    /// </summary>
    double TickTotalMs { get; }

    /// <summary>
    /// <see cref="IMatchHost.Submit"/>, and with <c>force</c> also while the session hangs (the session's own commands: a
    /// loaded cinematic's end). A command the transport itself refuses under the thread is told only by
    /// <see cref="SimHost.Post"/>'s ticket.
    /// </summary>
    SubmitResult Submit(IGameCommand command, bool force);

    /// <summary>
    /// One frame: <c>simSeconds</c> is the presentation's scaled step (Godot's process delta, which the game speed scales),
    /// <c>realSeconds</c> the unscaled one. Runs 0..n ticks. With the ticks on a thread of their own, which paces them by
    /// its own clock, it runs none and waits for none: it takes the records that have arrived since the last frame, and of
    /// the two times only the real one is kept, for the clock's <see cref="SimClock.RealDelta"/>.
    /// </summary>
    FrameTicks Advance(double simSeconds, double realSeconds);

    /// <summary>
    /// The pause (<see cref="LocalPause"/>): while set no simulation time passes, so no tick becomes due, while real time
    /// goes on (the session hangs after <see cref="SimHostOptions.HangSeconds"/>, as the original's does). Local, never a
    /// command.
    /// </summary>
    void SetPaused(bool paused);

    /// <summary>
    /// The hold: while set neither simulation nor real time passes (no tick becomes due and the session does not hang), while
    /// commands, requests and questions are still served and what they changed is published: for a tool that lets the match
    /// stand between its steps. Local, never a command.
    /// </summary>
    void SetHeld(bool held);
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
    /// 5.0 s, compared after the speed is applied, logic-core.md §3.1). With the ticks on a thread of their own, a "frame"
    /// is one turn of that thread's loop, and the value also bounds the simulation time owed by due ticks that have not run
    /// (a simulation that does not keep up with the speed): the remake's own rule.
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
    /// The check taken at every net tick boundary, from the world and the net tick (sim-boundary.md §4.1); null:
    /// <see cref="World.ComputeNetTickCheck"/>. A tool or test that plays a divergence in one part wraps it (the headless runner's
    /// <c>--desync-at=&lt;tick&gt;:&lt;part&gt;</c>).
    /// </summary>
    public Func<World, int, NetTickCheck>? Check { get; init; }

    /// <summary>
    /// The random and id fences (sim-boundary.md §10): between two ticks, nothing but a command may draw from the
    /// simulation generator or take an id. With them the world's thread guard is pinned to the simulation thread for as long
    /// as that runs, so a read of the live world on the main thread throws (sim-boundary.md §4.4). On in debug builds and
    /// tests.
    /// </summary>
#if DEBUG
    public bool Fences { get; init; } = true;
#else
    public bool Fences { get; init; }
#endif

    /// <summary>
    /// With the ticks on a thread of their own: how many tick records may wait for the main thread with all their motion
    /// samples (sim-boundary.md §4.3). It is a rule about memory, not a limit of the game: a main thread that takes nothing
    /// for longer (a stall of seconds, a dragged window) lets the further records wait on the simulation's side, where a
    /// motion sample is dropped as soon as a newer record holds one of the same entity; no event, grid change or net tick check
    /// is ever dropped, and the simulation never waits. The default holds 25 s of ticks at speed 1 and above a second at
    /// speed 20, which a frame that is merely slow never reaches.
    /// </summary>
    public int RecordQueueLimit { get; init; } = 256;

    /// <summary>
    /// How long a motion sample array that no tick has taken stays on the host's free list, in seconds of its time source
    /// (<see cref="Timestamp"/>; sim-boundary.md §4.3, SimHost.Motion.cs). The free list keeps what the ticks used within that
    /// time, so a need that comes back within it (the larger frames of a high game speed, a frame held up by the collector)
    /// finds its arrays and a steady match allocates none; after a stall of the main thread the arrays its waiting records
    /// held go once that time has passed without a need for them. A rule about memory, not a limit of the game: the arrays a
    /// tick needs are always made.
    /// </summary>
    public double MotionKeepSeconds { get; init; } = 60;

    /// <summary>
    /// The monotonic time source of the simulation thread's pacing and of the main thread's shown clock, in
    /// <see cref="System.Diagnostics.Stopwatch"/> ticks; null: <see cref="System.Diagnostics.Stopwatch.GetTimestamp"/>. Tests
    /// set a clock they move themselves (<see cref="SimHost.AwaitIdle"/>).
    /// </summary>
    public Func<long>? Timestamp { get; init; }

    /// <summary>
    /// The longest the simulation thread sleeps between two turns of its loop, in milliseconds (sim-boundary.md §4.3): while
    /// the game stands, and between two ticks that are further apart. A request, a question or a frame taken wakes it
    /// earlier. A test whose time source runs faster than real time sets it low, since the thread sleeps in real time.
    /// </summary>
    public int LongestSleepMilliseconds { get; init; } = 50;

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
/// original's model also offline, where the length is 1) the transport's commands for that boundary, then the net tick's check and
/// the transport's exchange; then the systems in their order. Commands the transport hands over between ticks (offline)
/// run between two ticks with the previous tick's counter: as soon as they are submitted (the original's
/// <c>QueueGameCommand</c> S 00408b10 dispatches them inside the interface call), else before the next tick. Every command
/// that runs goes into <see cref="Log"/> with its tick and phase, every net tick's check with it, so a replay
/// (<see cref="ReplayTransport"/>) runs the same session again.
/// </para>
/// <para>
/// An offline pause feeds no simulation seconds and the real ones (the original sets its speed scale to 0 and keeps its
/// frame loop running): no tick is due, commands still run at once, and after <see cref="SimHostOptions.HangSeconds"/>
/// of real time the session hangs and drops them (logic-core.md §3.1, §3.2).
/// </para>
/// <para>
/// In a match the ticks run on a thread of their own, paced by that thread's own clock with these rules
/// (<see cref="StartThread"/>, SimHost.Thread.cs; sim-boundary.md §4.3); headless runs, replays and tests run them in the
/// caller's frame, with the same results.
/// </para>
/// </summary>
public sealed partial class SimHost : ISimHost, IDisposable
{
    readonly World world;
    readonly ICommandTransport transport;
    readonly SimHostOptions options;
    readonly Func<World, int, NetTickCheck> check;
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
    /// A driver for a world loaded from the host's save in a running network match (a resync, docs/remake/multiplayer.md §5, or a save
    /// the host loads into the match, §9): it goes on from the host's net tick and sub-tick (<paramref name="at"/>, where the host's
    /// world stood when it saved, with the loaded world's tick), the transport is running and is not started again, and the log
    /// begins at the loaded tick and says so (<see cref="CommandLog.StartTick"/>): its replay runs from the host's save of that tick.
    /// <para>
    /// The world goes on at the match's speed: the game speed is set so that its ticks per net tick are the host's
    /// (<see cref="NetTickState.TicksPerNetTick"/> of <paramref name="at"/>). A load starts at speed 1 (the original's, the session's
    /// values in <see cref="World.Load(SimulationCatalog, Sadk.Engine.Registry.Registry, SaveGame, MapScriptSource)"/>),
    /// which would leave a player resynced from a host at speed 2 a net tick of half the host's and part it again at once
    /// (docs/remake/multiplayer.md §5).
    /// </para>
    /// </summary>
    public static SimHost Resume(World world, ICommandTransport transport, SimHostOptions options, NetTickState at)
    {
        if (world.Tick != at.Tick) throw new ArgumentException($"the world stands at tick {world.Tick}, the host's at {at.Tick}", nameof(at));
        int length = world.Session.NetTickLength;
        if (at.TicksPerNetTick < length || at.TicksPerNetTick % length != 0)
            throw new ArgumentException($"the host's {at.TicksPerNetTick} ticks per net tick are no game speed of the net tick length {length}", nameof(at));
        if (at.TicksPerNetTick / length != world.Session.GameSpeed) world.Session.SetGameSpeed(at.TicksPerNetTick / length);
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
        timestamp = options.Timestamp ?? System.Diagnostics.Stopwatch.GetTimestamp;
        check = options.Check ?? ((w, n) => w.ComputeNetTickCheck(n));
        // a world loaded from a save: its log begins there and says so (its replay needs the save)
        Log = new CommandLog(world.Setup) { Identity = world.Identity, StartTick = world.LoadedFromSave ? world.BuiltTick : 0 };
        shownControl = new ShownWorldControl(world);
        publication = new FramePublication(world, options.Fences);
        patcher = new GridPatcher(world.GridLayers.Published);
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
        // the match start: the check of the world as built opens net tick 0 (StartGame 0x30005,
        // SendEventUserChecksum(0), logic-core.md §3.2)
        var start = check(world, 0);
        Log.Checksums.Add(new LoggedChecksum(0, world.Tick, start));
        transport.Start(State, start);
        Fence();
    }

    /// <summary>
    /// The live world the driver runs: for the driver's code, the simulation and tools between two ticks. A match part reads
    /// the shown world (<see cref="IMatchHost.World"/>).
    /// </summary>
    public World World => world;

    /// <summary>
    /// The host lets its world go (docs/remake/mod-api.md M4): its simulation thread is stopped (<see cref="StopThread"/>), then
    /// the world is dropped (<see cref="World.Drop"/>: each system's <see cref="SimSystem.OnWorldDropped"/>, on the calling
    /// thread, the main thread). A host owns the world it was made with once its constructor has returned (a constructor that
    /// fails leaves the world with its caller); it is the one place where a driven world is dropped: the match's teardown, a
    /// world replaced by a resync or a load (its view is closed and a new one made), the debug world, replays and the headless
    /// commands. The transport is not the host's: its maker ends it. A second call does nothing.
    /// </summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        StopThread();
        world.Drop();
    }

    bool disposed;

    IWorldView IMatchHost.World => shown;
    SubmitResult IMatchHost.Submit(IGameCommand command) => Submit(command, false);
    public ICommandTransport Transport => transport;
    public SimHostOptions Options => options;

    /// <summary>
    /// The session so far: the commands that ran and the net ticks' checks (<see cref="FinishLog"/> adds the end).
    /// </summary>
    public CommandLog Log { get; }

    /// <summary>
    /// The net tick state after the last tick; with the ticks on a thread of their own, as that thread last reported it.
    /// </summary>
    public NetTickState Net => threaded ? stamp.Net : State;

    public bool Local => transport.Local;
    public CommandRegistry Commands => world.Catalog.Commands;

    /// <summary>
    /// The match's pieces (<see cref="World.Named"/>, fixed for the match): the kinds the presentation resolves as the
    /// simulation does (the building buffs' effects).
    /// </summary>
    public NamedImplementations Named => world.Named;

    NetTickState State => new(world.Tick, netTick, subTick, world.Session.TicksPerNetTick);

    /// <summary>
    /// The clock of the ticks the presentation shows: the driver's own while it runs the ticks in the caller's frame; with the
    /// ticks on a thread of their own (<see cref="StartThread"/>) the tick of the newest records the frame took, with the
    /// simulation time carried on to the frame's own moment (SimHost.Thread.cs), so the interpolation factor moves with
    /// simulation time between two ticks; its time scale is the one last asked for (<see cref="SetLocalTimeScale"/>).
    /// </summary>
    public SimClock Clock => threaded ? shownClock with { TimeScale = ShownTimeScale } : LiveClock;

    SimClock LiveClock => new(world.Tick, options.TickInterval, nextTickTime, now, simDelta, realDelta,
        TimeScaleOver(world.Session.GameSpeed), world.Session.GameSpeed, stalled, LiveHang);

    /// <summary>
    /// The original's hang test (<c>IsGameHanging</c> S 00408860): a reason of the transport's, no tick yet, or no tick for
    /// longer than the threshold in real time. With the ticks on a thread of their own, as that thread last reported it.
    /// </summary>
    public HangState Hang => threaded ? stamp.Hang : LiveHang;

    // the hang test, by the thread that holds the world
    HangState LiveHang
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
        if (!threaded) return SubmitHere(command, force);
        // what the main thread knows; the thread that holds the world checks again when it submits the command
        if (Refusal(command, force, stamp.Hang) is { } refused) return refused;
        Post(command, force);
        return SubmitResult.Ok;
    }

    // why the driver itself drops a command of the local player, null when it does not
    SubmitResult? Refusal(IGameCommand command, bool force, HangState hang)
    {
        var type = world.Catalog.Commands.Of(command);
        if (options.Watching && !type.Watcher) return SubmitResult.Dropped($"{type.Id}: this machine watches player {options.LocalPlayer}, it does not play it");
        if (!force && hang.IsHanging) return SubmitResult.Dropped(hang.ToString());
        return null;
    }

    // a command of the local player, by the thread that holds the world
    internal SubmitResult SubmitHere(IGameCommand command, bool force)
    {
        if (Refusal(command, force, LiveHang) is { } refused) return refused;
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
        if (threaded) return AdvanceThreaded(realSeconds);
        // the hold feeds no time at all, the pause no simulation time (LocalPause)
        if (held) simSeconds = realSeconds = 0;
        else if (paused) simSeconds = 0;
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
        // the time owed by due ticks that have not run (the simulation thread does not keep up, SimHost.Thread.cs) is kept up
        // to the clamp; beyond it the game slows (the remake's own rule; the synchronous driver never owes, its frame is
        // clamped below it)
        double over = now - nextTickTime - options.MaxFrameSeconds;
        if (over > 0)
        {
            now -= over;
            frameDelta -= over;
        }
        batchTicks = 0;
    }

    /// <summary>
    /// The second half: every tick that is due (at most <paramref name="most"/>: the simulation thread runs one per turn of
    /// its loop, with its service point between two), the gap's commands between two, until the transport's gate refuses
    /// one.
    /// </summary>
    void RunDue(int most = int.MaxValue)
    {
        while (nextTickTime <= now && batchTicks < most)
        {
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
    /// The log with its end: the last tick and the world's state hash now. With the ticks on a thread of their own it is a
    /// request (<see cref="RequestLog"/>) this call waits for: the thread serves it between two ticks, so the wait is at most
    /// the tick that runs, and what comes back is a copy of the log as it stood then (the thread goes on writing its own).
    /// </summary>
    public CommandLog FinishLog()
    {
        if (!threaded) return EndLog();
        var ticket = RequestLog();
        AwaitService(() => ticket.IsDone);
        return ticket.Log!;
    }

    // the log's end, by the thread that holds the world
    CommandLog EndLog()
    {
        Log.EndTick = world.Tick;
        Log.EndStateHash = world.ComputeStateHash();
        return Log;
    }

    void Begin()
    {
        advancing = true;
        published.Clear();
        stalled = false;
        if (built is not null)
        {
            published.Add(built);
            built = null;
        }
        // the buffers of the records before the last advance's; the simulation thread's go with their hand-over instead
        // (SimHost.Thread.cs)
        if (!threaded)
        {
            RecycleMotion();
            patcher.Recycle();
        }
        transport.Pump(State);
    }

    FrameTicks Publish(int ticks)
    {
        advancing = false;
        DropLocalTimeScaleOnSpeedChange(published);
        for (int i = 0; i < published.Count - 1; i++) published[i].MoreFollow = true;
        MirrorRecords(published);
        return new(published.Count == 0 ? Array.Empty<TickRecord>() : published.ToArray(), ticks, stalled, LiveOwed);
    }

    /// <summary>
    /// The ticks due but not run: the simulation thread does not keep up with the speed (as that thread last reported it,
    /// SimHost.Thread.cs); 0 for the synchronous driver, which runs every due tick.
    /// </summary>
    public int Owed => threaded ? stamp.Owed : LiveOwed;

    int LiveOwed => nextTickTime <= now ? (int)Math.Min(int.MaxValue, Math.Floor((now - nextTickTime) / options.TickInterval) + 1) : 0;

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
        NetTickCheck? sum = null;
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
            sum = check(world, netTick);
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

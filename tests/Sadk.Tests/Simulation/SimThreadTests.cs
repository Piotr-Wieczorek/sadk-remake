using System.Diagnostics;
using Core.Game;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Sadk.Session;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The ticks on a thread of their own, on that thread's own clock (sim-boundary.md §4.3, <see cref="SimHost.StartThread"/>):
/// the test's thread plays the main thread, which takes what has arrived (<see cref="SimHost.Advance"/>) and posts its
/// requests, and never waits for a tick. Where a test needs to know when a tick is due it moves the host's time source
/// itself (<see cref="ManualClock"/>) and waits for the thread to have run what is due (<see cref="SimHost.AwaitIdle"/>);
/// the proofs with whole matches let the thread run flat out against a main thread that comes and goes at random.
/// <para>
/// Paced by the same time, the thread runs the ticks the synchronous driver runs; its session replays on the synchronous
/// driver to the same checksums at every net tick, whatever the main thread did meanwhile; a main thread that stalls does
/// not stall the ticks, and loses no record of them; a save asked for mid-run is the synchronous run's world at that tick;
/// the world refuses the main thread for as long as the simulation thread runs.
/// </para>
/// </summary>
public sealed class SimThreadTests
{
    // a frame's time: 1/60 s with a little jitter, the same series for both hosts
    static IEnumerable<double> Frames(int count)
    {
        var r = new Random(7);
        for (int i = 0; i < count; i++) yield return 1 / 60.0 * (0.8 + 0.4 * r.NextDouble());
    }

    /// <summary>
    /// The offline transport whose gate takes a while before each tick: ticks that last.
    /// </summary>
    sealed class SlowTransport(ICommandTransport inner, int milliseconds) : ICommandTransport
    {
        public void Start(NetTickState state, NetTickCheck checksum) => inner.Start(state, checksum);
        public void Pump(NetTickState state) => inner.Pump(state);
        public SubmitResult Submit(int sender, IGameCommand command) => inner.Submit(sender, command);
        public void TakeGapCommands(NetTickState state, ICollection<ScheduledCommand> into) => inner.TakeGapCommands(state, into);
        public bool CanAdvance(NetTickState state)
        {
            Thread.Sleep(milliseconds);
            return inner.CanAdvance(state);
        }
        public void TakeBoundaryCommands(NetTickState state, ICollection<ScheduledCommand> into) => inner.TakeBoundaryCommands(state, into);
        public void EndNetTick(NetTickState state, NetTickCheck checksum) => inner.EndNetTick(state, checksum);
        public bool Local => inner.Local;
        public string? Waiting => inner.Waiting;
        public string? Hang => inner.Hang;
    }

    static (World World, SimHost Host, ManualClock Clock) Slow(int milliseconds)
    {
        var catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
        var world = new World(catalog, new MatchSetup { Players = new[] { 0, 1 } });
        var clock = new ManualClock();
        return (world, new SimHost(world, new SlowTransport(new OfflineTransport(catalog.Commands), milliseconds), SimKit.Options(clock)), clock);
    }

    // waits, by the real clock, until the condition holds
    static void Until(Func<bool> done, string what, int seconds = 60)
    {
        var watch = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(watch.Elapsed.TotalSeconds < seconds, $"waited {seconds} s for {what}");
            Thread.Sleep(1);
        }
    }

    [Fact]
    public void PacedByTheSameTimeTheThreadRunsTheSynchronousTicks()
    {
        var (syncWorld, sync, _) = SimKit.Offline();
        var (world, threaded, clock) = SimKit.Clocked();
        threaded.StartThread();
        int ticks = 0, syncTicks = 0;
        foreach (double dt in Frames(600))
        {
            syncTicks += sync.Advance(dt, dt).Ticks;
            ticks += SimKit.Frame(threaded, clock, dt).Ticks;
        }
        threaded.StopThread();
        // the thread's clock counts in the time source's ticks: a tick may fall on the other side of the last frame
        Assert.InRange(world.Tick - syncWorld.Tick, -1, 1);
        Assert.Equal(syncTicks + (world.Tick - syncWorld.Tick), ticks);
        int common = Math.Min(sync.Log.Checksums.Count, threaded.Log.Checksums.Count);
        Assert.True(common > 70);
        Assert.Equal(sync.Log.Checksums.Take(common), threaded.Log.Checksums.Take(common));
        while (syncWorld.Tick < world.Tick) sync.Step();
        if (syncWorld.Tick == world.Tick) Assert.Equal(syncWorld.ComputeStateHash(), world.ComputeStateHash());
    }

    /// <summary>
    /// The thread runs the due ticks without a frame; the main thread takes them when it comes, with the clock of the newest
    /// of them carried on to its own moment: the shown tick and the interpolation factor move with simulation time.
    /// </summary>
    [Fact]
    public void TheTicksRunWithoutAFrameAndAreShownByTheirOwnTime()
    {
        var (world, host, clock) = SimKit.Clocked();
        host.StartThread();
        Assert.Equal(-1, host.Clock.Tick);
        // 2.5 tick intervals pass, and no frame: ticks 0, 1 and 2 run
        clock.Advance(SimKit.Interval * 2.5);
        host.AwaitIdle();
        Assert.Equal(2, world.Tick);
        Assert.Equal(-1, host.Clock.Tick);   // nothing taken yet
        var frame = host.Advance(0, 0);
        Assert.Equal(3, frame.Ticks);
        Assert.Equal(new[] { 0, 1, 2 }, frame.Records.Where(r => !r.BetweenTicks).Select(r => r.Tick));
        Assert.True(frame.Records.Take(frame.Records.Count - 1).All(r => r.MoreFollow));
        Assert.False(frame.Records[^1].MoreFollow);
        Assert.Equal(2, host.Clock.Tick);
        Assert.Equal(0.5f, host.Clock.Alpha(true), 3);
        // a quarter interval later the main thread's own clock has carried the time on, whether the thread turned or not
        clock.Advance(SimKit.Interval * 0.25);
        Assert.Equal(0, host.Advance(0, 0).Ticks);
        Assert.Equal(2, host.Clock.Tick);
        Assert.Equal(0.75f, host.Clock.Alpha(true), 3);
        // the next tick is due and runs; until its record is taken the shown tick holds at its end
        clock.Advance(SimKit.Interval * 0.5);
        host.AwaitIdle();
        Assert.Equal(3, world.Tick);
        Assert.Equal(2, host.Clock.Tick);
        var next = host.Advance(0, 0);
        Assert.Equal(1, next.Ticks);
        Assert.Equal(3, host.Clock.Tick);
        Assert.Equal(0.25f, host.Clock.Alpha(true), 3);
        host.StopThread();
    }

    /// <summary>
    /// The thread guard is pinned to the simulation thread for as long as it runs (sim-boundary.md §4.4, §10): every entry
    /// point of the world refuses the main thread, and the facade refuses a live read. What the main thread wants of the
    /// world it posts: a command runs between two ticks on the simulation thread.
    /// </summary>
    [Fact]
    public void TheWorldIsTheSimulationThreadsWhileItsThreadRuns()
    {
        var (world, host, clock) = SimKit.Clocked();
        host.StartThread();
        Assert.True(host.Shown.Sealed);
        Assert.Throws<InvalidOperationException>(() => world.View<IMapView>());
        Assert.Throws<InvalidOperationException>(() => ((IMatchHost)host).World.View<IMapView>());
        SimKit.Frame(host, clock, SimKit.Interval * 3);
        Assert.Throws<InvalidOperationException>(() => world.View<IMapView>());
        Assert.Throws<InvalidOperationException>(() => world.TryGetSystem<SimSystem>(out _));
        Assert.Throws<InvalidOperationException>(() => world.Emit(new WorldBuildEnd()));
        // a command is posted and runs on the simulation thread, between two ticks
        Assert.True(host.Submit(new SetGameSpeed(2)).Queued);
        var ticket = host.Post(new SetGameSpeed(2));
        host.AwaitIdle();
        Assert.True(ticket.IsDone && ticket.Result.Queued);
        Assert.Equal(2, SimKit.OnSimulation(host, w => w.Session.GameSpeed));
        Assert.Equal(2, host.Clock.GameSpeed);
        // the synchronous driver's calls are refused while the thread runs
        Assert.Throws<InvalidOperationException>(() => host.Step());
        Assert.Throws<InvalidOperationException>(() => host.PublishNow());
        // what the main thread may read is the facade's: the fixed values, the shown tick
        Assert.Same(world.Setup, ((IMatchHost)host).World.Setup);
        Assert.Equal(host.Clock.Tick, ((IMatchHost)host).World.Tick);
        // another thread may not call the host
        Exception? refused = null;
        var other = new Thread(() =>
        {
            try { host.Submit(new SetGameSpeed(1)); }
            catch (Exception e) { refused = e; }
        });
        other.Start();
        other.Join();
        Assert.IsType<InvalidOperationException>(refused);
        host.StopThread();
        Assert.Equal(0, world.GuardedThread);
        Assert.False(host.Shown.Sealed);
        Assert.NotNull(world.View<IMapView>());   // every thread's again
        Assert.NotNull(((IMatchHost)host).World.View<IMapView>());
    }

    /// <summary>
    /// A threaded session with commands posted at whatever moment the main thread came, which sometimes waited for the due
    /// ticks and sometimes did not: its log replays on the synchronous host to the same checksums.
    /// </summary>
    [Fact]
    public void AThreadedSessionReplaysToTheSameChecksums()
    {
        var (world, host, clock) = SimKit.Clocked();
        host.StartThread();
        int frame = 0;
        foreach (double dt in Frames(900))
        {
            clock.Advance(dt);
            if (++frame % 5 == 0) host.AwaitIdle();
            host.Advance(dt, dt);
            if (frame % 97 == 0) host.Submit(new SetGameSpeed(frame % 3 + 1));
        }
        host.AwaitIdle();
        var log = host.FinishLog();
        host.StopThread();
        Assert.NotEmpty(log.Commands);
        Assert.True(log.EndTick > 100, $"tick {log.EndTick}");
        Assert.Equal(world.Tick, log.EndTick);
        var result = Replay.Run(world.Catalog, log, SimKit.Options());
        Assert.Equal(log.EndTick, result.EndTick);
        Assert.Empty(result.Mismatches);
        Assert.Equal(log.EndStateHash, result.EndStateHash);
    }

    /// <summary>
    /// Ticks that last: the main thread's frame returns at once with what has arrived, and the due ticks that have not run are
    /// told as owed.
    /// </summary>
    [Fact]
    public void AFrameNeverWaitsForTheDueTicks()
    {
        var (world, host, clock) = Slow(20);
        host.StartThread();
        host.AwaitIdle();
        Assert.Equal(1, host.Advance(0, 0).Ticks);   // tick 0
        clock.Advance(SimKit.Interval * 10);
        host.Advance(0, 0);   // the thread wakes and finds ten ticks due
        Until(() => host.RecordsWaiting > 0, "the first of the ten ticks");
        var watch = Stopwatch.StartNew();
        var frame = host.Advance(0, 0);
        double took = watch.Elapsed.TotalMilliseconds;
        Assert.InRange(frame.Ticks, 1, 9);
        Assert.InRange(frame.Owed, 1, 9);
        Assert.True(took < 10 * 20, $"the frame took {took} ms");
        // the shown tick holds at its end while the next ones are late
        Assert.Equal(1f, host.Clock.Alpha(true));
        host.AwaitIdle();
        var next = host.Advance(0, 0);
        Assert.Equal(10, frame.Ticks + next.Ticks);
        Assert.Equal(0, next.Owed);
        Assert.Equal(10, world.Tick);
        host.StopThread();
    }

    /// <summary>
    /// By the real clock the thread runs the ticks at their rate without a frame, and sleeps between them: its loop turns a
    /// few times per tick, never in a spin.
    /// </summary>
    [Fact]
    public void BetweenTwoTicksTheThreadSleeps()
    {
        var catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
        var world = new World(catalog, new MatchSetup { Players = new[] { 0, 1 } });
        // the real clock, a tick every 50 ms
        var host = new SimHost(world, new OfflineTransport(catalog.Commands), SimKit.Options(0.05));
        host.StartThread();
        var watch = Stopwatch.StartNew();
        Thread.Sleep(600);
        double seconds = watch.Elapsed.TotalSeconds;
        long turns = host.Turns;
        var frame = host.Advance(0, 0);
        host.StopThread();
        // tick 0 at once, then one per interval; a loaded machine may run late, never early
        Assert.InRange(frame.Ticks, 3, (int)(seconds / 0.05) + 2);
        Assert.True(turns <= frame.Ticks * 4 + 8, $"{turns} turns for {frame.Ticks} ticks");
        // the records reach the tick the world stands at, but for a tick that ran between the take and the stop
        Assert.InRange(world.Tick - frame.Records[^1].Tick, 0, 1);
    }

    /// <summary>
    /// The pause is a request: the game stands at once (the due ticks that have not run are dropped), no simulation time
    /// passes while real time does, so the session hangs and drops commands as the original's does; the hold lets no time
    /// pass at all.
    /// </summary>
    [Fact]
    public void ThePauseAndTheHoldAreRequests()
    {
        var (world, host, clock) = Slow(20);
        host.StartThread();
        host.AwaitIdle();
        host.Advance(0, 0);
        clock.Advance(SimKit.Interval * 10);
        host.Advance(0, 0);
        Until(() => host.RecordsWaiting > 0, "the first of the ten ticks");
        host.SetPaused(true);
        Assert.True(host.Paused);
        host.AwaitIdle();
        var frame = host.Advance(0, 0);
        Assert.Equal(0, frame.Owed);
        int stood = world.Tick;
        Assert.InRange(stood, 1, 9);
        // half a second of pause: no tick
        Assert.Equal(0, SimKit.Frame(host, clock, 0.5).Ticks);
        Assert.Equal(stood, world.Tick);
        Assert.False(host.Clock.Hang.IsHanging);
        // commands still run between two ticks
        Assert.True(host.Submit(new SetGameSpeed(2)).Queued);
        host.AwaitIdle();
        host.Advance(0, 0);
        Assert.Equal(2, host.Clock.GameSpeed);
        // past the hang's threshold the session hangs and a command is dropped
        SimKit.Frame(host, clock, host.Options.HangSeconds);
        Assert.Equal(HangReason.NoTick, host.Clock.Hang.Reason);
        Assert.False(host.Submit(new SetGameSpeed(1)).Queued);
        Assert.Equal(stood, world.Tick);
        // the game goes on where it stood
        host.SetPaused(false);
        // an interval of real time at speed 2, and the tick that was due when the pause came
        var on = SimKit.Frame(host, clock, SimKit.Interval);
        Assert.InRange(on.Ticks, 2, 3);
        Assert.False(host.Clock.Hang.IsHanging);
        // the hold: neither simulation nor real time, so no hang however long it lasts; requests are served
        host.SetHeld(true);
        host.AwaitIdle();
        stood = world.Tick;
        Assert.Equal(0, SimKit.Frame(host, clock, host.Options.HangSeconds * 2).Ticks);
        Assert.Equal(stood, world.Tick);
        Assert.False(host.Clock.Hang.IsHanging);
        Assert.True(host.Submit(new SetGameSpeed(1)).Queued);
        host.AwaitIdle();
        host.Advance(0, 0);
        Assert.Equal(1, host.Clock.GameSpeed);
        host.SetHeld(false);
        Assert.InRange(SimKit.Frame(host, clock, SimKit.Interval).Ticks, 1, 2);
        host.StopThread();
    }

    /// <summary>
    /// The owed time is kept up to the clamp (<see cref="SimHostOptions.MaxFrameSeconds"/>); a simulation that cannot keep up
    /// slows the game.
    /// </summary>
    [Fact]
    public void TheOwedTimeIsKeptUpToTheClamp()
    {
        var (world, host, clock) = Slow(5);
        host.StartThread();
        host.AwaitIdle();
        host.Advance(0, 0);
        int fed = 0;
        for (int i = 0; i < 12; i++)
        {
            // 2 s of game time at once, of which the thread runs a few ticks before the next 2 s come
            clock.Advance(2.0);
            fed += 16;
            host.Advance(0, 0);
            Thread.Sleep(12);
        }
        var frame = host.Advance(0, 0);
        Assert.InRange(frame.Owed, 1, (int)(host.Options.MaxFrameSeconds / SimKit.Interval) + 1);
        host.AwaitIdle();
        host.Advance(0, 0);
        Assert.True(world.Tick < fed, $"tick {world.Tick} of {fed} fed");
        host.StopThread();
    }

    /// <summary>
    /// The local time scale is a request to the thread that paces the ticks: the ticks run at that rate, the shown clock
    /// reports the asked scale at once, and a speed command drops it.
    /// </summary>
    [Fact]
    public void TheLocalTimeScaleIsARequest()
    {
        var (world, host, clock) = SimKit.Clocked();
        host.StartThread();
        SimKit.Frame(host, clock, 0);
        host.SetLocalTimeScale(4f);
        Assert.Equal(4f, host.Clock.TimeScale);
        host.AwaitIdle();
        host.Advance(0, 0);
        Assert.Equal(4f, host.LocalTimeScale);
        Assert.Equal(1, host.Clock.GameSpeed);
        // one interval of real time is four of the game's
        Assert.Equal(4, SimKit.Frame(host, clock, SimKit.Interval).Ticks);
        Assert.Equal(4, world.Tick);
        host.Submit(new SetGameSpeed(2));
        host.AwaitIdle();
        host.Advance(0, 0);
        Assert.Null(host.LocalTimeScale);
        Assert.Equal(2f, host.Clock.TimeScale);
        host.StopThread();
    }

    /// <summary>
    /// A main thread that takes nothing does not hold the ticks up, and no record is lost: once the queue is full the further
    /// records wait on the simulation's side, and all of them follow in order when the main thread takes again.
    /// </summary>
    [Fact]
    public void AMainThreadThatTakesNothingLosesNoRecord()
    {
        var catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
        var world = new World(catalog, new MatchSetup { Players = new[] { 0, 1 } });
        var clock = new ManualClock();
        var host = new SimHost(world, new OfflineTransport(catalog.Commands), SimKit.Options(clock) with { RecordQueueLimit = 8 });
        host.StartThread();
        // tick 0, then 40 more become due one by one, and no frame takes them
        for (int i = 0; i < 40; i++)
        {
            clock.Advance(SimKit.Interval);
            host.AwaitIdle();
        }
        Assert.Equal(40, world.Tick);
        Assert.InRange(host.RecordsWaiting, 8, 9);   // the build's record may ride with the first tick's
        Assert.True(host.KeptBack.Records >= 30, $"{host.KeptBack.Records} kept back");
        var taken = new List<TickRecord>();
        taken.AddRange(host.Advance(0, 0).Records);
        Assert.InRange(taken.Count, 8, 9);
        // what was kept back follows at once
        host.AwaitIdle();
        Assert.Equal(0, host.KeptBack.Records);
        taken.AddRange(host.Advance(0, 0).Records);
        var ticks = taken.Where(r => !r.BetweenTicks).ToList();
        Assert.Equal(Enumerable.Range(0, 41), ticks.Select(r => r.Tick));
        Assert.Equal(host.FinishLog().Checksums.Skip(1).Select(c => c.Value), ticks.Where(r => r.Checksum is not null).Select(r => r.Checksum!.Value));
        host.StopThread();
    }

    /// <summary>
    /// The motion arrays after the main thread stood still: while it takes nothing, the waiting records hold an array each
    /// (up to the queue's limit); once it takes again they come back, and when the keep time
    /// (<see cref="SimHostOptions.MotionKeepSeconds"/>) has passed without a need for them the free list keeps no more than
    /// the frames since need, not one array per record that once waited.
    /// </summary>
    [Fact]
    public void AfterAStallTheMotionArraysGoBackToWhatTheFramesNeed()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var clock = new ManualClock();
        const double keep = 20;
        var host = new SimHost(world, new OfflineTransport(world.Catalog.Commands),
            SimKit.Options(clock) with { RecordQueueLimit = 64, MotionKeepSeconds = keep });
        host.StartThread();
        void Frames(int n)
        {
            for (int i = 0; i < n; i++)
            {
                clock.Advance(SimKit.Interval);
                host.AwaitIdle();
                host.Advance(SimKit.Interval, SimKit.Interval);
            }
        }
        Frames(50);
        // the main thread stands still for 200 ticks
        for (int i = 0; i < 200; i++)
        {
            clock.Advance(SimKit.Interval);
            host.AwaitIdle();
        }
        var stalled = host.MotionPool;
        Assert.True(stalled.Out >= 60, $"{stalled.Out} arrays out while the main thread stood still");
        // within the keep time the arrays stay for a need that comes back
        Frames((int)(keep / 2 / SimKit.Interval));
        // the readout is read while the simulation thread is idle: after a frame it still takes the frame's arrays back
        host.AwaitIdle();
        var kept = host.MotionPool;
        Assert.True(kept.Free + kept.Out >= 60, $"{kept.Free} arrays free, {kept.Out} out half the keep time after the stall");
        Frames((int)(keep / SimKit.Interval) + 10);
        host.AwaitIdle();
        var after = host.MotionPool;
        Assert.True(after.Free <= 4, $"{after.Free} arrays free, {after.Out} out after the stall (were {stalled.Out} out)");
        host.StopThread();
    }

    /// <summary>
    /// A larger frame that comes back now and then, many turns of the simulation thread apart but within the keep time
    /// (<see cref="SimHostOptions.MotionKeepSeconds"/>): it finds the arrays the last one used, and after the first the pool
    /// makes none. A pool sized by the most arrays out in the last stretches of 256 turns forgot such a frame (at speed 20 a
    /// stretch lasts about a second) and made its arrays again every time: 55 MB of large arrays a minute on a 1024 x 1024 map
    /// (the maintainer's rig, 2026-12-20).
    /// </summary>
    [Fact]
    public void ALargeFrameNowAndThenFindsItsArraysAgain()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var clock = new ManualClock();
        var host = new SimHost(world, new OfflineTransport(world.Catalog.Commands), SimKit.Options(clock));
        host.StartThread();
        // frames of one tick, and every 24 s of the clock (192 frames, several stretches of 256 turns) one of six
        const int every = 192, large = 6;
        long madeAfterFirst = -1;
        int leastBefore = int.MaxValue;
        for (int frame = 1; frame <= 5 * every; frame++)
        {
            int ticks = frame % every == 0 ? large : 1;
            if (ticks == large && madeAfterFirst >= 0)
            {
                // the readout is read while the simulation thread is idle: the last frame woke it to take its arrays back
                host.AwaitIdle();
                var pool = host.MotionPool;
                leastBefore = Math.Min(leastBefore, pool.Free + pool.Out);
            }
            SimKit.Frame(host, clock, SimKit.Interval * ticks);
            if (ticks == large && madeAfterFirst < 0)
            {
                // the arrays of the first large frame come back two frames later
                SimKit.Frame(host, clock, SimKit.Interval);
                SimKit.Frame(host, clock, SimKit.Interval);
                frame += 2;
                host.AwaitIdle();
                madeAfterFirst = host.MotionPool.Made;
            }
        }
        host.AwaitIdle();
        var end = host.MotionPool;
        host.StopThread();
        Assert.True(leastBefore >= large, $"the pool held {leastBefore} arrays before a frame of {large} ticks");
        Assert.True(end.Made == madeAfterFirst, $"{end.Made - madeAfterFirst} arrays made after the first large frame");
    }

    /// <summary>
    /// The motion arrays over many stretches of turns in which the frames take one tick or several in a fixed round: the
    /// pool (the free arrays and those out) stays as large as the round's largest need. A peak measured anew from nothing at
    /// each stretch's start cut the free list to one array there, and the next larger frame allocated the rest again: at
    /// game speed 20 on a 1024 x 1024 map that was two megabytes of large arrays a second (the maintainer's rig, 2026-12-19).
    /// </summary>
    [Fact]
    public void OverManyStretchesTheMotionPoolKeepsWhatTheFramesNeed()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var clock = new ManualClock();
        var host = new SimHost(world, new OfflineTransport(world.Catalog.Commands), SimKit.Options(clock));
        host.StartThread();
        int[] round = [1, 1, 1, 5, 1, 2, 1];
        int frame = 0;
        int Pool()
        {
            int ticks = round[frame++ % round.Length];
            clock.Advance(SimKit.Interval * ticks);
            host.AwaitIdle();
            host.Advance(SimKit.Interval * ticks, SimKit.Interval);
            host.AwaitIdle();
            var pool = host.MotionPool;
            return pool.Free + pool.Out;
        }
        // two stretches for the measure to hold a whole stretch's peak, then four more watched
        for (int i = 0; i < 2 * 256 + 10; i++) Pool();
        int least = int.MaxValue, most = 0;
        for (int i = 0; i < 4 * 256; i++)
        {
            int pool = Pool();
            least = Math.Min(least, pool);
            most = Math.Max(most, pool);
        }
        host.StopThread();
        Assert.True(most >= 5, $"the pool held at most {most} arrays, the round's largest frame takes 5");
        Assert.True(least >= most - 1, $"the pool fell to {least} arrays where the frames need {most}");
    }

    /// <summary>
    /// A save asked for: the simulation thread captures the world between two ticks, a worker writes the file, and the main
    /// thread is told by a later frame; the capture is the synchronous driver's world at that tick.
    /// </summary>
    [Fact]
    public void ASaveIsCapturedBetweenTwoTicksAndWrittenOffTheThreads()
    {
        var (syncWorld, sync, _) = SimKit.Offline();
        var (world, host, clock) = SimKit.Clocked();
        string folder = Path.Combine(Path.GetTempPath(), "sadk-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            host.StartThread();
            SimKit.Frame(host, clock, SimKit.Interval * 12);
            SaveTicket? told = null;
            string path = Path.Combine(folder, "threaded.aav");
            var ticket = host.RequestSave(path, null, t => told = t);
            // the thread may have captured it already; the main thread is told by a frame only
            Assert.Null(told);
            host.AwaitIdle();
            Assert.True(ticket.IsCaptured);
            Assert.Null(ticket.Error);
            Assert.Equal(12, ticket.Tick);
            Assert.Equal(12, ticket.Net.Tick);
            // the ticks go on while the file is written; the main thread is told by a frame after it stands
            SimKit.Frame(host, clock, SimKit.Interval * 3);
            Until(() => ticket.IsDone, "the save's file");
            if (told is null) host.Advance(0, 0);
            Assert.Same(ticket, told);
            Assert.Null(ticket.Error);
            Assert.Equal(15, world.Tick);
            Assert.Equal(ticket.Bytes, SaveGame.ReadPlain(path));
            // the synchronous driver's save at that tick is the same world: the bytes differ in the logic record's three
            // floats of the driver's timing at most (the last frame's delta, the accumulated time)
            sync.Step(13);
            Assert.Equal(12, syncWorld.Tick);
            var theirs = sync.Save();
            Assert.Equal(theirs.Length, ticket.Bytes!.Length);
            int differing = 0;
            for (int i = 0; i < theirs.Length; i++)
                if (theirs[i] != ticket.Bytes[i]) differing++;
            Assert.InRange(differing, 0, 12);
            Assert.Equal(syncWorld.ComputeStateHash(), SimKit.OnSimulation(sync, w => w.ComputeStateHash()));
            // the waiting form, for tools and tests: the world three ticks on
            Assert.Equal(theirs.Length, host.Save().Length);
            host.StopThread();
        }
        finally
        {
            host.StopThread();
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// An exception on the simulation thread ends its loop and is thrown again by the main thread's next frame.
    /// </summary>
    [Fact]
    public void WhatTheSimulationThreadThrowsTheNextFrameThrows()
    {
        var (_, host, clock) = SimKit.Clocked();
        host.StartThread();
        SimKit.Frame(host, clock, SimKit.Interval);
        host.Ask(Sadk.Engine.Simulation.ReadModel.WorldQuery.Of<int>(_ => throw new FormatException("a question that throws")));
        var thrown = Assert.ThrowsAny<Exception>(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                host.Advance(0, 0);
                Thread.Sleep(1);
            }
        });
        Assert.IsType<FormatException>(thrown);
        host.StopThread();
    }

    // ── whole matches on the free-running thread ─────────────────────────

    static World Build(string map, bool scripted) => scripted ? MatchKit.BuildScripted(MatchKit.Map(map)) : MatchKit.Build(MatchKit.Map(map));

    // a host whose simulation thread runs by a clock 400 times faster than the real one, and sleeps a millisecond at most
    // (2.5 ticks of that clock): the ticks run flat out
    static SimHost Fast(World w, int queue = 256) =>
        new(w, new OfflineTransport(w.Catalog.Commands), SimKit.Options(w.System<VillageSystem>().GameConfig.GameSpeed) with
        {
            Timestamp = () => Stopwatch.GetTimestamp() * 400, RecordQueueLimit = queue, LongestSleepMilliseconds = 1,
        });

    // the synchronous driver fed a session's log: its checks at every net tick, its world at the log's end (with the commands that
    // ran between ticks after the last one, as Replay.Run: the log's end state hash was taken after them)
    static (World World, SimHost Host) Replayed(string map, bool scripted, CommandLog log, int? until = null)
    {
        var world = Build(map, scripted);
        var host = new SimHost(world, new ReplayTransport(log), SimKit.Options(world.System<VillageSystem>().GameConfig.GameSpeed));
        int end = until ?? log.EndTick;
        while (world.Tick < end) Assert.Equal(1, host.Step().Ticks);
        if (until is null) host.Flush();
        return (world, host);
    }

    /// <summary>
    /// The round's proof (sim-boundary.md §4.3): a free game with its computer players, and a campaign map with its map
    /// script, on the free-running simulation thread, against a main thread that takes the records and posts commands at
    /// random times. Replayed from its command log, the synchronous driver gives the same checksum at every net tick and the
    /// same world at the end; and the main thread got every tick's record, in order.
    /// </summary>
    [Heavy]
    [Theory]
    [InlineData("MP_2P_steinfjord", false, 2500)]
    [InlineData("C01", true, 1500)]
    public void AFreeRunningMatchReplaysToTheSynchronousChecksums(string map, bool scripted, int ticks)
    {
        if (!MatchKit.Available) return;
        var world = Build(map, scripted);
        var host = Fast(world);
        host.MirrorGrids();
        host.StartThread();
        var r = new Random(3);
        var seen = new List<int>();
        int posted = 0;
        var watch = Stopwatch.StartNew();
        // Until the ticks are run and enough commands are posted: a fast simulation thread reaches the ticks in fewer
        // turns of this loop than the random posts need.
        while (host.Clock.Tick < ticks || posted <= 3)
        {
            Assert.True(watch.Elapsed.TotalMinutes < 10, $"tick {host.Clock.Tick} after ten minutes");
            if (r.Next(4) == 0) Thread.Sleep(r.Next(0, 6));
            foreach (var record in host.Advance(0, 0).Records)
                if (!record.BetweenTicks) seen.Add(record.Tick);
            if (r.Next(40) == 0)
            {
                host.Post(new SetGameSpeed(r.Next(1, 4)), force: true);
                posted++;
            }
        }
        var log = host.FinishLog();
        host.StopThread();
        Assert.True(posted > 3, $"{posted} commands posted");
        Assert.True(log.Commands.Count(c => c.Command is SetGameSpeed) >= posted - 1);
        Assert.Equal(Enumerable.Range(0, seen.Count), seen);
        Assert.True(log.EndTick >= ticks);
        var (again, sync) = Replayed(map, scripted, log);
        Assert.Equal(log.Checksums, sync.Log.Checksums);
        Assert.Equal(log.EndStateHash, again.ComputeStateHash());
        // the world the thread left, a few ticks on, is the replay's at that tick
        while (again.Tick < world.Tick) sync.Step();
        Assert.Equal(world.ComputeStateHash(), again.ComputeStateHash());
    }

    /// <summary>
    /// A main thread that stalls for seconds does not stall the ticks, and what waits for it stays small: beyond the queue's
    /// bound the records are kept back with one motion sample per entity at most. When it comes back it gets every record,
    /// every event and every grid change, and each figure's newest position.
    /// </summary>
    [Heavy]
    [Fact]
    public void AStalledMainThreadDoesNotStallTheMatch()
    {
        if (!MatchKit.Available) return;
        const string map = "MP_2P_steinfjord";
        var world = Build(map, false);
        var host = Fast(world, queue: 32);
        var mirror = host.MirrorGrids();
        host.StartThread();
        var taken = new List<(int Tick, bool Between, int Events, NetTickCheck? Checksum)>();
        var last = new Dictionary<long, MotionSample>();
        void Take()
        {
            foreach (var record in host.Advance(0, 0).Records)
            {
                taken.Add((record.Tick, record.BetweenTicks, record.Events.Length, record.Checksum));
                foreach (var m in record.Motion.Span) last[m.Id.Value] = m;
            }
        }
        while (host.Clock.Tick < 300)
        {
            Take();
            Thread.Sleep(1);
        }
        // the stall: three seconds without a frame
        int before = host.Clock.Tick;
        Thread.Sleep(3000);
        Assert.InRange(host.RecordsWaiting, 1, 34);
        var kept = host.KeptBack;
        Assert.True(kept.Records > 200, $"{kept.Records} records kept back in three seconds");
        Assert.True(kept.MotionSamples < 400, $"{kept.MotionSamples} motion samples kept back");
        // back again: everything follows within a few frames
        Take();
        Until(() => { Take(); return host.KeptBack.Records == 0 && host.RecordsWaiting == 0; }, "the kept-back records");
        Assert.True(host.Clock.Tick > before + 200, $"tick {before} before the stall, {host.Clock.Tick} after");
        var log = host.FinishLog();
        Take();
        host.StopThread();
        // the synchronous driver over the same session: the same records, and each entity's newest sample
        var again = Build(map, false);
        var sync = new SimHost(again, new ReplayTransport(log), SimKit.Options(again.System<VillageSystem>().GameConfig.GameSpeed));
        var expected = new List<(int Tick, bool Between, int Events, NetTickCheck? Checksum)>();
        var expectedLast = new Dictionary<long, MotionSample>();
        int end = taken[^1].Tick;
        while (again.Tick < end)
            foreach (var record in sync.Step().Records)
            {
                expected.Add((record.Tick, record.BetweenTicks, record.Events.Length, record.Checksum));
                foreach (var m in record.Motion.Span) expectedLast[m.Id.Value] = m;
            }
        Assert.Equal(expected, taken.Take(expected.Count));
        Assert.Equal(expected.Count, taken.Count);
        Assert.Equal(expectedLast.Count, last.Count);
        foreach (var (id, sample) in expectedLast) Assert.Equal(sample, last[id]);
        // the grid mirror, fed the taken records' patches, is the grids of the world at the last taken record: the replay's,
        // since the thread may have run a tick more between the last take and its stop, whose record the stop discards
        Assert.Equal(end, again.Tick);
        var grids = world.Catalog.Grids.Select(t => (Sadk.Engine.Simulation.ReadModel.PublishedGrid)Activator.CreateInstance(t, nonPublic: true)!).ToList();
        foreach (var grid in grids)
        {
            var (w, h) = grid.Size(again);
            var live = new byte[w * h * grid.ElementBytes];
            for (int p = 0; p < (grid.PerPlayer ? MatchSetup.SlotCount : 1); p++)
            {
                grid.Copy(again, new GridRect(0, 0, w - 1, h - 1), grid.PerPlayer ? p : -1, live);
                Assert.True(live.AsSpan().SequenceEqual(mirror.Values<byte>(grid.Layer, grid.PerPlayer ? p : -1)), $"{grid.Layer} of player {p}");
            }
        }
    }

    /// <summary>
    /// A save asked for in the middle of a free-running match loads to the state the synchronous run's save at that tick loads
    /// to.
    /// </summary>
    [Heavy]
    [Theory]
    [InlineData("MP_2P_steinfjord", false)]
    [InlineData("C01", true)]
    public void ASaveAskedForMidRunIsTheSynchronousRunsSave(string map, bool scripted)
    {
        if (!MatchKit.Available) return;
        var world = Build(map, scripted);
        var host = Fast(world);
        host.StartThread();
        SaveTicket? ticket = null;
        var watch = Stopwatch.StartNew();
        while (ticket is not { IsCaptured: true } || host.Clock.Tick < ticket.Tick + 50)
        {
            Assert.True(watch.Elapsed.TotalMinutes < 10, $"tick {host.Clock.Tick} after ten minutes");
            host.Advance(0, 0);
            if (ticket is null && host.Clock.Tick > 700) ticket = host.RequestSave(null);
            Thread.Sleep(1);
        }
        var log = host.FinishLog();
        host.StopThread();
        Assert.Null(ticket.Error);
        Assert.True(ticket.Tick > 700);
        var (_, sync) = Replayed(map, scripted, log, until: ticket.Tick);
        Assert.Equal(ticket.Net, sync.Net);
        var catalog = MatchKit.Catalog();
        var mine = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(ticket.Bytes!, MatchKit.Registry));
        var theirs = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(sync.Save(), MatchKit.Registry));
        Assert.Equal(ticket.Tick, mine.Tick);
        Assert.Equal(theirs.ComputeStateHash(), mine.ComputeStateHash());
        Assert.Equal(theirs.ComputeStateHash(), mine.ComputeStateHash());
    }
}

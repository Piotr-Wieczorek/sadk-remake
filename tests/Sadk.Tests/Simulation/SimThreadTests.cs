using Core.Game;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Sadk.Session;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The ticks on a thread of their own (sim-boundary.md §4.3, <see cref="SimHost.StartThread"/>): the test's thread plays the
/// main thread's frame (<see cref="SimHost.Advance"/>, then the drawing between <see cref="SimHost.BeginDraw"/> and
/// <see cref="SimHost.EndDraw"/>, while which the simulation thread runs the due ticks). Fed the same frames and drawings as
/// long as their ticks (<see cref="SimHost.AwaitTicks"/>), the threaded host runs the same ticks as the synchronous one, one
/// frame later; a drawing that ends first leaves the rest owed to the next, and the ticks that ran are the synchronous host's
/// whatever the drawings' lengths; its session replays to the same checksums; the world refuses the main thread while the
/// simulation thread holds it.
/// </summary>
public sealed class SimThreadTests
{
    // a frame's time: 1/60 s with a little jitter, the same series for both hosts
    static IEnumerable<double> Frames(int count)
    {
        var r = new Random(7);
        for (int i = 0; i < count; i++) yield return 1 / 60.0 * (0.8 + 0.4 * r.NextDouble());
    }

    // a frame whose drawing lasts as long as its ticks
    static void Frame(SimHost host, double seconds)
    {
        host.Advance(seconds, seconds);
        host.BeginDraw();
        host.AwaitTicks();
    }

    /// <summary>
    /// The offline transport whose gate takes a while before each tick: ticks that last.
    /// </summary>
    sealed class SlowTransport(ICommandTransport inner, int milliseconds) : ICommandTransport
    {
        public void Start(NetTickState state, uint checksum) => inner.Start(state, checksum);
        public void Pump(NetTickState state) => inner.Pump(state);
        public SubmitResult Submit(int sender, IGameCommand command) => inner.Submit(sender, command);
        public void TakeGapCommands(NetTickState state, ICollection<ScheduledCommand> into) => inner.TakeGapCommands(state, into);
        public bool CanAdvance(NetTickState state)
        {
            Thread.Sleep(milliseconds);
            return inner.CanAdvance(state);
        }
        public void TakeBoundaryCommands(NetTickState state, ICollection<ScheduledCommand> into) => inner.TakeBoundaryCommands(state, into);
        public void EndNetTick(NetTickState state, uint checksum) => inner.EndNetTick(state, checksum);
        public bool Local => inner.Local;
        public string? Waiting => inner.Waiting;
        public string? Hang => inner.Hang;
    }

    static (World World, SimHost Host) Slow(int milliseconds)
    {
        var catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
        var world = new World(catalog, new MatchSetup { Players = new[] { 0, 1 } });
        return (world, new SimHost(world, new SlowTransport(new OfflineTransport(catalog.Commands), milliseconds), SimKit.Options()));
    }

    [Fact]
    public void FedTheSameFramesTheThreadRunsTheSameTicks()
    {
        var (syncWorld, sync, _) = SimKit.Offline();
        var (world, threaded, _) = SimKit.Offline();
        threaded.StartThread();
        foreach (double dt in Frames(600))
        {
            sync.Advance(dt, dt);
            Frame(threaded, dt);
        }
        // the threaded host has run its last frame's ticks while that frame was drawn
        Assert.Equal(syncWorld.Tick, world.Tick);
        Assert.Equal(sync.Log.Checksums, threaded.Log.Checksums);
        Assert.Equal(sync.Save(), threaded.Save());
        threaded.StopThread();
    }

    /// <summary>
    /// A frame's ticks are handed over with the next frame, with the clock as they left it: the shown tick and its interpolation
    /// factor stay a pair.
    /// </summary>
    [Fact]
    public void TheTicksOfAFrameAreShownWithTheNext()
    {
        var (world, host, _) = SimKit.Offline();
        host.StartThread();
        var first = host.Advance(0, 0);
        Assert.Equal(1, first.Ticks);   // tick 0, in the first frame
        host.BeginDraw();
        host.AwaitTicks();
        var second = host.Advance(SimKit.Interval * 2.5, 0.1);
        Assert.Equal(0, second.Ticks);   // the first frame was fed no time
        host.BeginDraw();
        host.AwaitTicks();
        Assert.Equal(2, world.Tick);
        var third = host.Advance(0, 0.1);
        Assert.Equal(2, third.Ticks);
        Assert.Equal(2, host.Clock.Tick);
        Assert.Equal(0.5f, host.Clock.Alpha(true), 3);
        host.StopThread();
    }

    [Fact]
    public void AFrameThatIsNotDrawnRunsItsTicksInTheNextAdvance()
    {
        var (world, host, _) = SimKit.Offline();
        host.StartThread();
        host.Advance(0, 0);
        host.BeginDraw();
        host.AwaitTicks();
        host.Advance(SimKit.Interval * 4, 0.5);
        // no drawing: the next frame runs the time itself
        var frame = host.Advance(0, 0);
        Assert.Equal(4, frame.Ticks);
        Assert.Equal(4, world.Tick);
        host.StopThread();
    }

    /// <summary>
    /// The thread guard follows the handoff: while the frame is drawn the world is the simulation thread's, and every entry
    /// point refuses the main thread; a command submitted then waits for the ticks and runs in the gap after them.
    /// </summary>
    [Fact]
    public void TheWorldIsTheSimulationThreadsWhileTheFrameIsDrawn()
    {
        var (world, host, _) = SimKit.Offline();
        host.StartThread();
        host.Advance(0, 0);
        host.BeginDraw();
        host.AwaitTicks();
        host.Advance(SimKit.Interval * 3, 0.1);
        host.BeginDraw();
        Assert.Throws<InvalidOperationException>(() => world.View<IMapView>());
        Assert.Throws<InvalidOperationException>(() => world.TryGetSystem<SimSystem>(out _));
        Assert.Throws<InvalidOperationException>(() => world.Emit(new WorldBuildEnd()));
        // the host takes the world back at the next tick boundary, then runs the command at once
        Assert.True(host.Submit(new SetGameSpeed(2)).Queued);
        Assert.InRange(world.Tick, 1, 3);
        Assert.Equal(2, world.Session.GameSpeed);
        Assert.NotNull(world.View<IMapView>());   // the main thread's again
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
    }

    /// <summary>
    /// A threaded session with commands at whatever frame they came: its log replays on the synchronous host to the same
    /// checksums.
    /// </summary>
    [Fact]
    public void AThreadedSessionReplaysToTheSameChecksums()
    {
        var (world, host, _) = SimKit.Offline();
        host.StartThread();
        int frame = 0;
        foreach (double dt in Frames(900))
        {
            host.Advance(dt, dt);
            if (++frame % 97 == 0) host.Submit(new SetGameSpeed(frame % 3 + 1));
            host.BeginDraw();
            // drawings of every length: some end before their ticks, which run in the next
            if (frame % 5 == 0) host.AwaitTicks();
            else host.EndDraw();
        }
        host.Advance(0, 0);
        var log = host.FinishLog();
        host.StopThread();
        Assert.NotEmpty(log.Commands);
        var result = Replay.Run(world.Catalog, log, SimKit.Options());
        Assert.Equal(log.EndTick, result.EndTick);
        Assert.Empty(result.Mismatches);
        Assert.Equal(log.EndChecksum, result.EndChecksum);
    }

    /// <summary>
    /// A drawing that ends before its ticks: the main thread takes the world back at the next tick boundary (after at least
    /// the drawing's first tick), the rest is owed and runs in the next drawing; the frame waits for one tick, not for all.
    /// </summary>
    [Fact]
    public void ADrawingThatEndsFirstOwesItsTicksToTheNext()
    {
        var (world, host) = Slow(20);
        host.StartThread();
        host.Advance(0, 0);
        host.BeginDraw();
        host.AwaitTicks();
        host.Advance(SimKit.Interval * 10, 0.1);
        host.BeginDraw();
        Thread.Sleep(30);
        double waited = host.EndDraw();
        var frame = host.Advance(0, 0);
        Assert.InRange(frame.Ticks, 1, 9);
        Assert.Equal(10, frame.Ticks + frame.Owed);
        Assert.True(waited < 10 * 20, $"waited {waited} ms");
        // the owed ticks run in the next drawing; the clock holds at the last tick that ran
        Assert.Equal(1f, host.Clock.Alpha(true));
        host.BeginDraw();
        host.AwaitTicks();
        var next = host.Advance(0, 0);
        Assert.Equal(frame.Owed, next.Ticks);
        Assert.Equal(0, next.Owed);
        Assert.Equal(10, world.Tick);
        host.StopThread();
    }

    /// <summary>
    /// An offline pause drops the owed ticks: the game stands at once.
    /// </summary>
    [Fact]
    public void APauseDropsTheOwedTicks()
    {
        var (world, host) = Slow(20);
        host.StartThread();
        host.Advance(0, 0);
        host.BeginDraw();
        host.AwaitTicks();
        host.Advance(SimKit.Interval * 10, 0.1);
        host.BeginDraw();
        host.EndDraw();
        var frame = host.Advance(0, 0.1);
        Assert.True(frame.Owed > 0);
        int stood = world.Tick;
        host.DropOwed();
        host.BeginDraw();
        host.AwaitTicks();
        var paused = host.Advance(0, 0.1);
        Assert.Equal(0, paused.Ticks);
        Assert.Equal(0, paused.Owed);
        Assert.Equal(stood, world.Tick);
        host.StopThread();
    }

    /// <summary>
    /// The owed time is kept up to the clamp (<see cref="SimHostOptions.MaxFrameSeconds"/>); a simulation that cannot keep up
    /// slows the game.
    /// </summary>
    [Fact]
    public void TheOwedTimeIsKeptUpToTheClamp()
    {
        var (world, host) = Slow(5);
        host.StartThread();
        host.Advance(0, 0);
        host.BeginDraw();
        host.AwaitTicks();
        int fed = 0;
        for (int i = 0; i < 12; i++)
        {
            // 2 s of game time a frame, drawings far shorter than its 16 ticks
            host.Advance(2.0, 0.05);
            fed += 16;
            host.BeginDraw();
            host.EndDraw();
        }
        var frame = host.Advance(0, 0);
        Assert.InRange(frame.Owed, 1, (int)(host.Options.MaxFrameSeconds / SimKit.Interval) + 1);
        host.BeginDraw();
        host.AwaitTicks();
        host.Advance(0, 0);
        Assert.True(world.Tick < fed, $"tick {world.Tick} of {fed} fed");
        host.StopThread();
    }

    /// <summary>
    /// However the drawings cut the ticks (the main thread taking the world back at any boundary), the ticks that ran are the
    /// synchronous host's: the same checksums at the same net ticks, the same save at the same tick.
    /// </summary>
    [Fact]
    public void DrawingsOfAnyLengthRunTheSynchronousTicks()
    {
        var (world, host) = Slow(1);
        host.StartThread();
        var r = new Random(11);
        int frame = 0;
        foreach (double dt in Frames(400))
        {
            host.Advance(dt * 20, dt);
            if (++frame % 53 == 0) host.Submit(new SetGameSpeed(frame % 3 + 1));
            host.BeginDraw();
            Thread.Sleep(r.Next(0, 4));
            host.EndDraw();
        }
        host.Advance(0, 0);
        var log = host.FinishLog();
        host.StopThread();
        Assert.True(world.Tick > 100, $"tick {world.Tick}");
        // the synchronous host, fed the session's commands at their ticks and gaps, gives every checksum and the end
        var result = Replay.Run(world.Catalog, log, SimKit.Options());
        Assert.Equal(log.EndTick, result.EndTick);
        Assert.Empty(result.Mismatches);
        Assert.Equal(log.EndChecksum, result.EndChecksum);
    }

    /// <summary>
    /// Matches with their computer players and a campaign map with its map script, the ticks on the simulation thread: the same
    /// checksums as the synchronous host fed the same frames.
    /// </summary>
    [Heavy]
    [Theory]
    [InlineData("MP_2P_steinfjord", false)]
    [InlineData("C01", true)]
    public void AMatchGivesTheSameChecksumsOnTheThread(string map, bool scripted)
    {
        if (!MatchKit.Available) return;
        World Build() => scripted ? MatchKit.BuildScripted(MatchKit.Map(map)) : MatchKit.Build(MatchKit.Map(map));
        SimHost Host(World w) =>
            new(w, new OfflineTransport(w.Catalog.Commands), SimKit.Options(w.System<VillageSystem>().GameConfig.GameSpeed));
        var sync = Host(Build());
        var threaded = Host(Build());
        threaded.StartThread();
        foreach (double dt in Frames(6000))
        {
            sync.Advance(dt, dt);
            Frame(threaded, dt);
        }
        Assert.True(sync.World.Tick > 400);
        Assert.Equal(sync.World.Tick, threaded.World.Tick);
        Assert.Equal(sync.Log.Checksums, threaded.Log.Checksums);
        threaded.StopThread();
    }

    /// <summary>
    /// A match with its computer players at speed 1 and 20, the ticks on the simulation thread cut by drawings of random
    /// length (the main thread taking the world back at any tick boundary, the rest owed): the ticks that ran give the
    /// checksums the synchronous host gives at the same net ticks, and the same world at the same tick.
    /// </summary>
    [Heavy]
    [Theory]
    [InlineData("MP_2P_steinfjord", 1)]
    [InlineData("MP_2P_steinfjord", 20)]
    public void DrawingsOfAnyLengthGiveAMatchTheSynchronousChecksums(string map, int speed)
    {
        if (!MatchKit.Available) return;
        SimHost Host(World w) =>
            new(w, new OfflineTransport(w.Catalog.Commands), SimKit.Options(w.System<VillageSystem>().GameConfig.GameSpeed));
        var sync = Host(MatchKit.Build(MatchKit.Map(map)));
        var threaded = Host(MatchKit.Build(MatchKit.Map(map)));
        Assert.True(sync.Submit(new SetGameSpeed(speed), force: true).Queued);
        Assert.True(threaded.Submit(new SetGameSpeed(speed), force: true).Queued);
        threaded.StartThread();
        var r = new Random(5);
        int owed = 0;
        foreach (double dt in Frames(speed == 1 ? 3000 : 600))
        {
            owed += threaded.Advance(dt * speed, dt).Owed;
            threaded.BeginDraw();
            if (r.Next(3) == 0) Thread.Sleep(r.Next(0, 3));
            threaded.EndDraw();
        }
        owed += threaded.Advance(0, 0).Owed;
        int end = threaded.World.Tick;
        threaded.StopThread();
        while (sync.World.Tick < end) Assert.Equal(1, sync.Step().Ticks);
        Assert.True(end > 400, $"tick {end}");
        Assert.Equal(sync.Log.Checksums, threaded.Log.Checksums);
        Assert.Equal(sync.World.ComputeChecksum(), threaded.World.ComputeChecksum());
        if (speed == 20) Assert.True(owed > 0, "no drawing ended before its ticks");
    }
}

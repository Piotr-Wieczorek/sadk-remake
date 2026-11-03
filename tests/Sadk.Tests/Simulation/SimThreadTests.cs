using Core.Game;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Sadk.Session;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The ticks on a thread of their own (sim-boundary.md §4.3, <see cref="SimHost.StartThread"/>): the test's thread plays the
/// main thread's frame (<see cref="SimHost.Advance"/>, then the drawing between <see cref="SimHost.BeginDraw"/> and
/// <see cref="SimHost.EndDraw"/>, while which the simulation thread runs the frame's ticks). Fed the same frames, the
/// threaded host runs the same ticks as the synchronous one, one frame later; its session replays to the same checksums;
/// the world refuses the main thread while the simulation thread holds it.
/// </summary>
public sealed class SimThreadTests
{
    // a frame's time: 1/60 s with a little jitter, the same series for both hosts
    static IEnumerable<double> Frames(int count)
    {
        var r = new Random(7);
        for (int i = 0; i < count; i++) yield return 1 / 60.0 * (0.8 + 0.4 * r.NextDouble());
    }

    static void Frame(SimHost host, double seconds)
    {
        host.Advance(seconds, seconds);
        host.BeginDraw();
        host.EndDraw();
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
        host.EndDraw();
        var second = host.Advance(SimKit.Interval * 2.5, 0.1);
        Assert.Equal(0, second.Ticks);   // the first frame was fed no time
        host.BeginDraw();
        host.EndDraw();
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
        host.EndDraw();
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
        host.EndDraw();
        host.Advance(SimKit.Interval * 3, 0.1);
        host.BeginDraw();
        Assert.Throws<InvalidOperationException>(() => world.View<IMapView>());
        Assert.Throws<InvalidOperationException>(() => world.TryGetSystem<SimSystem>(out _));
        Assert.Throws<InvalidOperationException>(() => world.Emit(new WorldBuildEnd()));
        // the host waits for the ticks, then runs the command at once
        Assert.True(host.Submit(new SetGameSpeed(2)).Queued);
        Assert.Equal(3, world.Tick);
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
            host.EndDraw();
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
}

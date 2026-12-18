using Core.Game;
using Sadk.Engine.Simulation;
using Sadk.Session;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The original's offline pause (logic-core.md §3.1, §3.2; ingame-ui.md §3.3.3): only in a local session with the game
/// screen open and no cinematic; the speed scale kept and given back at least 1; while paused the driver gets no simulation
/// time and the real time, so no tick runs, commands run at once for 2 s and are dropped afterwards; a replay of such a
/// session reaches the same state.
/// </summary>
public sealed class PauseTests
{
    [Fact]
    public void ThePauseKeyActsOnlyInALocalSessionWithItsScreenOpenAndNoCinematic()
    {
        var (_, offline, _) = SimKit.Offline();
        Assert.True(LocalPause.Allowed(offline, screenOpen: true, cinematicOpen: false));
        Assert.False(LocalPause.Allowed(offline, screenOpen: false, cinematicOpen: false));
        Assert.False(LocalPause.Allowed(offline, screenOpen: true, cinematicOpen: true));
        Assert.False(LocalPause.Allowed(null, screenOpen: true, cinematicOpen: false));
        var catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
        var network = new SimHost(new World(catalog, new MatchSetup { Players = new[] { 0 } }), new ScriptedTransport { Local = false }, SimKit.Options());
        Assert.False(LocalPause.Allowed(network, screenOpen: true, cinematicOpen: false));
    }

    [Theory]
    [InlineData(2f, 2f)]
    [InlineData(3f, 3f)]
    [InlineData(0f, 1f)]      // the options panel had stopped the game: back at 1
    [InlineData(0.5f, 1f)]    // a cinematic's blend
    public void UnpausingGivesBackTheKeptScaleAtLeastOne(float kept, float restored)
    {
        var pause = new LocalPause();
        pause.Pause(kept);
        Assert.True(pause.Paused);
        Assert.Equal(kept, pause.SavedScale);
        Assert.Equal(restored, pause.Resume());
        Assert.False(pause.Paused);
    }

    [Fact]
    public void APausedFrameFeedsNoSimulationTime()
    {
        Assert.Equal(0, LocalPause.SimSeconds(paused: true, 0.25));
        Assert.Equal(0.25, LocalPause.SimSeconds(paused: false, 0.25));
    }

    /// <summary>
    /// A paused frame of the driver: no simulation seconds, the real ones.
    /// </summary>
    static FrameTicks Paused(SimHost host, double real) => host.Advance(LocalPause.SimSeconds(true, real * host.Clock.TimeScale), real);

    [Fact]
    public void WhilePausedCommandsRunAtOnceForTwoSecondsThenTheSessionHangsAndDropsThem()
    {
        var (world, host, _) = SimKit.Offline();
        host.Advance(0.25, 0.25);                                     // ticks 0..2
        Assert.Equal(2, world.Tick);
        for (int i = 0; i < 6; i++) Assert.Equal(0, Paused(host, 0.25).Ticks);   // 1.5 s paused
        Assert.False(host.Hang.IsHanging);
        Assert.True(host.Submit(new Note(7)).Queued);
        Assert.Equal("note 7 at 2 from 0", world.System<Recorder>().Journal[^1]);  // at once, while paused
        Assert.Contains(SimKit.Events(Paused(host, 0.25).Records), e => e is Noted { Value: 7 });
        Paused(host, 0.25);                                           // 2.0 s: not yet more than 2
        Assert.False(host.Hang.IsHanging);
        Paused(host, 0.25);                                           // 2.25 s
        Assert.Equal(HangReason.NoTick, host.Hang.Reason);
        var dropped = host.Submit(new Note(8));
        Assert.False(dropped.Queued);
        Assert.DoesNotContain(world.System<Recorder>().Journal, l => l.StartsWith("note 8", StringComparison.Ordinal));
        Assert.Equal(2, world.Tick);
        // unpaused: the next tick runs with the next frame's time, and the hang ends with it
        Assert.Equal(1, host.Advance(SimKit.Interval, SimKit.Interval).Ticks);
        Assert.False(host.Hang.IsHanging);
        Assert.True(host.Submit(new Note(9)).Queued);
        Assert.Equal(new[] { "note 7 at 2 from 0", "note 9 at 3 from 0" }, world.System<Recorder>().Journal.Where(l => l.StartsWith("note", StringComparison.Ordinal)));
        Assert.Equal(new[] { (2, 7), (3, 9) }, host.Log.Commands.Select(c => (c.Tick, ((Note)c.Command).Value)));
    }

    [Fact]
    public void CommandsSubmittedOneByOneMakeOneRecordOfTheirGap()
    {
        var (_, host, _) = SimKit.Offline();
        host.Advance(0, 0);
        host.Submit(new Note(1));
        host.Submit(new SetDefenseFactor(0.6f));
        host.Submit(new Note(2));
        var gap = Assert.Single(host.Advance(0, 0).Records);
        Assert.True(gap.BetweenTicks);
        Assert.Equal(5, gap.Events.Length);                           // Noted, Resolved, Resolved, Noted, Resolved
    }

    [Fact]
    public void ASessionWithPausesReplaysToTheSameState()
    {
        var (world, host, _) = SimKit.Offline();
        var frames = new Random(3);
        bool paused = false;
        for (int f = 0; f < 300; f++)
        {
            if (f == 50 || f == 230) paused = true;                   // the pause key
            if (f == 190 || f == 270) paused = false;
            if (f == 60) host.Submit(new Note(1));                    // within 2 s of the pause: runs at once
            if (f == 61) host.Submit(new SetDefenseFactor(0.4f));
            if (f == 170) host.Submit(new Note(2));                   // more than 2 s paused (120 frames of 0.02 s or more): dropped
            if (f == 200) host.Submit(new SetGameSpeed(2));
            if (f == 235) host.Submit(new Note(3));
            double real = 0.02 + frames.NextDouble() * 0.02;
            host.Advance(LocalPause.SimSeconds(paused, real * host.Clock.TimeScale), real);
        }
        var log = host.FinishLog();
        Assert.DoesNotContain(log.Commands, c => c.Command is Note { Value: 2 });
        Assert.Contains(log.Commands, c => c.Command is Note { Value: 3 });
        var stream = new MemoryStream();
        log.Write(stream, world.Catalog.Commands);
        var catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
        var result = Replay.Run(catalog, CommandLog.Read(stream.ToArray(), catalog.Commands), SimKit.Options());
        Assert.True(result.Matches, string.Join("; ", result.Mismatches));
        Assert.Equal(log.EndStateHash, result.EndStateHash);
    }
}

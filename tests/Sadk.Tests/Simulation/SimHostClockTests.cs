using Core.Game;
using Sadk.Engine.Simulation;
using Sadk.Session;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The tick driver's clock against the original's (logic-core.md §3.1): fed the scaled frame time, one tick per interval
/// that is due, all due ticks in one frame, a frame over 5 s as one interval, the accumulator rolled back when the gate
/// refuses, the hang after 2 s without a tick. Most tests use an interval of 0.125 s, exact in binary.
/// </summary>
public sealed class SimHostClockTests
{
    [Fact]
    public void TickZeroRunsInTheFirstFrame()
    {
        var (world, host, _) = SimKit.Offline();
        Assert.Equal(-1, host.Clock.Tick);
        var frame = host.Advance(0, 0);
        Assert.Equal(1, frame.Ticks);
        Assert.Equal(0, world.Tick);
        Assert.Equal(SimKit.Interval, host.Clock.NextTickTime);
    }

    [Fact]
    public void TheRegistrysIntervalGivesTenTicksPerSecondAtSpeedOne()
    {
        var (world, host, _) = SimKit.Offline(interval: 0.1f);
        int ticks = 0;
        for (int i = 0; i < 600; i++) ticks += host.Advance(1 / 60.0, 1 / 60.0).Ticks;
        Assert.InRange(ticks, 99, 101);
        Assert.Equal(ticks - 1, world.Tick);
    }

    [Fact]
    public void TheSpeedScalesTheTimeTheDriverIsFed()
    {
        var (world, host, _) = SimKit.Offline();
        // a presentation frame: the driver gets Godot's step scaled by the time scale, which follows the speed
        int Run(double realSeconds)
        {
            int n = 0;
            for (double t = 0; t < realSeconds - 1e-9; t += 0.25) n += host.Advance(0.25 * host.Clock.TimeScale, 0.25).Ticks;
            return n;
        }
        Run(1);
        int atOne = Run(2);
        Assert.True(host.Submit(new SetGameSpeed(3)).Queued);
        host.Advance(0, 0);
        Assert.Equal(3f, host.Clock.TimeScale);
        Assert.Equal(3, world.Session.GameSpeed);
        int atThree = Run(2);
        Assert.Equal(16, atOne);
        Assert.Equal(48, atThree);
    }

    /// <summary>
    /// The presentation's local time scale (the cinematic's ramp, <c>nMenu::Cinematic::Update</c> S 005fb3e0): the clock reports
    /// it in place of the session's speed, so the driver is fed that many seconds and runs that many ticks, while the session's
    /// speed (the speed command's, the ticks per net tick) stays; a scale equal to the session's speed clears it, and a speed
    /// command drops it, as the command overwrites the profile's float (S 00782a20).
    /// </summary>
    [Fact]
    public void ALocalTimeScaleSetsTheTickRateNotTheSessionSpeed()
    {
        var (world, host, _) = SimKit.Offline();
        int Run(double realSeconds)
        {
            int n = 0;
            for (double t = 0; t < realSeconds - 1e-9; t += 0.25) n += host.Advance(0.25 * host.Clock.TimeScale, 0.25).Ticks;
            return n;
        }
        Assert.True(host.Submit(new SetGameSpeed(2), force: true).Queued);
        host.Advance(0, 0);
        Run(1);
        host.SetLocalTimeScale(1f);
        Assert.Equal(1f, host.Clock.TimeScale);
        Assert.Equal(2, host.Clock.GameSpeed);
        Assert.Equal(1f, host.LocalTimeScale);
        Assert.Equal(16, Run(2));
        Assert.Equal(2, world.Session.GameSpeed);
        Assert.Equal(2 * world.Session.NetTickLength, world.Session.TicksPerNetTick);
        host.SetLocalTimeScale(2f);
        Assert.Null(host.LocalTimeScale);
        host.SetLocalTimeScale(0.5f);
        Assert.Equal(4, Run(1));
        Assert.True(host.Submit(new SetGameSpeed(3)).Queued);
        host.Advance(0, 0);
        Assert.Null(host.LocalTimeScale);
        Assert.Equal(3f, host.Clock.TimeScale);
        Assert.Throws<ArgumentOutOfRangeException>(() => host.SetLocalTimeScale(0f));
    }

    /// <summary>
    /// The next tick time is the original's float32 sum (S 00527070 adds the float32 interval after each tick, logic-core.md
    /// §3.1), the one the save stores and the simulation reads: at an interval that is no binary fraction the clock the
    /// presentation reads and the saved one stay equal (summed in double they part: 1000 ticks of 0.1f are 99.99905 in float32).
    /// </summary>
    [Fact]
    public void TheNextTickTimeIsTheFloat32SumTheSaveStores()
    {
        var (_, host, _) = SimKit.Offline(interval: 0.1f);
        host.Step(1000);
        float sum = 0;
        for (int i = 0; i < 1000; i++) sum += 0.1f;
        Assert.Equal(sum, host.CurrentLogicClock.NextTickTime);
        Assert.Equal((double)sum, host.Clock.NextTickTime);
        Assert.True(host.CurrentLogicClock.AccumulatedTime < host.CurrentLogicClock.NextTickTime);
    }

    /// <summary>
    /// An accumulator closer below the next tick time than float32 can tell is saved just below it, as the original's loop
    /// always leaves it between two ticks; saved onto it, the load rule would move it back by 0.01 s.
    /// </summary>
    [Fact]
    public void TheAccumulatedTimeIsSavedBelowTheNextTickTime()
    {
        var (_, host, _) = SimKit.Offline();
        host.Advance(0, 0);                                                  // tick 0: the next is due at 0.125
        Assert.Equal(0, host.Advance(SimKit.Interval - 1e-9, 0).Ticks);      // not due yet
        Assert.Equal((float)SimKit.Interval, (float)host.Clock.Now);         // but float32 rounds the accumulator onto it
        var clock = host.CurrentLogicClock;
        Assert.Equal((float)SimKit.Interval, clock.NextTickTime);
        Assert.Equal(MathF.BitDecrement(clock.NextTickTime), clock.AccumulatedTime);
    }

    [Fact]
    public void AFrameOverFiveSecondsCountsAsOneInterval()
    {
        var (_, host, _) = SimKit.Offline();
        host.Advance(0, 0);                                   // tick 0
        Assert.Equal(1, host.Advance(6.0, 6.0).Ticks);       // clamped to one interval: tick 1
        Assert.Equal(SimKit.Interval, host.Clock.SimDelta);
        Assert.Equal(40, host.Advance(5.0, 5.0).Ticks);      // 5 s is not over the clamp
    }

    [Fact]
    public void DueTicksCatchUpWithoutACap()
    {
        var (world, host, _) = SimKit.Offline();
        host.Advance(0, 0);
        var frame = host.Advance(4.0, 4.0);
        Assert.Equal(32, frame.Ticks);
        Assert.Equal(32, world.Tick);
        Assert.Equal(32, frame.Records.Count(r => !r.BetweenTicks));
        Assert.Equal(Enumerable.Range(1, 32), frame.Records.Select(r => r.Tick));
    }

    [Fact]
    public void WithoutSimulationTimeNoTickRunsAndTheSessionHangsAfterTwoSeconds()
    {
        var (world, host, _) = SimKit.Offline();
        Assert.Equal(HangReason.NotStarted, host.Hang.Reason);
        Assert.False(host.Submit(new Note(1)).Queued);         // the original drops commands before the first tick
        host.Advance(0, 0);
        Assert.False(host.Hang.IsHanging);
        // paused: the driver's node gets no simulation time (SceneTree.Paused stops it); real time goes on
        for (int i = 0; i < 10; i++) Assert.Equal(0, host.Advance(0, 0.25).Ticks);
        Assert.Equal(0, world.Tick);
        Assert.Equal(HangReason.NoTick, host.Clock.Hang.Reason);
        var dropped = host.Submit(new Note(2));
        Assert.False(dropped.Queued);
        Assert.Contains("NoTick", dropped.Reason);
        Assert.True(host.Submit(new Note(3), force: true).Queued);
        host.Advance(SimKit.Interval, SimKit.Interval);
        Assert.Equal(1, world.Tick);
        Assert.False(host.Hang.IsHanging);
        Assert.Equal(new[] { "update 0", "note 3 at 0 from 0", "update 1" }, world.System<Recorder>().Journal);
    }

    [Fact]
    public void ARefusedTickRollsTheAccumulatorBack()
    {
        var catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
        var world = new World(catalog, new MatchSetup { Players = new[] { 0 } });
        var transport = new ScriptedTransport { Gate = s => s.Tick < 3 };
        var host = new SimHost(world, transport, SimKit.Options());
        var frame = host.Advance(1.0, 1.0);
        Assert.Equal(4, frame.Ticks);                         // ticks 0..3, then the gate refuses tick 4
        Assert.True(frame.Stalled);
        var c = host.Clock;
        Assert.Equal(0.375, c.Now);                          // one interval before the due time 0.5
        Assert.Equal(0.375, c.SimDelta);
        Assert.Equal(0f, c.Alpha(faithful: true));
        Assert.Equal(1f, c.Alpha(faithful: false));
        frame = host.Advance(0.1, 0.1);                      // not due yet: no stall
        Assert.False(frame.Stalled);
        Assert.Equal(0.8f, host.Clock.Alpha(faithful: true), 5);
        frame = host.Advance(0.1, 0.1);                      // due, refused: back again, the frame's delta negative
        Assert.True(frame.Stalled);
        Assert.Equal(-0.1, host.Clock.SimDelta, 9);
        Assert.Equal(0.375, host.Clock.Now, 9);
        Assert.False(host.Hang.IsHanging);
        // after 2 s of real time without a tick the session hangs, and says what it waits for
        host.Advance(0.1, 2.5);
        Assert.Equal(new HangState(HangReason.NoTick, "the script"), host.Hang);
        transport.Gate = _ => true;
        Assert.Equal(1, host.Advance(0.05, 0.05).Ticks);
        Assert.Equal(4, world.Tick);
    }

    /// <summary>
    /// Every record of an advance but its last says that more follow (<see cref="TickRecord.MoreFollow"/>), so the presentation
    /// does its per-frame work once, with the last; the synchronous driver owes no tick.
    /// </summary>
    [Fact]
    public void TheLastRecordOfAnAdvanceEndsTheFrame()
    {
        var (_, host, _) = SimKit.Offline();
        var first = host.Advance(SimKit.Interval * 3.5, 0.1);
        Assert.True(first.Records.Count >= 4);
        Assert.All(first.Records.Take(first.Records.Count - 1), r => Assert.True(r.MoreFollow));
        Assert.False(first.Records[^1].MoreFollow);
        Assert.Equal(0, first.Owed);
        var one = host.Advance(SimKit.Interval, 0.1);
        Assert.Single(one.Records);
        Assert.False(one.Records[0].MoreFollow);
    }
}

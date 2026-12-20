using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The hand-over's counts (<see cref="SimHost.Handovers"/>, sim-boundary.md §4.3): what a stalled main thread makes the
/// simulation thread do (records kept back, motion samples compacted, the kept-back records released at once) and how much one
/// advance takes, counted outside the simulation's state.
/// </summary>
public sealed class HandoverCountsTests
{
    /// <summary>
    /// A main thread that takes nothing behind a queue of 8: the records after the eighth are kept back, each turn's hand-over
    /// counted; the first take takes the queue, and the kept-back records then follow in one release.
    /// </summary>
    [Fact]
    public void AStallIsCountedAsKeptBackAndReleasedAtOnce()
    {
        var catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
        var world = new World(catalog, new MatchSetup { Players = new[] { 0, 1 } });
        var clock = new ManualClock();
        var host = new SimHost(world, new OfflineTransport(catalog.Commands), SimKit.Options(clock) with { RecordQueueLimit = 8 });
        host.StartThread();
        for (int i = 0; i < 40; i++)
        {
            clock.Advance(SimKit.Interval);
            host.AwaitIdle();
        }
        var stalled = host.Handovers;
        Assert.Equal(0, stalled.Takes);
        Assert.InRange(stalled.WaitingMost, 8, 9);
        Assert.Equal(host.KeptBack.Records, stalled.KeptBackMost);
        Assert.True(stalled.KeepBacks >= 30, $"{stalled.KeepBacks} hand-overs kept back");
        Assert.True(stalled.Handovers >= stalled.KeepBacks + 7, $"{stalled.Handovers} hand-overs");
        Assert.Equal(0, stalled.Releases);
        int first = host.Advance(0, 0).Records.Count;
        host.AwaitIdle();
        var released = host.Handovers;
        Assert.Equal(1, released.Takes);
        Assert.Equal(first, released.TakenMost);
        Assert.Equal(1, released.Releases);
        Assert.Equal(stalled.KeptBackMost, released.ReleasedMost);
        int second = host.Advance(0, 0).Records.Count;
        var after = host.Handovers;
        Assert.Equal(2, after.Takes);
        Assert.Equal(first + second, after.TakenRecords);
        Assert.Equal(Math.Max(first, second), after.TakenMost);
        host.StopThread();
    }

    /// <summary>
    /// On a map whose settlers move: a main thread that takes every frame keeps nothing back; one that stands still for 200
    /// ticks behind a queue of 64 has the kept-back records' superseded motion samples dropped, each record that lost some
    /// compacted into an array of its own.
    /// </summary>
    [Fact]
    public void TheCompactionOfAStallIsCounted()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var clock = new ManualClock();
        var host = new SimHost(world, new OfflineTransport(world.Catalog.Commands), SimKit.Options(clock) with { RecordQueueLimit = 64 });
        host.StartThread();
        for (int i = 0; i < 50; i++)
        {
            clock.Advance(SimKit.Interval);
            host.AwaitIdle();
            host.Advance(SimKit.Interval, SimKit.Interval);
        }
        var taking = host.Handovers;
        Assert.Equal(0, taking.KeepBacks);
        Assert.Equal(0, taking.Thinned);
        Assert.True(taking.Takes >= 49, $"{taking.Takes} takes");
        for (int i = 0; i < 200; i++)
        {
            clock.Advance(SimKit.Interval);
            host.AwaitIdle();
        }
        var stalled = host.Handovers;
        Assert.True(stalled.KeepBacks >= 130, $"{stalled.KeepBacks} hand-overs kept back");
        Assert.True(stalled.Thinned > 0, "no kept-back record lost a superseded sample");
        Assert.InRange(stalled.CompactedArrays, 1, stalled.Thinned);
        Assert.InRange(stalled.ThinnedAgain, 0, stalled.Thinned);
        Assert.True(stalled.SamplesCopied >= stalled.CompactedArrays);
        host.Advance(SimKit.Interval, SimKit.Interval);
        host.AwaitIdle();
        Assert.Equal(1, host.Handovers.Releases);
        host.StopThread();
    }
}

using Core.Game.Rendering;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Session;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// What a consumer of the simulation's events may keep, and for how long (docs/remake/mod-api.md M5, the SDK guide's "What
/// you may keep of a record"; the maintainer's choice of 2026-12-21: today's lifetimes through 0.4.0, no pooling of events).
/// An event is an immutable record made for its moment and never reused: a handler in the tick (<see cref="World.On{T}"/>,
/// the simulation thread) and one of the match (<see cref="MatchEvents"/>, the main thread) get the same object, and either
/// may keep it, and the record and its event list, for as long as it likes. A record's motion samples
/// (<see cref="TickRecord.Motion"/>, and its grid patches) are the host's arrays: valid through the frame that receives the
/// record and the next one, then reused, so a consumer that keeps them longer copies them.
/// </summary>
public sealed class EventLifetimeTests
{
    [Fact]
    public void AnEventAndItsRecordAreKeptAsTheyWereOnBothThreads()
    {
        var catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
        var world = new World(catalog, new MatchSetup { Players = new[] { 0, 1 } });
        var clock = new ManualClock();
        var host = new SimHost(world, new OfflineTransport(catalog.Commands), SimKit.Options(clock));
        // the simulation thread's handler keeps every event it gets, in the tick
        var inTick = new List<Noted>();
        world.On<Noted>(world.System<Recorder>(), inTick.Add);
        // the main thread's: a record consumer keeps the records and a copy of their event lists as they came, a handler the events
        using var scope = new RegistrySet("test");
        var events = new MatchEvents(scope);
        var records = new List<(TickRecord Record, SimEvent[] AsTheyCame)>();
        var onMain = new List<Noted>();
        events.OnRecord("test.keep", r => records.Add((r, r.Events.ToArray())), "test");
        events.On<Noted>(onMain.Add);
        host.StartThread();
        // the first tick before the first note: until a match's first tick has run it counts as hanging and a command
        // submitted without force is dropped (HangReason.NotStarted), so a note submitted while the thread starts would race
        // its first turn
        host.AwaitIdle();
        foreach (var r in host.Advance(0, 0).Records) events.Publish(r);
        for (int f = 0; f < 120; f++)
        {
            Assert.True(host.Submit(new Note(f)).Queued);
            clock.Advance(SimKit.Interval);
            host.AwaitIdle();
            foreach (var r in host.Advance(SimKit.Interval, SimKit.Interval).Records) events.Publish(r);
        }
        // the last notes' ticks
        for (int f = 0; f < 3; f++)
        {
            clock.Advance(SimKit.Interval);
            host.AwaitIdle();
            foreach (var r in host.Advance(SimKit.Interval, SimKit.Interval).Records) events.Publish(r);
        }
        host.StopThread();

        Assert.Equal(Enumerable.Range(0, 120), onMain.Select(n => n.Value));
        // one object per moment, the same on both threads
        Assert.Equal(inTick.Count, onMain.Count);
        for (int i = 0; i < inTick.Count; i++) Assert.Same(inTick[i], onMain[i]);
        // every record kept from the first frame on still lists the events it came with, unchanged
        Assert.True(records.Count >= 120);
        foreach (var (record, asTheyCame) in records) Assert.Equal(asTheyCame, record.Events.ToArray());
        Assert.Equal(Enumerable.Range(0, 120), records.SelectMany(r => r.Record.Events.ToArray()).OfType<Noted>().Select(n => n.Value));
    }

    [Fact]
    public void ARecordsMotionStaysThroughTheNextFrameAndIsReusedAfterIt()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var host = MatchKit.Host(world);
        host.Step(40);
        // a frame's record with motion, and a copy of its samples
        TickRecord kept = null!;
        for (int i = 0; i < 20 && (kept is null || kept.Motion.Length == 0); i++) kept = host.Step().Records.Last();
        Assert.True(kept.Motion.Length > 0);
        var copy = kept.Motion.ToArray();
        // the next frame: still the record's samples
        host.Step();
        Assert.Equal(copy, kept.Motion.ToArray());
        // the frames after: the host reuses the array for a later tick, so a consumer keeping samples longer copies them
        bool reused = false;
        for (int i = 0; i < 6 && !reused; i++)
        {
            host.Step();
            reused = !copy.AsSpan().SequenceEqual(kept.Motion.Span);
        }
        Assert.True(reused, "the record's motion array was not reused within six frames after the next one");
    }
}

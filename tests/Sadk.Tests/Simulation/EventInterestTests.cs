using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Moments made only while wanted (docs/remake/mod-api.md M5, <see cref="World.Wants{T}"/>, <see cref="EventInterest"/>): a
/// moment that happens often makes its event only while a handler of the world or a declared interest wants its type or a
/// base type of it; what a handler receives does not change, the world's state does not change with it, and the question
/// allocates nothing.
/// </summary>
public sealed class EventInterestTests
{
    static World World() =>
        new(SimulationCatalog.Build(new[] { SimulationSource.Of("ev", typeof(WantedEmitter), typeof(EverythingListener)) }),
            new MatchSetup { Players = new[] { 0 } });

    static SimEvent[] Tick(World w)
    {
        w.BeginTick();
        w.UpdateSystems();
        return w.TakeEvents();
    }

    [Fact]
    public void AMomentNobodyWantsIsNotMadeAndEveryWayOfWantingItMakesIt()
    {
        var w = World();
        w.TakeEvents();
        Assert.False(w.Wants<Pang>());
        Assert.Empty(Tick(w).OfType<Pang>());
        // a handler of the world of the type
        var exact = w.On<Pang>(w.System<EverythingListener>(), _ => { });
        Assert.True(w.Wants<Pang>());
        Assert.Single(Tick(w).OfType<Pang>());
        exact.Dispose();
        Assert.False(w.Wants<Pang>());
        Assert.Empty(Tick(w).OfType<Pang>());
        // a handler of a base type (SimEvent: every moment), which gets the event as before
        var listener = w.System<EverythingListener>();
        var all = listener.Listen();
        var events = Tick(w);
        Assert.Equal(events.OfType<Pang>(), listener.Heard.OfType<Pang>());
        Assert.Single(events.OfType<Pang>());
        all.Dispose();
        // an interest declared on another thread (the main thread's handlers, a record consumer), twice: wanted until both end
        IDisposable first = null!, second = null!;
        var t = new Thread(() =>
        {
            first = w.Interest.Want<Pang>();
            second = w.Interest.Want(typeof(SimEvent));
        });
        t.Start();
        t.Join();
        Assert.Equal(new[] { typeof(Pang), typeof(SimEvent) }, w.Interest.Types);
        Assert.Single(Tick(w).OfType<Pang>());
        first.Dispose();
        first.Dispose();
        Assert.True(w.Wants<Pang>());   // SimEvent still wanted
        second.Dispose();
        Assert.True(w.Interest.IsEmpty);
        Assert.False(w.Wants<Pang>());
        Assert.Empty(Tick(w).OfType<Pang>());
        Assert.Equal(3, w.System<WantedEmitter>().Skipped);   // the ticks nobody wanted it
        Assert.Throws<ArgumentException>(() => w.Interest.Want(typeof(string)));
    }

    /// <summary>
    /// Wanting changes nothing of the world: the state hash and the save of a world whose moments are wanted equal those of one
    /// nobody listens to, tick for tick.
    /// </summary>
    [Fact]
    public void WantingAMomentChangesNoStateOfTheWorld()
    {
        var plain = World();
        var wanted = World();
        using var interest = wanted.Interest.Want<SimEvent>();
        for (int tick = 0; tick < 5; tick++)
        {
            Assert.Empty(Tick(plain).OfType<Pang>());
            Assert.Single(Tick(wanted).OfType<Pang>());
            Assert.Equal(plain.ComputeStateHash(), wanted.ComputeStateHash());
            Assert.Equal(plain.ComputeNetTickCheck(tick), wanted.ComputeNetTickCheck(tick));
            Assert.Equal(plain.Save(default), wanted.Save(default));
        }
    }

    /// <summary>
    /// The question is a hot path (mod-api §3.5): after a type's first question it allocates nothing, wanted or not, with
    /// handlers and with an interest.
    /// </summary>
    [Fact]
    public void TheQuestionAllocatesNothing()
    {
        var w = World();
        w.On<Ping>(w.System<EverythingListener>(), _ => { });
        using var interest = w.Interest.Want<Pong>();
        Type[] types = [typeof(Pang), typeof(Ping), typeof(Pong), typeof(SpeedChanged)];
        foreach (var t in types) w.Wants(t);
        int yes = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
        {
            if (w.Wants<Pang>()) yes++;
            if (w.Wants<Ping>()) yes++;
            if (w.Wants<Pong>()) yes++;
            if (w.Wants<SpeedChanged>()) yes++;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.Equal(20_000, yes);
    }
}

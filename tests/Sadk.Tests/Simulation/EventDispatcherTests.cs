using System.Runtime.CompilerServices;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The one event dispatcher (<see cref="EventDispatcher"/>, design-principles §4.5): a handler gets its type and the types
/// derived from it, once each, in subscription order across the types asked for; a subscription ends when it is disposed; a
/// delivery allocates nothing; a throwing handler passes its exception on, or is ended and reported where the owner asks for
/// that.
/// </summary>
public sealed class EventDispatcherTests
{
    [Fact]
    public void AHandlerOfTheExactTypeGetsItsEventsAndNoOthers()
    {
        var d = new EventDispatcher();
        var seen = new List<string>();
        d.On<Ping>(e => seen.Add($"ping {e.N}"));
        d.On<Pong>(e => seen.Add($"pong {e.N}"));
        d.Dispatch(new Ping(1));
        d.Dispatch(new Pong(2));
        d.Dispatch(new SpeedChanged(3));
        d.Dispatch(new Ping(4));
        Assert.Equal(new[] { "ping 1", "pong 2", "ping 4" }, seen);
    }

    /// <summary>
    /// Every event type of the engine and core.game that derives from another event type (<see cref="BuildingAdded"/>,
    /// <see cref="StreetAdded"/>, <see cref="BuildingRemoved"/>, a sea route, a projectile, remains, a deposit, …) is emitted
    /// once: the handlers of its own type, of its base type and of <see cref="SimEvent"/> run once each, in the order they
    /// subscribed, although the base handler subscribed between the two others.
    /// </summary>
    [Fact]
    public void EverySubclassReachesItsBaseHandlersOnceInSubscriptionOrder()
    {
        var derived = new[] { typeof(SimEvent).Assembly, typeof(Core.Game.GameSystem).Assembly }
            .SelectMany(a => a.GetTypes())
            .Where(t => !t.IsAbstract && typeof(SimEvent).IsAssignableFrom(t) && t.BaseType != typeof(SimEvent))
            .OrderBy(t => t.FullName, StringComparer.Ordinal).ToArray();
        Assert.Contains(typeof(BuildingAdded), derived);
        Assert.Contains(typeof(BuildingRemoved), derived);
        Assert.Contains(typeof(StreetAdded), derived);
        Assert.True(derived.Length >= 7, $"{derived.Length} derived event types");
        foreach (var type in derived)
        {
            var d = new EventDispatcher();
            var seen = new List<string>();
            typeof(EventDispatcherTests).GetMethod(nameof(Subscribe), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .MakeGenericMethod(type, type.BaseType!).Invoke(null, [d, seen]);
            var e = (SimEvent)RuntimeHelpers.GetUninitializedObject(type);
            d.Dispatch(e);
            Assert.Equal(new[] { "all", "exact", "base", "exact again" }, seen);
            seen.Clear();
            d.Dispatch(new Ping(0));
            Assert.Equal(new[] { "all" }, seen);
        }
    }

    static void Subscribe<T, TBase>(EventDispatcher d, List<string> seen) where T : TBase where TBase : SimEvent
    {
        d.On<SimEvent>(_ => seen.Add("all"));
        d.On<T>(_ => seen.Add("exact"));
        d.On<TBase>(e => seen.Add(e is T ? "base" : "base: not the event"));
        d.On<T>(_ => seen.Add("exact again"));
    }

    [Fact]
    public void ABaseHandlerGetsThePlainBaseEventToo()
    {
        var d = new EventDispatcher();
        var seen = new List<string>();
        d.On<EntityRemoved>(e => seen.Add($"{e.GetType().Name} {e.Kind}"));
        d.On<BuildingRemoved>(e => seen.Add($"building {e.Destroyed}"));
        d.Dispatch(new EntityRemoved(new EntityId(1), EntityKind.Settler, null, 0, default, default, RemoveReason.Died));
        d.Dispatch(new BuildingRemoved(new EntityId(2), null, 0, default, default, RemoveReason.Removed, false, true, null));
        Assert.Equal(new[] { "EntityRemoved settler", "BuildingRemoved building", "building True" }, seen);
    }

    [Fact]
    public void ADisposedSubscriptionGetsNothingMoreAndTheOthersKeepTheirOrder()
    {
        var d = new EventDispatcher();
        var seen = new List<string>();
        d.On<Ping>(_ => seen.Add("a"));
        var b = d.On<Ping>(_ => seen.Add("b"));
        d.On<SimEvent>(_ => seen.Add("c"));
        d.Dispatch(new Ping(0));
        Assert.True(b.Active);
        b.Dispose();
        b.Dispose();
        Assert.False(b.Active);
        d.Dispatch(new Ping(0));
        Assert.Equal(new[] { "a", "b", "c", "a", "c" }, seen);
        Assert.Equal(2, d.Subscriptions.Count);
        Assert.Equal(typeof(Ping), d.Subscriptions[0].EventType);
    }

    [Fact]
    public void AHandlerMaySubscribeEndAndDispatchWhileItRuns()
    {
        var d = new EventDispatcher();
        var seen = new List<string>();
        IEventSubscription? later = null, victim = null;
        d.On<Ping>(e =>
        {
            seen.Add($"first {e.N}");
            later ??= d.On<Ping>(x => seen.Add($"later {x.N}"));   // starts with the next event
            victim!.Dispose();                                    // gets nothing more, this delivery included
            if (e.N == 1) d.Dispatch(new Pong(1));
        });
        victim = d.On<Ping>(e => seen.Add($"victim {e.N}"));
        d.On<Pong>(e => seen.Add($"pong {e.N}"));
        d.Dispatch(new Ping(1));
        d.Dispatch(new Ping(2));
        Assert.Equal(new[] { "first 1", "pong 1", "first 2", "later 2" }, seen);
    }

    [Fact]
    public void AThrowingHandlerPassesItsExceptionOnUnlessTheOwnerTakesFailures()
    {
        var strict = new EventDispatcher();
        strict.On<Ping>(_ => throw new InvalidOperationException("boom"));
        Assert.Throws<InvalidOperationException>(() => strict.Dispatch(new Ping(0)));
        Assert.Single(strict.Subscriptions);

        var failures = new List<string>();
        var seen = new List<string>();
        var lenient = new EventDispatcher { HandlerFailed = (s, ex) => failures.Add($"{s.Owner} {s.EventType.Name} {ex.Message}") };
        lenient.On<Ping>(_ => throw new InvalidOperationException("boom"), owner: "part");
        lenient.On<Ping>(e => seen.Add($"ping {e.N}"));
        lenient.Dispatch(new Ping(1));
        lenient.Dispatch(new Ping(2));
        Assert.Equal(new[] { "part Ping boom" }, failures);
        Assert.Equal(new[] { "ping 1", "ping 2" }, seen);
        Assert.Single(lenient.Subscriptions);
    }

    /// <summary>
    /// The hot path (mod-api §4.5): after the first delivery of each type, a delivery allocates nothing, with handlers of the
    /// exact type, of a base type, with none for the type, and with no subscription at all.
    /// </summary>
    [Fact]
    public void ADeliveryAllocatesNothing()
    {
        int count = 0;
        var d = new EventDispatcher();
        d.On<Ping>(_ => count++);
        d.On<EntityRemoved>(_ => count++);
        d.On<SimEvent>(_ => count++);
        var empty = new EventDispatcher();
        SimEvent[] events =
        [
            new Ping(1), new Pong(2), new EntityRemoved(new EntityId(1), EntityKind.Settler, null, 0, default, default, RemoveReason.Died),
            new BuildingRemoved(new EntityId(2), null, 0, default, default, RemoveReason.Removed, false, true, null),
        ];
        foreach (var e in events) { d.Dispatch(e); empty.Dispatch(e); }
        // the runtime's own tables (its cache of casts) grow now and then on the thread that happens to run: a pass that meets that
        // is measured again. What a delivery allocates, it allocates in every pass
        long allocated = -1;
        for (int pass = 0; pass < 3 && allocated != 0; pass++)
        {
            count = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10_000; i++)
                foreach (var e in events) { d.Dispatch(e); empty.Dispatch(e); }
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.Equal(0, allocated);
        Assert.Equal(10_000 * (2 + 1 + 2 + 2), count);
    }
}

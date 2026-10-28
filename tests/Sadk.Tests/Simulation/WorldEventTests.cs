using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The world's event handlers (<see cref="World.On{T}"/>, <see cref="SimSystem.On{T}"/>): a system's events reach their
/// handlers right after the system's update, before the next system runs, and a handler's own events in the same pass; the
/// build's events reach none; every event still goes to the presentation (<see cref="World.TakeEvents"/>).
/// </summary>
public sealed class WorldEventTests
{
    static World World() =>
        new(SimulationCatalog.Build(new[] { SimulationSource.Of("ev", typeof(PingEmitter), typeof(MiddleSystem), typeof(EventListener)) }),
            new MatchSetup { Players = new[] { 0 } });

    static void Tick(World w)
    {
        w.BeginTick();
        w.UpdateSystems();
    }

    [Fact]
    public void ASystemsEventsReachTheirHandlersBeforeTheNextSystemRuns()
    {
        var w = World();
        var log = w.System<EventListener>().Log;
        w.TakeEvents();
        Tick(w);
        // the first tick of a world without a map is 0; the build's Ping -100 (emitted in the emitter's start) reached no handler
        Assert.Equal(new[] { "emit 0", "ping 0", "pong 0", "middle", "listener" }, log);
        // the presentation gets every event, the handler's own included, in emission order
        Assert.Equal(new SimEvent[] { new Ping(0), new Pong(0) }, w.TakeEvents());
        Tick(w);
        Assert.Equal(new[] { "emit 0", "ping 0", "pong 0", "middle", "listener", "emit 1", "ping 1", "pong 1", "middle", "listener" }, log);
    }

    [Fact]
    public void EventsTheBuildEmittedAreNotDelivered()
    {
        var w = World();
        var log = w.System<EventListener>().Log;
        Assert.Contains(new Ping(-100), w.TakeEvents());   // emitted in Start, during the build
        Assert.Empty(log);
        Tick(w);
        Assert.DoesNotContain("ping -100", log);
    }
}

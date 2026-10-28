using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// The events of <c>WorldEventTests</c>.
/// </summary>
public sealed record Ping(int N) : SimEvent;

/// <summary>
/// The event a handler of <see cref="Ping"/> emits.
/// </summary>
public sealed record Pong(int N) : SimEvent;

/// <summary>
/// Three systems in a row recording into the last one's log: the first emits a <see cref="Ping"/> in its update (and one in
/// its start, during the world's build), the middle one only records that it ran, the last one handles both events.
/// </summary>
[SimSystem("ev.emitter")]
public sealed class PingEmitter : SimSystem
{
    public override void Start(MatchSetup setup) => World.Emit(new Ping(-100));

    public override void Update()
    {
        World.System<EventListener>().Log.Add($"emit {World.Tick}");
        World.Emit(new Ping(World.Tick));
    }
}

[SimSystem("ev.middle", After = "ev.emitter")]
public sealed class MiddleSystem : SimSystem
{
    public override void Update() => World.System<EventListener>().Log.Add("middle");
}

[SimSystem("ev.listener", After = "ev.middle")]
public sealed class EventListener : SimSystem
{
    public List<string> Log { get; } = new();

    public override void Start(MatchSetup setup)
    {
        On<Ping>(e =>
        {
            Log.Add($"ping {e.N}");
            World.Emit(new Pong(e.N));
        });
        On<Pong>(e => Log.Add($"pong {e.N}"));
    }

    public override void Update() => Log.Add("listener");
}

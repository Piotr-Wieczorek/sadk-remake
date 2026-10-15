using Sadk.Engine.Simulation;

namespace SimMod;

/// <summary>
/// A simulation mod for the tests (docs/remake/sim-boundary.md §7): a command, a system that draws from the simulation
/// generator every tick, a second system placed after it, and an event of its own. Loaded like a player's mod, in a
/// collectible context.
/// </summary>
[GameCommand("simmod.add")]
public sealed record Add(int Amount, string? Note = null) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => Amount >= 0 ? CommandResult.Ok : CommandResult.Refused("negative");

    public void Execute(CommandContext ctx)
    {
        var counter = ctx.World.System<Counter>();
        counter.Total += Amount;
        ctx.Emit(new Added(counter.Total, ctx.Tick));
    }
}

/// <summary>
/// The mod's own event.
/// </summary>
public sealed record Added(int Total, int Tick) : SimEvent;

/// <summary>
/// Adds a random number below 100 to its sum every tick, so the checksum depends on every tick and on the generator.
/// </summary>
[SimSystem("simmod.counter")]
public sealed class Counter : SimSystem
{
    public int Total { get; set; }
    public long Noise { get; private set; }

    public override void Update() => Noise += World.Random.Next(100);

    public override void WriteChecksum(ChecksumWriter w)
    {
        w.Int32(Total);
        w.Int64(Noise);
    }
}

/// <summary>
/// Runs after the counter; remembers the total it saw last.
/// </summary>
[SimSystem("simmod.watcher", After = "simmod.counter")]
public sealed class Watcher : SimSystem
{
    public int Seen { get; private set; }

    public override void Update() => Seen = World.System<Counter>().Total;

    public override void WriteChecksum(ChecksumWriter w) => w.Int32(Seen);
}

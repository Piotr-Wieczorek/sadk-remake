namespace Sadk.Engine.Simulation;

/// <summary>
/// Sets the base logic ticks per net tick (the original's session event <c>NE_InGame_ChangeNetTickLength</c> 0x3000D,
/// logic-core.md §3.2). The host's transport queues it from its latency measurement; it travels in the tick packages like
/// a command, so every machine applies it at the same net tick boundary. The original stores the value without a check
/// (<c>NComm_Manager::HandleEvent</c> S 0040e560); [deviation: crash] S 0040e560: below 1 is refused here, since a net tick
/// needs a logic tick.
/// </summary>
[GameCommand("engine.netticklength", Original = 0x3000D)]
public sealed record SetNetTickLength(int Length) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => Length >= 1 ? CommandResult.Ok : CommandResult.Refused("length-below-1");

    public void Execute(CommandContext ctx) => ctx.World.Session.SetNetTickLength(Length);
}

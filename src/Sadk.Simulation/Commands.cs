using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// <c>0x20023 GE_Logic_SpeedUp</c> (<c>Event1Integer</c>): the game speed. The speed button sends <c>floor(current) % 3 + 1</c>
/// (<c>SendCycleGameSpeedCommand</c> S 00782950); on execution the network manager packs <c>speed</c> times as many logic ticks
/// into a net tick and the game sets its time scale (S 0040e560, S 00782a20), here both through the world's session values.
/// The original's receiver has no range check; a speed below 1 is refused.
/// </summary>
/// <remarks>
/// <para>
/// The original's first commands (game-commands.md §3.4): the game speed and the player's military settings, the ones the
/// in-game settings panel sends. Each keeps the original's id, so it maps to the original's command event; each is checked
/// again where it runs. Where the original checks nothing and a bad value would write outside the player table or stop the
/// clock, the command is refused instead (game-commands.md §9).
/// </para>
/// </remarks>
[GameCommand("core.game.speed", Original = 0x20023, Watcher = true)]
public sealed record SetGameSpeed(int Speed) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => Speed >= 1 ? CommandResult.Ok : CommandResult.Refused("speed-below-1");

    public void Execute(CommandContext ctx) => ctx.World.Session.SetGameSpeed(Speed);
}

/// <summary>
/// <c>0x20011 GE_Military_SetDefenseFactor</c> (<c>Event1Integer</c>, the float's bits): the share of soldiers that defend
/// (<c>HandleCommand_20011</c> S 00781650): only for an active sender; no range check.
/// </summary>
[GameCommand("core.game.defensefactor", Original = 0x20011)]
public sealed record SetDefenseFactor(float Factor) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) =>
        ctx.World.System<PlayerTable>().IsActive(ctx.Sender) ? CommandResult.Ok : CommandResult.Refused("player-inactive");

    public void Execute(CommandContext ctx) => ctx.World.System<PlayerTable>()[ctx.Sender].Military.DefenseFactor = Factor;
}

/// <summary>
/// <c>0x20013 GE_Military_SetNearDistanceAllocationFactor</c> (<c>HandleSetMilitaryValue2</c> S 00782180): no range check
/// and, unlike the defence factor, no check that the sender is active.
/// </summary>
[GameCommand("core.game.nearfactor", Original = 0x20013)]
public sealed record SetNearAllocationFactor(float Factor) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => Senders.Slot(ctx);

    public void Execute(CommandContext ctx) => ctx.World.System<PlayerTable>()[ctx.Sender].Military.NearFactor = Factor;
}

/// <summary>
/// <c>0x20014 GE_Military_SetMediumDistanceAllocationFactor</c> (<c>HandleSetMilitaryValue1</c> S 00782260).
/// </summary>
[GameCommand("core.game.mediumfactor", Original = 0x20014)]
public sealed record SetMediumAllocationFactor(float Factor) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => Senders.Slot(ctx);

    public void Execute(CommandContext ctx) => ctx.World.System<PlayerTable>()[ctx.Sender].Military.MediumFactor = Factor;
}

/// <summary>
/// <c>0x20015 GE_Military_SetFarDistanceAllocationFactor</c> (<c>HandleSetMilitaryValue0</c> S 00782340).
/// </summary>
[GameCommand("core.game.farfactor", Original = 0x20015)]
public sealed record SetFarAllocationFactor(float Factor) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => Senders.Slot(ctx);

    public void Execute(CommandContext ctx) => ctx.World.System<PlayerTable>()[ctx.Sender].Military.FarFactor = Factor;
}

/// <summary>
/// <c>0x20016 GE_Military_Reset</c> (<c>EventBase</c>, no fields; <c>HandleResetMilitaryDefaults</c> S 007823c0): the
/// sender's military settings back to their defaults. The original's interface never sends it.
/// </summary>
[GameCommand("core.game.militaryreset", Original = 0x20016)]
public sealed record ResetMilitarySettings() : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => Senders.Slot(ctx);

    public void Execute(CommandContext ctx) => ctx.World.System<PlayerTable>()[ctx.Sender].Military.Reset();
}

/// <summary>
/// <c>0x20017 GE_Military_ToggleIgnoreDistance</c> (<c>Event1Integer</c>: another player's index;
/// <c>HandleToggleMilitaryFlag</c> S 00782390 → <c>NPlayer::Military::ToggleFlag</c> S 005c0990): the sender's "ignore that
/// player's buildings in the enemy distance" flag toggled (<see cref="MilitarySettings.IgnoresDistanceTo"/>; military.md §3.1).
/// The original's interface never sends it, but a peer's command must still run. [deviation: crash] S 005c0990: the original
/// checks neither the sender nor the index and writes past the eight flags for an index outside 0..7; such an index is
/// refused.
/// </summary>
[GameCommand("core.game.toggleignoredistance", Original = 0x20017)]
public sealed record ToggleIgnoreDistance(int Player) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        var sender = Senders.Slot(ctx);
        if (!sender.Accepted) return sender;
        return PlayerTable.IsSlot(Player) ? CommandResult.Ok : CommandResult.Refused("no-such-player");
    }

    public void Execute(CommandContext ctx)
    {
        var military = ctx.World.System<PlayerTable>()[ctx.Sender].Military;
        military.SetIgnoreDistance(Player, !military.IgnoresDistanceTo(Player));
    }
}

static class Senders
{
    /// <summary>
    /// The sender names a slot of the player table, else the command is refused ([deviation: crash]: the original's executors
    /// index the table with it unchecked; each command cites its executor).
    /// </summary>
    public static CommandResult Slot(CommandContext ctx) => PlayerTable.IsSlot(ctx.Sender) ? CommandResult.Ok : CommandResult.Refused("no-such-player");
}

using Core.Game.Map;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// <c>0x20004 GE_Flag_Create</c> (<c>Event2Integer</c>: x, y; <c>HandleCreateFlag</c> S 00783690): a flag for the sender
/// (<see cref="StreetNetSystem.LogicPlaceFlag"/>, which splits a street passing the cell); then, when the sender's planner has
/// a street under construction that can be completed now, it is built (<c>BuildPlannedStreet</c>): this is how a street ends
/// on a free cell. Refused when the sender is no player slot or <c>CanPlaceFlagAt(cell, sender, false)</c> fails.
/// </summary>
/// <remarks>
/// <para>
/// The street net's commands (game-commands.md §3.4 "Flags and streets", streets-transport.md §5). Each keeps the original's
/// id; the original's executors fail silently, so a command is refused exactly where the original's executor does nothing.
/// The local feedback the original gives by direct calls into its street placement mode comes from StreetPlannerChanged.
/// </para>
/// </remarks>
[GameCommand("core.game.createflag", Original = 0x20004)]
public sealed record CreateFlag(int X, int Y) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        if (!PlayerTable.IsSlot(ctx.Sender)) return CommandResult.Refused("no-such-player");
        return ctx.World.System<MapSystem>().Query.CanPlaceFlagAt(new MapPos(X, Y), ctx.Sender, false)
            ? CommandResult.Ok : CommandResult.Refused("cannot-place-flag");
    }

    public void Execute(CommandContext ctx)
    {
        ctx.World.System<StreetNetSystem>().LogicPlaceFlag(ctx.Sender, new MapPos(X, Y));
        var planners = ctx.World.System<StreetPlannerSystem>();
        var planner = planners[ctx.Sender];
        if (planner.IsActive && planner.CanComplete)
        {
            planners.BuildPlannedStreet(ctx.Sender);
            ctx.Emit(planner.Changed(0x20004));
        }
    }
}

/// <summary>
/// <c>0x20005 GE_Flag_Destroy</c> (<c>EventInt64</c>: flag id; S 007813d0): the sender's flag with this id, when its remove
/// block reason is 0 (<see cref="StreetNetSystem.RemoveBlockReason"/>), is removed with its streets and its building
/// (<see cref="StreetNetSystem.RemoveFlag"/>). Only the owner's ([original-bug] S 007813d0: the original finds the flag among
/// all players' flags and checks no owner, so a peer could remove another player's flag with its building; refused with
/// <c>not-your-flag</c>).
/// </summary>
[GameCommand("core.game.removeflag", Original = 0x20005)]
public sealed record RemoveFlag(long Flag) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        var net = ctx.World.System<StreetNetSystem>();
        if (net.FlagById(new EntityId(Flag)) is not { } flag) return CommandResult.Refused("no-such-flag");
        if (!PlayerTable.IsSlot(ctx.Sender) || flag.Owner != ctx.Sender) return CommandResult.Refused("not-your-flag");
        return net.RemoveBlockReason(flag) == 0 ? CommandResult.Ok : CommandResult.Refused("flag-blocked");
    }

    public void Execute(CommandContext ctx) => ctx.World.System<StreetNetSystem>().RemoveFlag(new EntityId(Flag));
}

/// <summary>
/// <c>0x20006 GE_Street_StartConstruction</c> (<c>Event3Integer</c>: x, y, water; <c>HandleBuildStreet</c> S 00783e10): on the
/// sender's planner, a street under construction is cancelled (state 6), then a new one started at the sender's flag on the
/// cell, a water street when <c>Water</c> is set (<see cref="StreetPlanner.BuildStreet"/>, state 5; a failure leaves the
/// state as it was). Always executed for a player slot.
/// </summary>
[GameCommand("core.game.startstreet", Original = 0x20006)]
public sealed record StartStreet(int X, int Y, bool Water) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => PlayerTable.IsSlot(ctx.Sender) ? CommandResult.Ok : CommandResult.Refused("no-such-player");

    public void Execute(CommandContext ctx)
    {
        var planner = ctx.World.System<StreetPlannerSystem>()[ctx.Sender];
        if (planner.IsActive) planner.Cancel();
        planner.BuildStreet(new MapPos(X, Y), Water ? StreetType.Water : StreetType.Land);
        ctx.Emit(planner.Changed(0x20006));
    }
}

/// <summary>
/// <c>0x20007 GE_Street_CancelConstruction</c> (<c>EventBase</c>; S 00783eb0): the sender's street under construction, if any,
/// is cancelled, state 6. Always executed for a player slot: the local sender's street placement mode is told either way
/// (<c>StreetBuildMode::OnPlannerCommand</c>, here through <see cref="StreetPlannerChanged"/>; with no street under
/// construction it ends).
/// </summary>
[GameCommand("core.game.cancelstreet", Original = 0x20007)]
public sealed record CancelStreet() : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => PlayerTable.IsSlot(ctx.Sender) ? CommandResult.Ok : CommandResult.Refused("no-such-player");

    public void Execute(CommandContext ctx)
    {
        var planner = ctx.World.System<StreetPlannerSystem>()[ctx.Sender];
        if (planner.IsActive) planner.Cancel();
        ctx.Emit(planner.Changed(0x20007));
    }
}

/// <summary>
/// <c>0x20008 GE_Street_BuildToPosition</c> (<c>Event2Integer</c>: x, y; <c>HandleExtendStreet</c> S 00783f60): on the sender's
/// planner, a street that can already be completed is built; otherwise it is extended to the cell
/// (<see cref="StreetPlanner.ExtendTo"/>) and built when it then can be (not after state 1, no route). Always executed for a
/// player slot: with no street under construction nothing changes, and the local sender's street placement mode is told
/// either way (<c>StreetBuildMode::RemoveWaypoint</c> on state 1 and <c>OnPlannerCommand</c>, here through
/// <see cref="StreetPlannerChanged"/>; the event of an inactive planner carries no street, so the mode ends).
/// </summary>
[GameCommand("core.game.extendstreet", Original = 0x20008)]
public sealed record ExtendStreet(int X, int Y) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => PlayerTable.IsSlot(ctx.Sender) ? CommandResult.Ok : CommandResult.Refused("no-such-player");

    public void Execute(CommandContext ctx)
    {
        var planners = ctx.World.System<StreetPlannerSystem>();
        var planner = planners[ctx.Sender];
        if (planner.IsActive)
        {
            if (planner.CanComplete) planners.BuildPlannedStreet(ctx.Sender);
            else
            {
                planner.ExtendTo(new MapPos(X, Y));
                if (planner.State != 1 && planner.CanComplete) planners.BuildPlannedStreet(ctx.Sender);
            }
        }
        ctx.Emit(planner.Changed(0x20008));
    }
}

/// <summary>
/// <c>0x20009 GE_Street_Destroy</c> (<c>EventInt64</c>: street id; <c>HandleRemoveStreet</c> S 00781290): the sender's street
/// with this id is removed (<see cref="StreetNetSystem.RemoveStreet"/>). Refused when there is none, and when it is not the
/// sender's ([original-bug] S 00781290: the original checks no owner, so a peer could remove another player's street;
/// refused with <c>not-your-street</c>).
/// </summary>
[GameCommand("core.game.removestreet", Original = 0x20009)]
public sealed record RemoveStreet(long Street) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        if (ctx.World.System<StreetNetSystem>().FindStreet(new EntityId(Street)) is not { } street) return CommandResult.Refused("no-such-street");
        return PlayerTable.IsSlot(ctx.Sender) && street.Owner == ctx.Sender ? CommandResult.Ok : CommandResult.Refused("not-your-street");
    }

    public void Execute(CommandContext ctx) => ctx.World.System<StreetNetSystem>().RemoveStreet(new EntityId(Street));
}

/// <summary>
/// <c>0x2000B GE_Order_Scholar</c> (<c>EventInt64</c>: flag id; S 00781010): send a specialist to a flag. The original's
/// executor finds the flag and stops at a gate that always answers false: the command does nothing in this build, so it is
/// always refused.
/// </summary>
[GameCommand("core.game.orderscholar", Original = 0x2000B)]
public sealed record OrderScholar(long Flag) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => CommandResult.Refused("no-effect");

    public void Execute(CommandContext ctx) { }
}

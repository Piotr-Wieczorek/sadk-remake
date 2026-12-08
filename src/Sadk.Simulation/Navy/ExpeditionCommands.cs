using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// <c>0x2001A</c> (<c>HandleAssignShipToRoute</c> S 00781ad0): when <see cref="Expeditions.GetAssignShipBlockReason"/> is 0, the
/// nearest idle ship starts an expedition on the route (<see cref="Expeditions.AssignNearestIdleShip"/>).
/// </summary>
/// <remarks>
/// <para>
/// The ship-route commands (navy.md §5.1; navy-and-military.md §6.1): the route's unique id and a player index
/// (EventInt64_1Integer). The handlers take the player from the payload and do not compare it with the sender; a route that is
/// not found makes the command do nothing (S 00781ad0, S 00781b70, S 00781c10).
/// </para>
/// </remarks>
[ModApi]
[GameCommand("core.game.assignship", Original = 0x2001A)]
public sealed record AssignShipToRoute(long Route, int Player) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) =>
        ctx.World.System<NavySystem>().RouteById(new EntityId(Route)) is null ? CommandResult.Refused("no-such-route") : CommandResult.Ok;

    public void Execute(CommandContext ctx)
    {
        var navy = ctx.World.System<NavySystem>();
        if (navy.RouteById(new EntityId(Route)) is { } r && navy.Expeditions.GetAssignShipBlockReason(r, Player) == 0)
            navy.Expeditions.AssignNearestIdleShip(r, Player);
    }
}

/// <summary>
/// <c>0x2001B</c> (<c>HandleAbortShipRouteJob</c> S 00781b70): when the player has an active expedition on the route, it turns back
/// (<see cref="Expeditions.AbortPlayerExpedition"/>).
/// </summary>
[ModApi]
[GameCommand("core.game.abortexpedition", Original = 0x2001B)]
public sealed record AbortExpedition(long Route, int Player) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) =>
        ctx.World.System<NavySystem>().RouteById(new EntityId(Route)) is null ? CommandResult.Refused("no-such-route") : CommandResult.Ok;

    public void Execute(CommandContext ctx)
    {
        var navy = ctx.World.System<NavySystem>();
        if (navy.RouteById(new EntityId(Route)) is { } r && navy.Expeditions.HasActivePlayerExpedition(r, Player))
            navy.Expeditions.AbortPlayerExpedition(r, Player);
    }
}

/// <summary>
/// <c>0x2001C</c> (S 00781c10): when the player's expedition on the route waits for orders, it founds the colony
/// (<see cref="Expeditions.OrderPlayerExpeditionFoundColony"/>).
/// </summary>
[ModApi]
[GameCommand("core.game.foundcolony", Original = 0x2001C)]
public sealed record FoundColony(long Route, int Player) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) =>
        ctx.World.System<NavySystem>().RouteById(new EntityId(Route)) is null ? CommandResult.Refused("no-such-route") : CommandResult.Ok;

    public void Execute(CommandContext ctx)
    {
        var navy = ctx.World.System<NavySystem>();
        if (navy.RouteById(new EntityId(Route)) is { } r && navy.Expeditions.HasActivePlayerExpedition(r, Player)
            && navy.Expeditions.IsPlayerExpeditionWaitingForOrders(r, Player))
            navy.Expeditions.OrderPlayerExpeditionFoundColony(r, Player);
    }
}

using Core.Game.Navy;
using Sadk.Engine.Simulation;

namespace NavalCombatFix.Invasion;

/// <summary>
/// "Prepare naval invasion" (<c>invasion.cpp</c> <c>prepare_invasion</c>, the mod's lockstep command <c>0x20040</c>,
/// <c>EventInt64_1Integer</c>: the route's unique id and the player): when nothing blocks it
/// (<see cref="InvasionSystem.BlockFor"/>), an idle ship is assigned to the route the way the game starts an expedition
/// (<see cref="Expeditions.AssignNearestIdleShip"/>, S 005ba720), and the player's ship on the route
/// (<see cref="SeaRoutes.PlayerShipOn"/>, <c>GetPlayerEntryOrFirst</c>) enters the invasion's first state,
/// <see cref="InvasionStates.SailHome"/>. As the game's ship-route commands, it takes the player from the payload and does not
/// compare it with the sender.
/// </summary>
/// <param name="Route">the sea route's id</param>
/// <param name="Player">the player who prepares the invasion</param>
[GameCommand("navalcombatfix.prepareinvasion")]
public sealed record PrepareInvasion(long Route, int Player) : IGameCommand
{
    /// <summary>
    /// The refusal codes, one per <see cref="InvasionBlock"/> but <see cref="InvasionBlock.Ready"/>, and
    /// <c>no-such-route</c>. The original ignores such a command silently.
    /// </summary>
    public static string Code(InvasionBlock block) => block switch
    {
        InvasionBlock.NoNeutralHarbour => "no-neutral-harbour",
        InvasionBlock.NotScouted => "not-scouted",
        InvasionBlock.ColonyFits => "colony-fits",
        InvasionBlock.NoShip => "no-ship",
        _ => "",
    };

    public CommandResult Validate(CommandContext ctx)
    {
        var navy = ctx.World.System<NavySystem>();
        if (navy.RouteById(new EntityId(Route)) is not { } r) return CommandResult.Refused("no-such-route");
        var block = InvasionSystem.BlockFor(navy, r, Player);
        return block == InvasionBlock.Ready ? CommandResult.Ok : CommandResult.Refused(Code(block));
    }

    public void Execute(CommandContext ctx)
    {
        var navy = ctx.World.System<NavySystem>();
        if (navy.RouteById(new EntityId(Route)) is not { } r || !navy.Expeditions.AssignNearestIdleShip(r, Player)) return;
        // assigning starts the ship's expedition in state 0 (NavyLink S 0053c010); it becomes an invasion
        if (navy.SeaRoutes.PlayerShipOn(r, Player) is { } ship) new ExpeditionContext(navy, ship).Enter(InvasionStates.SailHome);
    }
}

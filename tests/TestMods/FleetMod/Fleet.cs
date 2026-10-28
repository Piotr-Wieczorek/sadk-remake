using Core.Game.Navy;
using Core.Game.Sacrifices;
using Sadk.Engine.Simulation;

namespace Fleet;

/// <summary>
/// Two ferries of a player per sea route; expeditions and sea attacks keep the original's one.
/// </summary>
[Rule]
public sealed class TwoFerriesPerRoute(IRouteCapacityRule below) : IRouteCapacityRule
{
    public int Capacity(in RouteCapacityQuery q) => q.Ferry ? 2 : below.Capacity(q);
}

/// <summary>
/// The fleet's ship: a docked state that keeps a ship off the routes, and docks shared by the ships of one player.
/// </summary>
[Ferry(NavyNames.Ferry)]
public sealed class FleetFerry : ShipFerry
{
    /// <summary>
    /// Docked: anchored off the routes; neither the ferry service nor an expedition takes it.
    /// </summary>
    public const int Docked = FirstModState;

    protected override bool NeedsRoute(in FerryContext c, int state) => state != Docked && base.NeedsRoute(c, state);

    protected override void UpdateState(in FerryContext c, int state)
    {
        if (state != Docked) base.UpdateState(c, state);
    }

    // the original gives a second ship of the player no dock; the fleet's takes the nearest free one
    public override DockingPosition? FindDock(in FerryContext c, HarbourExit exit)
    {
        if (base.FindDock(c, exit) is { } d) return d;
        DockingPosition? best = null;
        foreach (var dock in exit.Docks)
            if (!dock.Ship.IsValid && (best is null || HexGrid.Distance(dock.Cell, c.Ship.Movement.Cell) < HexGrid.Distance(best.Cell, c.Ship.Movement.Cell)))
                best = dock;
        return best;
    }
}

/// <summary>
/// Docks a ship of the sender's: off its route, anchored where it lies, in the docked state. Undocks a docked one: back to
/// searching a route.
/// </summary>
[GameCommand("fleet.dock")]
public sealed record Dock(long Ship) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) =>
        ctx.World.System<NavySystem>().ShipById(new EntityId(Ship)) is { Finished: true } s && s.Owner == ctx.Sender
            ? CommandResult.Ok : CommandResult.Refused("no-own-ship");

    public void Execute(CommandContext ctx)
    {
        var navy = ctx.World.System<NavySystem>();
        var ship = navy.ShipById(new EntityId(Ship))!;
        var ferry = new FerryContext(navy, ship);
        if (ship.State == FleetFerry.Docked)
        {
            ferry.Enter(ShipStates.SearchShipRoute);
            return;
        }
        ship.TakeOffRoute();
        ship.MoveTo(ship.Movement.Cell);
        ferry.Enter(FleetFerry.Docked);
    }
}

/// <summary>
/// The sink sacrifice spares docked ships.
/// </summary>
[SacrificeEffect("sacrifice.functionDestroyShips")]
public sealed class SpareDockedShips : DestroyShipsEffect
{
    protected override bool Sinks(in SacrificeEffectContext c, EntityId ship) =>
        c.World.System<NavySystem>().ShipById(ship)?.State != FleetFerry.Docked;
}

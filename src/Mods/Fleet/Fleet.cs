using Core.Game.Navy;
using Core.Game.Sacrifices;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Fleet;

/// <summary>
/// The fleet's setting: how many ferries of a player serve one sea route.
/// </summary>
public sealed class FleetMod : IMod
{
    public void OnLoad(ModContext ctx) => ctx.AddSettingsStage(new FleetSettings());
}

/// <summary>
/// The fleet's startup settings, on the options' Game tab.
/// </summary>
public sealed class FleetSettings : ISettingsStage
{
    /// <summary>
    /// The ferries of a player per sea route (<see cref="FerriesPerRoute"/>).
    /// </summary>
    public const string Ferries = "ferriesPerRoute";

    public void Declare(ModSettings settings)
    {
        settings.Section("fleet", "!fleet", tab: "game");
        settings.Int(Ferries, 2, 1, 8, SettingScope.Startup, "The ferries of a player that serve one sea route");
    }
}

/// <summary>
/// Several ferries of a player per sea route: at least the setting <c>fleet.ferriesPerRoute</c> (two by default), more where
/// the rule below allows more; expeditions and sea attacks keep the rule below's (the original's one). A harbour exit has two
/// docks: a ferry beyond them waits for a free one.
/// </summary>
[SlotImplementation]
public sealed class FerriesPerRoute(IRouteCapacityRule below) : RouteCapacityLayer(below)
{
    [StartupSetting(FleetSettings.Ferries)] public int Ferries { get; set; } = 2;

    public override int Capacity(in RouteCapacityQuery q) => q.Ferry ? Math.Max(Ferries, base.Capacity(q)) : base.Capacity(q);
}

/// <summary>
/// The fleet's ship: a docked state that keeps a ship off the routes, and docks shared by the ships of one player.
/// </summary>
[SlotImplementation(NavyNames.Ferry)]
public sealed class FleetFerry(IShipFerry below) : ShipFerry(below)
{
    /// <summary>
    /// Docked: anchored off the routes, which the ferry service leaves alone. It lies still without a route, as an idle ship
    /// does, so an expedition may take it: then it leaves the dock and sails as the original's ship.
    /// </summary>
    public static readonly ModState Docked = new("fleet.docked");

    protected override bool NeedsRoute(in FerryContext c, int state) => state != Docked && base.NeedsRoute(c, state);

    protected override void UpdateState(in FerryContext c, int state)
    {
        if (state != Docked)
        {
            base.UpdateState(c, state);
            return;
        }
        if (!c.Ship.ExpeditionActive) return;
        c.Enter(ShipStates.SearchShipRoute);
        base.UpdateState(c, ShipStates.SearchShipRoute);
    }

    /// <summary>
    /// The route an idle ship takes up: of the player's own routes with room, one with the fewest of its ships, among those
    /// the nearest exit (the base game's rule looks at the distance alone, which is the same thing while a route takes one
    /// ship). So a route gets its second ferry only when every own route has its first: a ship back from an expedition or
    /// a sea attack, or a new one, does not join the nearest served route while another lies without a ferry.
    /// </summary>
    public override (Harbour Harbour, ShipRoute Route)? FindHomeRoute(in FerryContext c)
    {
        var navy = c.Navy;
        var s = c.Ship;
        (Harbour, ShipRoute)? best = null;
        int bestShips = int.MaxValue, bestDistance = int.MaxValue;
        foreach (var h in navy.Harbours)
        {
            if (h.Owner != s.Owner) continue;
            foreach (var exit in h.Exits)
            {
                if (navy.RouteById(exit.Route) is not { } r) continue;
                if (navy.HarbourById(r.HarbourA)?.Owner != s.Owner || navy.HarbourById(r.HarbourB)?.Owner != s.Owner) continue;
                if (!navy.SeaRoutes.CanPlayerAssignShip(r, s.Owner, ferry: true)) continue;
                int ships = navy.SeaRoutes.CountPlayerShips(r, s.Owner);
                int distance = HexGrid.Distance(exit.Cell, s.Movement.Cell);
                if (ships > bestShips || (ships == bestShips && distance >= bestDistance)) continue;
                best = (h, r);
                bestShips = ships;
                bestDistance = distance;
            }
        }
        return best;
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
/// The sink sacrifice spares docked ships, and those a mod below spares.
/// </summary>
[SlotImplementation("sacrifice.functionDestroyShips")]
public sealed class SpareDockedShips(ISacrificeEffect below) : DestroyShipsEffect(below)
{
    protected override bool Sinks(in SacrificeEffectContext c, EntityId ship) =>
        c.World.System<NavySystem>().ShipById(ship)?.State != FleetFerry.Docked && base.Sinks(c, ship);
}

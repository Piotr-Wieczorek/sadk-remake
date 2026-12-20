using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Expeditions (sadk-resurrected docs/sim/navy.md §3.10; navy-and-military.md §6) on MP_6P_ship_ahoi: an idle ship of player 0 is
/// assigned to the route from its harbour toward the free harbour across the water, gathers a soldier and the guard house's
/// materials from the castle over a street to the harbour flag, sails, waits for the order, lands and places the building.
/// </summary>
public sealed class ExpeditionTests(ITestOutputHelper output)
{
    const string Map = "MP_6P_ship_ahoi";

    // player 0's harbour (36, 71), the free harbour across its route (45, 55), the route; the castle's flag
    static readonly EntityId HomeHarbour = new(155019), FarHarbour = new(175051), Route = new(175082);
    static readonly MapPos CastleFlag = new(42, 75);

    sealed record Run(World World, NavySystem Navy, StreetNetSystem Net)
    {
        public void Step(int n = 1)
        {
            for (int i = 0; i < n; i++)
            {
                World.BeginTick();
                World.UpdateSystems();
                World.TakeEvents();
            }
        }
    }

    static Run? Open()
    {
        if (!MatchKit.Available) return null;
        var world = MatchKit.Build(MatchKit.Map(Map));
        world.TakeEvents();
        return new Run(world, world.System<NavySystem>(), world.System<StreetNetSystem>());
    }

    [Fact]
    public void AModsCodeAsksTheNavysOpenedQueriesAndPutsAShipOnAndOffARoute()
    {
        // the navy's opened operations: Movement::GetSpeed S 005b93b0, the free water test of the editor's ships, HarborExit::IsValid
        // S 005bbf40, NavyShipRoute::AddMovementRef S 005b73a0 and RemoveMovementRef S 005b73d0
        if (Open() is not { } run) return;
        run.Step();
        var navy = run.Navy;
        var home = navy.HarbourById(HomeHarbour)!;
        var route = navy.RouteById(Route)!;
        var exit = home.Exits[0];
        Assert.True(navy.IsValidExit(exit));
        Assert.True(navy.CanLieAt(exit.Cell));
        var ship = navy.CreateShip(0, exit.Cell);
        Assert.False(navy.CanLieAt(exit.Cell));
        Assert.True(navy.Navigation.Speed(ship) > 0);
        navy.SeaRoutes.AddRouteShip(route, ship);
        Assert.Contains(ship.Id, route.Ships);
        navy.SeaRoutes.RemoveRouteShip(route, ship);
        Assert.DoesNotContain(ship.Id, route.Ships);
    }

    [Heavy]
    [Fact]
    public void AnExpeditionLandsAndPlacesItsBuilding()
    {
        if (Open() is not { } run) return;
        run.Step();
        var navy = run.Navy;
        var home = navy.HarbourById(HomeHarbour)!;
        var far = navy.HarbourById(FarHarbour)!;
        var route = navy.RouteById(Route)!;
        Assert.Equal(0, home.Owner);
        Assert.Equal(-1, far.Owner);
        // a street from the castle's flag to the harbour flag
        var planner = run.World.System<StreetPlannerSystem>()[0];
        planner.BuildStreet(CastleFlag, StreetType.Land);
        planner.ExtendTo(home.Cell);
        Assert.NotNull(run.Net.BuildStreet(0, planner.TakePath(), StreetType.Land));
        // an idle ship anchored off the home harbour
        var ship = navy.CreateShip(0, home.Exits[0].Cell);
        run.Step();
        for (int t = 0; t < 300 && !(ship.Movement.LyingStill && !ship.Movement.MarkedTile.IsNone); t++) run.Step();
        Assert.True(ship.Movement.LyingStill);
        Assert.False(ship.Movement.MarkedTile.IsNone);
        // GetAssignShipBlockReason S 005ba970: allowed; the command assigns the ship and starts the expedition in state 0
        Assert.Equal(0, navy.GetAssignShipBlockReason(route, 0));
        Assert.True(navy.AssignNearestIdleShip(route, 0));
        Assert.True(ship.ExpeditionActive);
        Assert.Equal(1, navy.GetFoundColonyBlockReason(route, 1));
        int start = run.World.Tick, waiting = -1;
        for (int t = 0; t < 12000 && waiting < 0; t++)
        {
            run.Step();
            if (ship.ExpeditionState == ExpeditionStates.WaitingForOrders) waiting = run.World.Tick;
        }
        output.WriteLine($"assigned at tick {start}, waiting for orders at tick {waiting}");
        Assert.True(waiting > 0, $"the expedition did not arrive: state {ship.ExpeditionState}, units {ship.ExpeditionUnits.Count}, cargo {ship.Packages.Count} packages {ship.Settlers.Count} settlers");
        Assert.Equal(far.Id, ship.Movement.TargetHarbour);
        Assert.Single(ship.ExpeditionUnits);
        Assert.Equal(0, navy.GetFoundColonyBlockReason(route, 0));
        // 0x2001C: found
        navy.OrderPlayerExpeditionFoundColony(route, 0);
        run.Step(5);
        Assert.False(ship.ExpeditionActive);
        // the guard house stands near the far harbour, the harbour is player 0's, the ship serves the route as a ferry
        var village = run.World.System<VillageSystem>();
        var colony = village.Buildings.Single(b => b.Owner == 0 && HexGrid.Distance(b.Cell, far.Cell) < 9 && b.Definition.Military.TerritoryRange > 0);
        output.WriteLine($"colony {colony.Definition.Name} at {colony.Cell}, tick {run.World.Tick}");
        Assert.True(colony.Finished);
        Assert.Equal(0, far.Owner);
        Assert.Equal(route.Id, ship.Movement.Route);
        Assert.Empty(ship.ExpeditionUnits);
        // the soldier became the guard house's garrison and left the ship; the three planks aboard paid for the building
        Assert.Single(colony.Military.Garrison);
        Assert.Empty(ship.Settlers);
        Assert.Empty(ship.Packages);
        // the street from the harbour to the building's flag (the navy's planner, type 0)
        var entrance = run.Net.FlagById(colony.EntranceFlag)!;
        Assert.Contains(entrance.Links, l => l.Other.Cell == far.Cell);
    }
}

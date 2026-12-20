using Core.Game.Navy;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The piece <c>navy.seaStreet</c> (<see cref="ISeaStreet"/>: <c>IsStreetValidForPlayer</c> S 005b6d80, the end test of
/// <c>CanPlayerAssignShip</c> S 005b6d30) and the rule <c>navy.shipCapacity</c> (<see cref="IShipCapacityRule"/>: S 005bcc30,
/// S 005b9f30), docs/remake/mod-api.md api-30: core.game's are the original's; a mod's layers decide who serves a route, which
/// sea streets stay, and how much a ship takes, on a sea route of MP_6P_ship_ahoi with a ship of player 0 at one end.
/// </summary>
public sealed class NavySeaStreetTests
{
    static (World World, NavySystem Navy, ShipRoute Route, Ship Ship)? Open(params Type[] types)
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map("MP_6P_ship_ahoi");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map), MatchKit.Catalog(SimulationSource.Of("test", types)));
        var navy = world.System<NavySystem>();
        // a route of the map (no player owns an end at the start) and a ship of player 0 at one end
        var route = navy.Routes[0];
        var ship = navy.CreateShip(0, navy.HarbourById(route.HarbourA)!.Exits[0].Cell);
        return (world, navy, route, ship);
    }

    [Fact]
    public void CoreGamesAreTheOriginals()
    {
        var core = SimKit.Catalog(SimKit.CoreGame);
        var (name, impl) = Assert.Single(core.Named.Registry(NavyNames.SeaStreetRegistry)!.Entries);
        Assert.Equal((NavyNames.SeaStreet, typeof(SeaStreet)), (name, impl.Type));
        Assert.Null(core.Named.Record);
        if (Open() is not { } o) return;
        var (_, navy, route, ship) = o;
        Assert.IsType<SeaStreet>(navy.SeaStreet);
        Assert.IsType<CoreGameShipCapacity>(navy.ShipCapacity);
        // no player owns an end: none may assign a ship, no street is valid
        foreach (int player in new[] { 0, 1, 2, 3 })
        {
            Assert.False(navy.SeaRoutes.CanPlayerAssignShip(route, player));
            Assert.False(navy.SeaRoutes.IsStreetValidForPlayer(route, player));
        }
        // the cargo: twelve packages (sh_setStockLimit), no limit for a mission's soldiers
        Assert.Equal((ship.Type.Values.StockLimit, int.MaxValue), (navy.CapacityOf(ship, false), navy.CapacityOf(ship, true)));
    }

    [Fact]
    public void AModsLayersDecideWhoServesWhichStreetsStayAndWhatAShipTakes()
    {
        if (Open(typeof(ClosedSeaStreets), typeof(HalfHolds)) is not { } o) return;
        var (_, navy, route, ship) = o;
        Assert.IsType<ClosedSeaStreets>(navy.SeaStreet);
        Assert.IsType<HalfHolds>(navy.ShipCapacity);
        Assert.True(navy.SeaRoutes.CanPlayerAssignShip(route, 2));
        Assert.False(navy.SeaRoutes.CanPlayerAssignShip(route, 3));
        Assert.True(navy.SeaRoutes.IsStreetValidForPlayer(route, 1));
        Assert.False(navy.SeaRoutes.IsStreetValidForPlayer(route, 0));
        int half = ship.Type.Values.StockLimit / 2;
        Assert.Equal((half, 3), (navy.CapacityOf(ship, false), navy.CapacityOf(ship, true)));
        for (int i = 0; i < half - 1; i++) ship.Packages.Add(new EntityId(-1 - i));
        Assert.False(navy.Cargo.IsFull(ship));
        ship.Packages.Add(new EntityId(-100));
        Assert.True(navy.Cargo.IsFull(ship));
    }
}

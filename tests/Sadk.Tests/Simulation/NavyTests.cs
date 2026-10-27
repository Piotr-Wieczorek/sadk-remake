using Core.Game.Debug;
using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The navy (sadk-resurrected docs/sim/navy.md) on MP_6P_ship_ahoi, whose map stores six routes and twelve harbours: harbours
/// linked to the flag their territory owner gets, the stored route segments, the ship-building arithmetic, ships anchoring and
/// taking up ferry service with their sea street, movement timing, determinism.
/// </summary>
public sealed class NavyTests(ITestOutputHelper output)
{
    const string Map = "MP_6P_ship_ahoi";

    // player 0's harbour (36, 71) and the free harbour across its route (45, 55)
    static readonly EntityId HomeHarbour = new(155019), FarHarbour = new(175051), Route = new(175082);

    static (World World, Ticker Host)? Open()
    {
        if (!MatchKit.Available) return null;
        var world = MatchKit.Build(MatchKit.Map(Map));
        world.TakeEvents();
        return (world, new Ticker(world));
    }

    // ticks the world directly: the tests place ships and territory between ticks, which the tick driver's fences refuse
    sealed class Ticker(World world)
    {
        public List<SimEvent> Step(int n)
        {
            var events = new List<SimEvent>();
            for (int i = 0; i < n; i++)
            {
                world.BeginTick();
                world.UpdateSystems();
                events.AddRange(world.TakeEvents());
            }
            return events;
        }
    }

    [Fact]
    public void HarboursLinkToTheirTerritoryOwners()
    {
        if (Open() is not var (world, host)) return;
        var navy = world.System<NavySystem>();
        Assert.All(navy.Harbours, h => Assert.Equal(-1, h.Owner));
        var events = host.Step(1).OfType<HarbourLinked>().ToList();
        var net = world.System<StreetNetSystem>();
        var home = navy.HarbourById(HomeHarbour)!;
        // Harbor::PlaceFlagAndRevealExitsForCellOwner S 005b5670 → Logic_PlaceFlag → Harbor::AttachFlag S 005b49f0 on tick 0
        Assert.Equal(0, home.Owner);
        var flag = net.FlagById(home.Flag)!;
        Assert.Equal(home.Cell, flag.Cell);
        Assert.Equal(home.Id, flag.Harbour);
        Assert.Contains(events, e => e.Harbour == home.Id && e.Flag == flag.Id && e.Owner == 0);
        // the free harbour across the route lies in nobody's territory
        Assert.Equal(-1, navy.HarbourById(FarHarbour)!.Owner);
        // every linked harbour belongs to the territory owner of its cell
        var map = world.System<MapSystem>();
        foreach (var h in navy.Harbours.Where(h => h.Owner >= 0)) Assert.Equal(map.TerritoryAt(h.Cell), h.Owner);
    }

    [Fact]
    public void RouteSegmentsRunFromTargetToStart()
    {
        var path = new[] { new MapPos(0, 0), new MapPos(1, 0), new MapPos(2, 0), new MapPos(3, 0), new MapPos(4, 0) };
        var cells = new List<MapPos>();
        // from comes first in the path: walked back from the end
        ShipNavigation.ExtractSegment(path, path[1], path[3], cells);
        Assert.Equal(new[] { path[3], path[2], path[1] }, cells);
        cells.Clear();
        ShipNavigation.ExtractSegment(path, path[3], path[1], cells);
        Assert.Equal(new[] { path[1], path[2], path[3] }, cells);
        // a ship off the route: path[1] .. the end (MapPosVector_ExtractSegment S 005bd900, navy.md §3.4)
        cells.Clear();
        ShipNavigation.ExtractSegment(path, new MapPos(9, 9), path[1], cells);
        Assert.Equal(path.Skip(1), cells);
    }

    [Fact]
    public void AVisitAddsThirtyOneStrokes()
    {
        // ShipConstruct S 0077fa30 / S 0077f9c0 with the shipped sh_setConstructTime(30), frame cost 4, cost 8 (navy.md §3.3):
        // 31/120 per visit in the frame phase, 31/240 in the main phase, so 4 + 8 = 12 visits
        var ship = new Ship();
        int visits = 0;
        while (!ship.Finished)
        {
            float constructTime = 30f;
            int n = 1f - ship.RemainingFrame < 1f ? 4 : 8;
            float perStroke = 1f / (n * constructTime);
            for (int stroke = 0; stroke < (int)constructTime + 1; stroke++) Shipyards.AddWork(ship, perStroke);
            visits++;
        }
        Assert.Equal(12, visits);
    }

    [Fact]
    public void IdleShipsAnchorAndTakeUpFerryService()
    {
        if (Open() is not var (world, host)) return;
        var navy = world.System<NavySystem>();
        var map = world.System<MapSystem>();
        host.Step(1);
        var home = navy.HarbourById(HomeHarbour)!;
        var far = navy.HarbourById(FarHarbour)!;
        // the far harbour becomes player 0's: its flag is placed by the next navy tick
        map.AddTerritorySource(far.Cell, 4, 0, true);
        host.Step(1);
        Assert.Equal(0, far.Owner);
        var route = navy.RouteById(Route)!;
        Assert.False(route.Street.IsValid);
        // a finished ship on the water off the home harbour's exit
        var ship = navy.CreateShip(0, home.Exits[0].Cell);
        Assert.Equal(0u, ship.ShipNumber);
        Assert.True(ship.Finished);
        int tick = 0;
        while (!ship.Movement.Route.IsValid && tick++ < 1000) host.Step(1);
        // an anchored ship lies still for 102 still ticks, then ReturnToOwnHarbor S 005bab60 links it to the own-to-own route
        Assert.True(ship.Movement.Route.IsValid, "the idle ship took no route");
        Assert.Equal(Route, ship.Movement.Route);
        Assert.Equal(ShipStates.Unloading, ship.State);
        Assert.Contains(ship.Id, route.Ships);
        // the route's sea street (UpdateSeaStreet S 005b71d0): type 3, harbour A's cell → exits → harbour B's cell
        var street = world.System<StreetNetSystem>().FindStreet(route.Street);
        Assert.NotNull(street);
        Assert.Equal(StreetType.Sea, street!.StreetType);
        Assert.Equal(route.Id, street.ShipRoute);
        Assert.Equal(navy.HarbourById(route.HarbourA)!.Cell, street.Path[0]);
        Assert.Equal(navy.HarbourById(route.HarbourB)!.Cell, street.Path[^1]);
        // the ship docks at the harbour it was sent to and waits there (states 3 → 1)
        for (int i = 0; i < 2000 && ship.State != ShipStates.WaitForPassengers; i++) host.Step(1);
        Assert.Equal(ShipStates.WaitForPassengers, ship.State);
        Assert.True(ship.Movement.LyingStill);
        Assert.Contains(navy.Harbours.SelectMany(h => h.Exits).SelectMany(e => e.Docks), d => d.Ship == ship.Id && d.Cell == ship.Cell);
    }

    [Heavy]
    [Fact]
    public void ShipsSailOneCellPerSpeedFraction()
    {
        if (Open() is not var (world, host)) return;
        var navy = world.System<NavySystem>();
        host.Step(1);
        var home = navy.HarbourById(HomeHarbour)!;
        var ship = navy.CreateShip(0, home.Exits[0].Cell);
        // record the ticks between cell changes while the ship sails to its anchorage
        var changes = new List<int>();
        var last = ship.Cell;
        for (int i = 0; i < 400; i++)
        {
            host.Step(1);
            if (ship.Cell != last)
            {
                changes.Add(world.Tick);
                last = ship.Cell;
            }
        }
        if (changes.Count < 3) return;
        // bavarians sail at 0.06 cells per tick (sh_setSpeed): stepRate = 1 / (1 / 0.06f) in float32, a cell change when the
        // progress exceeds 1 (NMovement::Base::Update S 00772950), the overshoot carried
        float speed = 0.06f;
        float rate = 1f / (1f / speed);
        var expected = new List<int>();
        float progress = 0f, carry = 0f;
        int t = 0;
        while (expected.Count < changes.Count + 1)
        {
            progress += rate;
            t++;
            if (progress >= 1f) carry = progress - 1f;
            if (progress > 1f)
            {
                expected.Add(t);
                t = 0;
                progress = carry;
            }
        }
        var gaps = changes.Zip(changes.Skip(1), (a, b) => b - a).ToList();
        Assert.Equal(expected.Skip(1).Take(gaps.Count), gaps);
    }

    [Heavy]
    [Fact]
    public void AShipyardBuildsOneShipAndGoes() => ShipyardBuildsOneShip(god: false);

    /// <summary>
    /// The maintainer's "ship construction (may be godmode related)": a god's ship-building site was completed at its placement
    /// (batch editing, <c>Construction::StartWithType</c> S 0055efa0), so no constructor came and no ship was ever made. God mode
    /// now builds it normally (<see cref="GodModeSystem"/>): the constructor comes, the ship stands on
    /// <c>FindShipPlacement</c> S 005b4370's water cell, rises on the slipway and the site goes.
    /// </summary>
    [Heavy]
    [Fact]
    public void AGodsShipyardBuildsItsShipOnTheSlipwayToo() => ShipyardBuildsOneShip(god: true);

    void ShipyardBuildsOneShip(bool god)
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map(Map);
        var world = MatchKit.Build(loaded, MatchKit.Setup(loaded) with { GodPlayers = god ? new[] { 0 } : Array.Empty<int>() });
        world.TakeEvents();
        var host = new Ticker(world);
        var navy = world.System<NavySystem>();
        var map = world.System<MapSystem>();
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        host.Step(1);
        // the one cell where player 0 may place a ship-building site (size 0x10 in the construction flags)
        MapPos? site = null;
        for (int y = 0; y < map.Height && site is null; y++)
            for (int x = 0; x < map.Width; x++)
                if ((map.ConstructionFlagsAt(new MapPos(x, y), 0) & 0x1f) == 0x10)
                {
                    site = new MapPos(x, y);
                    break;
                }
        Assert.NotNull(site);
        Assert.True(MatchKit.Registry.TryGet(BaseKinds.Building, "shipBuilding", out var type));
        Assert.True(world.Execute(new PlaceBuilding(type.OriginalId!.Value, site!.Value.X, site.Value.Y), 0).Accepted);
        var yard = village.BuildingAt(site.Value)!;
        var yardFlag = village.EntranceFlagCell(yard);
        var castleFlag = village.Buildings.First(b => b.Owner == 0 && !b.UnderConstruction).Cell;
        Assert.True(world.Execute(new StartStreet(yardFlag.X, yardFlag.Y, false), 0).Accepted);
        Assert.True(world.Execute(new ExtendStreet(net.FlagsOf(0)[0].Cell.X, net.FlagsOf(0)[0].Cell.Y), 0).Accepted);
        // the site stays a site: its construction is the ship's
        Assert.True(yard.UnderConstruction);
        var placement = navy.FindShipPlacement(yard.Cell, yard.Definition.Production.WorkingRadius, 0);
        var messages = new List<MessagePosted>();
        Ship? ship = null;
        float lastFrame = 1f;
        for (int i = 0; i < 12000 && village.ById(yard.Id) is not null; i++)
        {
            messages.AddRange(host.Step(1).OfType<MessagePosted>());
            if (ship is null && navy.Ships.FirstOrDefault(s => s.Owner == 0) is { } made)
            {
                ship = made;
                // made unfinished on the placement's water cell, hammered at from its shore cell
                Assert.Equal((placement.Water, placement.Shore), (ship.Cell, ship.BuildCell));
                Assert.False(ship.Finished);
                Assert.Equal((1f, 1f), (ship.RemainingFrame, ship.RemainingMain));
            }
            if (ship is not null)
            {
                // the frame is consumed first and never grows
                Assert.True(ship.RemainingFrame <= lastFrame);
                lastFrame = ship.RemainingFrame;
            }
        }
        output.WriteLine($"god {god}: site {yard.Cell} (flag {yardFlag}, street to {net.FlagsOf(0)[0].Cell}), ship {ship?.Id} at {ship?.Cell}, finished at tick {world.Tick}");
        Assert.NotNull(ship);
        Assert.Null(village.ById(yard.Id));
        Assert.True(ship!.Finished);
        Assert.True(map.HasBits(ship.BuildCell, GridBits.Shore));
        Assert.True(map.HasBits(ship.Cell, GridBits.Water));
        Assert.Contains(messages, m => m.MessageKey == "!Ship constructed" && m.Player == 0);
        Assert.Single(navy.Ships, s => s.Owner == 0);
    }

    [Heavy]
    [Fact]
    public void TheNavyIsDeterministic()
    {
        if (!MatchKit.Available) return;
        uint Run()
        {
            var world = MatchKit.Build(MatchKit.Map(Map));
            var host = new Ticker(world);
            var navy = world.System<NavySystem>();
            host.Step(1);
            world.System<MapSystem>().AddTerritorySource(navy.HarbourById(FarHarbour)!.Cell, 4, 0, true);
            navy.CreateShip(0, navy.HarbourById(HomeHarbour)!.Exits[0].Cell);
            host.Step(600);
            return world.ComputeStateHash();
        }
        Assert.Equal(Run(), Run());
    }
}

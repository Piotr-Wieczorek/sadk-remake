using Core.Game;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using SimTestTypes;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The sea link <c>military.seaLink</c> (<see cref="ISeaLink"/>, mod-surface.md N1) and the rule <c>military.attackReach</c> on
/// MP_6P_ship_ahoi, with the setup of <see cref="SeaAttackTests"/>: player 0 (a god) has two guard houses by its harbour (36, 71)
/// and an idle ship off it, player 1 the harbour (45, 55) across the route and a castle 6 cells from it. core.game's link
/// answers as the original's code did; a mod's layer over each step is asked and its answer used (<see cref="ProbeSeaLink"/>);
/// the attack button's failure text names the most telling reason (decision 15); refined's fix counts only a ship that can carry
/// the fight (decision 14).
/// </summary>
public sealed class SeaLinkTests(ITestOutputHelper output)
{
    static readonly EntityId HomeHarbour = new(155019), FarHarbour = new(175051), Route = new(175082);

    sealed record Sea(World World, Harbour Home, Harbour Far, Building Guard, Building Guard2, Building Target, Ship? Ship)
    {
        public MilitarySystem Military => World.System<MilitarySystem>();
        public NavySystem Navy => World.System<NavySystem>();
        public AttackDispatch Dispatch => Military.AttackDispatch;
        public ISeaLink Link => Military.SeaLink;

        // a question outside every dispatch (the attack button's)
        public SeaLinkContext Outside => Dispatch.SeaContext(false);

        public void Step(int n = 1)
        {
            for (int i = 0; i < n; i++)
            {
                World.BeginTick();
                World.UpdateSystems();
                World.TakeEvents();
            }
        }

        // the dispatch of an attack's attackers, as StartAttack asks
        public SeaLinkContext Dispatching(Fight f) => Dispatch.SeaContext(true) with { Dispatching = f, MissionShipsReady = true };

        public int Shown() => Military.CountAttackersByKind(0, Target.Id, 1f, false) is var (s, b) ? s + b : 0;
    }

    // guards: false leaves player 0 without guard houses, so its territory stays out of the target's ring (S 00575850) and only a
    // landing brings the target in reach
    static Sea? Setup(SimulationCatalog? catalog = null, bool ship = true, bool guards = true)
    {
        if (!MatchKit.Available) return null;
        var loaded = MatchKit.Map("MP_6P_ship_ahoi");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded) with { GodPlayers = new[] { 0 } }, catalog);
        world.TakeEvents();
        var village = world.System<VillageSystem>();
        var navy = world.System<NavySystem>();
        var map = world.System<MapSystem>();
        var net = world.System<StreetNetSystem>();
        var sea = new Sea(world, null!, null!, null!, null!, null!, null);
        sea.Step();
        var home = navy.HarbourById(HomeHarbour)!;
        var far = navy.HarbourById(FarHarbour)!;
        map.AddTerritorySource(far.Cell, 4, 1, true);
        sea.Step();
        var castle0 = village.Buildings.First(b => b.Owner == 0);
        var castle1 = village.Buildings.First(b => b.Owner == 1);
        var cell = far.Cell;
        for (int i = 0; i < 6; i++) cell = HexGrid.Step(cell, 3);
        var target = village.PlaceBuilding(world.System<PlayerTable>()[1], castle1.Type!, cell);
        Building Guard(int max, int min)
        {
            var entry = world.Registry!.Get(BaseKinds.Building, "guardHouse");
            foreach (var c in Enumerable.Range(0, max + 1).SelectMany(d => d == 0 ? new[] { home.Cell } : HexGrid.Ring(home.Cell, d)))
            {
                if (HexGrid.Distance(c, home.Cell) < min || !map.Query.CanPlaceBuildingTypeAt((BuildingDef)entry.Definition!, c, 0)) continue;
                if (!world.Execute(new PlaceBuilding(entry.OriginalId!.Value, c.X, c.Y), 0).Accepted) continue;
                var b = village.BuildingAt(c)!;
                var flag = net.FlagById(b.EntranceFlag)!;
                var to = net.FlagById(castle0.EntranceFlag)!.Cell;
                Assert.True(world.Execute(new StartStreet(flag.Cell.X, flag.Cell.Y, false), 0).Accepted && world.Execute(new ExtendStreet(to.X, to.Y), 0).Accepted);
                return b;
            }
            throw new InvalidOperationException("no place for a guard house");
        }
        var guard = guards ? Guard(8, 3) : null;
        var guard2 = guards ? Guard(10, 5) : null;
        var s = ship ? navy.CreateShip(0, home.Exits[0].Cell) : null;
        sea = sea with { Home = home, Far = far, Guard = guard!, Guard2 = guard2!, Target = target, Ship = s };
        bool Manned(Building? b) => b is null || b.Military.Garrison.Count >= 2;
        // at least one pass of the enemy distances (every 11th tick), which makes the target attackable
        for (int i = 0; i < 3000 && (i < 12 || !(Manned(guard) && Manned(guard2) && (s is null || !s.Movement.MarkedTile.IsNone && s.Movement.LyingStill))); i++)
            sea.Step();
        Assert.True(Manned(guard) && Manned(guard2));
        return sea;
    }

    [Fact]
    public void TheOriginalSeaLinkFindsTheLandingTheOwnHarbourAndTheShip()
    {
        if (Setup() is not { } sea) return;
        var (link, c, ship) = (sea.Link, sea.Outside, sea.Ship!);
        // core.game alone: its own link and rule, and no named record (the checksum takes nothing of them)
        Assert.IsType<SeaLink>(link);
        Assert.IsType<OriginalAttackReach>(sea.Military.AttackReach);
        Assert.Null(sea.World.Named.Record);
        Assert.Same(sea.Far, link.NearestLanding(c, sea.Target, 0));
        Assert.Same(sea.Far, link.FindLanding(c, sea.Target, 0));
        Assert.True(link.IsInReach(c, sea.Target, 0));
        var pair = link.FindSeaLink(c, sea.Guard, sea.Target);
        Assert.NotNull(pair);
        Assert.Same(sea.Home, pair.Home);
        Assert.Same(sea.Far, pair.Landing);
        Assert.Same(sea.Navy.FindExitConnectedTo(sea.Home, sea.Far), pair.Exit);
        Assert.Equal(Route, pair.Route.Id);
        Assert.Equal(HexGrid.Distance(sea.Guard.Cell, sea.Home.Cell), pair.Distance);
        // the guard house stands on another landmass than the target: the reach is the sea link's falloff
        Assert.Equal(AttackDispatch.Falloff(pair.Distance), link.Reach(c, sea.Guard, sea.Target));
        Assert.Equal(AttackDispatch.Falloff(pair.Distance), sea.Dispatch.Reach(c, sea.Guard, sea.Target));
        Assert.True(link.IsReachableBySea(c, sea.Target, sea.Guard));
        Assert.True(link.GoesBySea(c, sea.Guard, sea.Target));
        Assert.False(link.DefendsBySea(c, sea.Guard2, sea.Guard));
        Assert.Same(ship, link.ShipFor(c, pair, 0));
        Assert.Equal(HexGrid.Distance(sea.Home.Cell, sea.Guard.Cell), link.SeaDistanceToEnemy(c, sea.Guard.Cell, 0, false, EnemyDistances.NoEnemyDistance));
        Assert.Equal(HexGrid.Distance(sea.Home.Cell, sea.Guard.Cell), sea.Military.EnemyDistances.MinDistanceToEnemyMilitaryBuilding(sea.Guard.Cell, 0, false));
        Assert.Equal(0, sea.Dispatch.Availability(0, sea.Target.Id));
        int shown = sea.Shown();
        Assert.True(shown > 0);
        // the attack: the idle ship linked to the route and the fight, the soldiers sent with it
        var fight = sea.Dispatch.StartAttack(0, sea.Target, 1f);
        output.WriteLine($"shown {shown}, sent {fight.Sides[0].Soldiers.Count}, ships {fight.Ships.Count}");
        Assert.Equal(new[] { ship.Id }, fight.Ships);
        Assert.Equal(fight.Id, ship.MilitaryFight);
        Assert.Equal(shown, fight.Sides[0].Soldiers.Count);
        Assert.All(fight.Sides[0].Soldiers, id => Assert.Equal(ship.Id, sea.Military.SoldierById(id)!.Ship));
    }

    /// <summary>
    /// Decision 15: the failure text of an attack across the water names the reason of the harbour in reach. The original's reason
    /// is the last harbour <c>FindNearestWithPlayerShipRoute</c> S 005b6090 evaluated: player 1's harbour (29, 47) comes after
    /// (45, 55) in the list and has no route to player 0 (status 2), so the button said "out of range" (1) whether the route's
    /// ship was busy or missing.
    /// </summary>
    [Fact]
    public void TheFailureTextNamesTheBusyShipOrTheMissingOne()
    {
        if (Setup(guards: false) is not { } sea) return;
        var ship = sea.Ship!;
        // in reach by the landing only; the castle sends no attackers: "no soldiers"
        Assert.Same(sea.Far, sea.Link.FindLanding(sea.Outside, sea.Target, 0));
        Assert.Equal(8, sea.Dispatch.Availability(0, sea.Target.Id));
        // the ship carries another fight (an attack on player 1's headquarters, which sends nobody)
        var castle1 = sea.World.System<VillageSystem>().Buildings.First(b => b.Owner == 1 && b != sea.Target);
        var other = sea.Dispatch.StartAttack(0, castle1, 1f);
        Assert.Empty(other.Sides[0].Soldiers);
        sea.Navy.StartMission(ship, sea.Navy.RouteById(Route)!, other);
        int status = -1;
        Assert.Null(sea.Navy.FindNearestWithPlayerShipRoute(sea.Target.Cell, 0, 1, false, ref status));
        Assert.Equal(2, status);
        Assert.Null(sea.Link.FindLanding(sea.Outside, sea.Target, 0));
        Assert.Equal(SeaLink.Failures.ShipBusy, sea.Link.LandingFailure(sea.Outside, sea.Target, 0));
        Assert.Equal(4, sea.Dispatch.Availability(0, sea.Target.Id));

        // no ship at all: "no ship available" (2), which the original never showed
        if (Setup(ship: false, guards: false) is not { } bare) return;
        Assert.Null(bare.Link.FindLanding(bare.Outside, bare.Target, 0));
        Assert.Equal(SeaLink.Failures.NoShip, bare.Link.LandingFailure(bare.Outside, bare.Target, 0));
        Assert.Equal(2, bare.Dispatch.Availability(0, bare.Target.Id));
        // a target out of every landing's reach: "out of range" (1)
        var far = bare.World.System<VillageSystem>().PlaceBuilding(bare.World.System<PlayerTable>()[1], bare.Target.Type!,
            Enumerable.Range(0, 20).Aggregate(bare.Far.Cell, (c, _) => HexGrid.Step(c, 3)));
        Assert.Equal(SeaLink.Failures.NoLanding, bare.Link.LandingFailure(bare.Outside, far, 0));
    }

    /// <summary>
    /// A mod's layer over every step (<see cref="ProbeSeaLink"/>): each step is asked where the original asks it, and its answer is
    /// what the simulation uses. Without answers the layer changes nothing.
    /// </summary>
    [Fact]
    public void EveryStepIsAskedAndItsAnswerUsed()
    {
        if (Setup(MatchKit.Catalog(SimulationSource.Of("test", typeof(ProbeSeaLink), typeof(SeaLinkProbe)))) is not { } sea) return;
        var probe = sea.World.System<SeaLinkProbe>();
        var d = sea.Dispatch;
        Assert.IsType<ProbeSeaLink>(sea.Link);
        int Availability() => d.Availability(0, sea.Target.Id);
        void With(Action check, params (string Step, object? Answer)[] answers)
        {
            probe.Asked.Clear();
            foreach (var (step, answer) in answers) probe.Answers[step] = answer;
            check();
            foreach (var (step, _) in answers)
            {
                Assert.True(probe.Asked.GetValueOrDefault(step) > 0, $"{step} was not asked");
                probe.Answers.Remove(step);
            }
        }

        // no answers: the base's
        Assert.Equal(0, Availability());
        int shown = sea.Shown();
        Assert.True(shown > 0);
        foreach (var step in new[] { "IsInReach", "FindLanding", "NearestLanding", "FindSeaLink", "Reach", "IsReachableBySea" })
            Assert.True(probe.Asked.GetValueOrDefault(step) > 0, $"{step} was not asked");

        // out of reach with a landing in range: "out of range"
        With(() => Assert.Equal(1, Availability()), ("IsInReach", false));
        // the guard houses' territory reaches the target's ring, so it stays in reach; without a landing no soldier counts
        With(() => Assert.Equal(8, Availability()), ("FindLanding", null));
        With(() => Assert.Equal(8, Availability()), ("NearestLanding", null));
        With(() => Assert.Equal(2, Availability()), ("IsInReach", false), ("FindLanding", null), ("LandingFailure", SeaLink.Failures.NoShip));
        With(() => Assert.Equal(0, sea.Shown()), ("FindSeaLink", null));
        With(() => Assert.Equal(0, sea.Shown()), ("IsReachableBySea", false));
        With(() => Assert.True(sea.Shown() < shown), ("Reach", 0.5f));
        With(() => Assert.Equal(1, sea.Military.EnemyDistances.MinDistanceToEnemyMilitaryBuilding(sea.Guard.Cell, 0, false)), ("SeaDistanceToEnemy", 1));
        With(() =>
        {
            var overland = new List<Building>();
            var bySea = new List<Building>();
            d.DispatchAttackers(0, sea.Target, 1f, (b, _) => overland.Add(b), (b, _) => bySea.Add(b));
            Assert.Contains(sea.Guard, overland);
            Assert.Empty(bySea);
        }, ("GoesBySea", false));
        With(() =>
        {
            var bySea = new List<Building>();
            d.DispatchDefenders(sea.Guard, 1f, (_, _) => { }, (b, _) => bySea.Add(b));
            Assert.Contains(sea.Guard2, bySea);
        }, ("DefendsBySea", true));
        // without the probe's answer the defenders go overland, as the original sends them
        var defenders = new List<Building>();
        d.DispatchDefenders(sea.Guard, 1f, (_, _) => { }, (b, _) => defenders.Add(b));
        Assert.Empty(defenders);

        // the ship busy with another fight: not ready outside a dispatch, unless the layer says so
        var ship = sea.Ship!;
        var castle1 = sea.World.System<VillageSystem>().Buildings.First(b => b.Owner == 1 && b != sea.Target);
        var other = d.StartAttack(0, castle1, 1f);
        Assert.Empty(other.Sides[0].Soldiers);
        sea.Navy.StartMission(ship, sea.Navy.RouteById(Route)!, other);
        Assert.Equal(8, Availability());
        With(() => Assert.Equal(0, Availability()), ("CountsAsReady", true));
        // the attack takes the ship the layer names although it carries the other fight
        Fight? fight = null;
        With(() => fight = d.StartAttack(0, sea.Target, 1f), ("ShipFor", ship));
        Assert.NotEmpty(fight!.Sides[0].Soldiers);
        Assert.All(fight.Sides[0].Soldiers, id => Assert.Equal(ship.Id, sea.Military.SoldierById(id)!.Ship));
    }

    /// <summary>
    /// <see cref="ISeaLink.PrepareShip"/>'s answer is the ship the attack sends its soldiers with: none sends nobody by sea, and
    /// the idle ship is not taken.
    /// </summary>
    [Fact]
    public void ThePreparedShipCarriesTheAttack()
    {
        if (Setup(MatchKit.Catalog(SimulationSource.Of("test", typeof(ProbeSeaLink), typeof(SeaLinkProbe)))) is not { } sea) return;
        var probe = sea.World.System<SeaLinkProbe>();
        probe.Answers["PrepareShip"] = null;
        var fight = sea.Dispatch.StartAttack(0, sea.Target, 1f);
        Assert.True(probe.Asked["PrepareShip"] > 0);
        Assert.False(probe.Asked.ContainsKey("ShipFor"));
        Assert.Empty(fight.Sides[0].Soldiers);
        Assert.Empty(fight.Ships);
        Assert.False(sea.Ship!.MilitaryActive);
    }

    /// <summary>
    /// Decision 14, refined's fix: while an attack dispatches, the player's ship on the route counts as ready only when it carries
    /// that attack, and a building counts by sea only when its route's ship can carry the fight. With the fix off the stack is
    /// core.game's and the original's count stands.
    /// </summary>
    [Fact]
    public void RefinedCountsOnlyAShipThatCanCarryTheFight()
    {
        // refined with this fix alone
        var only = MatchKit.RefinedFixesOff.Where(f => f.Name != "seaAttackShips").ToArray();
        if (Setup(MatchKit.RefinedCatalog(only)) is not { } sea) return;
        Assert.IsType<Refined.SeaAttackShipsCarryTheirFight>(sea.Link);
        var ship = sea.Ship!;
        var first = sea.Dispatch.StartAttack(0, sea.Target, 1f);
        Assert.Equal(new[] { ship.Id }, first.Ships);
        var castle1 = sea.World.System<VillageSystem>().Buildings.First(b => b.Owner == 1 && b != sea.Target);
        var second = sea.Dispatch.StartAttack(0, castle1, 1f);
        // the first attack's own dispatch still counts its ship; the second's does not
        Assert.True(sea.Link.CountsAsReady(sea.Dispatching(first), ship));
        Assert.False(sea.Link.CountsAsReady(sea.Dispatching(second), ship));
        Assert.Same(sea.Far, sea.Link.FindLanding(sea.Dispatching(first), sea.Target, 0));
        Assert.Null(sea.Link.FindLanding(sea.Dispatching(second), sea.Target, 0));
        Assert.Null(sea.Link.FindSeaLink(sea.Dispatching(second), sea.Guard2, sea.Target));

        // the fix off: core.game's link, which counts the busy ship as ready for any attack
        if (Setup(MatchKit.RefinedCatalog(MatchKit.RefinedFixesOff)) is not { } original) return;
        Assert.IsType<SeaLink>(original.Link);
        var originalShip = original.Ship!;
        var a = original.Dispatch.StartAttack(0, original.Target, 1f);
        var castle = original.World.System<VillageSystem>().Buildings.First(b => b.Owner == 1 && b != original.Target);
        var b2 = original.Dispatch.StartAttack(0, castle, 1f);
        Assert.Equal(new[] { originalShip.Id }, a.Ships);
        Assert.True(original.Link.CountsAsReady(original.Dispatching(b2), originalShip));
        Assert.Same(original.Far, original.Link.FindLanding(original.Dispatching(b2), original.Target, 0));
        Assert.NotNull(original.Link.FindSeaLink(original.Dispatching(b2), original.Guard2, original.Target));
        // the ship it counts cannot carry the second attack: the original sends nobody with it
        Assert.Null(original.Link.ShipFor(original.Dispatching(b2), original.Link.FindSeaLink(original.Dispatching(b2), original.Guard2, original.Target)!, 0));
    }

    [Fact]
    public void TheAttackReachRuleIsAskedForBothDistances()
    {
        if (Setup(MatchKit.Catalog(SimulationSource.Of("test", typeof(HalfReachBySea)))) is not { } sea) return;
        Assert.IsType<HalfReachBySea>(sea.Military.AttackReach);
        var c = sea.Outside;
        var pair = sea.Link.FindSeaLink(c, sea.Guard, sea.Target)!;
        Assert.Equal(AttackDispatch.Falloff(pair.Distance) / 2, sea.Dispatch.Reach(c, sea.Guard, sea.Target));
        Assert.Equal(AttackDispatch.Falloff(HexGrid.Distance(sea.Guard.Cell, sea.Guard2.Cell)), sea.Dispatch.OverlandReach(sea.Guard, sea.Guard2));
    }

    // ── the defence by sea a mod writes (DefendersBySea) ─────────────────────────────────────────────────────────────────

    // MP_2P_oases: the harbour (82, 50) on landmass 17 has two routes, 54015 to (68, 34) on landmass 8 and 54016 to (68, 66) on
    // landmass 33
    static readonly EntityId Attacked = new(53979), North = new(53975), South = new(53978), NorthRoute = new(54015), SouthRoute = new(54016);

    sealed record Defence(World World, Building Target, Building Beside, Building? FromNorth, Building? FromSouth, Building Attacker, Ship[] Ships)
    {
        public MilitarySystem Military => World.System<MilitarySystem>();
        public NavySystem Navy => World.System<NavySystem>();
    }

    // player 1 (a god) owns the three harbours, its target guard house by the attacked one, a second guard house on that landmass
    // and one by each other harbour; player 0 (a god) a guard house on the target's landmass; player 1's ships serve the streets
    // named; each god's guard house holds one soldier
    static Defence? DefenceSetup(bool north, bool south, params EntityId[] streetShips)
    {
        if (!MatchKit.Available) return null;
        var loaded = MatchKit.Map("MP_2P_oases");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded) with { GodPlayers = new[] { 0, 1 } },
            MatchKit.Catalog(SimulationSource.Of("test", typeof(DefendersBySea), typeof(DefenceMission))));
        world.TakeEvents();
        void Step(int n)
        {
            for (int i = 0; i < n; i++)
            {
                world.BeginTick();
                world.UpdateSystems();
                world.TakeEvents();
            }
        }
        Step(1);
        var navy = world.System<NavySystem>();
        var map = world.System<MapSystem>();
        var village = world.System<VillageSystem>();
        var entry = world.Registry!.Get(BaseKinds.Building, "guardHouse");
        var attacked = navy.HarbourById(Attacked)!;
        foreach (var h in new[] { attacked, navy.HarbourById(North)!, navy.HarbourById(South)! }) map.AddTerritorySource(h.Cell, 8, 1, true);
        Step(1);
        Building Place(int player, MapPos around, int from, int to, Building? apart = null)
        {
            int continent = map.ContinentAt(around);
            foreach (var c in Enumerable.Range(from, to - from + 1).SelectMany(d => HexGrid.Ring(around, d)))
            {
                if (!map.InMap(c) || map.ContinentAt(c) != continent || apart is not null && HexGrid.Distance(c, apart.Cell) < 4) continue;
                if (!map.Query.CanPlaceBuildingTypeAt((BuildingDef)entry.Definition!, c, player)) continue;
                if (!world.Execute(new PlaceBuilding(entry.OriginalId!.Value, c.X, c.Y), player).Accepted) continue;
                return village.BuildingAt(c)!;
            }
            throw new InvalidOperationException($"no place for a guard house of {player} around {around}");
        }
        var target = Place(1, attacked.Cell, 3, 5);
        var beside = Place(1, attacked.Cell, 3, 7, target);
        var fromNorth = north ? Place(1, navy.HarbourById(North)!.Cell, 3, 6) : null;
        var fromSouth = south ? Place(1, navy.HarbourById(South)!.Cell, 3, 6) : null;
        // player 0's territory on the attacked landmass, 9 to 11 cells from the target
        var source = Enumerable.Range(9, 3).SelectMany(d => HexGrid.Ring(target.Cell, d))
            .First(c => map.InMap(c) && map.ContinentAt(c) == map.ContinentAt(target.Cell) && map.TerritoryAt(c) != 1 && HexGrid.Distance(c, attacked.Cell) > 8);
        map.AddTerritorySource(source, 3, 0, true);
        Step(1);
        var attacker = Place(0, source, 0, 3);
        var ships = streetShips.Select(r =>
        {
            var route = navy.RouteById(r)!;
            var home = navy.HarbourById(route.HarbourA == Attacked ? route.HarbourB : route.HarbourA)!;
            var ship = navy.CreateShip(1, navy.FindExitConnectedTo(home, attacked)!.Cell);
            navy.ReturnToOwnHarbour(ship);
            Assert.Equal(r, ship.Movement.Route);
            return ship;
        }).ToArray();
        var all = new[] { target, beside, fromNorth, fromSouth, attacker }.OfType<Building>().ToArray();
        var military = world.System<MilitarySystem>();
        for (int i = 0; i < 200 && !all.All(b => military.Garrisons.GarrisonOf(b).Any(military.Garrisons.IsAvailableInBuilding)); i++) Step(1);
        Assert.All(all, b => Assert.Contains(military.Garrisons.GarrisonOf(b), military.Garrisons.IsAvailableInBuilding));
        return new Defence(world, target, beside, fromNorth, fromSouth, attacker, ships);
    }

    // the attack from the target's own landmass, then the defenders' dispatch at the full fraction
    static Fight Attack(Defence d)
    {
        var fight = d.Military.AttackDispatch.StartAttack(0, d.Target, 1f);
        d.Military.AttackDispatch.DispatchDefenders(fight, 1f);
        return fight;
    }

    static Soldier[] Sent(Defence d, Fight f, int side, Building b) =>
        f.Sides[side].Soldiers.Select(id => d.Military.SoldierById(id)!).Where(s => s.Building == b.Id).ToArray();

    /// <summary>
    /// A defended harbour with two sea connections: the defenders across either route come by sea, each building over its own pair
    /// and ship; the defenders on the target's landmass and the attackers from it go overland; nobody is sent twice.
    /// </summary>
    [Fact]
    public void AModsDefendersComeOverBothRoutesOfTheAttackedHarbour()
    {
        if (DefenceSetup(north: true, south: true, NorthRoute, SouthRoute) is not { } d) return;
        var (northShip, southShip) = (d.Ships[0], d.Ships[1]);
        var link = d.Military.SeaLink;
        var c = d.Military.AttackDispatch.SeaContext(true);
        // each building its own pair, the land ones none
        var northPair = Assert.IsType<DefencePair>(link.FindSeaLink(c, d.FromNorth!, d.Target));
        var southPair = Assert.IsType<DefencePair>(link.FindSeaLink(c, d.FromSouth!, d.Target));
        Assert.Equal((North, NorthRoute, DefenceShip.RouteShip), (northPair.Home.Id, northPair.Route.Id, northPair.Kind));
        Assert.Equal((South, SouthRoute, DefenceShip.RouteShip), (southPair.Home.Id, southPair.Route.Id, southPair.Kind));
        Assert.Null(link.FindSeaLink(c, d.Beside, d.Target));
        Assert.False(link.DefendsBySea(c, d.Beside, d.Target));
        Assert.True(link.DefendsBySea(c, d.FromNorth!, d.Target));

        var fight = Attack(d);
        // the attacker from the target's landmass goes overland
        var attackers = Sent(d, fight, 0, d.Attacker);
        Assert.NotEmpty(attackers);
        Assert.All(attackers, s => Assert.False(s.Ship.IsValid));
        // the defenders beside the target overland, those across the water by the ship of their own route
        Assert.All(Sent(d, fight, 1, d.Beside), s => Assert.False(s.Ship.IsValid));
        Assert.NotEmpty(Sent(d, fight, 1, d.Beside));
        Assert.All(Sent(d, fight, 1, d.FromNorth!), s => Assert.Equal(northShip.Id, s.Ship));
        Assert.All(Sent(d, fight, 1, d.FromSouth!), s => Assert.Equal(southShip.Id, s.Ship));
        Assert.NotEmpty(Sent(d, fight, 1, d.FromNorth!));
        Assert.NotEmpty(Sent(d, fight, 1, d.FromSouth!));
        Assert.Equal(new[] { northShip.Id, southShip.Id }.Order(), fight.Ships.Order());
        Assert.Equal((NorthRoute, fight.Id), (northShip.Movement.Route, northShip.MilitaryFight));
        Assert.Equal((SouthRoute, fight.Id), (southShip.Movement.Route, southShip.MilitaryFight));
        // nobody twice: every soldier once in the fight, on one ship at most
        var all = fight.Sides[0].Soldiers.Concat(fight.Sides[1].Soldiers).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.Empty(northShip.MilitarySoldiers.Intersect(southShip.MilitarySoldiers));

        // the mission half (DefenceMission over navy.militaryMission): each ship boards its defenders at its own end and sails
        // them to the attacked harbour
        var landed = new HashSet<EntityId>();
        for (int i = 0; i < 6000 && landed.Count < 2 && d.Military.FightController.FightById(fight.Id) is not null; i++)
        {
            d.World.BeginTick();
            d.World.UpdateSystems();
            d.World.TakeEvents();
            foreach (var ship in new[] { northShip, southShip })
                if (ship.MilitaryState == MissionStates.LandAttackers && ship.Movement.TargetHarbour == Attacked) landed.Add(ship.Id);
        }
        output.WriteLine($"landing at the attacked harbour: {landed.Count} ships, fight {(d.Military.FightController.FightById(fight.Id) is null ? "over" : "on")}");
        Assert.Equal(2, landed.Count);
    }

    /// <summary>
    /// One ship for two routes: the first building across the water takes the route's ship, the second finds none and stays home
    /// (nothing is dispatched twice); alone, the building whose route has no ship borrows the other street's ship.
    /// </summary>
    [Fact]
    public void OneShipForTwoRoutesIsTakenOnceOrBorrowed()
    {
        if (DefenceSetup(north: true, south: true, NorthRoute) is not { } d) return;
        var ship = d.Ships[0];
        var fight = Attack(d);
        var byNorth = Sent(d, fight, 1, d.FromNorth!);
        var bySouth = Sent(d, fight, 1, d.FromSouth!);
        output.WriteLine($"north {byNorth.Length}, south {bySouth.Length}, ships {string.Join(",", fight.Ships)}");
        Assert.Equal(new[] { ship.Id }, fight.Ships);
        // exactly one of the two buildings went, with the ship; the other kept its soldiers
        Assert.True(byNorth.Length > 0 ^ bySouth.Length > 0);
        Assert.All(byNorth.Concat(bySouth), s => Assert.Equal(ship.Id, s.Ship));

        // the building on the shipless route alone: it borrows the ship of the other street
        if (DefenceSetup(north: false, south: true, NorthRoute) is not { } alone) return;
        var borrowed = alone.Ships[0];
        var pair = Assert.IsType<DefencePair>(alone.Military.SeaLink.FindSeaLink(alone.Military.AttackDispatch.SeaContext(true), alone.FromSouth!, alone.Target));
        Assert.Equal((SouthRoute, DefenceShip.StreetShip), (pair.Route.Id, pair.Kind));
        var f = Attack(alone);
        Assert.NotEmpty(Sent(alone, f, 1, alone.FromSouth!));
        Assert.All(Sent(alone, f, 1, alone.FromSouth!), s => Assert.Equal(borrowed.Id, s.Ship));
        Assert.Equal((SouthRoute, f.Id, true), (borrowed.Movement.Route, borrowed.MilitaryFight, borrowed.MilitaryActive));
        Assert.DoesNotContain(borrowed.Id, alone.Navy.RouteById(NorthRoute)!.Ships);
    }
}

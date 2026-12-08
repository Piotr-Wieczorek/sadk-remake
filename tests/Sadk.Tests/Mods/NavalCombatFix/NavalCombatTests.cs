using Core.Game;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Settlers;
using Core.Game.Village;
using NavalCombatFix;
using NavalCombatFix.Combat;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.Mods.NavalCombatFix;

/// <summary>
/// navalcombatfix's combat half (src/Mods/NavalCombatFix/Simulation/Combat) in matches with the real mod and its match settings:
/// defences and attacks through own harbours on MP_2P_oases (the harbour 53979 with two sea routes), a lost sea attack and a
/// retreat pickup on MP_6P_ship_ahoi, each switch off against core.game alone, saves mid-way, and the mod beside refined.
/// </summary>
public sealed class NavalCombatTests(ITestOutputHelper output)
{
    // ── matches ────────────────────────────────────────────────────────────────────────────────────────────────────────

    // {core.game, navalcombatfix} (and refined with seaAttackShips) with navalcombatfix's settings as a profile gives them
    static SimulationCatalog Catalog(bool refined, params (string Name, string Value)[] settings)
    {
        var values = new ModSettings();
        values.Declare("navalcombatfix", new NavalSettings());
        values.SetValues(settings.Select(s => ($"navalcombatfix.{s.Name}", s.Value)));
        if (refined)
        {
            // seaAttackShips on, refined's other fixes off (they are not what is tested, and placeChecks moves the setup's places)
            values.Declare("refined", new global::Refined.RefinedSettings());
            values.SetValues(MatchKit.RefinedFixesOff.Select(s => ($"refined.{s.Name}", s.Name == "seaAttackShips" ? "true" : s.Value)));
        }
        var sources = refined ? new[] { SimKit.CoreGame, SimKit.Refined, SimKit.NavalCombatFix } : new[] { SimKit.CoreGame, SimKit.NavalCombatFix };
        var c = SimulationCatalog.Build(sources, values);
        Assert.Empty(c.Diagnostics.Errors);
        return c;
    }

    static SimulationCatalog Naval(params (string Name, string Value)[] settings) => Catalog(false, settings);

    static List<SimEvent> Step(World world, int n = 1)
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

    // ── the defended harbour with two sea connections (MP_2P_oases) ────────────────────────────────────────────────────

    // the harbour (82, 50) on landmass 17 has two routes, 54015 to (68, 34) on landmass 8 and 54016 to (68, 66) on landmass 33
    static readonly EntityId Attacked = new(53979), North = new(53975), South = new(53978), NorthRoute = new(54015), SouthRoute = new(54016);

    sealed record Defence(World World, Building Target, Building Beside, Building? FromNorth, Building? FromSouth, Building Attacker, Ship[] Ships)
    {
        public MilitarySystem Military => World.System<MilitarySystem>();
        public NavySystem Navy => World.System<NavySystem>();
        public CombatBook? Book => World.TryGetSystem<CombatBook>(out var b) ? b : null;
        public Building[] Buildings => new[] { Target, Beside, FromNorth, FromSouth, Attacker }.OfType<Building>().ToArray();
    }

    // player 1 (a god) owns the three harbours, its target guard house by the attacked one, a second guard house on that landmass
    // and one by each other harbour asked for; player 0 (a god) a guard house on the target's landmass; player 1's ships serve the
    // streets named; each guard house holds its soldiers (SeaLinkTests' setup, here with the real mod)
    static Defence? DefenceSetup(SimulationCatalog catalog, bool north, bool south, params EntityId[] streetShips)
    {
        if (!MatchKit.Available) return null;
        var loaded = MatchKit.Map("MP_2P_oases");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded) with { GodPlayers = new[] { 0, 1 } }, catalog);
        world.TakeEvents();
        Step(world);
        var navy = world.System<NavySystem>();
        var map = world.System<MapSystem>();
        var village = world.System<VillageSystem>();
        var entry = world.Registry!.Get(BaseKinds.Building, "guardHouse");
        var attacked = navy.HarbourById(Attacked)!;
        foreach (var h in new[] { attacked, navy.HarbourById(North)!, navy.HarbourById(South)! }) map.AddTerritorySource(h.Cell, 8, 1, true);
        Step(world);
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
        Step(world);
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
        var d = new Defence(world, target, beside, fromNorth, fromSouth, attacker, ships);
        var military = d.Military;
        for (int i = 0; i < 200 && !d.Buildings.All(b => military.Garrisons.GarrisonOf(b).Any(military.Garrisons.IsAvailableInBuilding)); i++) Step(world);
        Assert.All(d.Buildings, b => Assert.Contains(military.Garrisons.GarrisonOf(b), military.Garrisons.IsAvailableInBuilding));
        return d;
    }

    // player 0's attack from the target's own landmass, then the defenders' dispatch at the full fraction
    static Fight Attack(Defence d)
    {
        var fight = d.Military.AttackDispatch.StartAttack(0, d.Target, 1f);
        d.Military.AttackDispatch.DispatchDefenders(fight, 1f);
        return fight;
    }

    static Soldier[] Sent(Defence d, Fight f, int side, Building b) =>
        f.Sides[side].Soldiers.Select(id => d.Military.SoldierById(id)!).Where(s => s.Building == b.Id).ToArray();

    static void AssertNobodyTwice(Fight fight, params Ship[] ships)
    {
        var all = fight.Sides[0].Soldiers.Concat(fight.Sides[1].Soldiers).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        for (int i = 0; i < ships.Length; i++)
            for (int j = i + 1; j < ships.Length; j++) Assert.Empty(ships[i].MilitarySoldiers.Intersect(ships[j].MilitarySoldiers));
    }

    // steps until each ship lies at the attacked harbour landing its soldiers (mission state 4) while the fight is on; the ships seen
    static HashSet<EntityId> UntilLanded(Defence d, Fight fight, params Ship[] ships)
    {
        var landed = new HashSet<EntityId>();
        for (int i = 0; i < 6000 && landed.Count < ships.Length && d.Military.FightController.FightById(fight.Id) is not null; i++)
        {
            Step(d.World);
            foreach (var ship in ships)
                if (ship.MilitaryState == MissionStates.LandAttackers && ship.Movement.TargetHarbour == Attacked) landed.Add(ship.Id);
        }
        return landed;
    }

    /// <summary>
    /// Acceptance case 1 (a tester's report: "make it work during the defence of a harbour with 2 connections"): the defenders
    /// across either route are sent, each building over its own best pair (home, landing, route) and its route's ship; nobody is
    /// dispatched twice; both ships sail their defenders to the attacked harbour while the fight is on. The defenders beside the
    /// target and the attacker from the target's landmass walk.
    /// </summary>
    [Fact]
    public void DefendersComeOverBothRoutesOfTheAttackedHarbour()
    {
        if (DefenceSetup(Naval(), north: true, south: true, NorthRoute, SouthRoute) is not { } d) return;
        var (northShip, southShip) = (d.Ships[0], d.Ships[1]);
        var link = d.Military.SeaLink;
        var c = d.Military.AttackDispatch.SeaContext(true);
        var northPair = Assert.IsType<OwnSeaLinkPair>(link.FindSeaLink(c, d.FromNorth!, d.Target));
        var southPair = Assert.IsType<OwnSeaLinkPair>(link.FindSeaLink(c, d.FromSouth!, d.Target));
        Assert.Equal((North, Attacked, NorthRoute, OwnShipKind.RouteShip, northShip.Id), (northPair.Home.Id, northPair.Landing.Id, northPair.Route.Id, northPair.Kind, northPair.Ship.Id));
        Assert.Equal((South, Attacked, SouthRoute, OwnShipKind.RouteShip, southShip.Id), (southPair.Home.Id, southPair.Landing.Id, southPair.Route.Id, southPair.Kind, southPair.Ship.Id));
        Assert.Null(link.FindSeaLink(c, d.Beside, d.Target));
        Assert.False(link.DefendsBySea(c, d.Beside, d.Target));
        Assert.True(link.DefendsBySea(c, d.FromNorth!, d.Target));

        var fight = Attack(d);
        var attackers = Sent(d, fight, 0, d.Attacker);
        Assert.NotEmpty(attackers);
        Assert.All(attackers, s => Assert.False(s.Ship.IsValid));
        Assert.NotEmpty(Sent(d, fight, 1, d.Beside));
        Assert.All(Sent(d, fight, 1, d.Beside), s => Assert.False(s.Ship.IsValid));
        Assert.NotEmpty(Sent(d, fight, 1, d.FromNorth!));
        Assert.NotEmpty(Sent(d, fight, 1, d.FromSouth!));
        Assert.All(Sent(d, fight, 1, d.FromNorth!), s => Assert.Equal(northShip.Id, s.Ship));
        Assert.All(Sent(d, fight, 1, d.FromSouth!), s => Assert.Equal(southShip.Id, s.Ship));
        Assert.Equal(new[] { northShip.Id, southShip.Id }.Order(), fight.Ships.Order());
        Assert.Equal((NorthRoute, fight.Id), (northShip.Movement.Route, northShip.MilitaryFight));
        Assert.Equal((SouthRoute, fight.Id), (southShip.Movement.Route, southShip.MilitaryFight));
        AssertNobodyTwice(fight, northShip, southShip);
        // both route ships are lent from their streets
        Assert.Equal(new[] { (northShip.Id, NorthRoute), (southShip.Id, SouthRoute) }.Order(),
            d.Book!.LentShips.Select(p => (p.Key, p.Value)).Order());

        var landed = UntilLanded(d, fight, northShip, southShip);
        output.WriteLine($"landing at the attacked harbour: {landed.Count} ships, fight {(d.Military.FightController.FightById(fight.Id) is null ? "over" : "on")}");
        Assert.Equal(2, landed.Count);
    }

    /// <summary>
    /// Acceptance case 1, one ship for two routes: the route's ship is taken once (by the first building in the village's order;
    /// the other finds no ship and keeps its soldiers); a building alone on the shipless route borrows the other street's ship
    /// (<c>borrowStreetShips</c>), which goes back to its own street once the mission is over. Switched off, nothing is borrowed.
    /// </summary>
    [Fact]
    public void OneShipForTwoRoutesIsTakenOnceOrBorrowedAndGoesBackToItsStreet()
    {
        if (DefenceSetup(Naval(), north: true, south: true, NorthRoute) is not { } d) return;
        var ship = d.Ships[0];
        var fight = Attack(d);
        var byNorth = Sent(d, fight, 1, d.FromNorth!);
        var bySouth = Sent(d, fight, 1, d.FromSouth!);
        output.WriteLine($"two buildings: north {byNorth.Length}, south {bySouth.Length}, ships {string.Join(",", fight.Ships)}");
        Assert.Equal(new[] { ship.Id }, fight.Ships);
        Assert.True(byNorth.Length > 0 ^ bySouth.Length > 0);
        Assert.All(byNorth.Concat(bySouth), s => Assert.Equal(ship.Id, s.Ship));
        AssertNobodyTwice(fight, ship);

        // the building on the shipless route alone: it borrows the ship of the other street
        if (DefenceSetup(Naval(), north: false, south: true, NorthRoute) is not { } alone) return;
        var borrowed = alone.Ships[0];
        var pair = Assert.IsType<OwnSeaLinkPair>(alone.Military.SeaLink.FindSeaLink(alone.Military.AttackDispatch.SeaContext(true), alone.FromSouth!, alone.Target));
        Assert.Equal((SouthRoute, OwnShipKind.StreetShip, borrowed.Id), (pair.Route.Id, pair.Kind, pair.Ship.Id));
        var f = Attack(alone);
        Assert.NotEmpty(Sent(alone, f, 1, alone.FromSouth!));
        Assert.All(Sent(alone, f, 1, alone.FromSouth!), s => Assert.Equal(borrowed.Id, s.Ship));
        Assert.Equal((SouthRoute, f.Id, true), (borrowed.Movement.Route, borrowed.MilitaryFight, borrowed.MilitaryActive));
        Assert.DoesNotContain(borrowed.Id, alone.Navy.RouteById(NorthRoute)!.Ships);
        Assert.Equal(NorthRoute, alone.Book!.LentShips[borrowed.Id]);
        // the mission runs to its end; the ship goes back to the street it served
        int t = 0;
        for (; t < 30000 && (borrowed.MilitaryActive || alone.Book.IsLent(borrowed.Id)); t++) Step(alone.World);
        output.WriteLine($"borrowed ship: mission over after {t} ticks, on route {borrowed.Movement.Route}, ship state {borrowed.State}");
        Assert.False(borrowed.MilitaryActive);
        Assert.False(alone.Book.IsLent(borrowed.Id));
        Assert.Equal(NorthRoute, borrowed.Movement.Route);
        Assert.Contains(borrowed.Id, alone.Navy.RouteById(NorthRoute)!.Ships);

        // borrowStreetShips off: the shipless route has no ship, the building sends nobody
        if (DefenceSetup(Naval(("borrowStreetShips", "false")), north: false, south: true, NorthRoute) is not { } strict) return;
        Assert.Null(strict.Military.SeaLink.FindSeaLink(strict.Military.AttackDispatch.SeaContext(true), strict.FromSouth!, strict.Target));
        var g = Attack(strict);
        Assert.Empty(Sent(strict, g, 1, strict.FromSouth!));
        Assert.Empty(g.Ships);
    }

    /// <summary>
    /// Acceptance case 2 ("and / or the same continent"): a harbour attacked over land from its own landmass; the defenders on
    /// that landmass walk, those across the water come by ship, in the same defence, and the ship lands them while the fight is on.
    /// </summary>
    [Fact]
    public void DefendersOnTheTargetsLandmassWalkWhileThoseAcrossComeBySea()
    {
        if (DefenceSetup(Naval(), north: false, south: true, SouthRoute) is not { } d) return;
        var ship = d.Ships[0];
        var map = d.World.System<MapSystem>();
        Assert.Equal(map.ContinentAt(d.Target.Cell), map.ContinentAt(d.Attacker.Cell));
        Assert.Equal(map.ContinentAt(d.Target.Cell), map.ContinentAt(d.Beside.Cell));
        var fight = Attack(d);
        var walking = Sent(d, fight, 1, d.Beside);
        var sailing = Sent(d, fight, 1, d.FromSouth!);
        Assert.NotEmpty(walking);
        Assert.NotEmpty(sailing);
        Assert.All(walking, s => Assert.False(s.Ship.IsValid));
        Assert.All(sailing, s => Assert.Equal(ship.Id, s.Ship));
        Assert.All(Sent(d, fight, 0, d.Attacker), s => Assert.False(s.Ship.IsValid));
        Assert.Equal(new[] { ship.Id }, fight.Ships);
        AssertNobodyTwice(fight, ship);
        Assert.Single(UntilLanded(d, fight, ship));
    }

    // per building of the setup: the defenders (side 1) or attackers (side 0) it sent, and how many of them by ship
    static (int Sent, int BySea)[] Dispatch(Defence d, Fight f, int side) =>
        d.Buildings.Select(b => Sent(d, f, side, b)).Select(s => (s.Length, s.Count(x => x.Ship.IsValid))).ToArray();

    /// <summary>
    /// <c>defendersBySea</c> off: the defence is core.game's (every defender walks; across the water nobody comes), the same
    /// soldiers per building as a match without the mod.
    /// </summary>
    [Fact]
    public void WithDefendersBySeaOffTheDefenceIsCoreGames()
    {
        if (DefenceSetup(Naval(("defendersBySea", "false")), north: true, south: true, NorthRoute, SouthRoute) is not { } d) return;
        var core = DefenceSetup(MatchKit.Catalog(), north: true, south: true, NorthRoute, SouthRoute)!;
        var (fight, coreFight) = (Attack(d), Attack(core));
        var (mod, game) = (Dispatch(d, fight, 1), Dispatch(core, coreFight, 1));
        output.WriteLine($"defenders per building: mod {string.Join(" ", mod)}, core {string.Join(" ", game)}");
        Assert.Equal(game, mod);
        Assert.Empty(fight.Ships);
        Assert.Empty(Sent(d, fight, 1, d.FromNorth!));
        Assert.Equal(Dispatch(core, coreFight, 0), Dispatch(d, fight, 0));
    }

    /// <summary>
    /// Attackers through own harbours (<c>attackersBySea</c>): player 1 attacks player 0's guard house on the attacked harbour's
    /// landmass; its building across the water reaches it from its own harbour to its own harbour there (the reach is the own
    /// link's falloff), and the dispatch's sea slot takes the route's ship off its street for the fight. Switched off: core.game's
    /// reach (none across the water) and dispatch, the same as a match without the mod.
    /// </summary>
    [Fact]
    public void AttackersCrossThroughOwnHarboursAndTheSwitchOffIsCoreGames()
    {
        if (DefenceSetup(Naval(), north: true, south: false, NorthRoute) is not { } d) return;
        var ship = d.Ships[0];
        var link = d.Military.SeaLink;
        var c = d.Military.AttackDispatch.SeaContext(true);
        var pair = Assert.IsType<OwnSeaLinkPair>(link.FindSeaLink(c, d.FromNorth!, d.Attacker));
        Assert.Equal((North, Attacked, OwnShipKind.RouteShip), (pair.Home.Id, pair.Landing.Id, pair.Kind));
        Assert.Equal(AttackDispatch.Falloff(pair.Distance), d.Military.AttackDispatch.Reach(c, d.FromNorth!, d.Attacker));
        Assert.True(link.IsReachableBySea(c, d.Attacker, d.FromNorth!));
        var fight = d.Military.AttackDispatch.StartAttack(1, d.Attacker, 1f);
        Assert.All(Sent(d, fight, 0, d.FromNorth!), s => Assert.Equal(ship.Id, s.Ship));
        // the sea slot (SendSoldiersBySea) for the building: the route's ship, lent from its street to the fight
        var sending = c with { Dispatching = fight, MissionShipsReady = true };
        Assert.Equal(ship.Id, link.PrepareShip(sending, d.FromNorth!, d.Attacker, link.FindSeaLink(sending, d.FromNorth!, d.Attacker))?.Id);
        Assert.Equal((fight.Id, true, NorthRoute), (ship.MilitaryFight, ship.MilitaryActive, ship.Movement.Route));
        Assert.Equal(NorthRoute, d.Book!.LentShips[ship.Id]);
        Assert.Equal(new[] { ship.Id }, fight.Ships);
        // taken, it carries this fight: the next building over the route finds it on the route
        Assert.Equal(OwnShipKind.OnRoute, Assert.IsType<OwnSeaLinkPair>(link.FindSeaLink(sending, d.FromNorth!, d.Attacker)).Kind);
        // outside a dispatch a busy ship never counts
        Assert.Null(link.FindSeaLink(c, d.FromNorth!, d.Attacker));

        var off = DefenceSetup(Naval(("attackersBySea", "false")), north: true, south: false, NorthRoute)!;
        var core = DefenceSetup(MatchKit.Catalog(), north: true, south: false, NorthRoute)!;
        var oc = off.Military.AttackDispatch.SeaContext(true);
        Assert.Null(off.Military.SeaLink.FindSeaLink(oc, off.FromNorth!, off.Attacker));
        Assert.Equal(0f, off.Military.AttackDispatch.Reach(oc, off.FromNorth!, off.Attacker));
        var offFight = off.Military.AttackDispatch.StartAttack(1, off.Attacker, 1f);
        var coreFight = core.Military.AttackDispatch.StartAttack(1, core.Attacker, 1f);
        output.WriteLine($"attackers per building: on {string.Join(" ", Dispatch(d, fight, 0))}, off {string.Join(" ", Dispatch(off, offFight, 0))}, core {string.Join(" ", Dispatch(core, coreFight, 0))}");
        Assert.Equal(Dispatch(core, coreFight, 0), Dispatch(off, offFight, 0));
        Assert.Empty(Sent(off, offFight, 0, off.FromNorth!));
        Assert.Empty(offFight.Ships);
    }

    /// <summary>
    /// <c>proximityOverOwnRoutes</c>: player 1's guard house across the water from its own harbour on the attacked landmass has
    /// the distance to player 0's guard house there over its own route, d(building, North) + d(Attacked, enemy); switched off,
    /// core.game's distance.
    /// </summary>
    [Fact]
    public void OwnRoutesCountForTheDistanceToTheEnemy()
    {
        if (DefenceSetup(Naval(), north: true, south: false, NorthRoute) is not { } d) return;
        var off = DefenceSetup(Naval(("proximityOverOwnRoutes", "false")), north: true, south: false, NorthRoute)!;
        var core = DefenceSetup(MatchKit.Catalog(), north: true, south: false, NorthRoute)!;
        static int Distance(Defence x) => x.Military.EnemyDistances.MinDistanceToEnemyMilitaryBuilding(x.FromNorth!.Cell, 1, false);
        var map = d.World.System<MapSystem>();
        // player 0's only military building on the attacked landmass is its guard house there
        Assert.Equal(new[] { d.Attacker.Id }, d.World.System<VillageSystem>().TerritoryBuildings
            .Where(b => b.Owner == 0 && b.TerritoryActive && map.ContinentAt(b.Cell) == map.ContinentAt(d.Target.Cell)).Select(b => b.Id));
        int overOwnRoute = HexGrid.Distance(d.Navy.HarbourById(North)!.Cell, d.FromNorth!.Cell) + HexGrid.Distance(d.Navy.HarbourById(Attacked)!.Cell, d.Attacker.Cell);
        output.WriteLine($"distance to the enemy: mod {Distance(d)}, off {Distance(off)}, core {Distance(core)}, over the own route {overOwnRoute}");
        Assert.Equal(Distance(core), Distance(off));
        Assert.True(overOwnRoute < Distance(core));
        Assert.Equal(overOwnRoute, Distance(d));
    }

    /// <summary>
    /// A save in the middle of a defence by sea (the route ships lent, on their way) loads and runs on with the same checksums,
    /// and the combat book is the same after the load.
    /// </summary>
    [Fact]
    public void ASaveMidDefenceLoadsAndRunsOnInStep()
    {
        var catalog = Naval(("shipLostOnDefeat", "true"));
        if (DefenceSetup(catalog, north: true, south: true, NorthRoute, SouthRoute) is not { } d) return;
        var fight = Attack(d);
        Step(d.World, 150);
        Assert.NotEmpty(d.Book!.LentShips);
        Assert.Contains(d.Ships, s => s.MilitaryActive);
        var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(d.World.Save(d.World.CurrentClock), MatchKit.Registry));
        Assert.Equal(d.Book.LentShips.OrderBy(p => p.Key), loaded.System<CombatBook>().LentShips.OrderBy(p => p.Key));
        loaded.TakeEvents();
        for (int i = 0; i < 400; i++)
        {
            Step(d.World);
            Step(loaded);
            Assert.True(d.World.ComputeChecksum() == loaded.ComputeChecksum(), $"tick {d.World.Tick}: the checksums differ");
        }
        Assert.Equal(d.World.ComputeStateHash(), loaded.ComputeStateHash());
    }

    // ── a sea attack and a pickup (MP_6P_ship_ahoi) ────────────────────────────────────────────────────────────────────

    // player 0's harbour (36, 71) and the harbour (45, 55) across its route 175082
    static readonly EntityId HomeHarbour = new(155019), FarHarbour = new(175051), AhoiRoute = new(175082);

    sealed record Ahoi(World World, Harbour Home, Harbour Far, Building Castle0, Building? Target, Ship Ship)
    {
        public NavySystem Navy => World.System<NavySystem>();
        public MilitarySystem Military => World.System<MilitarySystem>();
        public CombatBook Book => World.System<CombatBook>();
    }

    // SeaAttackTests' setup without computer players: with an enemy, player 1 owns the far harbour and a castle 6 cells west of it; without, the far harbour
    // stays nobody's; player 0 has an idle ship anchored off its home harbour
    static Ahoi? AhoiSetup(SimulationCatalog catalog, bool enemy)
    {
        if (!MatchKit.Available) return null;
        var map0 = MatchKit.Map("MP_6P_ship_ahoi");
        var world = MatchKit.Build(map0, MatchKit.WithoutComputers(map0), catalog);
        world.TakeEvents();
        Step(world);
        var navy = world.System<NavySystem>();
        var village = world.System<VillageSystem>();
        var map = world.System<MapSystem>();
        var home = navy.HarbourById(HomeHarbour)!;
        var far = navy.HarbourById(FarHarbour)!;
        Building? target = null;
        if (enemy)
        {
            map.AddTerritorySource(far.Cell, 4, 1, true);
            Step(world);
            Assert.Equal(1, far.Owner);
            var castle1 = village.Buildings.First(b => b.Owner == 1);
            var cell = far.Cell;
            for (int i = 0; i < 6; i++) cell = HexGrid.Step(cell, 3);
            target = village.PlaceBuilding(world.System<PlayerTable>()[1], castle1.Type!, cell);
        }
        else Assert.Equal(-1, far.Owner);
        var ship = navy.CreateShip(0, home.Exits[0].Cell);
        for (int i = 0; i < 1000 && (ship.Movement.MarkedTile.IsNone || !ship.Movement.LyingStill); i++) Step(world);
        Assert.True(ship.Movement.LyingStill);
        Assert.False(ship.Movement.Route.IsValid);
        return new Ahoi(world, home, far, village.Buildings.First(b => b.Owner == 0), target, ship);
    }

    static Soldier NewSoldier(World world, int player, MapPos cell)
    {
        var good = MatchKit.Registry.EntriesById(BaseKinds.Good).First(e => e.Definition is GoodDef { SettlerType: SettlerType.Soldier });
        return (Soldier)world.System<SettlerSystem>().CreateSettler(player, cell, good, false)!;
    }

    // player 0's sea attack on the castle: the idle ship linked to the route and the fight, one scripted soldier on the mission,
    // stepped until the ship lies at the far harbour waiting for the soldiers coming back (mission state 5)
    static (Fight Fight, Soldier Soldier) LostSeaAttack(Ahoi a)
    {
        var fight = a.Military.AttackDispatch.StartAttack(0, a.Target!, 1f);
        var sea = a.Military.SeaLink;
        var c = a.Military.AttackDispatch.SeaContext(true) with { Dispatching = fight, MissionShipsReady = true };
        Assert.Equal(a.Ship.Id, sea.PrepareShip(c, a.Castle0, a.Target!, sea.FindSeaLink(c, a.Castle0, a.Target!))?.Id);
        var soldier = NewSoldier(a.World, 0, a.Home.Cell);
        soldier.State = MilitarySystem.States.InBuilding;
        a.Navy.LinkMilitarySoldier(soldier, a.Ship.Id);
        for (int i = 0; i < 4000 && a.Ship.MilitaryState != MissionStates.BoardReturning; i++) Step(a.World);
        Assert.Equal(MissionStates.BoardReturning, a.Ship.MilitaryState);
        Assert.Equal(a.Far.Id, a.Ship.Movement.TargetHarbour);
        Assert.Equal(FightPhase.Fighting, a.Military.FightController.PhaseOf(fight));
        return (fight, soldier);
    }

    /// <summary>
    /// <c>shipLostOnDefeat</c> on: the ship of a lost attack by sea (the fight still in its Fighting phase once its soldiers have
    /// left it, at the enemy's harbour) sinks there with a message; the soldier ashore is left behind. Off: the ship boards its
    /// soldier and sails home (core.game's mission).
    /// </summary>
    [Fact]
    public void ALostSeaAttackSinksItsShipOnlyWithShipLostOnDefeat()
    {
        if (AhoiSetup(Naval(("shipLostOnDefeat", "true")), enemy: true) is not { } a) return;
        var (_, soldier) = LostSeaAttack(a);
        soldier.FightState.LeftFight = true;
        var events = Step(a.World, 3);
        Assert.True(NavySystem.IsSinkingOrSunk(a.Ship));
        Assert.Contains(events, e => e is MessagePosted { MessageKey: "!navalcombatfix_attack_lost_sunk", Player: 0 });
        Assert.False(soldier.Movement.IsAboard);
        for (int i = 0; i < 2000 && a.Navy.ShipById(a.Ship.Id) is not null; i++) Step(a.World);
        Assert.Null(a.Navy.ShipById(a.Ship.Id));

        if (AhoiSetup(Naval(("shipLostOnDefeat", "false")), enemy: true) is not { } safe) return;
        var (_, back) = LostSeaAttack(safe);
        back.FightState.LeftFight = true;
        for (int i = 0; i < 4000 && safe.Ship.MilitaryActive; i++) Step(safe.World);
        Assert.False(safe.Ship.MilitaryActive);
        Assert.False(NavySystem.IsSinkingOrSunk(safe.Ship));
        Assert.Equal(safe.Home.Cell, back.Cell);
    }

    /// <summary>
    /// <c>landingReach</c>: the enemy's harbour beyond the target's territory range + 1 (here 2 cells beyond) still lands an attack
    /// by sea: it is the target's landing, the target is in reach, and the dispatch's sea slot gets the ship (the original mod's
    /// hook counted such soldiers, and the game's own sending, which tests the range inline, sent none). At 0 the game's rule.
    /// </summary>
    [Fact]
    public void LandingReachWidensTheGamesLandingForCountingAndSending()
    {
        if (AhoiSetup(Naval(), enemy: true) is not { } a) return;
        var map = a.World.System<MapSystem>();
        var castle = a.Target!;
        int beyond = castle.TerritoryRange + 3;
        var cell = HexGrid.Ring(a.Far.Cell, beyond).First(c => map.InMap(c) && map.ContinentAt(c) == map.ContinentAt(a.Far.Cell)
            && map.TerritoryAt(c) == 1 && a.World.System<VillageSystem>().BuildingAt(c) is null);
        var target = a.World.System<VillageSystem>().PlaceBuilding(a.World.System<PlayerTable>()[1], castle.Type!, cell);
        Step(a.World);
        var link = a.Military.SeaLink;
        var c = a.Military.AttackDispatch.SeaContext(true);
        Assert.Same(a.Far, link.NearestLanding(c, target, 0));
        Assert.True(HexGrid.Distance(a.Far.Cell, target.Cell) >= target.TerritoryRange + 1);
        Assert.Same(a.Far, link.FindLanding(c, target, 0));
        Assert.True(link.IsInReach(c, target, 0));
        var fight = a.Military.AttackDispatch.StartAttack(0, target, 1f);
        var sending = c with { Dispatching = fight, MissionShipsReady = true };
        Assert.Equal(a.Ship.Id, link.PrepareShip(sending, a.Castle0, target, link.FindSeaLink(sending, a.Castle0, target))?.Id);
        Assert.Equal((fight.Id, AhoiRoute), (a.Ship.MilitaryFight, a.Ship.Movement.Route));

        if (AhoiSetup(Naval(("landingReach", "0")), enemy: true) is not { } game) return;
        var gameTarget = game.World.System<VillageSystem>().PlaceBuilding(game.World.System<PlayerTable>()[1], castle.Type!, cell);
        Step(game.World);
        var gc = game.Military.AttackDispatch.SeaContext(true);
        Assert.Null(game.Military.SeaLink.FindLanding(gc, gameTarget, 0));
        var gameFight = game.Military.AttackDispatch.StartAttack(0, gameTarget, 1f);
        var gs = gc with { Dispatching = gameFight, MissionShipsReady = true };
        Assert.Null(game.Military.SeaLink.PrepareShip(gs, game.Castle0, gameTarget, game.Military.SeaLink.FindSeaLink(gs, game.Castle0, gameTarget)));
    }

    // a soldier of player 0 stranded at the far harbour (nobody's): no home it can reach, going home (state 3)
    static Soldier Strand(Ahoi a)
    {
        var soldier = NewSoldier(a.World, 0, a.Far.Cell);
        soldier.StopAndSetState3();
        return soldier;
    }

    /// <summary>
    /// The retreat pickup (<c>validRetreatHarbors</c> Neutral, the default): a soldier stranded across the water is fetched by its
    /// player's idle ship from the nearest nobody's harbour of its landmass and landed at home. A save made while the ship waits
    /// there loads and runs on in step. With <c>Own</c> nobody is fetched: the soldier strays as in core.game.
    /// </summary>
    [Fact]
    public void AStrandedSoldierIsPickedUpAtANeutralHarbourAndNotWithOwn()
    {
        var catalog = Naval();
        if (AhoiSetup(catalog, enemy: false) is not { } a) return;
        var soldier = Strand(a);
        var map = a.World.System<MapSystem>();
        int t = 0;
        for (; t < 400 && !soldier.Ship.IsValid; t++) Step(a.World);
        Assert.Equal(a.Ship.Id, soldier.Ship);
        Assert.Equal((true, NavalMission.Pickup, false), (a.Ship.MilitaryActive, a.Ship.MilitaryState, a.Ship.MilitaryFight.IsValid));
        var landing = a.Navy.HarbourById(a.Ship.Movement.TargetHarbour)!;
        Assert.Equal(map.ContinentAt(a.Far.Cell), map.ContinentAt(landing.Cell));
        Assert.Equal(-1, landing.Owner);
        // out of state 3 (its LeaveMap no longer runs): walking to the ship's harbour (0x21, then 0x31)
        Assert.NotEqual(SettlerStates.GoingHome, soldier.State);
        output.WriteLine($"stranded soldier linked to the ship after {t} ticks, pickup at {landing.Cell}");

        // the ship waits at the harbour: a save there loads and runs on in step
        for (int i = 0; i < 4000 && !a.Book.WaitSince.ContainsKey(a.Ship.Id); i++) Step(a.World);
        Assert.True(a.Book.WaitSince.ContainsKey(a.Ship.Id));
        var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(a.World.Save(a.World.CurrentClock), MatchKit.Registry));
        Assert.Equal(a.Book.WaitSince[a.Ship.Id], loaded.System<CombatBook>().WaitSince[a.Ship.Id]);
        loaded.TakeEvents();
        for (int i = 0; i < 300; i++)
        {
            Step(a.World);
            Step(loaded);
            if (a.World.ComputeChecksum() != loaded.ComputeChecksum())
            {
                var before = loaded.ComputeStateHashes().ToDictionary(h => h.Id, h => h.Hash);
                var differ = a.World.ComputeStateHashes().Where(h => before.GetValueOrDefault(h.Id) != h.Hash).Select(h => h.Id);
                Assert.Fail($"tick {a.World.Tick}: the checksums differ ({string.Join(", ", differ)})");
            }
        }
        Assert.Equal(a.World.ComputeStateHash(), loaded.ComputeStateHash());

        // the soldier boards, the ship sails home and lands it
        for (int i = 0; i < 6000 && a.Ship.MilitaryActive; i++) Step(a.World);
        Assert.False(a.Ship.MilitaryActive);
        Assert.False(a.Book.WaitSince.ContainsKey(a.Ship.Id));
        Assert.Equal(map.ContinentAt(a.Home.Cell), map.ContinentAt(soldier.Cell));
        Assert.True(soldier.HitPoints > 0);

        // Own: the game's way home only
        if (AhoiSetup(Naval(("validRetreatHarbors", "Own")), enemy: false) is not { } own) return;
        var stray = Strand(own);
        Step(own.World, 400);
        Assert.False(stray.Ship.IsValid);
        Assert.False(own.Ship.MilitaryActive);
    }

    // ── beside refined ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// navalcombatfix beside refined (<c>seaAttackShips</c> on): both resolve into one sea link stack, and the defence over both
    /// routes runs as with navalcombatfix alone. refined's ready rule (a busy ship counts only for the fight it carries) governs the
    /// game's enemy landings; navalcombatfix's own pairs carry their ship (<see cref="OwnHarbourSeaLink.ShipFor"/>), which refined's
    /// link test accepts.
    /// </summary>
    [Fact]
    public void BesideRefinedTheDefenceOverBothRoutesRuns()
    {
        if (DefenceSetup(Catalog(true), north: true, south: true, NorthRoute, SouthRoute) is not { } d) return;
        Assert.True(d.World.MatchSettings.Get<bool>("refined.seaAttackShips"));
        var c = d.Military.AttackDispatch.SeaContext(true);
        Assert.IsType<OwnSeaLinkPair>(d.Military.SeaLink.FindSeaLink(c, d.FromNorth!, d.Target));
        var fight = Attack(d);
        Assert.NotEmpty(Sent(d, fight, 1, d.FromNorth!));
        Assert.NotEmpty(Sent(d, fight, 1, d.FromSouth!));
        Assert.Equal(2, fight.Ships.Count);
        AssertNobodyTwice(fight, d.Ships);
        Assert.Equal(2, UntilLanded(d, fight, d.Ships).Count);
    }
}

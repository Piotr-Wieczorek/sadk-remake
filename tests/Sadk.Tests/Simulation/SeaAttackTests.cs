using Core.Game;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Sea attacks (sadk-resurrected docs/navy-and-military.md §5, navy.md §3.11) on MP_6P_ship_ahoi: player 0's harbour (36, 71) and
/// the harbour (45, 55) across its route, here player 1's, beside a castle of player 1: the harbour finders, the ship choice of
/// <c>SendSoldiersBySea</c> S 00575510 (an idle anchored ship linked to the route and the fight), and the mission
/// (<c>NNavy::Military::Update</c> S 005ba250): sail to the own end, board, sail to the defender's end, land, wait for the soldiers
/// that left the fight, bring them back, finish.
/// </summary>
public sealed class SeaAttackTests(ITestOutputHelper output)
{
    const string Map = "MP_6P_ship_ahoi";

    static readonly EntityId HomeHarbour = new(155019), FarHarbour = new(175051), Route = new(175082);

    sealed record Run(World World, NavySystem Navy, MilitarySystem Military, VillageSystem Village, MapSystem Map)
    {
        public List<SimEvent> Step(int n = 1)
        {
            var events = new List<SimEvent>();
            for (int i = 0; i < n; i++)
            {
                World.BeginTick();
                World.UpdateSystems();
                events.AddRange(World.TakeEvents());
            }
            return events;
        }
    }

    // player 1 owns the far harbour and a castle within its range; player 0 has an idle anchored ship off its home harbour
    static (Run Run, Harbour Home, Harbour Far, Building Attacker, Building Target, Ship Ship)? Setup()
    {
        if (!MatchKit.Available) return null;
        var world = MatchKit.Build(MatchKit.Map(Map));
        world.TakeEvents();
        var run = new Run(world, world.System<NavySystem>(), world.System<MilitarySystem>(), world.System<VillageSystem>(),
            world.System<MapSystem>());
        run.Step();
        var home = run.Navy.HarbourById(HomeHarbour)!;
        var far = run.Navy.HarbourById(FarHarbour)!;
        run.Map.AddTerritorySource(far.Cell, 4, 1, true);
        run.Step();
        Assert.Equal(1, far.Owner);
        var castle0 = run.Village.Buildings.First(b => b.Owner == 0);
        var castle1 = run.Village.Buildings.First(b => b.Owner == 1);
        // a second castle of player 1 on the far harbour's landmass, 6 cells west of it (no placement test)
        var cell = far.Cell;
        for (int i = 0; i < 6; i++) cell = HexGrid.Step(cell, 3);
        Assert.Equal(run.Map.ContinentAt(far.Cell), run.Map.ContinentAt(cell));
        var target = run.Village.PlaceBuilding(world.System<PlayerTable>()[1], castle1.Type!, cell);
        var ship = run.Navy.CreateShip(0, home.Exits[0].Cell);
        // the anchorage search (Movement::Update S 005b9b90) finds a tile at player 0's coast; the ship sails there and lies still
        for (int i = 0; i < 1000 && (ship.Movement.MarkedTile.IsNone || !ship.Movement.LyingStill); i++) run.Step();
        Assert.False(ship.Movement.MarkedTile.IsNone);
        Assert.True(ship.Movement.LyingStill);
        Assert.False(ship.Movement.Route.IsValid);
        return (run, home, far, castle0, target, ship);
    }

    // the sea link's ship for one building of the fight, asked as StartAttack's dispatch asks it (SendSoldiersBySea S 00575510)
    static EntityId PrepareShip(Run run, Fight fight, Building building, Building target)
    {
        var sea = run.Military.SeaLink;
        var c = run.Military.AttackDispatch.SeaContext(true) with { Dispatching = fight, MissionShipsReady = true };
        return sea.PrepareShip(c, building, target, sea.FindSeaLink(c, building, target))?.Id ?? EntityId.None;
    }

    [Fact]
    public void TheHarbourFindersSeeTheLandingHarbour()
    {
        if (Setup() is not var (run, home, far, attacker, target, ship)) return;
        var navy = run.Navy;
        // EvaluateRouteToPlayer S 005b48c0: the far end is player 0's, no ship of 0 on the route, an idle anchored one at the exit
        Assert.Equal(0, navy.EvaluateRouteToPlayer(far, 0, false));
        // the route's far end is not player 1's: no route to that player
        Assert.Equal(2, navy.EvaluateRouteToPlayer(far, 1, false));
        // the status is the last evaluation (S 005b6090): player 1's other harbour on the landmass, (29, 47), comes after (45, 55)
        // in the list and has no route to player 0
        int status = -1;
        Assert.Same(far, navy.FindNearestWithPlayerShipRoute(target.Cell, 0, 1, true, ref status));
        Assert.Equal(2, status);
        Assert.Same(home, navy.FindOwnHarbourConnectedToTargetHarbour(attacker.Cell, target.Cell, 0, 1, true));
        Assert.Same(home.Exits[0], navy.FindExitConnectedTo(home, far));
        // player 0's harbour has a route to an enemy's harbour: its hex distance from the castle (S 005b5e00)
        Assert.Equal(HexGrid.Distance(home.Cell, attacker.Cell), navy.NearestHarbourWithEnemyRoute(attacker.Cell, 0, false));
        Assert.Equal(-1, navy.NearestHarbourWithEnemyRoute(attacker.Cell, 2, false));
        Assert.False(ship.MilitaryActive);
    }

    [Fact]
    public void ASeaAttackIsDispatchedAndTheShipCarriesItsSoldiersThereAndBack()
    {
        if (Setup() is not var (run, home, far, attacker, target, ship)) return;
        var navy = run.Navy;
        // the attack's fight (the castle is a depot: it provides no attackers, so the dispatch itself sends nobody)
        var fight = run.Military.AttackDispatch.StartAttack(0, target, 1f);
        Assert.Empty(fight.Sides[0].Soldiers);
        // SendSoldiersBySea S 00575510: the idle ship is linked to the route and to the fight, which activates its mission
        var chosen = PrepareShip(run, fight, attacker, target);
        Assert.Equal(ship.Id, chosen);
        Assert.True(ship.MilitaryActive);
        Assert.Equal(0, ship.MilitaryState);
        Assert.Equal(fight.Id, ship.MilitaryFight);
        Assert.Equal(new[] { ship.Id }, fight.Ships);
        Assert.Equal(Route, ship.Movement.Route);
        Assert.Contains(ship.Id, navy.RouteById(Route)!.Ships);
        // a second building of the same attack takes the same ship (its mission carries this fight)
        Assert.Equal(ship.Id, PrepareShip(run, fight, attacker, target));
        Assert.Single(fight.Ships);

        // one soldier of player 0 on the home harbour cell, linked to the mission, standing still (state 0xc without a home)
        var good = MatchKit.Registry.EntriesById(BaseKinds.Good).First(e => e.Definition is GoodDef { SettlerType: SettlerType.Soldier });
        var soldier = (Soldier)run.World.System<SettlerSystem>().CreateSettler(0, home.Cell, good, false)!;
        soldier.State = MilitarySystem.States.InBuilding;
        navy.LinkMilitarySoldier(soldier, ship.Id);
        Assert.Equal(ship.Id, soldier.Ship);
        Assert.Equal(new[] { soldier.Id }, ship.MilitarySoldiers);

        var ticks = new List<(int State, int Tick)>();
        int start = run.World.Tick;
        int last = -1;
        void Watch(int limit, Func<bool> until)
        {
            for (int i = 0; i < limit && !until(); i++)
            {
                run.Step();
                if (ship.MilitaryActive && ship.MilitaryState != last)
                {
                    last = ship.MilitaryState;
                    ticks.Add((last, run.World.Tick - start));
                }
            }
        }
        // mission 0 → 1 → 2 (at the home harbour) → 3 (boarded) → 4 (at the defender's end) → 5 (landed)
        Watch(4000, () => ship.MilitaryState == 5);
        Assert.Equal(5, ship.MilitaryState);
        Assert.Equal(ShipStates.MilitaryMission, ship.State);
        Assert.Equal(far.Id, ship.Movement.TargetHarbour);
        Assert.False(soldier.Movement.IsAboard);
        Assert.Equal(far.Cell, soldier.Cell);
        Assert.Empty(ship.Settlers);
        // it stays in 5 while the soldier has not left its fight; then it boards it (returning) and brings it back
        run.Step(20);
        Assert.Equal(5, ship.MilitaryState);
        soldier.FightState.LeftFight = true;
        Watch(4000, () => !ship.MilitaryActive);
        Assert.False(ship.MilitaryActive);
        foreach (var (state, tick) in ticks) output.WriteLine($"mission state {state} at tick +{tick}");
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7 }, ticks.Select(t => t.State).Distinct().Order());
        // Finish S 005ba190: the soldier unlinked (state 7 took it off the mission), the fight's ship list empty, off the route
        Assert.False(soldier.Ship.IsValid);
        Assert.Equal(home.Cell, soldier.Cell);
        Assert.Empty(ship.MilitarySoldiers);
        Assert.False(ship.MilitaryFight.IsValid);
        Assert.DoesNotContain(ship.Id, fight.Ships);
        Assert.DoesNotContain(ship.Id, navy.RouteById(Route)!.Ships);
        Assert.Equal(ShipStates.SearchShipRoute, ship.State);
    }

    [Fact]
    public void AnEndedFightReleasesItsShips()
    {
        if (Setup() is not var (run, _, _, attacker, target, ship)) return;
        var fight = run.Military.AttackDispatch.StartAttack(0, target, 1f);
        Assert.Equal(ship.Id, PrepareShip(run, fight, attacker, target));
        // Fight::dtor S 00571790 → NavyLink_UnlinkMilitaryFight S 0053c160 → Finish (the mission still active)
        ((IMilitaryNavy)run.Navy).FightDeleted(fight);
        Assert.Empty(fight.Ships);
        Assert.False(ship.MilitaryActive);
        Assert.False(ship.MilitaryFight.IsValid);
        Assert.False(ship.Movement.Route.IsValid);
        Assert.Empty(run.Navy.RouteById(Route)!.Ships);
    }
}

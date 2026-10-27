using Core.Game;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Soldiers across a sea route on MP_6P_ship_ahoi with gods 0 and 1 (no computers), player 0's harbour (36, 71) and the harbour
/// (45, 55) across its route: reinforcements ride the ferry of an own-to-own route like any street walker (navy.md §3.8, §3.9,
/// §3.12), and a sea attack (navy-and-military.md §5) carries the attackers over, captures the target and brings the ship home:
/// the capturers leave the mission when they join the captured building (<c>Military_TryAssignSoldierToBuilding</c> S 00574c50 →
/// <c>NavyLink_UnlinkMilitarySoldier</c> S 0053c0a0), the others ride back, the mission finishes (S 005ba250, S 005ba190).
/// </summary>
public sealed class SeaSoldierTests(ITestOutputHelper output)
{
    const string Map = "MP_6P_ship_ahoi";

    static readonly EntityId HomeHarbour = new(155019), FarHarbour = new(175051), Route = new(175082);

    sealed class Session(World world)
    {
        public World World { get; } = world;
        public NavySystem Navy => World.System<NavySystem>();
        public VillageSystem Village => World.System<VillageSystem>();
        public MilitarySystem Military => World.System<MilitarySystem>();
        public MapSystem Map => World.System<MapSystem>();
        public StreetNetSystem Net => World.System<StreetNetSystem>();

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

    // the far harbour's side becomes `farOwner`'s (its flag is placed by the next navy tick)
    static Session? Open(int farOwner)
    {
        if (!MatchKit.Available) return null;
        var loaded = MatchKit.Map(Map);
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded) with { GodPlayers = new[] { 0, 1 } });
        world.TakeEvents();
        var s = new Session(world);
        s.Step();
        var far = s.Navy.HarbourById(FarHarbour)!;
        s.Map.AddTerritorySource(far.Cell, 8, farOwner, true);
        s.Step();
        Assert.Equal(farOwner, far.Owner);
        return s;
    }

    // the tribe's smallest territory building with soldiers (not a headquarters or depot)
    static RegistryEntry GuardHouse(World world, int player)
    {
        var tribe = world.System<PlayerTable>()[player].TribeDef!;
        return tribe.Buildings.Select(r => r.Entry!).Where(e => e.Definition is BuildingDef d && d.Military.SoldierLimit > 0
                && d.Military.TerritoryRange > 0 && !VillageSystem.IsHeadquartersType(d) && !d.Depot)
            .OrderBy(e => ((BuildingDef)e.Definition).Size).ThenBy(e => ((BuildingDef)e.Definition).Military.SoldierLimit).First();
    }

    // a god's guard house near `around` (at least `min` away), complete at once, with a land street from its flag to `flag`
    static Building PlaceGuardHouse(Session s, int player, MapPos around, MapPos flag, int min, int max)
    {
        var type = GuardHouse(s.World, player);
        var def = (BuildingDef)type.Definition;
        var queries = (IStreetNetQueries)s.Net;
        var path = new List<MapPos>();
        foreach (var c in HexGrid.Spiral(around, max))
        {
            if (HexGrid.Distance(c, around) < min || !s.Map.Query.CanPlaceBuildingTypeAt(def, c, player)) continue;
            if (!queries.PreviewStreet(player, StreetType.Land, new[] { flag }, HexGrid.Step(c, 1), path) || path.Count < 2) continue;
            Assert.True(s.World.Execute(new PlaceBuilding(type.OriginalId!.Value, c.X, c.Y), player).Accepted);
            Assert.NotNull(s.Net.BuildStreet(player, path, StreetType.Land));
            return s.Village.BuildingAt(c)!;
        }
        throw new InvalidOperationException("no site");
    }

    int Present(Session s, Building b) =>
        b.Military.Garrison.Count(id => s.Military.SoldierById(id) is { } x && s.Military.IsPresentInBuilding(x, true));

    [Fact]
    public void ReinforcementsRideTheFerryToAGuardHouseOnTheFarIsland()
    {
        if (Open(0) is not { } s) return;
        var home = s.Navy.HarbourById(HomeHarbour)!;
        var far = s.Navy.HarbourById(FarHarbour)!;
        var castle = s.Village.Buildings.First(b => b.Owner == 0);
        var path = new List<MapPos>();
        Assert.True(((IStreetNetQueries)s.Net).PreviewStreet(0, StreetType.Land, new[] { s.Net.FlagById(castle.EntranceFlag)!.Cell }, home.Cell, path));
        Assert.NotNull(s.Net.BuildStreet(0, path, StreetType.Land));
        // a god's building has its first soldier at the door; the rest are ordered from the castle and cross on the ferry
        var guard = PlaceGuardHouse(s, 0, far.Cell, far.Cell, 3, 7);
        var ship = s.Navy.CreateShip(0, home.Exits[0].Cell);
        int wanted = s.Military.Garrisons.WantedGarrison(guard);
        var riders = new HashSet<EntityId>();
        for (int t = 0; t < 8000 && Present(s, guard) < wanted; t++)
        {
            s.Step();
            foreach (var id in guard.Military.Garrison)
                if (s.Military.SoldierById(id) is { Movement.IsAboard: true }) riders.Add(id);
        }
        output.WriteLine($"guard at {guard.Cell}: {Present(s, guard)} of {wanted} present at tick {s.World.Tick}, {riders.Count} rode the ship");
        Assert.True(wanted > 1);
        Assert.Equal(wanted, Present(s, guard));
        Assert.Equal(Route, ship.Movement.Route);
        Assert.Equal(wanted - 1, riders.Count);
    }

    [Fact]
    public void ASeaAttackCarriesTheAttackersCapturesTheTargetAndTheShipComesHome()
    {
        if (Open(1) is not { } s) return;
        var world = s.World;
        var home = s.Navy.HarbourById(HomeHarbour)!;
        var far = s.Navy.HarbourById(FarHarbour)!;
        // player 1's guard house beside the far harbour (its first soldier at the door)
        var target = PlaceGuardHouse(s, 1, far.Cell, far.Cell, 3, 7);
        var targetCell = target.Cell;
        // two guard houses of player 0 near its harbour, filled from the castle: more attackers than the target holds
        var castleFlag = s.Net.FlagById(s.Village.Buildings.First(b => b.Owner == 0).EntranceFlag)!.Cell;
        var g1 = PlaceGuardHouse(s, 0, home.Cell, castleFlag, 3, 10);
        var g2 = PlaceGuardHouse(s, 0, g1.Cell, castleFlag, 4, 10);
        int wanted = s.Military.Garrisons.WantedGarrison(g1) + s.Military.Garrisons.WantedGarrison(g2);
        for (int i = 0; i < 4000 && Present(s, g1) + Present(s, g2) < wanted; i++) s.Step();
        Assert.Equal(wanted, Present(s, g1) + Present(s, g2));
        // an idle ship anchored off the home harbour
        var ship = s.Navy.CreateShip(0, home.Exits[0].Cell);
        for (int i = 0; i < 1000 && (ship.Movement.MarkedTile.IsNone || !ship.Movement.LyingStill); i++) s.Step();
        Assert.False(ship.Movement.Route.IsValid);

        var fight = s.Military.AttackDispatch.StartAttack(0, target, 1f);
        var attackers = fight.Sides[0].Soldiers.ToList();
        output.WriteLine($"tick {world.Tick}: {attackers.Count} attackers, target capacity {Garrisons.Capacity(target)}");
        Assert.True(attackers.Count > Garrisons.Capacity(target));
        Assert.Equal(new[] { ship.Id }, fight.Ships);
        Assert.Equal(attackers.Order(), ship.MilitarySoldiers.Order());
        Assert.All(attackers, id => Assert.Equal(ship.Id, s.Military.SoldierById(id)!.Ship));

        int farBody = s.Map.ContinentAt(far.Cell), homeBody = s.Map.ContinentAt(home.Cell);
        var states = new List<(int State, int Tick)>();
        int start = world.Tick, landed = -1;
        for (int t = 0; t < 12000 && ship.MilitaryActive; t++)
        {
            s.Step();
            if (states.Count == 0 || states[^1].State != ship.MilitaryState) states.Add((ship.MilitaryState, world.Tick - start));
            if (landed < 0 && attackers.Any(id => s.Military.SoldierById(id) is { Movement.IsAboard: false } x && s.Map.ContinentAt(x.Cell) == farBody))
                landed = world.Tick - start;
        }
        output.WriteLine($"first attacker landed at +{landed}; mission {string.Join(" ", states.Select(x => $"{x.State}@+{x.Tick}"))}");
        // the mission went through every state and is over: off the route, no soldiers, no fight
        Assert.True(landed > 0);
        Assert.False(ship.MilitaryActive);
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7 }, states.Select(x => x.State).Distinct().Order());
        Assert.Empty(ship.MilitarySoldiers);
        Assert.False(ship.MilitaryFight.IsValid);
        // Finish took it off the route; back in state 0 it calls ReturnToOwnHarbor (S 005bab60): the capture made the far harbour
        // player 0's, so the ship takes the now own-to-own route up again as its ferry
        output.WriteLine($"far harbour owner {far.Owner}, ship state {ship.State}, route {ship.Movement.Route}");
        Assert.NotEqual(ShipStates.MilitaryMission, ship.State);
        Assert.True(!ship.Movement.Route.IsValid || far.Owner == 0 && ship.Movement.Route == Route);
        // the target is player 0's now (a new building at the cell), the capturers in it; every other survivor rode home
        var captured = s.Village.BuildingAt(targetCell)!;
        Assert.Equal(0, captured.Owner);
        int inCaptured = 0, back = 0;
        for (int t = 0; t < 3000; t++)
        {
            s.Step();
            inCaptured = back = 0;
            foreach (var id in attackers)
            {
                if (s.Military.SoldierById(id) is not { } x) continue;
                if (x.Building == captured.Id) inCaptured++;
                else if (s.Map.ContinentAt(x.Cell) == homeBody && x.State == MilitarySystem.States.InBuilding) back++;
            }
            if (inCaptured + back == attackers.Count(id => s.Military.SoldierById(id) is not null)) break;
        }
        output.WriteLine($"tick {world.Tick}: {inCaptured} in the captured building, {back} back home; fight {(s.Military.FightController.FightById(fight.Id) is { } f ? $"active {f.Active} sides {f.Sides[0].Soldiers.Count}/{f.Sides[1].Soldiers.Count} ships {f.Ships.Count} phase {f.Phase}" : "deleted")}");
        Assert.True(inCaptured > 0);
        Assert.True(back > 0);
        Assert.All(attackers, id => Assert.False(s.Military.SoldierById(id)?.Ship.IsValid ?? false));
    }
}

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
/// The navy's sessions of the faithful capture: a sea attack and an expedition on MP_6P_ship_ahoi (player 0's harbour (36, 71),
/// the harbour (45, 55) across its route), so a round that moves the mission (<c>NNavy::Military::Update</c> S 005ba250) or the
/// expedition (<c>NNavy::Expedition::Update</c> S 005b8ac0) is measured as the other sessions measure the rest. Each session
/// writes a <c>navy</c> line whenever a ship's state, mission state or expedition state changes.
/// </summary>
public static partial class FaithfulCapture
{
    static readonly EntityId NavyHomeHarbour = new(155019), NavyFarHarbour = new(175051), NavyRoute = new(175082);

    // a navy line for every change of a ship's state, mission or expedition
    static void NoteShips(Session s, Dictionary<EntityId, string> last)
    {
        foreach (var ship in s.World.System<NavySystem>().Ships)
        {
            var now = $"state {ship.State} mission {(ship.MilitaryActive ? 1 : 0)}/{ship.MilitaryState} expedition {(ship.ExpeditionActive ? 1 : 0)}/{ship.ExpeditionState} route {ship.Movement.Route.Value}";
            if (last.TryGetValue(ship.Id, out var before) && before == now) continue;
            last[ship.Id] = now;
            s.Lines.Add($"{s.World.Tick} navy {ship.Id.Value} {now}");
        }
    }

    // the tribe's smallest territory building with soldiers (not a headquarters or depot)
    static RegistryEntry NavyGuardHouse(World world, int player)
    {
        var tribe = world.System<PlayerTable>()[player].TribeDef!;
        return tribe.Buildings.Select(r => r.Entry!).Where(e => e.Definition is BuildingDef d && d.Military.SoldierLimit > 0
                && d.Military.TerritoryRange > 0 && !VillageSystem.IsHeadquartersType(d) && !d.Depot)
            .OrderBy(e => ((BuildingDef)e.Definition).Size).ThenBy(e => ((BuildingDef)e.Definition).Military.SoldierLimit)
            .ThenBy(e => e.Key, StringComparer.Ordinal).First();
    }

    // a god's guard house near `around` (at least `min` away) with a land street from its flag to `flag`
    static EntityId NavyPlaceGuardHouse(World world, int player, MapPos around, MapPos flag, int min, int max)
    {
        var type = NavyGuardHouse(world, player);
        var def = (BuildingDef)type.Definition;
        var map = world.System<MapSystem>();
        var net = world.System<StreetNetSystem>();
        var path = new List<MapPos>();
        foreach (var c in HexGrid.Spiral(around, max))
        {
            if (HexGrid.Distance(c, around) < min || !map.Query.CanPlaceBuildingTypeAt(def, c, player)) continue;
            if (!((IStreetNetQueries)net).PreviewStreet(player, StreetType.Land, new[] { flag }, HexGrid.Step(c, 1), path) || path.Count < 2) continue;
            if (!world.Execute(new PlaceBuilding(type.OriginalId!.Value, c.X, c.Y), player).Accepted) continue;
            net.BuildStreet(player, path, StreetType.Land);
            return world.System<VillageSystem>().BuildingAt(c)!.Id;
        }
        return EntityId.None;
    }

    static int NavyPresent(World world, EntityId building)
    {
        var military = world.System<MilitarySystem>();
        return world.System<VillageSystem>().ById(building) is { } b
            ? b.Military.Garrison.Count(id => military.SoldierById(id) is { } x && military.IsPresentInBuilding(x, true)) : 0;
    }

    /// <summary>
    /// Gods 0 and 1 on MP_6P_ship_ahoi (no computer): the far harbour's side becomes player 1's, with a guard house of player 1
    /// beside it; two guard houses of player 0 near its harbour fill from the castle; then an idle ship anchors off the home
    /// harbour and player 0 attacks the guard house across the water (<c>StartAttack</c>): the ship boards the attackers, lands
    /// them, waits for those who leave the fight and brings them home.
    /// </summary>
    public sealed class SeaAttack(ITestOutputHelper output)
    {
        [Heavy]
        [Fact]
        public void Capture()
        {
            if (Folder is null || !MatchKit.Available) return;
            var map = MatchKit.Map("MP_6P_ship_ahoi");
            EntityId target = EntityId.None, g1 = EntityId.None, g2 = EntityId.None, ship = EntityId.None;
            bool attacked = false;
            var last = new Dictionary<EntityId, string>();
            Run(output, "navy-seaattack", MatchKit.Build(map, MatchKit.WithoutComputers(map) with { GodPlayers = new[] { 0, 1 } }), 9000, s =>
            {
                var world = s.World;
                var navy = world.System<NavySystem>();
                int t = world.Tick;
                NoteShips(s, last);
                if (t == 1) world.System<MapSystem>().AddTerritorySource(navy.HarbourById(NavyFarHarbour)!.Cell, 8, 1, true);
                if (t == 3)
                {
                    var home = navy.HarbourById(NavyHomeHarbour)!;
                    var far = navy.HarbourById(NavyFarHarbour)!;
                    var village = world.System<VillageSystem>();
                    var castleFlag = world.System<StreetNetSystem>().FlagById(village.Buildings.First(b => b.Owner == 0).EntranceFlag)!.Cell;
                    target = NavyPlaceGuardHouse(world, 1, far.Cell, far.Cell, 3, 7);
                    g1 = NavyPlaceGuardHouse(world, 0, home.Cell, castleFlag, 3, 10);
                    if (village.ById(g1) is { } first) g2 = NavyPlaceGuardHouse(world, 0, first.Cell, castleFlag, 4, 10);
                    s.Lines.Add($"{t} navy target {target.Value} guards {g1.Value} {g2.Value}");
                }
                if (t < 4 || attacked || !target.IsValid) return;
                var garrisons = world.System<MilitarySystem>().Garrisons;
                var village2 = world.System<VillageSystem>();
                if (!ship.IsValid)
                {
                    if (village2.ById(g1) is not { } b1 || village2.ById(g2) is not { } b2) return;
                    if (NavyPresent(world, g1) + NavyPresent(world, g2) < garrisons.WantedGarrison(b1) + garrisons.WantedGarrison(b2)) return;
                    ship = navy.CreateShip(0, navy.HarbourById(NavyHomeHarbour)!.Exits[0].Cell).Id;
                    s.Lines.Add($"{t} navy ship {ship.Value}");
                    return;
                }
                if (navy.ShipById(ship) is not { } sh || sh.Movement.MarkedTile.IsNone || !sh.Movement.LyingStill) return;
                attacked = true;
                s.Submit(new StartAttack(target.Value, 1f));
                s.Lines.Add($"{t} navy attack");
            }, fences: false);
        }
    }

    /// <summary>
    /// Player 0 alone on MP_6P_ship_ahoi (no computer): a street from its castle to its harbour, an idle ship anchored off the
    /// harbour, the route toward the free harbour across the water assigned to it (<c>AssignShipToRoute</c>): the expedition
    /// gathers its soldier and materials, sails, waits for the order and founds the colony (<c>FoundColony</c>); the ship then
    /// serves the route as its ferry.
    /// </summary>
    public sealed class Expedition(ITestOutputHelper output)
    {
        [Heavy]
        [Fact]
        public void Capture()
        {
            if (Folder is null || !MatchKit.Available) return;
            var map = MatchKit.Map("MP_6P_ship_ahoi");
            EntityId ship = EntityId.None;
            bool assigned = false, ordered = false;
            var last = new Dictionary<EntityId, string>();
            Run(output, "navy-expedition", MatchKit.Build(map, MatchKit.WithoutComputers(map)), 8000, s =>
            {
                var world = s.World;
                var navy = world.System<NavySystem>();
                int t = world.Tick;
                NoteShips(s, last);
                if (t == 1)
                {
                    var village = world.System<VillageSystem>();
                    var net = world.System<StreetNetSystem>();
                    var castleFlag = net.FlagById(village.Buildings.First(b => b.Owner == 0).EntranceFlag)!.Cell;
                    var planner = world.System<StreetPlannerSystem>()[0];
                    planner.BuildStreet(castleFlag, StreetType.Land);
                    planner.ExtendTo(navy.HarbourById(NavyHomeHarbour)!.Cell);
                    net.BuildStreet(0, planner.TakePath(), StreetType.Land);
                    ship = navy.CreateShip(0, navy.HarbourById(NavyHomeHarbour)!.Exits[0].Cell).Id;
                    s.Lines.Add($"{t} navy ship {ship.Value}");
                }
                if (navy.ShipById(ship) is not { } sh) return;
                if (!assigned && sh.Movement.LyingStill && !sh.Movement.MarkedTile.IsNone)
                {
                    assigned = true;
                    s.Submit(new AssignShipToRoute(NavyRoute.Value, 0));
                    s.Lines.Add($"{t} navy assign");
                }
                if (assigned && !ordered && sh.ExpeditionActive && sh.ExpeditionState == ExpeditionStates.WaitingForOrders)
                {
                    ordered = true;
                    s.Submit(new FoundColony(NavyRoute.Value, 0));
                    s.Lines.Add($"{t} navy found");
                }
            }, fences: false);
        }
    }
}

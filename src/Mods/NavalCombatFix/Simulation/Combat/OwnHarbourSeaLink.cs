using Core.Game;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace NavalCombatFix.Combat;

/// <summary>
/// How an own sea link's ship is to be brought in (<c>combat.cpp</c> <c>SeaLink</c>'s flags), decided when the link is found
/// (<c>route_ship</c>) and acted on when the soldiers are sent (<c>send_by_sea</c>).
/// </summary>
public enum OwnShipKind
{
    /// <summary>The player's ship on the route, its mission active and carrying the fight being dispatched: nothing to do.</summary>
    OnRoute,
    /// <summary>The nearest idle ship at the home harbour's exit: linked to the route and the fight.</summary>
    Idle,
    /// <summary>The route's own ship, serving its sea street: taken from its service (<c>take_route_ship</c>).</summary>
    RouteShip,
    /// <summary>The ship of another sea street of the player (<c>borrowStreetShips</c>): moved to this route (<c>take_street_ship</c>).</summary>
    StreetShip,
    /// <summary>A naval invasion ship waiting at home on the route (<see cref="InvasionStates.IsReady"/>): the fight starts its boarding.</summary>
    Invasion,
}

/// <summary>
/// An own sea link (<c>combat.cpp</c> <c>SeaLink</c>): the home harbour H2 of the building's owner on the building's landmass,
/// the landing H1 on the target's (the player's own, or a neutral one without room for a colony), the route between them, the
/// ship for it and how it comes in. <see cref="SeaLinkPair.Distance"/> is the soldier count's sum
/// d(target, H1) + <c>crossingDistance</c> + d(H2, building).
/// </summary>
public sealed record OwnSeaLinkPair(Harbour Home, Harbour Landing, HarbourExit Exit, ShipRoute Route, int Distance, Ship Ship, OwnShipKind Kind)
    : SeaLinkPair(Home, Landing, Exit, Route, Distance);

/// <summary>
/// <c>military.seaLink</c> with navalcombatfix's own harbours (<c>combat.cpp</c>, <c>landing.cpp</c>, <c>proximity.cpp</c>;
/// sadk-resurrected docs/navy-and-military.md §7): soldiers cross the water between two harbours of their own player, attackers
/// and defenders alike, and land at an own harbour or at a neutral one without room for a colony. Where the game's own rules
/// find a way (an enemy landing whose reach is above 0) they stand; the own link counts and sends only where they find none
/// (<c>reach_factor</c>, <c>send_by_sea</c>). Each rule has its match setting; a rule switched off passes to the layer below.
/// <para>
/// The original mod hooked <c>Military_GetAttackReachFactor</c> S 00575320, <c>Military_IsTargetReachable</c> S 00575cb0,
/// <c>Military_IsEnemyTerritoryInRange</c> S 00575850, <c>Military_IsHarborWithinBuildingRange</c> S 00574f70,
/// <c>Attack::DispatchDefenders</c> S 00576400, <c>AttackConnector::SendSoldiersBySea</c> S 00575510 and
/// <c>GameQueryHelper::MinDistanceToEnemyMilitaryBuilding</c> S 005337e0. Here: the own link is <see cref="FindSeaLink"/>'s
/// answer, so core.game's <see cref="SeaLink.Reach"/> (its falloff through <c>military.attackReach</c>) and
/// <see cref="SeaLink.IsReachableBySea"/> follow it, and no layer over the falloff rule is needed; the ship choice travels in
/// an <see cref="OwnSeaLinkPair"/> to <see cref="PrepareShip"/>. The fight being dispatched is the context's
/// <see cref="SeaLinkContext.Dispatching"/> (the original mod's <c>DispatchScope</c>, which told the real connector from the
/// computer player's strength counter by its vtable).
/// </para>
/// </summary>
[SlotImplementation(MilitaryNames.SeaLink)]
public sealed class OwnHarbourSeaLink(ISeaLink below) : SeaLink(below)
{
    /// <summary><c>AttackersBySea</c>: an attacking building across the water counts and sends through its owner's harbours.</summary>
    [MatchSetting(NavalSettings.AttackersBySea)] public bool AttackersBySea { get; set; } = true;

    /// <summary><c>DefendersBySea</c>: a defending building across the water sends its soldiers by its owner's ships.</summary>
    [MatchSetting(NavalSettings.DefendersBySea)] public bool DefendersBySea { get; set; } = true;

    /// <summary><c>AttackFromOwnLanding</c>: an own landing within a target's range makes the target attackable.</summary>
    [MatchSetting(NavalSettings.AttackFromOwnLanding)] public bool AttackFromOwnLanding { get; set; } = true;

    /// <summary><c>NeutralLandings</c>: a neutral harbour without room for a colony is a landing.</summary>
    [MatchSetting(NavalSettings.NeutralLandings)] public bool NeutralLandings { get; set; } = true;

    /// <summary><c>ProximityOverOwnRoutes</c>: own routes count for the distance to the enemy.</summary>
    [MatchSetting(NavalSettings.ProximityOverOwnRoutes)] public bool ProximityOverOwnRoutes { get; set; } = true;

    /// <summary><c>BorrowStreetShips</c>: a route without a ship may take the player's nearest ship of another sea street.</summary>
    [MatchSetting(NavalSettings.BorrowStreetShips)] public bool BorrowStreetShips { get; set; } = true;

    /// <summary><c>CrossingDistance</c>: the cells a sea crossing counts as.</summary>
    [MatchSetting(NavalSettings.CrossingDistance)] public int CrossingDistance { get; set; }

    /// <summary><c>LandingReach</c>: the cells a landing may lie beyond a target's territory range + 1; 0 is the game's rule.</summary>
    [MatchSetting(NavalSettings.LandingReach)] public int LandingReach { get; set; } = 9;

    // ── Landings (landing.cpp) ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A harbour <paramref name="player"/>'s soldiers may land at (<c>landing.cpp</c> <c>is_landing</c>): one of the player's own,
    /// or (<see cref="NeutralLandings"/>) a neutral one where the player could not found a colony
    /// (<see cref="NavalTerms.ColonyFits"/>): with room for the colony, found it instead.
    /// </summary>
    public bool IsLanding(NavySystem navy, Harbour harbour, int player)
    {
        if (harbour.Owner == player) return true;
        return harbour.Owner == -1 && NeutralLandings && !NavalTerms.ColonyFits(navy, harbour, player);
    }

    // ── The ship for a route (combat.cpp route_ship, other_street_ship) ────────────────────────────────────────────────

    /// <summary>
    /// The ship of <paramref name="player"/> that can carry soldiers over the route from <paramref name="home"/> to
    /// <paramref name="landing"/> (<c>combat.cpp</c> <c>route_ship</c>, the checks of <c>SendSoldiersBySea</c> S 00575510 for this
    /// one route; a route takes one ship per player, <c>NavyShipRoute::CanPlayerAssignShip</c> S 005b6d30):
    /// <list type="bullet">
    /// <item>the player's ship on the route (<c>GetPlayerEntryOrFirst</c> S 005b6ca0): an invasion ship waiting at home, for an
    /// attack (<see cref="OwnShipKind.Invasion"/>); else the route's own ship while it serves its sea street, taken whatever it
    /// carries, so a fight never depends on when the ship is free (maintainer's rule, <see cref="OwnShipKind.RouteShip"/>); else a
    /// ship whose mission is active and carries the fight being dispatched (<see cref="OwnShipKind.OnRoute"/>); outside a dispatch
    /// a busy ship never counts;</item>
    /// <item>else the nearest idle ship at the home harbour's exit (<c>FindNearestIdleShipAtHarborExit</c> S 005b3450,
    /// <see cref="OwnShipKind.Idle"/>);</item>
    /// <item>else, with <see cref="BorrowStreetShips"/>, the player's nearest ship serving another sea street
    /// (<see cref="OtherStreetShip"/>, <see cref="OwnShipKind.StreetShip"/>): a player with no more ships than sea streets has
    /// no idle ship at all, since every idle ship puts itself on a street without one (<c>Ship::ReturnToOwnHarbor</c>
    /// S 005bab60).</item>
    /// </list>
    /// Null when the harbours have no route between them or no ship can be had.
    /// </summary>
    public OwnSeaLinkPair? RouteShip(in SeaLinkContext c, NavySystem navy, Harbour home, Harbour landing, int player, bool attacking, int distance)
    {
        if (navy.FindExitConnectedTo(home, landing) is not { } exit || navy.RouteById(exit.Route) is not { } route) return null;
        Ship? ship;
        OwnShipKind kind;
        if (navy.HasPlayerShip(route, player))
        {
            ship = navy.PlayerShipOn(route, player) ?? (route.Ships.Count > 0 ? navy.ShipById(route.Ships[0]) : null);
            if (ship is null) return null;
            if (attacking && InvasionStates.IsReady(ship) && !ship.MilitaryActive) kind = OwnShipKind.Invasion;
            else if (NavalTerms.ServesRoute(ship)) kind = OwnShipKind.RouteShip;
            else if (c.Dispatching is { } fight && ship.MilitaryActive && ship.MilitaryFight == fight.Id) kind = OwnShipKind.OnRoute;
            else return null;
        }
        else if ((ship = navy.FindNearestIdleShipAtHarbourExit(player, exit)) is not null) kind = OwnShipKind.Idle;
        else if (BorrowStreetShips && (ship = OtherStreetShip(navy, exit, player)) is not null) kind = OwnShipKind.StreetShip;
        else return null;
        return new OwnSeaLinkPair(home, landing, exit, route, distance, ship, kind);
    }

    /// <summary>
    /// The ship of <paramref name="player"/> serving a sea street (<see cref="NavalTerms.ServesRoute"/>, on a route) that is
    /// nearest to the exit on its water (<c>combat.cpp</c> <c>other_street_ship</c>): the game's idle-ship search (same water body,
    /// hex distance, the first in the navy's order on ties) for ships that have a route.
    /// </summary>
    public static Ship? OtherStreetShip(NavySystem navy, HarbourExit exit, int player)
    {
        var map = navy.World.System<MapSystem>();
        int water = NavalTerms.Region(map, exit.Cell);
        Ship? best = null;
        int bestDistance = 0;
        foreach (var ship in navy.Ships)
        {
            var m = ship.Movement;
            if (ship.Owner != player || !NavalTerms.ServesRoute(ship) || !m.Route.IsValid || NavalTerms.Region(map, m.Cell) != water) continue;
            int d = NavalTerms.Distance(m.Cell, exit.Cell);
            if (best is null || d < bestDistance) (best, bestDistance) = (ship, d);
        }
        return best;
    }

    // ── Own sea links (combat.cpp own_sea_link) ────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The best usable pair of the building owner's harbours for carrying the building's soldiers to the target
    /// (<c>combat.cpp</c> <c>own_sea_link</c>): a landing H1 on the target's landmass (<see cref="IsLanding"/>), a home H2 of the
    /// player on the building's landmass, a ship for the route between them (<see cref="RouteShip"/>), and the smallest
    /// d(target, H1) + <see cref="CrossingDistance"/> + d(H2, building) below <see cref="NavalTerms.AttackRange"/>; the first
    /// pair in the navy's harbour order on ties. Only for a building on another landmass than the target (the game's overland
    /// rules stay untouched), and only while the side's switch is on (<see cref="DefendersBySea"/> for the target's owner,
    /// <see cref="AttackersBySea"/> for anyone else). Counting and sending both use it, so the soldiers counted for a building
    /// are the ones its ship can take, and a blocked route falls back to the next pair.
    /// </summary>
    public OwnSeaLinkPair? OwnSeaLink(in SeaLinkContext c, Building building, Building target)
    {
        if (c.Navy is not { } navy) return null;
        var map = navy.World.System<MapSystem>();
        int player = building.Owner, targetRegion = NavalTerms.Region(map, target.Cell), buildingRegion = NavalTerms.Region(map, building.Cell);
        if (buildingRegion == targetRegion) return null;
        bool defending = player == target.Owner;
        if (defending ? !DefendersBySea : !AttackersBySea) return null;
        OwnSeaLinkPair? best = null;
        foreach (var landing in navy.Harbours)
        {
            if (NavalTerms.Region(map, landing.Cell) != targetRegion) continue;
            // is_landing, asked only once a pair would count: the colony test of a neutral harbour is the costly part, and the
            // answer is the same whenever it is asked (the tests read only)
            bool? lands = null;
            foreach (var home in navy.Harbours)
            {
                if (home.Owner != player || NavalTerms.Region(map, home.Cell) != buildingRegion) continue;
                int d = NavalTerms.Distance(landing.Cell, target.Cell) + CrossingDistance + NavalTerms.Distance(home.Cell, building.Cell);
                if (d >= NavalTerms.AttackRange || best is not null && d >= best.Distance) continue;
                if (RouteShip(c, navy, home, landing, player, !defending, d) is not { } link) continue;
                if (!(lands ??= IsLanding(navy, landing, player))) break;
                best = link;
            }
        }
        return best;
    }

    /// <summary>
    /// The game's link (the layer below), as long as its reach is above 0; else this mod's own link, if there is one
    /// (<c>combat.cpp</c> <c>reach_factor</c>: "original != 0 ? original : falloff(own)", and <c>send_by_sea</c>, which keeps the
    /// game's sending exactly when the game's reach is above 0). Core.game's <see cref="SeaLink.Reach"/> and
    /// <see cref="SeaLink.IsReachableBySea"/> follow the answer: <c>target_reachable</c>'s "original || own" holds, since an own
    /// link's sum below 24 puts its home harbour closer than 24 to the building.
    /// </summary>
    public override SeaLinkPair? FindSeaLink(in SeaLinkContext c, Building building, Building target)
    {
        var game = base.FindSeaLink(c, building, target);
        if (game is not null && GameReach(c, building, target, game) != 0f) return game;
        return OwnSeaLink(c, building, target) ?? game;
    }

    // the falloff core.game's Reach gives the game's link (S 00575320 through military.attackReach)
    static float GameReach(in SeaLinkContext c, Building building, Building target, SeaLinkPair link) =>
        c.Military.AttackReach.Falloff(new AttackReachQuery(building.Owner, building.Id, target.Id, link.Distance, true)
        {
            HomeHarbour = link.Home.Id,
            LandingHarbour = link.Landing.Id,
        });

    /// <summary>
    /// The ship an own link carries (its choice of <see cref="RouteShip"/>), else the layer below's. So core.game's
    /// <see cref="SeaLink.FindSeaLink"/>, which keeps a link only with a ship, and any layer that asks for a link's ship see the
    /// own link's ship.
    /// </summary>
    public override Ship? ShipFor(in SeaLinkContext c, SeaLinkPair link, int player) =>
        link is OwnSeaLinkPair own ? own.Ship : base.ShipFor(c, link, player);

    /// <summary>
    /// <c>DefendersBySea</c> (<c>combat.cpp</c> <c>dispatch_defenders</c>): a defending building on another landmass than the
    /// target sends its soldiers through the connector's sea slot (<see cref="PrepareShip"/> then finds its own link); one on the
    /// target's landmass walks. Switched off: the layer below's (core.game: every defender walks).
    /// </summary>
    public override bool DefendsBySea(in SeaLinkContext c, Building building, Building target)
    {
        if (!DefendersBySea) return base.DefendsBySea(c, building, target);
        var map = c.Military.World.System<MapSystem>();
        return NavalTerms.Region(map, building.Cell) != NavalTerms.Region(map, target.Cell) || base.DefendsBySea(c, building, target);
    }

    /// <summary>
    /// <c>combat.cpp</c> <c>send_by_sea</c>: an own link brings its ship in (<see cref="OwnShipKind"/>), with the ships of the
    /// building's owner (the game would use the attacker's, which is wrong for defenders): a street ship is taken off its street
    /// (<see cref="TakeStreetShip"/>); an idle ship is linked to the route and the fight (<c>NavyLink_LinkMilitaryRoute</c>
    /// S 0053c0d0, <c>NavyLink_LinkMilitaryFight</c> S 0053c130); an invasion ship on its route gets the fight, which starts its
    /// boarding; the route's own ship is taken from its service (<see cref="TakeRouteShip"/>); a ship already carrying the fight
    /// needs nothing. The game's link goes to the layer below, and (<see cref="LandingReach"/>) to <see cref="PrepareWidened"/> when
    /// the game's landing lies beyond its range + 1.
    /// </summary>
    public override Ship? PrepareShip(in SeaLinkContext c, Building building, Building target, SeaLinkPair? link)
    {
        if (link is not OwnSeaLinkPair own) return base.PrepareShip(c, building, target, link) ?? PrepareWidened(c, building, target);
        if (c.Navy is not { } navy || c.Dispatching is not { } fight) return null;
        var ship = own.Ship;
        switch (own.Kind)
        {
            case OwnShipKind.StreetShip: TakeStreetShip(navy, ship, own.Route, own.Home, fight); break;
            case OwnShipKind.Idle: navy.StartMission(ship, own.Route, fight); break;
            case OwnShipKind.Invasion: navy.LinkMilitaryFight(fight, ship); break;
            case OwnShipKind.RouteShip: TakeRouteShip(navy, ship, own.Route, own.Home, fight); break;
        }
        return ship;
    }

    /// <summary>
    /// Takes the route's own ship for a fight, whatever it is doing (<c>combat.cpp</c> <c>take_route_ship</c>; maintainer's rule: a
    /// fight must not depend on when the ship is free): the passengers assigned to board it released
    /// (<c>NavyCargo::UnassignPendingSettlers</c> S 005bd3b0), its mission started (<c>NNavy::Military::Activate</c>; the ship stays
    /// on its route) and the fight linked, ship state 0 (from which the ship's update starts the mission; a route ship cycles
    /// through 1..3 and never passes 0), and the ship sent at once to the harbour on the soldiers' side
    /// (<c>Movement::MoveToHarbor</c> S 005b97f0), since the soldiers walk to the ship's target harbour as soon as they leave. The
    /// route is remembered in <see cref="CombatBook"/>; <see cref="NavalFerry"/> puts the ship back on it when the mission is over.
    /// </summary>
    public static void TakeRouteShip(NavySystem navy, Ship ship, ShipRoute route, Harbour soldiersSide, Fight fight)
    {
        ship.UnassignPendingPassengers();
        navy.ActivateMilitary(ship);
        navy.LinkMilitaryFight(fight, ship);
        new FerryContext(navy, ship).Enter(ShipStates.SearchShipRoute);
        ship.SailTo(soldiersSide);
        navy.World.System<CombatBook>().Lend(ship.Id, route.Id);
    }

    /// <summary>
    /// Takes the ship of another sea street for a fight over <paramref name="route"/> (<c>combat.cpp</c> <c>take_street_ship</c>):
    /// as <see cref="TakeRouteShip"/>, but the ship leaves its street (<c>NavyLink_UnlinkMovementRoute</c> S 0053c3f0, which also
    /// releases its docking position; the street goes while it has no ship, <c>NavyShipRoute::UpdateSeaStreet</c> S 005b71d0) and
    /// is put on <paramref name="route"/> the way the game puts an idle ship there (<c>NavyLink_LinkMilitaryRoute</c> S 0053c0d0).
    /// The street it served is remembered for <see cref="NavalFerry"/>.
    /// </summary>
    public static void TakeStreetShip(NavySystem navy, Ship ship, ShipRoute route, Harbour soldiersSide, Fight fight)
    {
        var served = navy.RouteById(ship.Movement.Route);
        ship.UnassignPendingPassengers();
        if (served is not null) navy.SeaRoutes.UnlinkMovementRoute(ship, served);
        navy.LinkMilitaryRoute(route, ship);
        navy.LinkMilitaryFight(fight, ship);
        new FerryContext(navy, ship).Enter(ShipStates.SearchShipRoute);
        ship.SailTo(soldiersSide);
        if (served is not null) navy.World.System<CombatBook>().Lend(ship.Id, served.Id);
    }

    /// <summary>
    /// <see cref="LandingReach"/> at the sending of the game's link: the steps of core.game's <see cref="SeaLink.PrepareShip"/>
    /// (<c>SendSoldiersBySea</c> S 00575510) for a landing that lies beyond the target's range + 1 but within
    /// <see cref="LandingReach"/> more. [deviation from the original mod] Its hook widened only
    /// <c>Military_IsHarborWithinBuildingRange</c> S 00574f70, which the reach factor reads, while S 00575510 repeats the range
    /// test inline (its callees: <c>GetTerritoryRange</c> S 0055fca0 and <c>HexDistance</c> S 00675040, not S 00574f70); so the
    /// original counted such a building's soldiers by sea and sent none. The rule (README, "widens the landing test for every
    /// landing") sends them.
    /// </summary>
    Ship? PrepareWidened(in SeaLinkContext c, Building building, Building target)
    {
        if (LandingReach <= 0 || c.Navy is not { } navy || c.Dispatching is not { } fight) return null;
        var ready = c with { MissionShipsReady = true };
        var top = Top;
        if (top.NearestLanding(ready, target, building.Owner) is not { } landing) return null;
        int d = NavalTerms.Distance(landing.Cell, target.Cell), range = NavalTerms.RangeOf(target) + 1;
        if (d < range || d >= range + LandingReach) return null;
        if (navy.FindNearestConnectedTo(building.Cell, building.Owner, landing, NavySystem.ConnectedHarbourRange) is not { } home) return null;
        if (navy.FindExitConnectedTo(landing, home) is null) return null;
        if (navy.FindExitConnectedTo(home, landing) is not { } exit || navy.RouteById(exit.Route) is not { } route) return null;
        int attacker = fight.AttackerPlayer;
        bool onRoute = navy.HasPlayerShip(route, attacker);
        var pair = new SeaLinkPair(home, landing, exit, route, NavalTerms.Distance(building.Cell, home.Cell));
        if (top.ShipFor(ready, pair, attacker) is not { } ship) return null;
        if (!onRoute) navy.StartMission(ship, route, fight);
        return ship;
    }

    // ── Attackability (combat.cpp harbor_in_range, territory_in_range) ─────────────────────────────────────────────────

    /// <summary>
    /// <c>combat.cpp</c> <c>harbor_in_range</c> (<c>Military_IsHarborWithinBuildingRange</c> S 00574f70): the game's landing (an
    /// enemy's harbour with a route to the player, the nearest to the target), up to <see cref="LandingReach"/> cells beyond the
    /// target's territory range + 1. Core.game's attack button (<see cref="SeaLink.IsInReach"/>), its reach and its reachability
    /// all ask this step, so the wider landing makes a target attackable here; in the original the button's own landing test
    /// (S 00575850) is inline and stayed at range + 1.
    /// </summary>
    public override Harbour? FindLanding(in SeaLinkContext c, Building target, int player)
    {
        if (base.FindLanding(c, target, player) is { } h) return h;
        if (LandingReach <= 0) return null;
        return Top.NearestLanding(c, target, player) is { } landing
            && NavalTerms.Distance(landing.Cell, target.Cell) < NavalTerms.RangeOf(target) + 1 + LandingReach ? landing : null;
    }

    /// <summary>
    /// <c>combat.cpp</c> <c>territory_in_range</c> (<c>Military_IsEnemyTerritoryInRange</c> S 00575850, the attack button): also
    /// true, with <see cref="AttackFromOwnLanding"/>, for an own landing in range (<see cref="OwnLandingInRange"/>).
    /// </summary>
    public override bool IsInReach(in SeaLinkContext c, Building target, int player) =>
        base.IsInReach(c, target, player) || AttackFromOwnLanding && OwnLandingInRange(c, target, player);

    /// <summary>
    /// A landing of <paramref name="player"/> (<see cref="IsLanding"/>) on the target's landmass closer than the target's
    /// territory range + 1 + <see cref="LandingReach"/>, with a route to one of the player's harbours across the water and a ship
    /// for it (<c>combat.cpp</c> <c>own_landing_in_range</c>: the game's harbour test without its owner condition).
    /// </summary>
    public bool OwnLandingInRange(in SeaLinkContext c, Building target, int player)
    {
        if (c.Navy is not { } navy) return false;
        var map = navy.World.System<MapSystem>();
        int range = NavalTerms.RangeOf(target), targetRegion = NavalTerms.Region(map, target.Cell);
        foreach (var landing in navy.Harbours)
        {
            if (NavalTerms.Region(map, landing.Cell) != targetRegion || NavalTerms.Distance(landing.Cell, target.Cell) >= range + 1 + LandingReach)
                continue;
            // is_landing last (see OwnSeaLink): the same answer, the colony test only where a route and a ship are there
            foreach (var home in navy.Harbours)
                if (home.Owner == player && NavalTerms.Region(map, home.Cell) != targetRegion
                    && RouteShip(c, navy, home, landing, player, true, 0) is not null)
                {
                    if (IsLanding(navy, landing, player)) return true;
                    break;
                }
        }
        return false;
    }

    // ── The distance to the enemy (proximity.cpp) ──────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>proximity.cpp</c> <c>min_enemy_distance</c> (<c>GameQueryHelper::MinDistanceToEnemyMilitaryBuilding</c> S 005337e0 with
    /// <c>includeHarbors</c>; the remake's callers all include the harbours): with <see cref="ProximityOverOwnRoutes"/>, the
    /// smallest of the layer below's distance, the one over an own route (<see cref="OverOwnRoute"/>) and the one over an enemy's
    /// own route (<see cref="OverEnemyRoute"/>). Like the game, no ship is asked for: the route only has to exist.
    /// </summary>
    public override int SeaDistanceToEnemy(in SeaLinkContext c, MapPos cell, int player, bool useIgnoreFlags, int best)
    {
        int d = base.SeaDistanceToEnemy(c, cell, player, useIgnoreFlags, best);
        if (!ProximityOverOwnRoutes || c.Navy is not { } navy || !PlayerTable.IsSlot(player)) return d;
        d = Math.Min(d, OverOwnRoute(navy, cell, player, useIgnoreFlags));
        return Math.Min(d, OverEnemyRoute(navy, cell, player, useIgnoreFlags));
    }

    /// <summary>
    /// Own route (<c>proximity.cpp</c> <c>over_own_route</c>): an own harbour H2 on the cell's landmass, a route to a landing H1
    /// of the player elsewhere (<see cref="IsLanding"/>): d(cell, H2) + <see cref="CrossingDistance"/> + d(H1, the nearest enemy
    /// military building on H1's landmass); <see cref="NavalTerms.Far"/> without one.
    /// </summary>
    public int OverOwnRoute(NavySystem navy, MapPos cell, int player, bool filterDiplomacy)
    {
        var map = navy.World.System<MapSystem>();
        int best = NavalTerms.Far, here = NavalTerms.Region(map, cell);
        foreach (var home in navy.Harbours)
        {
            if (home.Owner != player || NavalTerms.Region(map, home.Cell) != here) continue;
            foreach (var landing in navy.Harbours)
            {
                if (NavalTerms.Region(map, landing.Cell) == here || !NavalTerms.RouteBetween(navy, home, landing) || !IsLanding(navy, landing, player))
                    continue;
                int toEnemy = NearestBuilding(navy, landing, b => EnemyOf(navy.World, b.Owner, player, filterDiplomacy));
                best = Math.Min(best, NavalTerms.Distance(home.Cell, cell) + CrossingDistance + toEnemy);
            }
        }
        return best;
    }

    /// <summary>
    /// The enemy's own route (<c>proximity.cpp</c> <c>over_enemy_route</c>): a landing H1 of an enemy on the cell's landmass (its
    /// own, or a neutral one without room for its colony), a route to that enemy's harbour H2 elsewhere: d(cell, H1) +
    /// <see cref="CrossingDistance"/> + d(H2, the nearest military building of that enemy on H2's landmass). A target near a
    /// colony's harbour so reaches zone 2 through the colonist's route home.
    /// </summary>
    public int OverEnemyRoute(NavySystem navy, MapPos cell, int player, bool filterDiplomacy)
    {
        var map = navy.World.System<MapSystem>();
        int best = NavalTerms.Far, here = NavalTerms.Region(map, cell);
        foreach (var landing in navy.Harbours)
        {
            if (landing.Owner == player || NavalTerms.Region(map, landing.Cell) != here) continue;
            foreach (var home in navy.Harbours)
            {
                if (home.Owner < 0 || home.Owner == player || NavalTerms.Region(map, home.Cell) == here || !NavalTerms.RouteBetween(navy, landing, home))
                    continue;
                int enemy = home.Owner;
                if (!EnemyOf(navy.World, enemy, player, filterDiplomacy) || !IsLanding(navy, landing, enemy)) continue;
                int toEnemy = NearestBuilding(navy, home, b => b.Owner == enemy);
                best = Math.Min(best, NavalTerms.Distance(landing.Cell, cell) + CrossingDistance + toEnemy);
            }
        }
        return best;
    }

    // the game's enemy filters (S 005337e0): an enemy (Player::IsEnemyOf S 005be280), with the filter not an ignored player
    static bool EnemyOf(World world, int other, int player, bool filterDiplomacy) =>
        NavalTerms.IsEnemy(world, other, player)
        && (!filterDiplomacy || !world.System<PlayerTable>()[player].Military.IgnoresDistanceTo(other));

    // proximity.cpp nearest_building: of the territory buildings whose territory is active (TerritoryUpdater+8), on the
    // harbour's landmass and wanted, the nearest to the harbour; Far if none
    static int NearestBuilding(NavySystem navy, Harbour harbour, Func<Building, bool> wanted)
    {
        var map = navy.World.System<MapSystem>();
        int best = NavalTerms.Far, landmass = NavalTerms.Region(map, harbour.Cell);
        foreach (var b in navy.World.System<VillageSystem>().TerritoryBuildings)
            if (b.TerritoryActive && NavalTerms.Region(map, b.Cell) == landmass && wanted(b))
                best = Math.Min(best, NavalTerms.Distance(harbour.Cell, b.Cell));
        return best;
    }
}

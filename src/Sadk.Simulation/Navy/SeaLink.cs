using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// The base game's sea link, <see cref="MilitaryNames.SeaLink"/> (<see cref="ISeaLink"/>): the original's sea attack
/// (navy-and-military.md §3, §5). The landing is the target owner's harbour nearest to the target whose route to the player has
/// a ship ready (<c>HarborList::FindNearestWithPlayerShipRoute</c> S 005b6090; a ship of the player's on an active mission counts
/// only for the fight it carries, <see cref="CountsAsReady"/>) and lies closer than the target's territory range + 1
/// (S 00574f70); the building boards at its owner's harbour connected to it, nearest within 25 cells (S 005b65d0); its reach
/// is <c>military.attackReach</c> for the distance from the building to that harbour (S 00575320); it goes by sea when no short
/// walk leads to the target or the sea reach is the larger (S 00576250); the ship is the attacker's on the route when its
/// mission carries the fight, else an idle one at the exit, which is then linked (S 00575510), and a building counts by sea
/// only when that ship exists (<see cref="FindSeaLink"/>). Defenders never go by sea.
/// <para>
/// [original-bug] S 005b48c0, S 00575510: during an attack's dispatch (<c>g_bSeaAttackDispatch</c> S 0088a4cc)
/// <c>Harbor::EvaluateRouteToPlayer</c> counts the player's ship on a route as ready whenever its mission is active, whatever
/// fight it carries, but <c>AttackConnector::SendSoldiersBySea</c> then sends soldiers only with a ship that carries this
/// fight. So a building whose nearest landing's route has the player's ship busy with another fight is chosen to go by sea and
/// sends nobody, although another landing with a free ship would have taken its soldiers, and the attack's count and the
/// soldiers sent differ (navy-and-military.md §5.2, mod-surface.md decision 14). The remake counts a busy ship only for its
/// own fight and a link only with a ship that can carry the attack.
/// </para>
/// <para>
/// A mod extends it by deriving from it and registering its class under the same name (<see cref="SeaLinkAttribute"/>); a class
/// that wraps the link before it (a constructor taking <see cref="ISeaLink"/>, <see cref="StackedPiece{TSelf, TContract}"/>)
/// keeps every step of the mods below it that it does not override, and <c>base.Step</c> goes one mod down. The steps ask each
/// other through the top of the stack: <see cref="FindLanding"/> asks <see cref="NearestLanding"/>, which asks
/// <see cref="CountsAsReady"/>; <see cref="IsInReach"/> and <see cref="FindSeaLink"/> ask <see cref="FindLanding"/>;
/// <see cref="Reach"/> and <see cref="IsReachableBySea"/> ask <see cref="FindSeaLink"/>; <see cref="GoesBySea"/> asks the whole
/// reach (<see cref="AttackDispatch.Reach"/>, which asks <see cref="Reach"/>); <see cref="PrepareShip"/> asks
/// <see cref="NearestLanding"/> and <see cref="ShipFor"/>. So a wider landing in <see cref="FindLanding"/> widens the button,
/// the count and the reach at once. What a link must remember (lent ships, the fights it carries) lives in the mod's own system.
/// </para>
/// <para>
/// Completeness: <c>Military_IsHarborWithinBuildingRange</c> S 00574f70 complete (its reason code: <see cref="LandingFailure"/>,
/// fixed); <c>Military_IsEnemyTerritoryInRange</c> S 00575850 complete; the sea branch of
/// <c>Military_GetAttackReachFactor</c> S 00575320 with <c>FindOwnHarborConnectedToTargetHarbor</c> S 005b65d0 complete; the sea
/// branch of <c>Military_IsTargetReachable</c> S 00575cb0 complete; <c>Military_ShouldAttackBySea</c> S 00576250 complete;
/// <c>AttackConnector::SendSoldiersBySea</c>'s ship choice S 00575510 complete; the harbour term of
/// <c>GameQueryHelper::MinDistanceToEnemyMilitaryBuilding</c> S 005337e0 (S 005b5e00) complete.
/// </para>
/// </summary>
[ModApi]
[SlotImplementation(MilitaryNames.SeaLink)]
public class SeaLink : StackedPiece<SeaLink, ISeaLink>, ISeaLink
{
    /// <summary>
    /// The base game's sea link (or a mod's that replaces it).
    /// </summary>
    public SeaLink() { }

    /// <summary>
    /// A sea link over the one registered before it.
    /// </summary>
    protected SeaLink(ISeaLink below) : base(below) { }

    /// <summary>
    /// The original's, for a world whose mod set registers no sea link (tests).
    /// </summary>
    internal static SeaLink Base { get; } = new();

    /// <summary>
    /// The reason codes of <see cref="LandingFailure"/>, the original's route statuses (<c>Harbor::EvaluateRouteToPlayer</c>
    /// S 005b48c0) and the failure of S 00574f70; the attack button turns them into its failure texts (S 005759f0: 1 → 2
    /// <c>!AttackFailure_NoShip</c>, 3 → 4 <c>!AttackFailure_ShipOnRoute</c>, 2 and 4 → 1 <c>!AttackFailure_OutOfRange</c>).
    /// </summary>
    public static class Failures
    {
        /// <summary>
        /// A route from a harbour in reach ends at the player's harbour, but no ship of the player is on it or idle at its exit.
        /// </summary>
        public const int NoShip = 1;

        /// <summary>
        /// No route from the harbour ends at a harbour of the player.
        /// </summary>
        public const int NoRoute = 2;

        /// <summary>
        /// The player's ship on a route from a harbour in reach is not ready (busy with other orders).
        /// </summary>
        public const int ShipBusy = 3;

        /// <summary>
        /// No harbour of the target's owner in reach of the target (S 00574f70's failure).
        /// </summary>
        public const int NoLanding = 4;
    }

    /// <inheritdoc/>
    public virtual bool CountsAsReady(in SeaLinkContext c, Ship ship)
    {
        if (Below is { } below) return below.CountsAsReady(c, ship);
        // S 005b48c0: with militaryActive, the player's ship on the route is ready when its mission is active; while an attack
        // dispatches, only for the fight it carries (the original's [original-bug]: any fight, see the class)
        return c.MissionShipsReady && ship.MilitaryActive && (c.Dispatching is not { } fight || ship.MilitaryFight == fight.Id);
    }

    /// <summary>
    /// The test of the player's ship on a route that the navy's route evaluations ask (<see cref="CountsAsReady"/> of the top of
    /// the stack, with <paramref name="c"/>).
    /// </summary>
    protected Func<Ship, bool> ReadinessOf(in SeaLinkContext c)
    {
        var top = Top;
        var context = c;
        return ship => top.CountsAsReady(context, ship);
    }

    /// <inheritdoc/>
    public virtual Harbour? NearestLanding(in SeaLinkContext c, Building target, int player)
    {
        if (Below is { } below) return below.NearestLanding(c, target, player);
        if (c.Navy is not { } navy) return null;
        int status = 0;
        return navy.FindNearestWithPlayerShipRoute(target.Cell, player, target.Owner, ReadinessOf(c), ref status);
    }

    /// <inheritdoc/>
    public virtual Harbour? FindLanding(in SeaLinkContext c, Building target, int player)
    {
        if (Below is { } below) return below.FindLanding(c, target, player);
        // S 00574f70: the landing closer to the target than its territory range + 1
        return Top.NearestLanding(c, target, player) is { } h && HexGrid.Distance(h.Cell, target.Cell) < target.TerritoryRange + 1 ? h : null;
    }

    /// <summary>
    /// <inheritdoc/>
    /// <para>
    /// The base game's [the remake's own, decision 15 of mod-surface.md]: of the target owner's harbours on the target's landmass
    /// that lie within its territory range + 1 (where a landing would serve), <see cref="Failures.ShipBusy"/> when the player's
    /// ship on a route from one of them is not ready, else <see cref="Failures.NoShip"/> when such a route has no ship, else
    /// <see cref="Failures.NoLanding"/>. The busy ship comes first because the original itself keeps that code over its own
    /// failure (S 00574f70 writes 4 unless the code is 3), and a busy ship is the reason a player can wait out.
    /// </para>
    /// <para>
    /// The original's reason is the status of the last harbour <c>FindNearestWithPlayerShipRoute</c> S 005b6090 evaluated, any
    /// harbour of the owner on the landmass in list order, near the target or not; S 00574f70 then turns every status but 3 into
    /// 4. So the button said "out of range" for a landing in reach whose ship was busy, whenever a harbour after it in the list had
    /// no route, and it never showed "no ship". The code only picks the button's failure text: the availability's readers in the
    /// simulation (the computer player's attack, <c>Military_CountAttackersByKind</c>'s availability test) ask only whether it is 0,
    /// and no reason maps to 0; so the fix is the base game's, without a setting.
    /// </para>
    /// </summary>
    public virtual int LandingFailure(in SeaLinkContext c, Building target, int player)
    {
        if (Below is { } below) return below.LandingFailure(c, target, player);
        if (c.Navy is not { } navy) return Failures.NoLanding;
        var map = c.Military.World.System<MapSystem>();
        if (!map.InMap(target.Cell)) return Failures.NoLanding;
        int body = map.ContinentAt(target.Cell);
        var ready = ReadinessOf(c);
        int reason = Failures.NoLanding;
        foreach (var h in navy.Harbours)
        {
            if (h.Owner != target.Owner || !map.InMap(h.Cell) || map.ContinentAt(h.Cell) != body
                || HexGrid.Distance(h.Cell, target.Cell) >= target.TerritoryRange + 1) continue;
            int status = navy.EvaluateRouteToPlayer(h, player, ready);
            if (status == Failures.ShipBusy) return Failures.ShipBusy;
            if (status == Failures.NoShip) reason = Failures.NoShip;
        }
        return reason;
    }

    /// <inheritdoc/>
    public virtual bool IsInReach(in SeaLinkContext c, Building target, int player)
    {
        if (Below is { } below) return below.IsInReach(c, target, player);
        // S 00575850: from one step in direction 4 by the range + 1, then that many steps in each direction 0..5, tested after
        // every step
        var map = c.Military.World.System<MapSystem>();
        int r = target.TerritoryRange + 1;
        var cell = target.Cell;
        for (int i = 0; i < r; i++) cell = HexGrid.Step(cell, 4);
        for (int dir = 0; dir < 6; dir++)
            for (int step = 0; step < r; step++)
            {
                cell = HexGrid.Step(cell, dir);
                if (map.InMap(cell) && map.TerritoryAt(cell) == player) return true;
            }
        // then S 005b6090 and the range test of S 00574f70, repeated inline
        return Top.FindLanding(c, target, player) is not null;
    }

    /// <inheritdoc/>
    public virtual SeaLinkPair? FindSeaLink(in SeaLinkContext c, Building building, Building target)
    {
        if (Below is { } below) return below.FindSeaLink(c, building, target);
        if (c.Navy is not { } navy || !IsEnemy(c, building.Owner, target.Owner)) return null;
        // S 00575320 tests the landing in range (S 00574f70), then FindOwnHarborConnectedToTargetHarbor S 005b65d0 searches it
        // again with the same arguments (S 005b6090) and takes the building owner's harbour connected to it nearest the building
        if (Top.FindLanding(c, target, building.Owner) is not { } landing) return null;
        if (navy.FindNearestConnectedTo(building.Cell, building.Owner, landing, NavySystem.ConnectedHarbourRange) is not { } home) return null;
        if (navy.FindExitConnectedTo(home, landing) is not { } exit || navy.RouteById(exit.Route) is not { } route) return null;
        var link = new SeaLinkPair(home, landing, exit, route, HexGrid.Distance(building.Cell, home.Cell));
        // a link counts only with a ship that can carry the attack (ShipFor, S 00575510's choice; the original's [original-bug]:
        // it counts the link without one, see the class)
        return Top.ShipFor(c, link, building.Owner) is not null ? link : null;
    }

    /// <inheritdoc/>
    public virtual float Reach(in SeaLinkContext c, Building building, Building target)
    {
        if (Below is { } below) return below.Reach(c, building, target);
        if (Top.FindSeaLink(c, building, target) is not { } link) return 0f;
        return c.Military.AttackReach.Falloff(new AttackReachQuery(building.Owner, building.Id, target.Id, link.Distance, true)
        {
            HomeHarbour = link.Home.Id,
            LandingHarbour = link.Landing.Id,
        });
    }

    /// <inheritdoc/>
    public virtual bool IsReachableBySea(in SeaLinkContext c, Building target, Building building)
    {
        if (Below is { } below) return below.IsReachableBySea(c, target, building);
        // S 00575cb0: the own harbour closer than 24 to the building (CMP EAX,0x18; JL at S 00575dab)
        return Top.FindSeaLink(c, building, target) is { } link && HexGrid.Distance(link.Home.Cell, building.Cell)
            < c.Military.Config.Limits.SeaReach;
    }

    /// <inheritdoc/>
    public virtual bool GoesBySea(in SeaLinkContext c, Building building, Building target)
    {
        if (Below is { } below) return below.GoesBySea(c, building, target);
        var dispatch = c.Military.AttackDispatch;
        int d = HexGrid.Distance(building.Cell, target.Cell);
        // S 00576250: the persistent cache, whatever the count's
        if (dispatch.CachedPathLength(HexGrid.Step(target.Cell, 1), HexGrid.Step(building.Cell, 1), true) < 2 * d
            && dispatch.Reach(c, building, target) <= dispatch.OverlandReach(building, target)) return false;
        return true;
    }

    /// <inheritdoc/>
    public virtual bool DefendsBySea(in SeaLinkContext c, Building building, Building target) =>
        Below?.DefendsBySea(c, building, target) ?? false;

    /// <inheritdoc/>
    public virtual Ship? ShipFor(in SeaLinkContext c, SeaLinkPair link, int player)
    {
        if (Below is { } below) return below.ShipFor(c, link, player);
        if (c.Navy is not { } navy) return null;
        var route = link.Route;
        if (navy.HasPlayerShip(route, player))
        {
            // NavyShipRoute::GetPlayerEntryOrFirst S 005b6ca0
            var ship = navy.PlayerShipOn(route, player) ?? (route.Ships.Count > 0 ? navy.ShipById(route.Ships[0]) : null);
            return ship is { MilitaryActive: true } && c.Dispatching is { } fight && ship.MilitaryFight == fight.Id ? ship : null;
        }
        return navy.FindNearestIdleShipAtHarbourExit(player, link.Exit);
    }

    /// <inheritdoc/>
    public virtual Ship? PrepareShip(in SeaLinkContext c, Building building, Building target, SeaLinkPair? link)
    {
        if (Below is { } below) return below.PrepareShip(c, building, target, link);
        if (c.Navy is not { } navy || c.Dispatching is not { } fight) return null;
        // S 00575510 passes militaryActive = 1 to both harbour searches: H2 = FindOwnHarborConnectedToTargetHarbor S 005b65d0
        // (whose H1 search is the one below), then H1 = FindNearestWithPlayerShipRoute S 005b6090 with the same arguments
        var ready = c with { MissionShipsReady = true };
        var top = Top;
        // [deviation: crash] S 00575510: the original reads H1 unchecked
        if (top.NearestLanding(ready, target, building.Owner) is not { } landing) return null;
        if (navy.FindNearestConnectedTo(building.Cell, building.Owner, landing, NavySystem.ConnectedHarbourRange) is not { } home) return null;
        if (navy.FindExitConnectedTo(landing, home) is null) return null;
        if (HexGrid.Distance(landing.Cell, target.Cell) >= target.TerritoryRange + 1) return null;
        if (navy.FindExitConnectedTo(home, landing) is not { } exit || navy.RouteById(exit.Route) is not { } route) return null;
        // the connector's player, the attacker
        int attacker = fight.AttackerPlayer;
        bool onRoute = navy.HasPlayerShip(route, attacker);
        if (top.ShipFor(ready, new SeaLinkPair(home, landing, exit, route, HexGrid.Distance(building.Cell, home.Cell)), attacker) is not { } ship)
            return null;
        // an idle ship: NavyLink_LinkMilitaryRoute S 0053c0d0, then NavyLink_LinkMilitaryFight S 0053c130
        if (!onRoute) navy.StartMission(ship, route, fight);
        return ship;
    }

    /// <inheritdoc/>
    public virtual int SeaDistanceToEnemy(in SeaLinkContext c, MapPos cell, int player, bool useIgnoreFlags, int best)
    {
        if (Below is { } below) return below.SeaDistanceToEnemy(c, cell, player, useIgnoreFlags, best);
        // S 005337e0: a nearer own harbour with a route to an enemy's harbour replaces the overland distance (strictly nearer)
        if (c.Navy is not { } navy) return best;
        int harbour = navy.NearestHarbourWithEnemyRoute(cell, player, useIgnoreFlags);
        return harbour >= 0 && harbour < best ? harbour : best;
    }

    /// <summary>
    /// Whether the players are enemies (both player slots).
    /// </summary>
    protected static bool IsEnemy(in SeaLinkContext c, int a, int b)
    {
        if (!PlayerTable.IsSlot(a) || !PlayerTable.IsSlot(b)) return false;
        var players = c.Military.World.System<PlayerTable>();
        return players[a].IsEnemyOf(players[b]);
    }
}

using Core.Game;
using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Settlers;
using Sadk.Engine.Simulation;

namespace NavalCombatFix.Combat;

/// <summary>
/// <c>settlers.noHome</c> with the retreat pickup (<c>retreat.cpp</c>, sadk-resurrected docs/navy-and-military.md §7 "Retreat
/// pickup"): a soldier with no reachable home (across the water a home is reachable only over a sea street, which exists only
/// while both harbours of the route are the player's) would stray until it dies; instead a ship of its player picks it up, from
/// a harbour <see cref="Harbours"/> allows on its landmass. The ship gets a transport mission without a fight
/// (<see cref="NavalMission.Pickup"/>), sails there and waits; the soldier, linked to the ship, walks to it as a soldier coming
/// back from a fight does (state <c>0x21</c>); the ship lands it at its player's harbour, where it finds a home.
/// <para>
/// The original mod hooked <c>NMovie::MoveToHome::Start</c> S 007776f0 where the game's search fails; here the piece is asked
/// exactly then (core.game's <c>MoveToHome</c>, from <c>LeaveMap::Update</c> S 00776bd0 and <c>MoveToHome::Update</c>
/// S 007775f0). The layer below answers first; with <see cref="RetreatHarbours.Own"/> it is the only answer.
/// </para>
/// </summary>
[SlotImplementation(SettlerNames.NoHome)]
public sealed class RetreatByShip(IHomelessSettler below) : HomelessSettler(below)
{
    /// <summary><c>ValidRetreatHarbors</c>: the harbours a ship picks stranded soldiers up from; <see cref="RetreatHarbours.Own"/> is off.</summary>
    [MatchSetting(NavalSettings.ValidRetreatHarbors)] public RetreatHarbours Harbours { get; set; } = RetreatHarbours.Neutral;

    /// <summary>
    /// <c>retreat.cpp</c> <c>move_to_home</c>: a stranded soldier (going home, state 3; life points left; on no ship) gets a ship
    /// (<see cref="PickupShip"/>), is linked to it and walks to it (<see cref="NavySystem.BoardMission"/>,
    /// <c>NavyLink_LinkMilitarySoldier</c> S 0053c070 and state <c>0x21</c>); it leaves state 3, so its <c>LeaveMap</c> no longer
    /// runs. Without a ship, the soldier strays as in the game.
    /// </summary>
    public override bool OnNoHome(in NoHomeContext c)
    {
        if (base.OnNoHome(c)) return true;
        if (Harbours == RetreatHarbours.Own || c.Settler.State != SettlerStates.GoingHome || c.Soldier is not { HitPoints: > 0 } soldier
            || soldier.Ship.IsValid || !c.World.TryGetSystem<NavySystem>(out var navy)) return false;
        if (PickupShip(c, navy) is not { } ship) return false;
        navy.BoardMission(soldier, ship);
        return true;
    }

    /// <summary>
    /// The ship to pick the soldier up (<c>retreat.cpp</c> <c>pickup_ship</c>): at the nearest harbour of its landmass that
    /// <see cref="IsValidRetreatHarbour"/> allows and that has one (the navy's order on equal distances,
    /// <see cref="NoHomeContext.NearestHarbours"/>), the player's ship already waiting there (<see cref="WaitingShip"/>), else an
    /// idle one, sent there to wait (<see cref="IdleShipFor"/>, <see cref="SendToWait"/>).
    /// </summary>
    public Ship? PickupShip(in NoHomeContext c, NavySystem navy)
    {
        int player = c.Player;
        foreach (var landing in c.NearestHarbours())
        {
            if (!IsValidRetreatHarbour(c.World, landing, player)) continue;
            if (WaitingShip(navy, landing, player) is { } waiting) return waiting;
            if (IdleShipFor(navy, landing, player) is { } idle)
            {
                SendToWait(navy, idle.Ship, idle.Exit, landing);
                return idle.Ship;
            }
        }
        return null;
    }

    /// <summary>
    /// <c>ValidRetreatHarbors</c> (<c>retreat.cpp</c> <c>valid_retreat_harbor</c>): the harbour counts as the owner's of the land at
    /// its flag cell (its own owner when that land is nobody's; a harbour is nobody's both when its land became nobody's and when
    /// an enemy took it, only the territory tells them apart). Nobody's: from <see cref="RetreatHarbours.Neutral"/>; the player's
    /// own: never (its sea streets are the game's way home); a team mate's: from <see cref="RetreatHarbours.Friendly"/>; an
    /// enemy's (<c>Player::IsEnemyOf</c> S 005be280): <see cref="RetreatHarbours.All"/>.
    /// </summary>
    public bool IsValidRetreatHarbour(World world, Harbour harbour, int player)
    {
        var map = world.System<MapSystem>();
        int holder = map.InMap(harbour.Cell) ? map.TerritoryAt(harbour.Cell) : -1;
        if (holder == -1) holder = harbour.Owner;
        if (holder == -1) return Harbours >= RetreatHarbours.Neutral;
        if (holder == player) return false;
        return Harbours >= (NavalTerms.IsEnemy(world, player, holder) ? RetreatHarbours.All : RetreatHarbours.Friendly);
    }

    /// <summary>
    /// A ship of <paramref name="player"/> already waiting at the harbour for soldiers (<c>retreat.cpp</c> <c>waiting_ship</c>): its
    /// mission active without a fight, in <see cref="NavalMission.Pickup"/>, its target harbour this one. So a second stranded
    /// soldier joins the ship the first one called.
    /// </summary>
    public static Ship? WaitingShip(NavySystem navy, Harbour landing, int player)
    {
        foreach (var ship in navy.Ships)
            if (ship.Owner == player && ship.MilitaryActive && !ship.MilitaryFight.IsValid && ship.MilitaryState == NavalMission.Pickup
                && ship.Movement.TargetHarbour == landing.Id) return ship;
        return null;
    }

    /// <summary>
    /// An idle ship of <paramref name="player"/> for a route from one of the player's harbours to the landing, with that route's
    /// exit (<c>retreat.cpp</c> <c>idle_ship_for</c>): the player's harbours in the navy's order, the first whose exit to the landing
    /// (<c>Harbor::FindExitConnectedTo</c> S 005b4fe0) has an idle ship (<c>FindNearestIdleShipAtHarborExit</c> S 005b3450, which
    /// finds none on a route the player already serves).
    /// </summary>
    public static (Ship Ship, HarbourExit Exit)? IdleShipFor(NavySystem navy, Harbour landing, int player)
    {
        foreach (var home in navy.Harbours)
        {
            if (home.Owner != player || navy.FindExitConnectedTo(home, landing) is not { } exit) continue;
            if (navy.FindNearestIdleShipAtHarbourExit(player, exit) is { } ship) return (ship, exit);
        }
        return null;
    }

    /// <summary>
    /// Sends an idle ship to wait at the landing (<c>retreat.cpp</c> <c>send_to_wait</c>): on the exit's route with its mission
    /// active (<c>NavyLink_LinkMilitaryRoute</c> S 0053c0d0), to the landing (<c>Movement::MoveToHarbor</c> S 005b97f0), in
    /// <see cref="NavalMission.Pickup"/>.
    /// </summary>
    public static void SendToWait(NavySystem navy, Ship ship, HarbourExit exit, Harbour landing)
    {
        if (navy.RouteById(exit.Route) is not { } route) return;
        navy.LinkMilitaryRoute(route, ship);
        ship.SailTo(landing);
        new MissionContext(navy, ship).Enter(NavalMission.Pickup);
    }
}

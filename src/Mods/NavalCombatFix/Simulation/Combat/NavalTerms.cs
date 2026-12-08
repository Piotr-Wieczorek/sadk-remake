using Core.Game;
using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace NavalCombatFix.Combat;

/// <summary>
/// The terms the combat half's pieces share (the original mod's <c>navy.hpp</c> and the small helpers of <c>combat.cpp</c>):
/// landmasses, distances, the ship tests and the players' relations. Reads only.
/// </summary>
public static class NavalTerms
{
    /// <summary>
    /// The ground-attack range (<c>navy.hpp</c> <c>kAttackRange</c>): <c>Military_DistanceFalloff</c> S 00574fe0 reaches 0 at 24
    /// cells (<see cref="Core.Game.Military.AttackDispatch.FalloffEnd"/>); an own sea link's sum must stay below it.
    /// </summary>
    public const int AttackRange = Core.Game.Military.AttackDispatch.FalloffEnd;

    /// <summary>
    /// The game's "no enemy" distance (<c>proximity.cpp</c> <c>kFar</c>, <see cref="Core.Game.Military.EnemyDistances.NoEnemyDistance"/>).
    /// </summary>
    public const int Far = Core.Game.Military.EnemyDistances.NoEnemyDistance;

    /// <summary>
    /// The landmass (or water body) of a cell (<c>navy.hpp</c> <c>region</c>, <see cref="MapSystem.ContinentAt"/>); −1 off the map.
    /// </summary>
    public static int Region(MapSystem map, MapPos cell) => map.InMap(cell) ? map.ContinentAt(cell) : -1;

    /// <summary>
    /// The hex distance between two cells (<c>navy.hpp</c> <c>distance</c>, <c>HexDistance</c> S 00675040).
    /// </summary>
    public static int Distance(MapPos a, MapPos b) => HexGrid.Distance(a, b);

    /// <summary>
    /// Whether a ship serves its sea route (<c>combat.cpp</c> <c>serves_route</c>): ship states 0..3 (searching a route,
    /// waiting for passengers, loading, carrying), no mission, no expedition.
    /// </summary>
    public static bool ServesRoute(Ship ship) =>
        ship.State >= ShipStates.SearchShipRoute && ship.State <= ShipStates.Unloading && !ship.MilitaryActive && !ship.ExpeditionActive;

    /// <summary>
    /// The harbour a ship lies at or sails to is its player's (<c>navy.hpp</c> <c>at_own_harbor</c>): a lost attack from there is
    /// a coastal attack, the ship is safe.
    /// </summary>
    public static bool AtOwnHarbour(NavySystem navy, Ship ship) =>
        navy.HarbourById(ship.Movement.TargetHarbour) is { } h && h.Owner == ship.Owner;

    /// <summary>
    /// Whether two harbours are joined by a route (<c>proximity.cpp</c> <c>route_between</c>): two harbours, and an exit of the
    /// first connected to the second (<c>Harbor::FindExitConnectedTo</c> S 005b4fe0).
    /// </summary>
    public static bool RouteBetween(NavySystem navy, Harbour a, Harbour b) => a != b && navy.FindExitConnectedTo(a, b) is not null;

    /// <summary>
    /// <c>ai::player::Player::IsEnemyOf</c> S 005be280 for two player slots: a different index and a different team, or team −1.
    /// False when either is not a slot.
    /// </summary>
    public static bool IsEnemy(World world, int a, int b)
    {
        if (!PlayerTable.IsSlot(a) || !PlayerTable.IsSlot(b)) return false;
        var players = world.System<PlayerTable>();
        return players[a].IsEnemyOf(players[b]);
    }

    /// <summary>
    /// Room for <paramref name="player"/>'s colony at the harbour (<c>landing.cpp</c> <c>colony_fits</c>): the expedition's own
    /// search for its building (<c>NNavy::Expedition::FindBuildingPosition</c> S 005b7e50 without the ship,
    /// <see cref="Expeditions.FindBuildingPosition(Harbour, BuildingDef, int)"/>), with the tribe's expedition building
    /// (<c>ShipConfig::GetExpeditionBuilding</c> S 00555510). A tribe without an expedition building has no room anywhere (the
    /// original reads the entry unchecked).
    /// <para>
    /// The original mod reuses an answer within one tick (a ring of 64, for speed); the port asks the search each time, so an
    /// answer never outlives a change of the map within the tick, whatever asked first.
    /// </para>
    /// </summary>
    public static bool ColonyFits(NavySystem navy, Harbour harbour, int player) =>
        navy.Expeditions.ExpeditionBuilding(player)?.Definition is BuildingDef type
        && navy.Expeditions.FindBuildingPosition(harbour, type, player) != MapPos.None;

    /// <summary>
    /// The building's territory range (<c>NVillage::Military::GetTerritoryRange</c> S 0055fca0).
    /// </summary>
    public static int RangeOf(Building b) => b.TerritoryRange;
}

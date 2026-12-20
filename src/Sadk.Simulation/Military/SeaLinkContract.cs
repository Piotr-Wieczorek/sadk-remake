using Core.Game.Navy;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// The names of the military's named pieces.
/// </summary>
[ModApi]
public static class MilitaryNames
{
    /// <summary>
    /// The registry of the sea links (<see cref="ISeaLink"/>).
    /// </summary>
    public const string SeaLinkRegistry = "seaLink";

    /// <summary>
    /// How soldiers reach a target across the water (<see cref="Navy.SeaLink"/>, navy-and-military.md §5).
    /// </summary>
    public const string SeaLink = "military.seaLink";

    /// <summary>
    /// The registry of the fights' decisions (<see cref="IFightTactics"/>).
    /// </summary>
    public const string FightRegistry = "fight";

    /// <summary>
    /// The decisions of a fight once its soldiers are bound (<see cref="FightTactics"/>, military.md §3.6, §3.8).
    /// </summary>
    public const string Fight = "military.fight";

    /// <summary>
    /// The registry of the attacks' decisions (<see cref="IAttackPolicy"/>).
    /// </summary>
    public const string AttackRegistry = "attack";

    /// <summary>
    /// Who goes to an attack and whether one can start (<see cref="AttackPolicy"/>, military.md §3.3, §3.4).
    /// </summary>
    public const string Attack = "military.attack";

    /// <summary>
    /// The registry of the catapults' decisions (<see cref="ICatapultPolicy"/>).
    /// </summary>
    public const string CatapultRegistry = "catapult";

    /// <summary>
    /// What a catapult shoots at and what its stone does (<see cref="CatapultPolicy"/>, military.md §3.10).
    /// </summary>
    public const string Catapult = "military.catapult";

    /// <summary>
    /// The registry of the soldiers' state machines (<see cref="ISoldierStateMachine"/>).
    /// </summary>
    public const string SoldierJobsRegistry = "soldierJobs";

    /// <summary>
    /// What a soldier does each tick in its state, <c>NSettlers::Soldier::Update</c> S 006594a0 (<see cref="SoldierStateMachine"/>).
    /// </summary>
    public const string SoldierJobs = "military.soldierJobs";
}

/// <summary>
/// The military and the navy at one question about a sea link: the fight being dispatched, the path cache the question runs
/// with, and whether a ship on an active mission counts as ready.
/// </summary>
/// <param name="Military">The military system.</param>
/// <param name="Navy">The navy system; null in a match without a navy, where no sea link exists.</param>
/// <param name="Dispatching">The fight whose soldiers are being sent: the attack's while <see cref="AttackDispatch.StartAttack"/>
/// dispatches its attackers, the fight's while its defenders are dispatched (<see cref="AttackDispatch.DispatchDefenders(Fight, float)"/>);
/// null for every count outside a dispatch (the attack button and slider, the computer player's estimates).</param>
/// <param name="Persistent">The path cache of the count that asks (<c>GetAvailableAttackers(…, persistent)</c> S 00575dc0): the
/// persistent one (saved, in the checksum) for the dispatches and the computer player, the transient one for the menu.</param>
/// <param name="MissionShipsReady">The original's <c>g_bSeaAttackDispatch</c> S 0088a4cc: set only while
/// <see cref="AttackDispatch.StartAttack"/> dispatches the attackers (S 00576500), and passed as 1 by <c>SendSoldiersBySea</c>
/// S 00575510; a ship of the player on a route counts as ready when its mission is active, and while a fight is dispatched
/// only when it carries that fight (<see cref="ISeaLink.CountsAsReady"/>).
/// Off for the defenders' dispatch and every count outside a dispatch.</param>
[ModApi]
public readonly record struct SeaLinkContext(MilitarySystem Military, NavySystem? Navy, Fight? Dispatching, bool Persistent, bool MissionShipsReady);

/// <summary>
/// A way across the water for one building's soldiers: the own harbour they board at, the harbour at the target they land
/// at, the exit and route between them, and the distance the reach falls off over (<c>military.attackReach</c>,
/// <see cref="AttackReachQuery.Distance"/>). Not sealed: a mod's <see cref="ISeaLink.FindSeaLink"/> may return a pair of its own
/// type that carries what its <see cref="ISeaLink.PrepareShip"/> needs (a ship already chosen, how to take it).
/// </summary>
/// <param name="Home">The own harbour on the building's landmass (the original's H2).</param>
/// <param name="Landing">The harbour on the target's landmass (H1).</param>
/// <param name="Exit">The exit of <paramref name="Home"/> whose route leads to <paramref name="Landing"/>.</param>
/// <param name="Route">That exit's route.</param>
/// <param name="Distance">The distance the reach falls off over: the original's, from the building to <paramref name="Home"/>
/// (S 00575320).</param>
[ModApi]
public record SeaLinkPair(Harbour Home, Harbour Landing, HarbourExit Exit, ShipRoute Route, int Distance);

/// <summary>
/// How soldiers reach a target across the water (navy-and-military.md §3, §5): which harbour they land at, whether a building can
/// send soldiers to the target by sea and how many of them count, whether it sends them by sea, which ship carries them, and the
/// harbours' term of the distance to the enemy. The attack dispatch (<see cref="AttackDispatch"/>) and the enemy distances
/// (<see cref="EnemyDistances"/>) ask it; overland reach and paths stay theirs. Registered by name
/// (<see cref="SeaLinkAttribute"/>); extend it through <see cref="Navy.SeaLink"/>, the original's.
/// <para>
/// Every step is asked with a <see cref="SeaLinkContext"/>: whether a fight is being dispatched and which, and whether a ship on
/// an active mission counts as ready, so a step tells the attack button's count from the dispatch that sends the soldiers.
/// Asked outside a dispatch, a step must not change the world: the attack button and the computer player's estimates ask the same
/// steps as the dispatch. Only <see cref="PrepareShip"/> may take a ship.
/// </para>
/// </summary>
[ModApi]
[Slot(MilitaryNames.SeaLinkRegistry, Pieces = true)]
public interface ISeaLink
{
    /// <summary>
    /// Whether the player's ship on a route to the landing harbour counts as ready for the landing although it is not idle
    /// (<c>Harbor::EvaluateRouteToPlayer</c> S 005b48c0 with <c>militaryActive</c>, S 0088a4cc): core.game's counts a ship on an
    /// active mission, while a fight is dispatched only one that carries it.
    /// </summary>
    bool CountsAsReady(in SeaLinkContext c, Ship ship);

    /// <summary>
    /// The harbour of the target's owner on the target's landmass that the player can land at, the nearest to the target, without
    /// a range test (<c>HarborList::FindNearestWithPlayerShipRoute</c> S 005b6090): a route from it ends at a harbour of the player
    /// with a ship ready for it (<see cref="CountsAsReady"/>, or an idle ship at the exit).
    /// </summary>
    Harbour? NearestLanding(in SeaLinkContext c, Building target, int player);

    /// <summary>
    /// The landing harbour at the target within its reach (<c>Military_IsHarborWithinBuildingRange</c> S 00574f70): the
    /// <see cref="NearestLanding"/> closer to the target than its territory range + 1; null when there is none.
    /// </summary>
    Harbour? FindLanding(in SeaLinkContext c, Building target, int player);

    /// <summary>
    /// Why <see cref="FindLanding"/> found no landing, for the attack button's failure text: the original's reason codes, 1 (a
    /// route but no ship), 3 (the player's ship on the route is busy) or 4 (no harbour in reach), which the button turns into
    /// <c>!AttackFailure_NoShip</c>, <c>!AttackFailure_ShipOnRoute</c> and <c>!AttackFailure_OutOfRange</c>
    /// (<see cref="AttackDispatch.Availability(int, Building, bool)"/>). Never 0: the simulation reads only whether the
    /// availability is 0.
    /// </summary>
    int LandingFailure(in SeaLinkContext c, Building target, int player);

    /// <summary>
    /// Whether the player can attack the target at all (<c>Military_IsEnemyTerritoryInRange</c> S 00575850): the player's
    /// territory reaches the ring at the target's territory range + 1, or it has a landing within reach.
    /// </summary>
    bool IsInReach(in SeaLinkContext c, Building target, int player);

    /// <summary>
    /// The way across the water for the building's soldiers to the target (the sea branch of
    /// <c>Military_GetAttackReachFactor</c> S 00575320 with <c>FindOwnHarborConnectedToTargetHarbor</c> S 005b65d0): the target's
    /// owner is an enemy of the building's, the landing in reach (<see cref="FindLanding"/>) and the building owner's harbour
    /// connected to it, nearest to the building within 25 cells; core.game's keeps it only when a ship can carry the soldiers
    /// over it (<see cref="ShipFor"/>). Null when there is none.
    /// </summary>
    SeaLinkPair? FindSeaLink(in SeaLinkContext c, Building building, Building target);

    /// <summary>
    /// The building's reach to the target by sea, asked when the overland reach is 0 or the target lies on another landmass
    /// (S 00575320): <c>military.attackReach</c>'s answer for the sea link's distance (<see cref="FindSeaLink"/>), 0 without a
    /// link.
    /// </summary>
    float Reach(in SeaLinkContext c, Building building, Building target);

    /// <summary>
    /// Whether the building can send soldiers to the target by sea when no short walk leads there (the sea branch of
    /// <c>Military_IsTargetReachable</c> S 00575cb0): its sea link's own harbour lies closer than 24 cells to it.
    /// </summary>
    bool IsReachableBySea(in SeaLinkContext c, Building target, Building building);

    /// <summary>
    /// Whether the attackers of the building go by sea (<c>Military_ShouldAttackBySea</c> S 00576250): not when the cached walk
    /// between the cells in front of both is shorter than twice their distance and the reach is not above the overland one.
    /// </summary>
    bool GoesBySea(in SeaLinkContext c, Building building, Building target);

    /// <summary>
    /// Whether the defenders of the building go by sea (<see cref="AttackDispatch.DispatchDefenders(Building, float, Action{Building, int}, Action{Building, int})"/>):
    /// never in the original, whose <c>Attack::DispatchDefenders</c> S 00576400 sends every defender overland.
    /// </summary>
    bool DefendsBySea(in SeaLinkContext c, Building building, Building target);

    /// <summary>
    /// The ship of the player that carries soldiers over the link, without taking it (the choice of <c>SendSoldiersBySea</c>
    /// S 00575510): the player's ship on the route when its mission is active and carries the fight being dispatched, else
    /// (no ship of the player on the route) the nearest idle ship of the player at the link's exit; null when neither.
    /// </summary>
    Ship? ShipFor(in SeaLinkContext c, SeaLinkPair link, int player);

    /// <summary>
    /// The ship that carries the building's soldiers to the target for the fight being dispatched, linked to the route and the
    /// fight when it is taken up now (<c>AttackConnector::SendSoldiersBySea</c> S 00575510); null sends nobody.
    /// <paramref name="link"/> is what <see cref="FindSeaLink"/> found for the building (the original searches its own harbours
    /// again and does not use it).
    /// </summary>
    Ship? PrepareShip(in SeaLinkContext c, Building building, Building target, SeaLinkPair? link);

    /// <summary>
    /// The harbours' term of the distance from a cell to the enemy (<c>GameQueryHelper::MinDistanceToEnemyMilitaryBuilding</c>
    /// S 005337e0 with S 005b5e00): <paramref name="best"/>, the distance to the nearest enemy military building found overland,
    /// or a smaller distance over the water.
    /// </summary>
    int SeaDistanceToEnemy(in SeaLinkContext c, MapPos cell, int player, bool useIgnoreFlags, int best);
}

/// <summary>
/// Registers a sea link (<see cref="ISeaLink"/>) under its name; a later mod's class under the same name wraps the earlier one
/// when its constructor takes <see cref="ISeaLink"/> (<see cref="StackedPiece{TSelf, TContract}"/>).
/// </summary>
[ModApi]
[Obsolete(Sadk.Engine.Mods.DeprecatedNames.DerivedImplementation, DiagnosticId = Sadk.Engine.Mods.DeprecatedNames.DiagnosticId)]
public sealed class SeaLinkAttribute(string name) : NamedAttribute(name);

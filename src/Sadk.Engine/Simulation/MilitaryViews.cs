using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// What the presentation reads of a soldier (<c>NSettlers::Soldier</c>, military.md §2.6).
/// </summary>
public interface ISoldierView : IEntityView
{
    /// <summary>
    /// The kind: 0 sword, 1 bow.
    /// </summary>
    int SoldierKind { get; }

    /// <summary>
    /// The level 0..4 of the soldier good for its owner's tribe, −1 when the tribe has none.
    /// </summary>
    int Level { get; }

    /// <summary>
    /// The life points (<c>+0x1ec</c>).
    /// </summary>
    int LifePoints { get; }

    /// <summary>
    /// The life points over the good's <c>health</c>.
    /// </summary>
    float LifeRatio { get; }

    /// <summary>
    /// <c>SoldierFightState+0x101 inFight</c>.
    /// </summary>
    bool InFight { get; }

    /// <summary>
    /// The enemy soldier it fights, none when none.
    /// </summary>
    EntityId Opponent { get; }

    /// <summary>
    /// The military building it belongs to (<c>+0x1c0</c>), none when none.
    /// </summary>
    EntityId Home { get; }
}

/// <summary>
/// The phases of a fight (<c>Fight::GetPhase</c> S 005708a0).
/// </summary>
public enum FightPhase
{
    Fighting = 0,
    Gathering = 1,
    Ending = 2,
    TargetCaptured = 3,
    NoTarget = 4,
}

/// <summary>
/// What the presentation reads of a fight (<c>NMilitary::Fight</c>, military.md §2.7).
/// </summary>
public interface IFightView : IEntityView
{
    /// <summary>
    /// The phase.
    /// </summary>
    FightPhase Phase { get; }

    /// <summary>
    /// The attacking player.
    /// </summary>
    int AttackerPlayer { get; }

    /// <summary>
    /// The defending player, −1 until the target is bound.
    /// </summary>
    int DefenderPlayer { get; }

    /// <summary>
    /// The target building.
    /// </summary>
    EntityId Target { get; }

    /// <summary>
    /// The soldiers of a side (0 attackers, 1 defenders) in list order.
    /// </summary>
    IReadOnlyList<EntityId> SideSoldiers(int side);

    /// <summary>
    /// The gathering cells: 0 centre, 1 far, 2 near.
    /// </summary>
    MapPos GatheringCell(int slot);
}

/// <summary>
/// What the presentation reads of a building's military part (<c>NVillage::Military</c>, military.md §2.4) and its catapult.
/// </summary>
public interface IMilitaryBuildingView
{
    /// <summary>
    /// The zone of the enemy distance A (stripes): 0 far, 1 medium, 2 near; −1 when the building is not occupied.
    /// </summary>
    int Zone { get; }

    /// <summary>
    /// The flag's soldier count (S 0055fd40): the present soldiers, or the stocked soldiers of a headquarters; at most 10.
    /// </summary>
    int FlagSoldierCount { get; }

    /// <summary>
    /// The garrison in list order (soldiers on the way included).
    /// </summary>
    IReadOnlyList<EntityId> Garrison { get; }

    /// <summary>
    /// The wanted soldier kind (0 sword, 1 bow).
    /// </summary>
    int SoldierKind { get; }

    /// <summary>
    /// The fight this building is the target of; none when it is not under attack.
    /// </summary>
    EntityId UnderAttackBy { get; }

    /// <summary>
    /// The catapult's current direction 0..5.
    /// </summary>
    int CatapultDirection { get; }

    /// <summary>
    /// The catapult's aim cell, (−1, −1) for none.
    /// </summary>
    MapPos CatapultAim { get; }
}

/// <summary>
/// The attack queries of the menu and the computer player (<c>NMilitary::Attack</c>, navy-and-military.md §2, §3; military.md
/// §5 "Offers"). Pure: they change no simulation state (sim-boundary.md §6.1).
/// </summary>
public interface IAttackQueries
{
    /// <summary>
    /// <c>Attack::GetAttackAvailability</c> S 005759f0: 0 an attack is possible; otherwise the button code that says why not.
    /// </summary>
    int Availability(int player, EntityId target);

    /// <summary>
    /// <c>Military_GetMinAttackerFraction</c> S 00575f00: the lowest fraction the attack slider may send.
    /// </summary>
    float MinAttackerFraction(int player, EntityId target);

    /// <summary>
    /// <c>Military_CountAttackersByKind</c> S 00575fd0: the soldiers of a kind the player could send against the target.
    /// </summary>
    int CountAttackers(int player, EntityId target, int kind);
}

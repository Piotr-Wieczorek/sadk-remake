using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// What the presentation reads of a soldier (<c>NSettlers::Soldier</c>, military.md §2.6).
/// </summary>
[ModApi]
[ReadModel.Streamed(typeof(SettlerRenderInputsChanged), typeof(SoldierLifeChanged), typeof(SoldierFightLinkChanged))]
[ReadModel.Asked]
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
    /// The armour with its owner's sacrifice bonus (<c>Soldier::GetArmor</c> S 00658f00: the good's <c>armor</c> × the factor,
    /// + 0.5, truncated; what a hit is reduced by).
    /// </summary>
    int Armor { get; }

    /// <summary>
    /// The hit damage with its owner's sacrifice bonus (<c>Soldier::GetHitDamage</c> S 00658f20: the good's <c>hitDamage</c> × the
    /// factor, + 0.5, truncated).
    /// </summary>
    int HitDamage { get; }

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

    /// <summary>
    /// Bound to a fight (its fight reference <c>+0x2ec</c> is valid) or flagged in one (<c>+0x331</c>): the "fighting" mark of its
    /// good button (<c>GoodListEntry::InitFromSettler</c> S 0062fed0).
    /// </summary>
    bool Fighting { get; }

    /// <summary>
    /// The settler's "not arrived yet" test (vtable slot 9, S 00658830 for soldiers: state 0, 1, 3, 4, 0x11 or 0x26): the
    /// "moving" mark of its good button (S 0062fed0).
    /// </summary>
    bool NotArrived { get; }

    /// <summary>
    /// The soldier it is paired with for an exchange (<c>+0x338</c>, set when an order of an exchange slot is delivered), none
    /// when none: the "upgrading" mark of its good button (S 0062fed0).
    /// </summary>
    EntityId PairedSoldier { get; }

    /// <summary>
    /// <c>Soldier::IsPresentInBuilding(ignoreFight = true)</c> S 00658f90: a home, not moving, on the home's door cell
    /// (<c>+0xf8</c>): the inside flag its figure reads (<c>CharacterSoldier::UpdateAttachedItem</c> S 006c7b50).
    /// </summary>
    bool PresentInBuilding { get; }
}

/// <summary>
/// The phases of a fight (<c>Fight::GetPhase</c> S 005708a0).
/// </summary>
[ModApi]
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
[ModApi]
[ReadModel.Streamed(typeof(SoldierFightLinkChanged), typeof(FightEnded))]
[ReadModel.Asked]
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

    /// <summary>
    /// <c>+0xb4</c>: the end countdown in ticks, −1 idle (the fight overlay's clock, <c>OverlayFight::UpdateDisplay</c>
    /// S 0063e190).
    /// </summary>
    int EndCountdown { get; }

    /// <summary>
    /// <c>+0xb8</c>: the fight is ending (<c>Military_GetFlagB8</c> S 00570890).
    /// </summary>
    bool Ending { get; }

    /// <summary>
    /// <c>+0x24</c>: the ticks until the fight starts (<c>mi_setWaitForTacticTime</c>); 0 once the defenders were dispatched
    /// ([known] <c>Military_IsField24Zero</c> S 00570700: fight+0x24 == 0, which <c>InfoBoxFight::Update</c> S 006382e0 tests
    /// before it shows the defenders).
    /// </summary>
    int StartCountdown { get; }

    /// <summary>
    /// <c>Fight::IsActive</c> S 00571090 [known]: not (start countdown running and no target), and a side list or the ship list
    /// is not empty.
    /// </summary>
    bool Active { get; }

    /// <summary>
    /// <c>FightSoldierList+0x1c/+0x20</c> of a side (0 attackers, 1 defenders): its soldiers of a kind (0 sword, 1 bow), the
    /// counts the fight box shows ([known] <c>FightSoldierList::Add</c> S 00576710, <c>InfoBoxFight::Update</c> S 006382e0).
    /// </summary>
    int CountByKind(int side, int kind);
}

/// <summary>
/// What the presentation reads of the fight list as a whole (<c>ai::military::FightList</c>).
/// </summary>
[ModApi]
[ReadModel.Asked]
public interface IFightListView
{
    /// <summary>
    /// <c>FightList::IsPlayerInvolved</c> S 00573ad0: the player attacks in a fight, owns a fight's target building, or owns the
    /// first soldier of a fight's defending side (the battle music's condition, <c>GameMusicState::UpdateBattleMusic</c>
    /// S 0078c0e0).
    /// </summary>
    bool IsPlayerInvolved(int player);
}

/// <summary>
/// What the presentation reads of a building's military part (<c>NVillage::Military</c>, military.md §2.4) and its catapult.
/// </summary>
[ModApi]
[ReadModel.Streamed(typeof(BuildingRenderInputsChanged), typeof(GarrisonChanged), typeof(CatapultChanged))]
[ReadModel.Asked]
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
    /// <c>Military+0x90</c> <c>destroyCountdown</c> in ticks: −1 idle, counting down to the demolition (the fight overlay's clock
    /// for a defender, <c>OverlayFight::UpdateDisplay</c> S 0063e190).
    /// </summary>
    int DestroyCountdown { get; }

    /// <summary>
    /// The territory updater is active (<c>TerritoryUpdater+0x08</c>): set once the building is first occupied, never cleared
    /// but by an upgrade.
    /// </summary>
    bool TerritoryActive { get; }

    /// <summary>
    /// <c>Building::GetHpScaledSoldierCapacity</c> S 0055c1a0: <c>max(1, trunc(hitpointRatio × soldierLimit))</c>, the soldier
    /// slots the military box shows.
    /// </summary>
    int Capacity { get; }

    /// <summary>
    /// The goods of the open settler orders linked to the building (<c>Building+0xd0</c>), in linking order: the soldiers on
    /// their way that no settler serves yet.
    /// </summary>
    IReadOnlyList<RegistryEntry> OpenOrders { get; }

    /// <summary>
    /// The catapult's current direction 0..5.
    /// </summary>
    int CatapultDirection { get; }

    /// <summary>
    /// The catapult's aim cell, (−1, −1) for none.
    /// </summary>
    MapPos CatapultAim { get; }

    /// <summary>
    /// The catapult's fire stamp (<c>NVillage::Catapult +0x18</c>): the game time of its shot, written by <c>Catapult::Fire</c>
    /// S 005678b0 and set back to 0 when the shot's animation has run out (<c>NMovie::ShootCatapult::Update</c> S 0077eb00); above
    /// 0 while a shot runs, which <c>CatapultBuilding::Update</c> S 006d6000 reads for the throw and its sound.
    /// </summary>
    float CatapultFireStamp { get; }

    /// <summary>
    /// The cell a catapult aims its next stone at (its catapult state's target); <see cref="MapPos.None"/> for none and for
    /// another building.
    /// </summary>
    MapPos CatapultTarget => MapPos.None;

    /// <summary>
    /// The building standing on <see cref="CatapultTarget"/>; none without one.
    /// </summary>
    EntityId CatapultTargetBuilding => EntityId.None;
}

/// <summary>
/// The attack queries of the menu and the computer player (<c>NMilitary::Attack</c>, navy-and-military.md §2, §3; military.md
/// §5 "Offers"). Pure: they change no simulation state (sim-boundary.md §6.1).
/// </summary>
[ModApi]
[ReadModel.Asked]
public interface IAttackQueries
{
    /// <summary>
    /// <c>Attack::GetAttackAvailability</c> S 005759f0: 0 an attack is possible; otherwise the button code that says why not.
    /// </summary>
    int Availability(int player, EntityId target);

    /// <summary>
    /// <c>NMilitary::Attack::GetAvailableAttackers(target, building, persistent = false)</c> S 00575dc0: the soldiers one territory
    /// building could send against the target at the full fraction (its available soldiers times the reach, truncated; 0 when
    /// it cannot provide attackers, is bound to another fight or cannot reach the target; [known] S 00575dc0).
    /// </summary>
    int AvailableAttackers(EntityId target, EntityId building);

    /// <summary>
    /// <c>Military_GetMinAttackerFraction</c> S 00575f00: the lowest fraction the attack slider may send.
    /// </summary>
    float MinAttackerFraction(int player, EntityId target);

    /// <summary>
    /// <c>Military_CountAttackersByKind(target, player, persistent = false, scale, out counts, checkAvailability)</c> S 00575fd0:
    /// with <paramref name="checkAvailability"/> nothing unless <see cref="Availability"/> is 0; else, over the player's territory
    /// buildings in the village's list order, each building's available attackers scaled by <paramref name="scale"/> added to
    /// the count of the building's soldier kind (sword, bow).
    /// </summary>
    (int Sword, int Bow) CountAttackersByKind(int player, EntityId target, float scale, bool checkAvailability);
}

/// <summary>
/// The military's queries of one building that the menu asks (military.md §3.3; game-commands.md §5.1). Pure: they change no
/// simulation state (sim-boundary.md §6.1).
/// </summary>
[ModApi]
[ReadModel.Streamed(typeof(BuildingRenderInputsChanged))]
[ReadModel.Asked]
public interface IMilitaryQueries
{
    /// <summary>
    /// <c>NVillage::Military::GetToggleSoldierKindBlockReason</c> S 0055fe50: 0 the kind can be switched (actions 13 / 14,
    /// command 0x20012); 2 the building is under attack, 1 a soldier of the other kind is still in the garrison, 3 a soldier is
    /// in a fight; −1 for no such building.
    /// </summary>
    int ToggleSoldierKindBlockReason(EntityId building);

    /// <summary>
    /// <c>NVillage::Building::IsOccupied</c> S 0055c400: a type with a soldier limit has a present soldier or an active territory
    /// updater, and a type with workers has an arrived worker; false for no such building.
    /// </summary>
    bool IsOccupied(EntityId building);
}

/// <summary>
/// What the barracks box reads of a building's soldier training (<c>ai::village::SoldierTraining</c>, <c>Building+0x124</c>,
/// military.md §2.5); every building has one, only barracks use it.
/// </summary>
[ModApi]
[ReadModel.Asked]
public interface ISoldierTrainingView
{
    /// <summary>
    /// A training slot (0 sword, 1 bow) is switched on (<c>SoldierTrainingSlot+4</c>).
    /// </summary>
    bool TrainingEnabled(int slot);

    /// <summary>
    /// The soldier good a training slot makes (<c>SoldierTrainingSlot+8</c>: the level-0 soldier of the kind of the owner's
    /// tribe), null when none.
    /// </summary>
    RegistryEntry? TrainingGood(int slot);

    /// <summary>
    /// The promotion is switched on (<c>SoldierUpgrade+4</c>).
    /// </summary>
    bool UpgradeEnabled { get; }

    /// <summary>
    /// The promotion's cost list (<c>SoldierUpgrade+0x10</c>: the tribe's upgrade good, 1).
    /// </summary>
    IReadOnlyList<(RegistryEntry Good, int Amount)> UpgradeCost { get; }
}

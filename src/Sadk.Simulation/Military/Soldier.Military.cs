using Core.Game.Military;
using Core.Game.Settlers.Kernels;
using Core.Game.Village.Orders;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// The military part of <c>NSettlers::Soldier</c> (0x398, ctor S 00658420; military.md §2.6): life points with the
/// regeneration counter, the exchange links (paired soldier, order building, order), the bow, the projectiles flying at it,
/// the fight state and the movies of the military states.
/// </summary>
public sealed partial class Soldier : ISoldierView
{
    GoToWorkingPlace? goToWorkingPlace;
    MoveToAttackBuilding? moveToAttackBuilding;
    StrikeMovie? strikeMovie;
    ReturnToMilitaryBuilding? returnToMilitaryBuilding;
    MoveToPosition? moveToPosition;
    MoveToFinePosition? moveToFinePosition;
    ReturnToLogicGrid? returnToLogicGrid;
    MapPos lastCell = MapPos.None;

    /// <summary>
    /// The military that runs the soldier's states (<see cref="ISoldierJobs"/>), null without one.
    /// </summary>
    internal MilitarySystem? Military => System.SoldierJobs as MilitarySystem;

    /// <summary>
    /// <c>Soldier+0x58</c>'s soldier fields (<c>GoodProperty+0x80..+0xb8</c>).
    /// </summary>
    public SoldierSection? SoldierGood => (Profession.Definition as GoodDef)?.Soldier;

    /// <summary>
    /// <c>GoodProperty+0x80</c>: 0 sword, 1 bow.
    /// </summary>
    public int SoldierKind => (int)(SoldierGood?.SoldierType ?? SoldierType.Sword);

    /// <summary>
    /// <c>GoodProperty+0x88</c> <c>health</c>: the maximum life points.
    /// </summary>
    public int MaxHealth => SoldierGood?.Health ?? 0;

    /// <summary>
    /// <c>Livepoints+0x10</c>: the regeneration tick counter, 0..101.
    /// </summary>
    public int RegenCounter { get; set; }

    /// <summary>
    /// <c>+0x338</c>: the soldier this one replaces, or its replacement.
    /// </summary>
    public EntityId PairedSoldier { get; set; } = EntityId.None;

    /// <summary>
    /// <c>+0x358</c>: the building whose exchange slot this soldier serves.
    /// </summary>
    public EntityId OrderBuilding { get; set; } = EntityId.None;

    /// <summary>
    /// <c>+0x378</c>: the village order this soldier waits on (as the old soldier of an exchange).
    /// </summary>
    public SettlerOrder? Order { get; set; }

    /// <summary>
    /// <c>+0x1f4</c>: the projectiles flying at this soldier.
    /// </summary>
    public List<Projectile> IncomingProjectiles { get; } = new();

    /// <summary>
    /// <c>+0x208</c> <c>ai::settlers::Bow</c>: the last projectile shot.
    /// </summary>
    public Projectile? LastProjectile { get; set; }

    /// <summary>
    /// <c>+0x230</c>: the fight state.
    /// </summary>
    public SoldierFightState FightState { get; } = new();

    /// <summary>
    /// <c>+0x11c</c>: <c>GoToWorkingPlace</c> (state 4).
    /// </summary>
    public GoToWorkingPlace GoToWorkingPlaceMovie =>
        goToWorkingPlace ??= new GoToWorkingPlace(this, new MoveToStreetPosition(this, WorkingPlaceGridCell), new EnterBuilding(this, System.Buildings));

    /// <summary>
    /// <c>+0x164</c>: <c>MoveToAttackBuilding</c> (state 0xd).
    /// </summary>
    public MoveToAttackBuilding MoveToAttackBuildingMovie => moveToAttackBuilding ??= new MoveToAttackBuilding(this);

    /// <summary>
    /// <c>+0x180</c>: the strike (<c>NMovie::Fight</c>, state 0x30).
    /// </summary>
    public StrikeMovie StrikeMovie => strikeMovie ??= new StrikeMovie(this);

    /// <summary>
    /// <c>+0x188</c>: <c>ReturnToMilitaryBuilding</c> (state 0xe).
    /// </summary>
    public ReturnToMilitaryBuilding ReturnToMilitaryBuildingMovie => returnToMilitaryBuilding ??= new ReturnToMilitaryBuilding(this);

    /// <summary>
    /// <c>+0x1a8</c>: <c>MoveToPosition</c> (states 0x2a, 0x31, 0x34).
    /// </summary>
    public MoveToPosition MoveToPositionMovie => moveToPosition ??= new MoveToPosition(this);

    /// <summary>
    /// <c>+0x1b0</c>: <c>MoveToFinePosition</c> (state 0x2c).
    /// </summary>
    public MoveToFinePosition MoveToFinePositionMovie => moveToFinePosition ??= new MoveToFinePosition(this);

    /// <summary>
    /// <c>+0x1b8</c>: <c>ReturnToLogicGrid</c> (state 0x2f).
    /// </summary>
    public ReturnToLogicGrid ReturnToLogicGridMovie => returnToLogicGrid ??= new ReturnToLogicGrid(this);

    /// <summary>
    /// Slot 11, <c>Soldier::GetWorkBuildingFlagPos</c> S 00658e50: the cell of the home building's entrance flag, else of the
    /// order building's.
    /// </summary>
    public override MapPos WorkingPlaceCell =>
        Military?.EntranceFlagCell(Building.IsValid ? Building : OrderBuilding) ?? MapPos.None;

    /// <summary>
    /// Slot 10, <c>Soldier::IsInWorkCycle</c> S 00658860: states 7, 0xd, 0xe, 0xf, 0x21 and 0x28..0x34.
    /// </summary>
    public override bool IsInWorkCycle => State is 7 or 0xd or 0xe or 0xf or 0x21 or (>= 0x28 and <= 0x34);

    /// <summary>
    /// Slot 8, <c>Soldier::OnEnterBuilding</c> S 00659300.
    /// </summary>
    public override void OnEnteredBuilding(EntityId building) => Military?.OnSoldierEnteredBuilding(this, building);

    /// <summary>
    /// The cell before this tick's movement (the original reads it before <c>Settler::Update</c>), for the exploration.
    /// </summary>
    internal MapPos TakePreviousCell()
    {
        var previous = lastCell.X == -1 ? Cell : lastCell;
        lastCell = Cell;
        return previous;
    }

    int ISoldierView.Level => Military?.LevelOf(this) ?? -1;
    int ISoldierView.LifePoints => HitPoints;
    float ISoldierView.LifeRatio => MaxHealth <= 0 ? 1f : (float)HitPoints / MaxHealth;
    int ISoldierView.Armor => Military?.ArmorOf(this) ?? SoldierGood?.Armor ?? 0;
    int ISoldierView.HitDamage => Military?.HitDamageOf(this) ?? SoldierGood?.HitDamage ?? 0;
    bool ISoldierView.InFight => FightState.InFight;
    EntityId ISoldierView.Opponent => FightState.Opponent;
    EntityId ISoldierView.Home => Building;
    bool ISoldierView.Fighting => FightState.IsInFight;
    bool ISoldierView.NotArrived => HasNotArrived;
    EntityId ISoldierView.PairedSoldier => PairedSoldier;
    bool ISoldierView.PresentInBuilding => Military?.IsPresentInBuilding(this, true) ?? false;
}

public sealed partial class Soldier
{
    // Soldier::StoreUntagged S 00658c30 up to the base: the packages' steps, the home, the life points, the bow, the projectiles,
    // the fight state, the exchange links
    void WriteMilitaryUntagged(ChecksumWriter w)
    {
        w.Int32(goToWorkingPlace?.CurrentStep ?? 0);
        w.Int64(Building.Value);
        w.Int32(OwnLeaveBuilding.CurrentStep);
        w.Int32(moveToAttackBuilding?.CurrentStep ?? 0);
        w.Int32(returnToMilitaryBuilding?.CurrentStep ?? 0);
        w.Int32(HitPoints);
        w.Int64(LastProjectile?.Id.Value ?? -1);
        w.Int32(IncomingProjectiles.Count);
        foreach (var p in IncomingProjectiles) w.Int64(p.Id.Value);
        FightState.WriteChecksum(w);
        w.Int64(OrderBuilding.Value);
        w.Int64(PairedSoldier.Value);
        w.Int64(Order?.Id.Value ?? -1);
    }
}

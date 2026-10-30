using Sadk.Engine;
namespace Core.Game.Settlers;

/// <summary>
/// The state numbers of <c>Settler +0x54</c> (settlers-jobs.md §2.4): one numbering for all classes, kept as the original's
/// numbers because saves store them and the checksum compares them. A number can mean different things in different
/// classes; the names say which.
/// </summary>
[ModApi]
public static class SettlerStates
{
    /// <summary>
    /// Leaving the building it was created in (<c>LeaveBuilding</c> runs); set by the constructor.
    /// </summary>
    public const int LeavingBuilding = 0;

    /// <summary>
    /// Ready, nothing started yet: the class update starts its first movie.
    /// </summary>
    public const int Ready = 1;

    /// <summary>
    /// Entered a building: the system removes it this tick and returns its value to the building.
    /// </summary>
    public const int Entered = 2;

    /// <summary>
    /// No job: going home (<c>LeaveMap</c>).
    /// </summary>
    public const int GoingHome = 3;

    /// <summary>
    /// Worker, Constructor, Soldier: <c>GoToWorkingPlace</c> / <c>GoToConstructionPlace</c>.
    /// </summary>
    public const int GoToWorkingPlace = 4;

    /// <summary>
    /// Dying (the death animation).
    /// </summary>
    public const int Dying = 5;

    /// <summary>
    /// Dead: the system removes it this tick.
    /// </summary>
    public const int Dead = 6;

    /// <summary>
    /// Soldier: leave the building to fight.
    /// </summary>
    public const int SoldierLeaveToFight = 7;

    /// <summary>
    /// Specialist: walking to its target flag.
    /// </summary>
    public const int SpecialistToFlag = 8;

    /// <summary>
    /// Specialist: <c>GoDigging</c>.
    /// </summary>
    public const int SpecialistDigging = 10;

    /// <summary>
    /// Specialist: <c>ReturnToWorkingPosition</c>.
    /// </summary>
    public const int SpecialistReturn = 11;

    /// <summary>
    /// Worker: <c>IdleOutside</c>; Soldier: idle in the building.
    /// </summary>
    public const int IdleOutside = 0x0c;

    /// <summary>
    /// Carrier, Soldier: <c>LeaveBuilding</c>.
    /// </summary>
    public const int CarrierLeaveBuilding = 0x11;

    /// <summary>
    /// Carrier: <c>GoToPackageTarget</c>; NPC: walking to a cell (<c>MoveToPosition</c>).
    /// </summary>
    public const int ToPackageTargetOrNpcWalk = 0x12;

    /// <summary>
    /// Carrier: <c>EnterBuilding</c> with the package; Worker: <c>ReturnFromIdle</c>.
    /// </summary>
    public const int CarrierEnterOrReturnFromIdle = 0x13;

    /// <summary>
    /// Carrier: inside the destination building, deliver.
    /// </summary>
    public const int CarrierDeliver = 0x14;

    /// <summary>
    /// Carrier: <c>LeaveBuilding</c> after the delivery.
    /// </summary>
    public const int CarrierLeaveAfterDelivery = 0x15;

    /// <summary>
    /// Carrier: <c>WaitForPackage</c>.
    /// </summary>
    public const int CarrierWaitForPackage = 0x16;

    /// <summary>
    /// Carrier: <c>MoveToStreetPosition</c> to the flag holding the chosen package.
    /// </summary>
    public const int CarrierToPackageFlag = 0x17;

    /// <summary>
    /// Carrier: <c>Pickup</c>.
    /// </summary>
    public const int CarrierPickup = 0x18;

    /// <summary>
    /// Carrier: <c>PutDownPackage</c> (street carrier) or <c>Drop</c> (unassigned carrier).
    /// </summary>
    public const int CarrierPutDown = 0x19;

    /// <summary>
    /// Carrier: stepping one cell back onto the street; NPC: a fine walk (<c>MoveToFinePosition</c>).
    /// </summary>
    public const int CarrierStepBackOrNpcFineWalk = 0x1a;

    /// <summary>
    /// Constructor: <c>ConstructBuilding</c>.
    /// </summary>
    public const int ConstructBuilding = 0x1b;

    /// <summary>
    /// Constructor: <c>ConstructShip</c>.
    /// </summary>
    public const int ConstructShip = 0x1c;

    /// <summary>
    /// Worker: the work movie of the workplace's working mode.
    /// </summary>
    public const int Work = 0x1d;

    /// <summary>
    /// Worker: the second work movie (mode 2 planting; mode 5 the rest after a catapult shot).
    /// </summary>
    public const int SecondWork = 0x1e;

    /// <summary>
    /// Worker: <c>BringGoodHome</c>.
    /// </summary>
    public const int BringGoodHome = 0x20;

    /// <summary>
    /// Worker: <c>ReturnHome</c> (empty-handed).
    /// </summary>
    public const int ReturnHome = 0x21;

    /// <summary>
    /// Worker: <c>Rest</c>.
    /// </summary>
    public const int Rest = 0x23;

    /// <summary>
    /// Worker: production finished, waiting to release the produced settler or animal.
    /// </summary>
    public const int ReleaseProduct = 0x24;

    /// <summary>
    /// NPC: idle.
    /// </summary>
    public const int NpcIdle = 0x29;

    /// <summary>
    /// NPC: returning to the logic grid.
    /// </summary>
    public const int NpcReturnToGrid = 0x2f;

    /// <summary>
    /// Worker: <c>BringGoodOut</c>.
    /// </summary>
    public const int BringGoodOut = 0x35;

    /// <summary>
    /// "Active" (<c>Settler::IsStateNotIdleLike</c> S 006567f0): the state is not 0, 2, 3, 5 or 6. A class update does
    /// nothing after the base update when the settler is not active.
    /// </summary>
    public static bool IsActive(int state) => state is not (LeavingBuilding or Entered or GoingHome or Dying or Dead);
}

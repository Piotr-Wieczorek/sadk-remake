using Core.Game.Map.Kernels;
using Sadk.Engine.Content;

namespace Core.Game.Settlers.Kernels;

/// <summary>
/// The owner's flags (<c>NNet::System::FindFlagAt(owner player, cell)</c>).
/// </summary>
/// <remarks>
/// <para>
/// The village, street-net and transport sides of the job movies, implemented by the integration. Each method is the
/// original's function named in its comment; the movies call them at the original's points and in its order, and the methods
/// with side effects (the flag test, package creation) must have exactly the original's effects. Ids are unique ids; a
/// negative id is "none".
/// </para>
/// </remarks>
public interface IFlagWorld
{
    /// <summary>
    /// The flag of the settler's owner on the cell, or −1.
    /// </summary>
    long OwnFlagAt(SettlerCore settler, GridCell cell);
}

/// <summary>
/// Carrying packages (<c>NTransport</c>; settlers-jobs.md §3.6.2, §3.7).
/// </summary>
public interface ICarryWorld : IFlagWorld
{
    /// <summary>
    /// The settler's package reference (<c>Settler +0x30</c>) is valid.
    /// </summary>
    bool HoldsPackage(SettlerCore settler);

    /// <summary>
    /// <c>NTransport::System::CreateCarriedPackage</c> S 0064cce0: a new package of the good in the settler's hands.
    /// </summary>
    void CreateCarriedPackage(SettlerCore settler, int good);

    /// <summary>
    /// <c>Transport_PickupPackageFromFlag</c> S 0064cd10: take the linked package from the flag on the settler's cell.
    /// </summary>
    void PickupPackageFromFlag(SettlerCore settler);

    /// <summary>
    /// <c>NTransport::System::CarrierBeginDropAtFlag</c> S 0064d410, called by <c>Drop::Start</c>.
    /// </summary>
    void BeginDropAtFlag(SettlerCore settler);

    /// <summary>
    /// <c>NTransport::System::PutDownCarriedPackage</c> S 0064d590: the package goes onto the flag.
    /// </summary>
    void PutDownCarriedPackage(SettlerCore settler);

    /// <summary>
    /// <c>Transport_CarrierTryPlacePackageOnFlag(settler, flag)</c> S 0064dae0: "can the flag take my package", with its
    /// side effects (exchange reservations, the waiting score and attempt counter, the <c>!flag blocked</c> message;
    /// settlers-jobs.md §3.6.2).
    /// </summary>
    bool TryPlacePackageOnFlag(SettlerCore settler, long flag);

    /// <summary>
    /// The end of <c>PutDownPackage</c>'s step 0x13 (S 0077a8e0), after its <c>Drop</c> finished: for a Worker holding
    /// nothing whose working mode is 1, 2, 3 or 7, the extra harvest goods (the workplace's goods entry 0 with the
    /// corn-doubling sacrifice, statistics, <c>count − 1</c> more packages put down or discarded). Nothing for others.
    /// </summary>
    void OnPutDownFinished(SettlerCore settler);
}

/// <summary>
/// Buildings at cells (<c>NVillage::System</c>).
/// </summary>
public interface IBuildingWorld
{
    /// <summary>
    /// <c>NVillage::System::FindBuildingAtOrNearest(cell, 0)</c>: the building on the cell, or −1.
    /// </summary>
    long BuildingAt(GridCell cell);

    /// <summary>
    /// The building's door offset direction (<c>BuildingProperty::GetEntranceDirection</c> for its tribe), −1 when its type
    /// has none.
    /// </summary>
    int EntranceDirection(long building);

    /// <summary>
    /// The settler's virtual slot 8, called with the building when <c>EnterBuilding</c> completes (a no-op except for
    /// soldiers).
    /// </summary>
    void OnEnteredBuilding(SettlerCore settler, long building);
}

/// <summary>
/// A worker's workplace (<c>Worker +0x120</c>) and its production (settlers-jobs.md §3.5).
/// </summary>
public interface IWorkplaceWorld
{
    /// <summary>
    /// <c>NVillage::Depot::HasAnyWare</c> on the workplace's depot.
    /// </summary>
    bool DepotHasAnyWare(SettlerCore worker);

    /// <summary>
    /// The good <c>PickupProduct::Start</c> S 00777f80 picks: one ware taken from the depot if it has any
    /// (<c>Depot::TakeOneWare</c>); else entry 0 of the building's goods list, and for working mode 7 with a valid animal
    /// reference a good popped from the animal's stack (the animal goes to state 8 when the stack is then exhausted).
    /// </summary>
    int ChooseProductGood(SettlerCore worker);

    /// <summary>
    /// The workplace's flag (<c>building +0xa0</c>), or −1.
    /// </summary>
    long WorkplaceFlag(SettlerCore worker);

    /// <summary>
    /// <c>NVillage::Production::StartProductionCycle</c>.
    /// </summary>
    void StartProductionCycle(SettlerCore worker);

    /// <summary>
    /// <c>NVillage::Production::GetProductionDuration</c> S 00565ed0: <c>productionTime</c>, times <c>effective[4]</c> for
    /// working modes 6 and 10 (float32, not truncated).
    /// </summary>
    float ProductionDuration(SettlerCore worker);

    /// <summary>
    /// <c>NVillage::Production::OnProductionFinished</c>.
    /// </summary>
    void OnProductionFinished(SettlerCore worker);

    /// <summary>
    /// <c>Rest::Start</c> S 0077b6d0: <c>trunc(restTime · effective[13])</c> of the workplace (float32 product, truncated).
    /// </summary>
    int RestTicks(SettlerCore worker);
}

/// <summary>
/// The two handling times of <c>GameConfig</c> (settlers-jobs.md §3.7): <c>+0x0c</c> <c>cfg_setPickupTime</c> and
/// <c>+0x10</c> <c>cfg_setDropTime</c>, both 3.3 in the shipped data (4 ticks per phase). Both pick-up and put-down use the
/// drop time for their first phase and the pick-up time for their second. Taken from the registry
/// (<c>GameConfigDef.PickupTime</c>, <c>DropTime</c>).
/// </summary>
public readonly record struct HandlingTimes(float PickupTime, float DropTime)
{
    /// <summary>
    /// The times of the loaded game configuration.
    /// </summary>
    public static HandlingTimes From(GameConfigDef config) => new(config.PickupTime, config.DropTime);
}

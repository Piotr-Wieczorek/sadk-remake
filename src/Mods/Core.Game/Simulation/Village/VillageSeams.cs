using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

// What the village asks of the systems that are built beside it (village-buildings.md §5.3). Each side is an interface; the
// village uses the first system in tick order that implements it (as the world finds its INewPlayerHandlers). Without one
// the village behaves as the original does in a world without that subsystem: no package is made (every flag counts as
// full), every sacrifice factor is neutral. The settlers, the street net and the resources are core.game's own systems,
// called directly (VillageSystem.Settlers.cs, VillageSystem.StreetNet.cs, VillageSystem.Resources.cs).

/// <summary>
/// The transport's side of the village (streets-transport.md §3.11; village-buildings.md §3.5, §3.19): packages on a flag and
/// the needs behind a building's ware requests.
/// </summary>
public interface IVillageTransport
{
    /// <summary>
    /// <c>FlagPackageStacks::IsFullForGood</c> S 0066b6f0.
    /// </summary>
    bool IsFlagFullForGood(Flag flag, RegistryEntry good);

    /// <summary>
    /// One unit as a new package on the flag (<c>CreatePackageAt</c> S 0064cd90 for a paused site; the create, attach, route
    /// and free-package steps of <c>SpillGoodsOntoFlag</c> S 0064d9d0 for a removal).
    /// </summary>
    void PutPackageOnFlag(Flag flag, RegistryEntry good);

    /// <summary>
    /// A ware request was filed (<c>NeedGoods::AddRequest</c> S 0064eb80 → <c>NeedSystem::CreateNeed</c> S 00652420): the
    /// transport makes its need.
    /// </summary>
    void RequestAdded(Building building, WareRequest request);

    /// <summary>
    /// A ware request went (cancelled, cleared, served): the transport removes its need and, for a request with a package on
    /// its way, releases the package to the free packages (<c>NeedGoods::CancelRequest</c> S 0064e3a0).
    /// </summary>
    void RequestRemoved(Building building, WareRequest request);
}

/// <summary>
/// The sacrifices' side of the village (properties-data.md §3.9; village-buildings.md §3.7, §3.8, §3.14): the owner's
/// sacrifice modifiers (<c>SacrificeModifiers</c> S 006634f0).
/// </summary>
public interface IVillageSacrifices
{
    /// <summary>
    /// <c>effective[4]</c> (<c>Effect_ProductionSpeed</c>, S 00663390): the factor of a production cycle of modes 6 and 10;
    /// 1.0 by default.
    /// </summary>
    float ProductionSpeedFactor(int player);

    /// <summary>
    /// <c>effective[13]</c> (<c>Effect_WorkerPause</c>, S 00663410): the factor of a worker's rest; 1.0 by default.
    /// </summary>
    float WorkerPauseFactor(int player);

    /// <summary>
    /// <c>flags[12]</c> (<c>Effect_CornDoubleProduction</c>, S 00663450): 0 by default.
    /// </summary>
    int CornDoublingFlag(int player);

    /// <summary>
    /// <c>flags[7]</c> (<c>Effect_MinerNeedNoFood</c>, S 00663430): 0 by default.
    /// </summary>
    int MinerNeedNoFoodFlag(int player);

    /// <summary>
    /// <c>flags[14]</c> (<c>Effect_ExpandTerritory</c>, S 006634d0): added to a territory range; 0 by default.
    /// </summary>
    int TerritoryBonus(int player);
}

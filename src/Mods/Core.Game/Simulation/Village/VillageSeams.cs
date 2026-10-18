using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

// What the village asks of the systems that are built beside it (village-buildings.md §5.3). Each side is an interface; the
// village uses the first system in tick order that implements it (as the world finds its INewPlayerHandlers). Without one
// the village behaves as the original does in a world without that subsystem: every sacrifice factor is neutral. The
// settlers, the street net, the resources and the transport are core.game's own systems, called directly
// (VillageSystem.Settlers.cs, VillageSystem.StreetNet.cs, VillageSystem.Resources.cs, VillageSystem.Transport.cs).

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
    /// Whether a product slot of the player's buildings holding the good yields twice its amount
    /// (<c>GetEntryWithModifiers</c> S 00661c50 → <c>ApplyAmountDoubling</c> S 00663450; <see cref="SacrificeModifiers.DoublesProduct"/>):
    /// flag 12 above 0 and the good one the running effect doubles. False by default.
    /// </summary>
    bool DoublesProduct(int player, RegistryEntry good);

    /// <summary>
    /// <c>flags[7]</c> (<c>Effect_MinerNeedNoFood</c>, S 00663430): 0 by default.
    /// </summary>
    int MinerNeedNoFoodFlag(int player);

    /// <summary>
    /// <c>flags[14]</c> (<c>Effect_ExpandTerritory</c>, S 006634d0): added to a territory range; 0 by default.
    /// </summary>
    int TerritoryBonus(int player);

    /// <summary>
    /// <c>VillageSacrifice::Update</c> S 00561940 for a finished building of working mode 9, after its stock keeping and before
    /// its hit points (<c>Building::Update</c> S 0055e2f0).
    /// </summary>
    void UpdateBuilding(Building b);

    /// <summary>
    /// The sacrifice part of <c>Building::dtor</c> S 0055ce70: the research reference unlinked and the component's destructor
    /// (<c>VillageSacrifice::dtor</c> S 00560cf0, a running sacrifice removed).
    /// </summary>
    void OnBuildingDestroyed(Building b);

    /// <summary>
    /// <c>GameSystem+0xec</c>: a cinematic runs (set by <c>BeginCinematic</c> S 00782b60, cleared by <c>EndCinematic</c>
    /// S 00782bb0); the buildings' hit points do not regenerate meanwhile (<c>Hitpoints::Update</c> S 0055b910).
    /// </summary>
    bool CinematicActive { get; }
}

/// <summary>
/// The batch-editing query of the placement (<c>Building::ctor_Place</c> S 0055d980) and of a construction's start
/// (<c>Construction::StartWithType</c> S 0055efa0): vtable +4 of <c>NLogic::System+0x38</c> (<c>NLogic::Edit</c>,
/// village-buildings.md §3.2, §3.4). The original asks it for the whole game, and only its editor sets it; the village asks it per
/// owner, and the remake's god mode (<see cref="GodModeSystem"/>) answers it for its players. Without an implementation every
/// placement takes the normal branch.
/// </summary>
public interface IVillageBatchEditing
{
    /// <summary>
    /// Whether a building of the type, placed or started for the owner, is placed and started as in batch editing: complete at
    /// once, occupied by its first settler.
    /// </summary>
    bool IsBatchEditing(int owner, BuildingDef type);
}

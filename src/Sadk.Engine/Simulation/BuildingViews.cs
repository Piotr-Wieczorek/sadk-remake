using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// What the presentation reads of a building (<c>NVillage::Building</c>, village-buildings.md §2.3, §2.4): its type, owner
/// and anchor cell (<see cref="IEntityView"/>), the tribe whose variant it is, its entrance and entrance flag, and its
/// construction. A building has no state enum: it is under construction while either remaining fraction is above 0
/// (<c>IsUnderConstruction</c> S 00526ed0). Read on the thread that holds the world (a question's answer, a system); the
/// presentation takes what it draws of a building from the tick records (docs/remake/sim-boundary.md §4.4), so no frame holds
/// a copy.
/// </summary>
[ModApi]
[ReadModel.Streamed(typeof(BuildingAdded), typeof(BuildingRemoved), typeof(BuildingRenderInputsChanged), typeof(SiteStockChanged), typeof(ConstructionChanged), typeof(UpgradeChanged), typeof(HitpointsChanged))]
[ReadModel.Asked]
public interface IBuildingView : IEntityView
{
    /// <summary>
    /// The owner's tribe at placement (<c>variantKey</c>, +0x34): the key of the type's per-tribe maps (door, construction
    /// positions) and the model variant.
    /// </summary>
    RegistryEntry? Tribe { get; }

    /// <summary>
    /// The entrance cell (+0xf8): the anchor stepped once in the type's door direction for the tribe, else the anchor.
    /// </summary>
    MapPos Entrance { get; }

    /// <summary>
    /// The flag in front of the door (+0xa0), always the anchor stepped once in direction 1; none when it could not be placed.
    /// </summary>
    EntityId EntranceFlag { get; }

    /// <summary>
    /// The remaining fraction of the main phase (<c>remainingA</c>, +0x70; the <c>cost</c> list): 1 for a new site, 0 when done.
    /// </summary>
    float RemainingA { get; }

    /// <summary>
    /// The remaining fraction of the frame phase (<c>remainingB</c>, +0x74; the <c>frameCost</c> list).
    /// </summary>
    float RemainingB { get; }

    /// <summary>
    /// A remaining fraction is above 0.
    /// </summary>
    bool UnderConstruction { get; }

    /// <summary>
    /// The site is paused (command 0x20029, <c>aborted</c> +0x78).
    /// </summary>
    bool Paused { get; }

    /// <summary>
    /// The builder bound to the effective construction (<c>Building::GetEffectiveConstruction</c> S 0055bf90: the upgrade's
    /// while one runs; its builder reference, id at <c>+0x40/+0x44</c>), none while no builder is bound: the overlay's
    /// "no worker" icon of a site (<c>OverlayBuilding::UpdateFromBuilding</c> S 006403c0).
    /// </summary>
    EntityId Builder => EntityId.None;

    /// <summary>
    /// <c>Hitpoints::GetRatio</c> S 0055b850: the hit points over the type's <c>health</c>; 1 for a type without hit points.
    /// The original's building renderer reads it for the fire effects (<c>UpdateFireEffects</c> S 006abbb0).
    /// </summary>
    float HitpointRatio { get; }

    /// <summary>
    /// Production switched on (<c>Production+0x08</c>; command 0x2000a toggles it).
    /// </summary>
    bool ProductionEnabled { get; }

    /// <summary>
    /// A production cycle is running (<c>Production+0x09</c>).
    /// </summary>
    bool ProductionRunning { get; }

    /// <summary>
    /// The input stock (<c>Depot+0x0c</c>) in the signed good-id order: wares delivered for production.
    /// </summary>
    IEnumerable<KeyValuePair<RegistryEntry, int>> InputStock { get; }

    /// <summary>
    /// The output and store stock (<c>Depot+0x28</c>): products, stored wares, stored settlers.
    /// </summary>
    IEnumerable<KeyValuePair<RegistryEntry, int>> OutputStock { get; }

    /// <summary>
    /// The site stock of the effective construction (<c>Construction+0x10</c>): materials delivered and not yet built in.
    /// </summary>
    IEnumerable<KeyValuePair<RegistryEntry, int>> SiteStock { get; }

    /// <summary>
    /// The good flags (<c>GoodFlags</c>, +0xe4): the goods a storage building is asked to collect, enabled or not.
    /// </summary>
    IEnumerable<KeyValuePair<RegistryEntry, bool>> GoodFlags { get; }

    /// <summary>
    /// The workers linked to the building (<c>Workers+0x08</c> <c>workerCount</c>).
    /// </summary>
    int WorkerCount { get; }

    /// <summary>
    /// An upgrade runs (<c>Upgrade+0x08</c> <c>bActive</c>); the effective construction is then the upgrade's.
    /// </summary>
    bool Upgrading { get; }

    /// <summary>
    /// The type the running upgrade builds (<c>Upgrade+0x0c</c> <c>targetTypeId</c>); null when no upgrade runs.
    /// </summary>
    RegistryEntry? UpgradeTarget { get; }

    /// <summary>
    /// The remaining fraction of the upgrade construction's main phase (its <c>remainingA</c>); 0 when no upgrade runs.
    /// </summary>
    float UpgradeRemainingA { get; }

    /// <summary>
    /// The remaining fraction of the upgrade construction's frame phase (its <c>remainingB</c>); 0 when no upgrade runs.
    /// </summary>
    float UpgradeRemainingB { get; }

    /// <summary>
    /// The depot's ware requests (<c>NTransport::NeedGoods</c>, <c>Depot+0x44</c>), one per requested unit in filing order: the
    /// good and the package on its way, none while the request is open.
    /// </summary>
    IReadOnlyList<BuildingRequest> Requests => Array.Empty<BuildingRequest>();

    /// <summary>
    /// The worker slots (<c>Workers</c>, <c>Building+0x40</c>) in slot order: the worker's id, none for an empty slot. The
    /// workers' states are their own views' (<see cref="ISettlerView.State"/>).
    /// </summary>
    IReadOnlyList<EntityId> Workers => Array.Empty<EntityId>();

    /// <summary>
    /// The settlers linked to the depot (<c>Depot</c>'s settler references): those it sent out and those stored in it.
    /// </summary>
    IReadOnlyList<EntityId> DepotSettlers => Array.Empty<EntityId>();

    /// <summary>
    /// The settlers whose home is this store or barracks (<c>BuildingOrderingComp+0x04</c>, <c>Building+0x108</c>), in link
    /// order: those an order sent here and on their way (<c>Settler_LinkDestinationReference</c> S 0053bf50). The info boxes'
    /// "+N" of a soldier or a second carrier counts them by type (<c>ReferencesSettler::CountByPropertyId</c> S 0053d840).
    /// </summary>
    IReadOnlyList<EntityId> HomeSettlers => Array.Empty<EntityId>();

    /// <summary>
    /// The remaining main and frame work of the ship a ship-building site builds (<c>Construction +0x50</c>, <c>shipRef</c>; the
    /// ship's <c>+0x4c</c> and <c>+0x48</c>), null for any other building.
    /// </summary>
    (float RemainingMain, float RemainingFrame)? SiteShip => null;
}

/// <summary>
/// One requested unit of a building (<c>NTransport::NeedGoods</c> element <c>{goodId, packageRef}</c>): the good and the package
/// serving it, <see cref="EntityId.None"/> while the request is open.
/// </summary>
[ModApi]
public readonly record struct BuildingRequest(RegistryEntry Good, EntityId Package)
{
    /// <summary>
    /// A package is on its way.
    /// </summary>
    public bool OnTheWay => Package.IsValid;
}

/// <summary>
/// What the presentation reads of a flag (<c>NNet::Flag</c>, streets-transport.md §2.2): its owner and cell
/// (<see cref="IEntityView"/>) and the building whose entrance flag it is.
/// </summary>
[ModApi]
[ReadModel.Streamed(typeof(EntityAdded), typeof(EntityRemoved), typeof(HarbourLinked))]
[ReadModel.Asked]
public interface IFlagView : IEntityView
{
    /// <summary>
    /// The building whose entrance flag this is (+0x08), or none.
    /// </summary>
    EntityId Building { get; }

    /// <summary>
    /// The harbour the flag serves (the reference at +0x168, <c>NNet::Flag::LinkNavyObject</c> S 00669e60), or none: the
    /// renderer draws such a flag as <c>z_harbor_flag_00</c> (<c>Scene::OnFlagCreated</c> S 00682ca0).
    /// </summary>
    EntityId Harbour { get; }
}

/// <summary>
/// A building appeared (the original's village callback slot +0x08, raised by <c>Building::ctor_Place</c> S 0055d980 after the
/// building marked its anchor cell): with what its drawing needs at once, the tribe variant, the entrance and the
/// construction state (a fresh site 1/1, a building completed at placement 0/0).
/// </summary>
[ModApi]
public sealed record BuildingAdded(EntityId Id, RegistryEntry? Type, int Owner, MapPos Cell, FinePos FinePos, AddReason Reason,
    RegistryEntry? Tribe, MapPos Entrance, float RemainingA, float RemainingB) : EntityAdded(Id, EntityKind.Building, Type, Owner, Cell, FinePos, Reason);

/// <summary>
/// Ruins appeared (the "remains added" callback, slot 28 of the scene's logic receiver, <c>Scene::OnRemainsAdded</c>
/// S 0067f210, raised by <c>CreateRemains</c> S 005598a0 and for every loaded remains object): <paramref name="Type"/> is the
/// remains type, with the two things the ruin's drawing needs (<c>BuildingRenderer::AddRuin</c> S 006a19b0): the type of the
/// building that left them (the remains object's <c>+0x08</c>, whose ground decal the ruin lays) and the tribe of its variant
/// (<c>+0x40</c>, the prefix of both descriptor names).
/// </summary>
[ModApi]
public sealed record RemainsAdded(EntityId Id, RegistryEntry? Type, MapPos Cell, FinePos FinePos, AddReason Reason,
    RegistryEntry? BuildingType, RegistryEntry? Tribe) : EntityAdded(Id, EntityKind.Remains, Type, -1, Cell, FinePos, Reason);

/// <summary>
/// A building's construction changed (work done, paused, continued): its two remaining fractions and the pause.
/// </summary>
[ModApi]
public sealed record ConstructionChanged(EntityId Id, float RemainingA, float RemainingB, bool Paused) : SimEvent;

/// <summary>
/// A building's construction completed (<c>Construction::Complete</c> S 0055ef00 on a site with work left, or
/// <c>AdvanceWork</c> S 0055eff0 when the main phase drops below 0: the original's "building completed" notification to the
/// observer list at <c>NLogic::CallbackManager+0x04</c>, village-buildings.md §3.4).
/// </summary>
[ModApi]
public sealed record BuildingCompleted(EntityId Id) : SimEvent;

namespace Sadk.Engine.Simulation;

/// <summary>
/// What the settlers' render logics read of the logic settlers every logic tick (animation-models.md §3.10): what a working
/// worker or a building builder faces, the ship a waiting settler faces, the rough path a walker follows and the speed of a
/// worker's work animation. The simulation answers each from its own entities and rules; an id that is no settler of the
/// asked kind, or a settler with nothing to face, answers none.
/// </summary>
[ModApi]
[ReadModel.Streamed(typeof(SettlerRenderInputsChanged), typeof(SettlerPathChanged))]
public interface ISettlerWorkView
{
    /// <summary>
    /// What a working worker faces while its action timer kind is 4 or 5 (<c>CharacterWorker::Update</c> S 006c8ab0,
    /// <c>UpdateWorkplaceWork</c> S 006c88c0), by its workplace's working mode (<c>BuildingProperty +0x80</c>): 1 (mining) the
    /// fine position of the workplace's linked deposit; 0 and 2 the centre of the deposit's cell (<c>+0x20</c>); 3 the centre of
    /// the field connection's cell (<c>building +0x94</c>, unless -1); 7 the centre of the hunted animal's current cell
    /// (<c>+0x30</c>); null for any other mode or without the reference.
    /// <para>
    /// The original faces a mining work object (<c>FindWorkObject</c> S 006c8650, <c>MapObjLayer::GetInstanceByUniqueAndType</c>
    /// S 0068e150; <c>UpdateFellingObject</c> S 006c87d0 for a tree, else <c>FaceWorkObject</c> S 006c86d0) at the translation
    /// of its world matrix, which <c>MapObjLayer::AddInstance</c> S 0068dd40 set to the vertex plus the landscape element's
    /// offset (<c>SpawnLandscapeObject</c> S 00690240) [known]: a presentation that draws the objects faces the drawn object;
    /// the deposit's fine position here has no element offset [deviation: the shipped trees and stones have none].
    /// </para>
    /// </summary>
    FinePos? WorkTarget(EntityId worker);

    /// <summary>
    /// The deposit whose map object a worker of a mining workplace works at (<c>CharacterWorker::FindWorkObject</c> S 006c8650:
    /// the job's target reference <c>+0x50</c>, the workplace's linked deposit); none for none or another working mode.
    /// </summary>
    EntityId WorkDeposit(EntityId worker);

    /// <summary>
    /// What a builder faces while its action timer kind is 4 (<c>CharacterConstructor::Update</c> S 006c8480), null for
    /// nothing: with a valid site (<c>Constructor +0x188</c>, id <c>+0x19c</c>), the cell of the ship it builds when its ship
    /// reference is valid (<c>+0x120</c>, id <c>+0x134</c>: the ship movement's cell, <c>NNavy::Movement +0x04</c>), else the
    /// site's entrance cell (<c>Building +0xf8</c>), at the cell's centre.
    /// </summary>
    FinePos? SiteTarget(EntityId builder);

    /// <summary>
    /// The ship a standing settler faces (<c>CharacterSettler::UpdateShipRideFacing</c> S 006c7140), null for none: with a
    /// valid ship reference in its movement (<c>SettlerMovement +0x178</c>) and not aboard it (aboard: no wait flag reference
    /// <c>+0x158</c> and the flag wait state <c>+0x1cc</c> 4), the centre of the ship movement's cell when it lies on the map.
    /// </summary>
    FinePos? ShipRideTarget(EntityId settler);

    /// <summary>
    /// The rough path a settler walks: the street path's cells and index in street mode, else the free path's
    /// (<c>Path::Mode</c>, <c>SettlerMovement +0x44</c>); null for no settler. The cells are read as the logic keeps them,
    /// without a copy: valid until the next advance.
    /// </summary>
    SettlerRoute? RouteOf(EntityId settler);

    /// <summary>
    /// The speed factor of a worker's work animation while it is not away from its workplace
    /// (<c>Worker::IsAwayFromWorkplace</c> S 0065cd70, <c>Worker::GetWorkAnimSpeedFactor</c> S 0065ce30); null for no worker
    /// or one away from its workplace.
    /// </summary>
    float? WorkAnimSpeed(EntityId worker);

    /// <summary>
    /// The street a carrier's movement refers to (<c>NSettlers::Carrier::GetStreetCached</c> S 0065a6c0: the street path's
    /// current street reference, whatever the path mode, while its id is valid), which <c>CharacterCarrier::Update</c>
    /// S 006c9250 looks up among the drawn streets for the boat of a water street; none for no carrier or no reference.
    /// </summary>
    EntityId CarrierStreet(EntityId carrier);

    /// <summary>
    /// Whether a settler walks faster than the base speed: <c>cfg_setSettlerSpeed</c> below the owner's sacrifice-scaled
    /// speed of its kind (<c>SacrificeModifierQuery::GetScaledValueForUnitKind</c> S 00663310), the flag
    /// <c>CharacterMovement::UpdateLogic</c> S 006c4f40 sets for the <c>SettlerSpeed</c> effect; false for no settler.
    /// </summary>
    bool SpeedRaised(EntityId settler);
}

/// <summary>
/// A settler's rough path: its cells and the index of the cell it walks to.
/// </summary>
[ModApi]
public readonly record struct SettlerRoute(IReadOnlyList<MapPos> Cells, int Index);

/// <summary>
/// What the presentation asks of a building type's work behaviour (docs/remake/mods.md §14.1; core.game's
/// <c>IWorkBehaviour</c>), for the choice of its info box and its worker's figure: the simulation answers from the behaviour
/// the type runs in the match's mod set.
/// </summary>
[ModApi]
[ReadModel.Streamed(typeof(SettlerRenderInputsChanged))]
[ReadModel.Asked]
public interface IWorkBehaviourView
{
    /// <summary>
    /// The properties of the behaviour <paramref name="type"/> runs.
    /// </summary>
    WorkBehaviourTraits TraitsOf(Content.BuildingDef type);
}

/// <summary>
/// The properties of a building type's work behaviour that the presentation reads.
/// </summary>
/// <param name="Name">the behaviour's registered name (core.game's <c>WorkBehaviourNames.Of</c>)</param>
/// <param name="Sacrifice">a sacrifice building (working mode 9): the sacrifice info box, the minimap's sacrifice mark</param>
/// <param name="Mine">a mine (<c>size == 8</c>, working mode 6): the mine's info box</param>
/// <param name="Scholar">a scholar's building (working mode 11): the scholar's default info box</param>
/// <param name="WorksAtDeposit">the worker works at the drawn object of the linked deposit (working mode 1,
/// <c>CharacterWorker::Update</c> S 006c8ab0 job kind 1)</param>
[ModApi]
public readonly record struct WorkBehaviourTraits(string Name, bool Sacrifice, bool Mine, bool Scholar, bool WorksAtDeposit);

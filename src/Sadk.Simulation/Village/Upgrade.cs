using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// A building's upgrade component (<c>NVillage::Upgrade</c>, <c>Building+0x104</c>; village-buildings.md §3.13): whether an
/// upgrade runs (+0x08 <c>bActive</c>), the type it builds (+0x0c <c>targetTypeId</c>), its own construction (+0x10, made by
/// <c>Upgrade::Start</c> S 005671a0 and deleted by <c>Complete</c> S 005672c0 and <c>Cancel</c> S 00567320) and its
/// bulldozing helper (+0x14). While it runs, the builder, the site stock and the pause act on its construction
/// (<c>Building::GetConstruction</c> S 0055bf90); the building itself stays finished and keeps working.
/// </summary>
public sealed class Upgrade
{
    /// <summary>
    /// +0x08 <c>bActive</c>.
    /// </summary>
    public bool Active { get; internal set; }

    /// <summary>
    /// +0x0c <c>targetTypeId</c>: the type the upgrade builds (the type's <c>upgrade</c> at the start); null when none runs.
    /// </summary>
    public RegistryEntry? Target { get; internal set; }

    /// <summary>
    /// +0x10: the upgrade's construction; a fresh one (1/1, empty) per start. Meaningful only while <see cref="Active"/>.
    /// </summary>
    public ConstructionSite Site { get; internal set; } = new();

    /// <summary>
    /// The upgrade construction's type (<c>Construction+0x0c</c>): the building's type from <c>Construction::ctor</c>
    /// S 0055e460, then the target from <c>StartWithType</c> S 0055efa0.
    /// </summary>
    public RegistryEntry? SiteTypeEntry { get; internal set; }

    /// <summary>
    /// <see cref="SiteTypeEntry"/>'s definition.
    /// </summary>
    public BuildingDef SiteType => (BuildingDef)SiteTypeEntry!.Definition;

    /// <summary>
    /// The bulldozing helper's type (<c>Bulldozing+0x0c</c>, S 00567de0, then <c>Bulldozing::Begin</c> S 00568040): the target.
    /// </summary>
    public RegistryEntry? BulldozingType { get; internal set; }

    /// <summary>
    /// The upgrade construction's <c>builderRef</c> (+0x30): the builder bound to it.
    /// </summary>
    public EntityId Builder { get; internal set; } = EntityId.None;
}

public sealed partial class Building
{
    int? maxHitpoints, blockingSize;

    /// <summary>
    /// <c>Hitpoints+0x0c</c> <c>maxHitpoints</c>: the type's <c>health</c> from the constructor (not stored, so a load gives the
    /// type's again), replaced by the target's at an upgrade's rescale (<c>Hitpoints::RescaleToTypeMax</c> S 0055b990); only
    /// that rescale reads it (village-buildings.md §7).
    /// </summary>
    public int MaxHitpoints
    {
        get => maxHitpoints ?? Definition.Health;
        internal set => maxHitpoints = value;
    }

    /// <summary>
    /// <c>Blocking+0x0c</c> <c>patternId</c>: the size mask the footprint is blocked with (bit 0x1 on the anchor, 0x100 on the
    /// footprint, <c>Blocking::ApplyToMap</c> S 00566e10): the type's size from placement, the target's while an upgrade runs
    /// (<c>Upgrade::Start</c> S 005671a0), the type's again after a cancel (<see cref="VillageUpgrades.Cancel"/>; the
    /// original's cancel leaves the target's, [original-bug] S 00567320). The destructor clears this footprint.
    /// </summary>
    public int BlockingSize
    {
        get => blockingSize ?? Definition.Size;
        internal set => blockingSize = value;
    }
}

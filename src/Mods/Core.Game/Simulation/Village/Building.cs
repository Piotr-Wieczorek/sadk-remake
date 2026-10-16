using Core.Game.Logic;
using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// A building (<c>NVillage::Building</c>, 0x140 bytes, village-buildings.md §2.3): its type, owner, anchor cell and id, the
/// owner's tribe at placement (the key of the type's per-tribe maps), the entrance and its flag, the construction (§2.4), the
/// depot's stocks and open ware requests (§2.5), and the territory updater's latch. It is drawn at its anchor's sample vertex.
/// The other components (workers, production, settler spawn, military, upgrade, ordering, hit points, sacrifice) come with
/// the economy.
/// </summary>
public sealed class Building : MapEntity, IBuildingView
{
    public override EntityKind Kind => EntityKind.Building;

    /// <summary>
    /// +0x0c: the building type.
    /// </summary>
    public BuildingDef Definition => (BuildingDef)Type!.Definition;

    /// <summary>
    /// +0x34 <c>variantKey</c>: the owner's tribe id at placement.
    /// </summary>
    public int VariantKey { get; internal set; } = -1;

    /// <summary>
    /// The registry entry of <see cref="VariantKey"/>.
    /// </summary>
    public RegistryEntry? Tribe { get; internal set; }

    /// <summary>
    /// +0xf8: the entrance cell.
    /// </summary>
    public MapPos Entrance { get; internal set; } = MapPos.None;

    /// <summary>
    /// +0xa0: the entrance flag.
    /// </summary>
    public EntityId EntranceFlag { get; internal set; } = EntityId.None;

    /// <summary>
    /// +0x44: the construction (<c>NVillage::Construction</c>): both fractions 1.0 for a new site, the site stock.
    /// </summary>
    public ConstructionSite Construction { get; } = new();

    /// <summary>
    /// <c>Construction+0x0c</c>: the type being built (set by <c>StartWithType</c>).
    /// </summary>
    public RegistryEntry? ConstructionType { get; internal set; }

    /// <summary>
    /// <c>Depot+0x0c</c> <c>stockA</c>: the input stock.
    /// </summary>
    public Stock InputStock { get; } = new();

    /// <summary>
    /// <c>Depot+0x28</c> <c>stockB</c>: the output and store stock.
    /// </summary>
    public Stock OutputStock { get; } = new();

    /// <summary>
    /// <c>Depot+0x44</c> <c>needGoods</c>: the open ware requests, one per unit, in filing order. Transport serves them once it
    /// exists; until then a site keeps them, as the original's site waits until a street reaches it.
    /// </summary>
    public List<RegistryEntry> NeedGoods { get; } = new();

    /// <summary>
    /// <c>Depot+0x08</c> <c>flag08</c>: true from placement; never read (village-buildings.md §2.5).
    /// </summary>
    public bool DepotFlag08 { get; internal set; }

    /// <summary>
    /// <c>TerritoryUpdater+0x08</c> <c>bActive</c>: the territory source and the sight are live.
    /// </summary>
    public bool TerritoryActive { get; internal set; }

    /// <summary>
    /// <c>Military+0x68</c> <c>soldierKind</c>: chosen when a territory building completes before its territory is active
    /// (<c>Military::SelectInitialSoldierKind</c> S 0055fce0); 0 from the constructor.
    /// </summary>
    public int SoldierKind { get; internal set; }

    /// <summary>
    /// The building's productivity statistic (<c>Statistics::ResetBuildingProductivity</c> S 00538440 sets 0.5 at placement for
    /// a type with <c>productivity</c> and a planting deposit or a product); NaN when the type has none.
    /// </summary>
    public float Productivity { get; internal set; } = float.NaN;

    /// <summary>
    /// +0x28: the worker-request ticker (period 100).
    /// </summary>
    public Ticker Ticker { get; } = new(100);

    /// <summary>
    /// +0x138: the footprint fell outside the owner's territory; removed in the next update.
    /// </summary>
    public bool MarkedOutsideTerritory { get; internal set; }

    float IBuildingView.RemainingA => Construction.RemainingA;
    float IBuildingView.RemainingB => Construction.RemainingB;
    public bool UnderConstruction => Construction.IsUnderConstruction;
    bool IBuildingView.Paused => Construction.Paused;

    public override EntityAdded Added(AddReason reason) =>
        new BuildingAdded(Id, Type, Owner, Cell, FinePos, reason, Tribe, Entrance, Construction.RemainingA, Construction.RemainingB);

    /// <summary>
    /// The footprint cells (<see cref="Footprint"/>).
    /// </summary>
    public IEnumerable<MapPos> FootprintCells => Footprint.Cells(Cell, Definition.Size);

    /// <summary>
    /// <c>NVillage::Military::GetTerritoryRange</c> S 0055fca0: 0 when the type's range is not above 0, else the range plus the
    /// owner's sacrifice modifier 14 (<c>Effect_ExpandTerritory</c>; sacrifices are not built, so 0).
    /// </summary>
    public int TerritoryRange => Definition.Military.TerritoryRange <= 0 ? 0 : Definition.Military.TerritoryRange;
}

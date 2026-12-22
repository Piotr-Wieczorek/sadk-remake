using Sadk.Engine;
using Core.Game.Entities;
using Core.Game.Logic;
using Core.Game.Map;
using Core.Game.Sacrifices;
using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// A building (<c>NVillage::Building</c>, 0x140 bytes, village-buildings.md §2.3): its type, owner, anchor cell and id, the
/// owner's tribe at placement (the key of the type's per-tribe maps), the entrance and its flag, the construction (§2.4), the
/// depot's stocks and open ware requests (§2.5), and the territory updater's latch. It is drawn at its anchor's sample vertex.
/// The components of the economy (workers, production, settler spawn, good flags, hit points, the military's countdown, the
/// orders) are in <c>Building.Components.cs</c>.
/// </summary>
[ModApi]
public sealed partial class Building : MapEntity, IBuildingView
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
    /// +0xa0: the entrance flag. A change marks the building for the presentation (<see cref="VillageSystem.MarkRenderInputs"/>).
    /// </summary>
    public EntityId EntranceFlag
    {
        get => entranceFlag;
        internal set
        {
            if (entranceFlag == value) return;
            entranceFlag = value;
            MarkRenderInputs();
        }
    }

    EntityId entranceFlag = EntityId.None;

    /// <summary>
    /// +0x44: the construction (<c>NVillage::Construction</c>): both fractions 1.0 for a new site, the site stock.
    /// </summary>
    public ConstructionSite Construction { get; } = new();

    /// <summary>
    /// <c>Construction+0x0c</c>: the type being built (set by <c>StartWithType</c>).
    /// </summary>
    public RegistryEntry? ConstructionType { get; internal set; }

    /// <summary>
    /// +0xc8 <c>Bulldozing+0x0c</c>: the type the building's own bulldozing helper levelled the ground for, the type it was placed
    /// as (<c>Bulldozing::ctor</c> S 00567de0 takes the building's type, <c>Bulldozing::Begin</c> S 00568040 the placed type, in
    /// <c>Building::ctor_Place</c> S 0055d980) or transferred as (<c>Building::ctor_Transfer</c> S 0055d4e0, no <c>Begin</c>), read
    /// back by <c>Bulldozing::Deserialize</c> S 00567e40. An upgrade changes the building's type (<c>Building::SetType</c>
    /// S 0055c110) and levels with a helper of its own (<see cref="Upgrade.BulldozingType"/>), so this one keeps the placed type.
    /// Saved and in the checksum (<c>Bulldozing::Serialize</c> S 00567e10).
    /// </summary>
    public RegistryEntry? BulldozingType { get; internal set; }

    /// <summary>
    /// <c>Depot+0x0c</c> <c>stockA</c>: the input stock.
    /// </summary>
    public Stock InputStock { get; } = new();

    /// <summary>
    /// <c>Depot+0x28</c> <c>stockB</c>: the output and store stock.
    /// </summary>
    public Stock OutputStock { get; } = new();

    /// <summary>
    /// The goods of the open ware requests (<see cref="Requests"/>) in filing order.
    /// </summary>
    public IEnumerable<RegistryEntry> NeedGoods => Requests.Goods;

    /// <summary>
    /// <c>Depot+0x08</c> <c>flag08</c>: true from placement; never read (village-buildings.md §2.5).
    /// </summary>
    public bool DepotFlag08 { get; internal set; }

    /// <summary>
    /// <c>TerritoryUpdater+0x08</c> <c>bActive</c>: the territory source and the sight are live.
    /// </summary>
    /// A change marks the building as <see cref="EntranceFlag"/> does.
    public bool TerritoryActive
    {
        get => territoryActive;
        internal set
        {
            if (territoryActive == value) return;
            territoryActive = value;
            MarkRenderInputs();
        }
    }

    bool territoryActive;

    /// <summary>
    /// <c>Military+0x68</c> <c>soldierKind</c>: chosen when a territory building completes before its territory is active
    /// (<c>Military::SelectInitialSoldierKind</c> S 0055fce0); 0 from the constructor. A change marks the building as
    /// <see cref="EntranceFlag"/> does.
    /// </summary>
    public int SoldierKind
    {
        get => soldierKind;
        internal set
        {
            if (soldierKind == value) return;
            soldierKind = value;
            MarkRenderInputs();
        }
    }

    int soldierKind;

    /// <summary>
    /// +0x28: the worker-request ticker (period 100 from the constructor; a placed building's is
    /// <see cref="BuildingTimingsSection.WorkerTickerPeriod"/>, a loaded one's the saved period).
    /// </summary>
    public Ticker Ticker { get; init; } = new(100);

    VillageSacrifice? sacrifice;

    /// <summary>
    /// +0x128: the sacrifice component (<see cref="VillageSacrifice"/>), used by buildings of working mode 9, with the research
    /// reference +0x12c.
    /// </summary>
    public VillageSacrifice Sacrifice => sacrifice ??= new VillageSacrifice(this);

    /// <summary>
    /// +0x138: the footprint fell outside the owner's territory; removed in the next update.
    /// </summary>
    public bool MarkedOutsideTerritory { get; internal set; }

    float IBuildingView.RemainingA => Construction.RemainingA;
    float IBuildingView.RemainingB => Construction.RemainingB;
    public bool UnderConstruction => Construction.IsUnderConstruction;
    bool IBuildingView.Paused => EffectiveConstruction.Paused;
    float IBuildingView.HitpointRatio => HitpointRatio;
    bool IBuildingView.ProductionEnabled => ProductionEnabled;
    bool IBuildingView.ProductionRunning => Production.CycleRunning;
    IEnumerable<KeyValuePair<RegistryEntry, int>> IBuildingView.InputStock => InputStock.Entries;
    IEnumerable<KeyValuePair<RegistryEntry, int>> IBuildingView.OutputStock => OutputStock.Entries;
    IEnumerable<KeyValuePair<RegistryEntry, int>> IBuildingView.SiteStock => EffectiveConstruction.Stock.Entries;
    IEnumerable<KeyValuePair<RegistryEntry, bool>> IBuildingView.GoodFlags => GoodFlags;
    (float RemainingMain, float RemainingFrame)? IBuildingView.SiteShip => Village.SiteShip(this);
    int IBuildingView.WorkerCount => WorkerCount;
    bool IBuildingView.Upgrading => Upgrade.Active;

    /// <summary>
    /// The render inputs the stream announced last (<see cref="VillageSystem.AnnounceRenderInputs"/>, docs/remake/mod-api.md
    /// §5.3), to announce only what changed: presentation bookkeeping, neither saved nor hashed, so a loaded building announces
    /// its own again; a new building's (<c>default</c>) holds the start, <see cref="BuildingRenderInputs.None"/>.
    /// </summary>
    internal Sadk.Engine.Simulation.ReadModel.StreamSlot<BuildingRenderInputs> InputsSlot;

    /// <summary>
    /// The site stock announced last (<see cref="SiteStockChanged"/>), bookkeeping as <see cref="InputsSlot"/>.
    /// </summary>
    internal (RegistryEntry Good, int Count)[] AnnouncedSiteStock { get; set; } = [];

    /// <summary>
    /// The building waits in the village's marked list for the next announcement (<see cref="VillageSystem.MarkRenderInputs"/>),
    /// and it is compared after every tick (a site under construction, a headquarters): bookkeeping as
    /// <see cref="InputsSlot"/>.
    /// </summary>
    internal bool RenderMarked { get; set; }

    /// <inheritdoc cref="RenderMarked"/>
    internal bool RenderWatched { get; set; }

    /// <summary>
    /// Marks the building for the village's announcement after the tick: a source of what the presentation draws of it changed
    /// (docs/remake/sim-boundary.md §4.4). Only bookkeeping.
    /// </summary>
    internal void MarkRenderInputs() => Village?.MarkRenderInputs(this);
    RegistryEntry? IBuildingView.UpgradeTarget => Upgrade.Active ? Upgrade.Target : null;
    float IBuildingView.UpgradeRemainingA => Upgrade.Active ? Upgrade.Site.RemainingA : 0f;
    float IBuildingView.UpgradeRemainingB => Upgrade.Active ? Upgrade.Site.RemainingB : 0f;
    // the view's list, refilled at each read (valid until the next): a view cache, never saved, hashed or walked by the simulation
    readonly List<BuildingRequest> requestsView = new();

    IReadOnlyList<BuildingRequest> IBuildingView.Requests
    {
        get
        {
            requestsView.Clear();
            var all = Requests.All;
            for (int i = 0; i < all.Count; i++) requestsView.Add(new BuildingRequest(all[i].Good, all[i].Package));
            return requestsView;
        }
    }
    IReadOnlyList<EntityId> IBuildingView.Workers => WorkerSlots;
    IReadOnlyList<EntityId> IBuildingView.DepotSettlers => DepotSettlers;
    IReadOnlyList<EntityId> IBuildingView.HomeSettlers => HomeSettlers;

    public override EntityAdded Added(AddReason reason)
    {
        // the presentation makes the building again with its added event (a type change, a transfer, a load): its render
        // inputs and site stock are announced anew
        InputsSlot = default;
        AnnouncedSiteStock = [];
        MarkRenderInputs();
        // a type change gives the workers another behaviour and production time
        Village?.MarkWorkersRenderInputs(this);
        return new BuildingAdded(Id, Type, Owner, Cell, FinePos, reason, Tribe, Entrance, Construction.RemainingA, Construction.RemainingB);
    }

    /// <summary>
    /// The footprint cells (<see cref="PlacementClassSet.Footprint"/> of the type's size mask).
    /// </summary>
    public IEnumerable<MapPos> FootprintCells => Village.World.System<MapSystem>().PlacementClasses.Footprint(Cell, Definition.Size);

    /// <summary>
    /// <c>NVillage::Military::GetTerritoryRange</c> S 0055fca0: 0 when the type's range is not above 0, else the range plus the
    /// owner's sacrifice modifier 14 (<c>Effect_ExpandTerritory</c>).
    /// </summary>
    public int TerritoryRange => Definition.Military.TerritoryRange <= 0 ? 0 : Definition.Military.TerritoryRange + TerritoryBonus;

    /// <summary>
    /// The owner's sacrifice modifier 14 (<see cref="IVillageSacrifices.TerritoryBonus"/>), set at placement and by the sacrifices
    /// whenever their tables change (<c>SacrificeSystem.RecomputeModifiers</c>), so it is always the table's value.
    /// </summary>
    public int TerritoryBonus { get; internal set; }
}

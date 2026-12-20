using Sadk.Engine;
using Core.Game.AI;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Statistics;
using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// The service that removes the animals standing on a new building's footprint (<c>NResources::System::RemoveAllAnimalsAt</c>
/// S 0053f840, the last step of <c>NVillage::System::PlaceBuilding</c>): the village calls it per footprint cell; core.game's
/// resources serve it, a mod's system that implements it replaces or wraps them (<see cref="World.Service{T}"/>).
/// </summary>
[ModApi(Since = "0.4")]
[Service("village.animalRemover")]
public interface IAnimalRemover
{
    /// <summary>
    /// Every animal registered on the cell is removed.
    /// </summary>
    void RemoveAllAnimalsAt(MapPos cell);
}

/// <remarks>
/// <para>
/// Placing a building (NVillage::System::PlaceBuilding S 0055a090 with Building::ctor_Place S 0055d980, Bulldozing S 00568040,
/// Construction::StartWithType S 0055efa0 and the territory updater; village-buildings.md §3.2..§3.4, §3.14), each re-read in
/// Ghidra 2026-10-16. The original's batch-editing branch (NLogic::Edit, the editor and script placement) is taken per owner, for
/// the remake's god mode (IVillageBatchEditing, Debug/GodModeSystem.cs); every other placement takes the normal branch, as the
/// start buildings and the command do.
/// </para>
/// </remarks>
public sealed partial class VillageSystem
{
    IVillageBatchEditing? batchEditing;

    // the service village.animalRemover (core.game's resources), null without one
    IAnimalRemover? animalRemover;

    /// <summary>
    /// The batch-editing query: true when the placement asks for it (<see cref="PlaceOptions.BatchEditing"/>,
    /// <see cref="PlaceOptions.SetUp"/>), else the answer of <see cref="IVillageBatchEditing"/> for the owner and the type
    /// (false without a system that answers it).
    /// </summary>
    bool IsBatchEditing(int owner, BuildingDef type, in PlaceOptions how) =>
        how.BatchEditing || how.SetUp || batchEditing?.IsBatchEditing(owner, type) == true;

    /// <summary>
    /// <c>NVillage::System::PlaceBuilding(owner, type, cell)</c> S 0055a090, without a placement test (callers make it):
    /// <list type="number">
    /// <item><description>a map-update bracket opened;</description></item>
    /// <item><description>the building made (<see cref="CreatePlaced"/>);</description></item>
    /// <item><description>into the id map and appended to the vector;</description></item>
    /// <item><description>the entrance flag attached (<see cref="AttachEntranceFlag"/>);</description></item>
    /// <item><description>the doodads of every footprint cell queued for the close; the construction flags within radius 4 of
    /// the anchor invalidated once;</description></item>
    /// <item><description>the bracket closed;</description></item>
    /// <item><description>the productivity statistic reset to 0.5 for a type with <c>productivity</c> and a planting deposit or
    /// a product (<c>Statistics::ResetBuildingProductivity</c> S 00538440);</description></item>
    /// <item><description>the category lists;</description></item>
    /// <item><description>the animals on every footprint cell removed (<see cref="IAnimalRemover"/>).</description></item>
    /// </list>
    /// As a match places (<see cref="PlaceOptions.Play"/>; batch editing when the owner's god mode says so).
    /// </summary>
    public Building PlaceBuilding(Player owner, RegistryEntry type, MapPos cell) => PlaceBuilding(owner, type, cell, PlaceOptions.Play);

    /// <summary>
    /// <see cref="PlaceBuilding(Player, RegistryEntry, MapPos)"/> with the original's branches chosen by
    /// <paramref name="how"/> (<see cref="PlaceOptions"/>): batch editing (the building complete and staffed at once), its land
    /// taken quietly, the ground kept as it lies (for the call, <c>MapSystem</c>'s levelling of the plot and the flag's cell is
    /// off), the map editor's set-up. Without a placement test, as the three-argument form.
    /// </summary>
    public Building PlaceBuilding(Player owner, RegistryEntry type, MapPos cell, in PlaceOptions how)
    {
        var map = World.System<MapSystem>();
        bool keptGround = map.KeepsGround;
        if (how.KeepGround) map.KeepsGround = true;
        try { return Place(owner, type, cell, map, how); }
        finally { map.KeepsGround = keptGround; }
    }

    Building Place(Player owner, RegistryEntry type, MapPos cell, MapSystem map, in PlaceOptions how)
    {
        var batch = World.MapBatch;
        batch.Begin();
        var b = CreatePlaced(owner, type, cell, map, how);
        byId[b.Id] = b;
        buildings.Add(b);
        AttachEntranceFlag(b, map, how.SetUp);
        foreach (var c in b.FootprintCells) batch.MarkDoodads(new GridRect(c.X, c.Y, c.X, c.Y));
        batch.InvalidateConstructionAround(cell, map.Width, map.Height);
        batch.End();
        var d = b.Definition;
        if (!how.SetUp && d.Production.Productivity && (d.Production.PlantingDeposit is not null || d.Production.Product.Good is not null)
            && World.TryGetSystem<StatisticsSystem>(out var statistics))
            statistics.Productivity.Reset(Unique(b));
        IndexBuilding(b);
        if (animalRemover is { } remover)
            foreach (var c in b.FootprintCells) remover.RemoveAllAnimalsAt(c);
        return b;
    }

    /// <summary>
    /// <c>NVillage::Building::ctor_Place</c> S 0055d980: the components made first (ticker 100, <c>variantKey</c> = the owner's
    /// tribe, construction 1.0/1.0, entrance (−1, −1)), then the new id, the depot's <c>flag08</c>, the entrance cell, the
    /// footprint blocked (<c>Blocking::ApplyToMap</c> S 00566e10: bit 0x1 on the anchor, 0x100 on every in-map footprint cell),
    /// the ground prepared and the construction started (<see cref="BeginBulldozing"/>), the territory updater activated if the
    /// building is occupied (in batch editing <see cref="PlaceBatchEdited"/> instead), the headquarters' soldier training
    /// switched off (<see cref="SwitchOffHeadquartersTraining"/>; the training itself is made with the other components, <see cref="CreateTraining"/>), the anchor marked in object layer 1,
    /// the "building added" event, then the computer players' hook (<c>AIPlayers_NotifyBuildingAdded</c> S 0053bdd0 at the
    /// constructor's end, <see cref="IVillageAi"/>: the owner's active computer player mirrors it and draws its ids). Last, the
    /// remake's components a type makes on its construction site (<see cref="SyncComponents"/>, mods.md §14.2).
    /// A mod places through <c>PlaceBuilding(owner, type, cell, options)</c>, whose options choose this step's branch.
    /// [decision: closed — invariant: a step of PlaceBuilding]
    /// </summary>
    Building CreatePlaced(Player owner, RegistryEntry type, MapPos cell, MapSystem map, in PlaceOptions how)
    {
        var b = new Building
        {
            Village = this, Type = type, TypeId = type.Id, Owner = owner.Index, Cell = cell, FinePos = cell.SampleVertex,
            VariantKey = owner.TribeId, Tribe = owner.Tribe, Ticker = new(GameConfig.Buildings.WorkerTickerPeriod),
        };
        CreateTraining(b, owner);
        b.Id = World.Ids.NewId();
        b.DepotFlag08 = true;
        b.Hitpoints = type.Definition is BuildingDef { Health: var health } ? health : 0;
        b.Requests.Transport = TransportSys;
        b.TerritoryBonus = Sacrifices?.TerritoryBonus(owner.Index) ?? 0;
        b.Entrance = EntrancePosition(b);
        var d = b.Definition;
        if (map.InMap(cell)) map.SetBits(cell, GridBits.Blocked);
        foreach (var c in map.PlacementClasses.Footprint(cell, d.Size))
            if (map.InMap(c)) map.SetBits(c, GridBits.Building);
        b.BulldozingType = type;
        BeginBulldozing(b, type, map, how);
        if (IsBatchEditing(owner.Index, d, how)) PlaceBatchEdited(b, owner, map, how);
        else ActivateIfOccupied(b, map, notify: !how.QuietTerritory);
        SwitchOffHeadquartersTraining(b);
        if (map.InMap(cell)) map.SetObject(cell, EntityKind.Building, b.Id);
        World.Emit(b.Added(AddReason.Placed));
        Ai?.BuildingAdded(b);
        SyncComponents(b);
        return b;
    }

    /// <summary>
    /// The batch-editing branch of <c>Building::ctor_Place</c> S 0055d980 (read 2026-10-16), right after the construction started
    /// (which batch editing completed already, <see cref="StartConstruction"/>): the territory updater activated
    /// (<see cref="ActivateTerritory"/>, without the occupancy test), the construction completed (<c>Construction::Complete</c>,
    /// nothing left to do), then a type with a worker limit above 0 gets its worker inside (<c>Workers::SpawnWorker</c> S 0055b6a0,
    /// <see cref="SpawnWorker"/>); otherwise a territory building that is a depot its initial stock
    /// (<c>Depot::AddInitialStock</c> S 0055b020, <see cref="AddInitialStock"/>), any other territory building one soldier of kind 0
    /// and level 0 at its door (<c>Soldiers::SpawnSoldier(0)</c> S 00566440). The settlers are made before the building joins the id
    /// map and the vector, as in the original. In the map editor's world (<see cref="PlaceOptions.SetUp"/>) it takes its land and
    /// is complete, and nothing of a match comes with it (<see cref="PlaceSetUp"/>).
    /// A mod places through <c>PlaceBuilding(owner, type, cell, options)</c>, whose options choose this step's branch.
    /// [decision: closed — invariant: a step of PlaceBuilding]
    /// </summary>
    void PlaceBatchEdited(Building b, Player owner, MapSystem map, in PlaceOptions how)
    {
        if (how.SetUp)
        {
            PlaceSetUp(b, map);
            return;
        }
        ActivateTerritory(b, map, notify: !how.QuietTerritory);
        CompleteConstruction(b);
        var d = b.Definition;
        if (d.Production.WorkerLimit > 0) SpawnWorker(b);
        else if (d.Military.TerritoryBuilding)
        {
            if (d.Depot) AddInitialStock(b, owner);
            else if (World.TryGetSystem<MilitarySystem>(out var military)) military.Garrisons.SpawnSoldier(b, 0);
        }
    }

    /// <summary>
    /// <c>Depot::AddInitialStock</c> S 0055b020: the map's starting goods for the owner's tribe (<c>MapInfo::GetInitialGoods</c>),
    /// then the tribe's bonus list (<c>tp_addBonusResources</c>) when the owner gets it (<c>Player::IsStateDefault</c>,
    /// <see cref="Player.GetsStartBonus"/>), into the output stock. A good the registry lacks is reported and skipped.
    /// [decision: closed — a step of PlaceBuilding (a depot's start stock, match.playerStart's bonus)]
    /// </summary>
    void AddInitialStock(Building b, Player owner)
    {
        var registry = World.Registry;
        foreach (var (good, amount) in World.System<MapSystem>().Info.InitialGoodsFor(owner.TribeId))
        {
            if (registry is not null && registry.TryGetById(BaseKinds.Good, good, out var entry)) b.OutputStock.AddEntry(entry, amount);
            else Warn($"player {owner.Index}: the start good {(uint)good:x8} is not in the registry");
        }
        if (owner.GetsStartBonus && owner.TribeDef is { } tribe) b.OutputStock.AddList(tribe.BonusResources);
    }

    /// <summary>
    /// <c>Building::GetEntrancePosition</c> S 0055d1f0: the anchor stepped once in the type's door direction for the variant's
    /// tribe (the stored number as is, <c>MapPos::StepDirection</c>), or the anchor when the type has no entry for the tribe
    /// (97 of the 104 shipped types have none; village-buildings.md §3.2).
    /// </summary>
    public static MapPos EntrancePosition(Building b)
    {
        if (b.Tribe?.Definition is TribeDef tribe && b.Definition.Construction.DoorOffsetDirection.TryGetValue(tribe, out int dir) && dir is >= 0 and <= 7)
            return HexGrid.Step(b.Cell, dir);
        return b.Cell;
    }

    /// <summary>
    /// <c>Bulldozing::Begin(type)</c> S 00568040 with <c>LevelNeighboursAndStartConstruction</c> S 00567f70 (read 2026-10-16,
    /// again 2026-12-16): when the ground is not level (<see cref="IsGroundLevel"/>) the anchor is levelled to the average
    /// height of radius 2 (<see cref="MapSystem.LevelCellToAverageHeight"/>); then, inside a map-update bracket of its own, a
    /// type whose neighbours <c>village.levelPlot</c> levels (<see cref="LevelPlotRule"/>; core.game: every large type) and
    /// whose ground is still not level has its six neighbour cells levelled to the anchor's height, starting with the
    /// neighbour in direction 4 and stepping in the directions 0..5 (the neighbours in directions 4, 5, 0, 1, 2, 3; the test
    /// is made once, before the first); then the construction starts with the type (<see cref="StartConstruction"/>).
    /// [original-bug] S 00567f70: the original levels the neighbours for the size mask 4 alone, not for the large military
    /// types (0x44; <see cref="CoreGameLevelPlot"/>).
    /// [decision: closed — a step of PlaceBuilding and of the upgrade's start]
    /// </summary>
    internal void BeginBulldozing(Building b, RegistryEntry type, MapSystem map) => BeginBulldozing(b, type, map, PlaceOptions.Play);

    void BeginBulldozing(Building b, RegistryEntry type, MapSystem map, in PlaceOptions how)
    {
        if (!IsGroundLevel(b.Cell, map)) map.LevelCellToAverageHeight(b.Cell, 2);
        World.MapBatch.Begin();
        if (LevelPlotRule.LevelsNeighbours(new LevelPlotQuery(b.Cell, type, (BuildingDef)type.Definition)) && !IsGroundLevel(b.Cell, map))
        {
            var n = HexGrid.Step(b.Cell, 4);
            for (int dir = 0; dir < 6; dir++)
            {
                map.LevelCellToCellHeight(n, b.Cell);
                n = HexGrid.Step(n, dir);
            }
        }
        World.MapBatch.End();
        StartConstruction(b, type, how);
    }

    /// <summary>
    /// <c>Bulldozing::IsGroundLevel</c> S 00567e90: the height of the anchor's sample vertex equals the heights of the sample
    /// vertices of the six neighbour cells, visited from the neighbour in direction 4 stepping in the directions 0..5.
    /// [deviation: crash] S 00567e90: the original reads a neighbour outside the vertex grid unchecked; here such a neighbour
    /// counts as not level.
    /// </summary>
    public static bool IsGroundLevel(MapPos anchor, MapSystem map)
    {
        int centre = map.HeightAt(HexGrid.SampleVertex(anchor));
        var n = HexGrid.Step(anchor, 4);
        for (int dir = 0; dir < 6; dir++)
        {
            var v = HexGrid.SampleVertex(n);
            if (!map.InVertexGrid(v) || map.HeightAt(v) != centre) return false;
            n = HexGrid.Step(n, dir);
        }
        return true;
    }

    /// <summary>
    /// <c>Construction::StartWithType(type)</c> S 0055efa0 on the effective construction (the building's own at placement, the
    /// upgrade's from <see cref="StartUpgrade"/>): the type stored; with a construction time above 0 and no batch editing for the
    /// owner (<see cref="IsBatchEditing"/>) the materials are requested (<see cref="RequestMaterials"/>), otherwise the
    /// construction completes at once (<see cref="CompleteConstruction"/>; the castle's −1, a god player's every building).
    /// A mod places through <c>PlaceBuilding(owner, type, cell, options)</c>, whose options choose this step's branch.
    /// [decision: closed — invariant: a step of PlaceBuilding]
    /// </summary>
    void StartConstruction(Building b, RegistryEntry type, in PlaceOptions how)
    {
        if (b.Upgrade.Active) b.Upgrade.SiteTypeEntry = type;
        else b.ConstructionType = type;
        var d = (BuildingDef)type.Definition;
        if (d.Construction.ConstructionTime > 0 && !IsBatchEditing(b.Owner, d, how)) RequestMaterials(b, d);
        else CompleteConstruction(b);
    }

    /// <summary>
    /// <c>Construction::RequestMaterials</c> S 0055eb50: one request per unit not yet built in and not in the site stock, frame
    /// cost first (the kernel's <see cref="Village.Kernels.ConstructionSite.RequestMaterials(IReadOnlyList{GoodAmount}, IReadOnlyList{GoodAmount}, Action{RegistryEntry})"/>).
    /// The requests draw no ids (village-buildings.md §3.2); they stay with the building until transport serves them.
    /// [decision: closed — a step of PlaceBuilding; ContinueConstruction requests again]
    /// </summary>
    static void RequestMaterials(Building b, BuildingDef type) =>
        b.EffectiveConstruction.RequestMaterials(type.Construction.FrameCost, type.Construction.Cost, b.Requests.AddRequest);

    /// <summary>
    /// <c>Construction::Complete</c> S 0055ef00 on the effective construction: the depot's ware requests cleared, both fractions
    /// 0; when work was left, the
    /// "building completed" event and, for a territory building whose territory is not active yet, the initial soldier kind
    /// (<c>Military::SelectInitialSoldierKind</c> S 0055fce0: 1 when the owner has no stocked soldier of class 0, else 0; the base
    /// game's two kinds, a mod's kind is the mod's to set, <see cref="Garrisons.ChangeSoldierKind"/>); then
    /// the remake's components of the finished building (<see cref="SyncComponents"/>, mods.md §14.2; none for the original's
    /// types).
    /// </summary>
    public void CompleteConstruction(Building b)
    {
        b.Requests.ClearAll();
        var site = b.EffectiveConstruction;
        bool wasUnderConstruction = site.IsUnderConstruction;
        site.RemainingA = 0f;
        site.RemainingB = 0f;
        if (!wasUnderConstruction) return;
        World.Emit(new BuildingCompleted(b.Id));
        if (b.Definition.Military.TerritoryBuilding && !b.TerritoryActive) b.SoldierKind = CountStockedSoldiersOfKind(b.Owner, SoldierKind.Sword) == 0 ? SoldierKind.Bow : SoldierKind.Sword;
        SyncComponents(b);
    }

    /// <summary>
    /// <c>TerritoryUpdater::ActivateIfOccupied</c> S 005653d0 (read 2026-10-16): nothing once active or while the building is
    /// not occupied (<see cref="IsOccupied"/>; the original asks no construction state, so a site of a type without soldiers
    /// and workers activates at placement); otherwise, for a type that is not a headquarters type (<see cref="IsHeadquartersType"/>),
    /// a message to the owner (type 1, the type's name, at the anchor; posted, not refreshed): <c>!Military building occupied!</c>
    /// for a territory range of 1 or more, else <c>!Watchtower occupied!</c> for an explore radius of 1 or more, else none; then
    /// <see cref="BuildingOccupied"/> (made while wanted) and <see cref="ActivateTerritory"/>.
    /// A mod places through <c>PlaceBuilding(owner, type, cell, options)</c>, whose options choose this step's branch.
    /// [decision: closed — invariant: a step of PlaceBuilding]
    /// </summary>
    void ActivateIfOccupied(Building b, MapSystem map, bool notify = true)
    {
        if (b.TerritoryActive || !IsOccupied(b)) return;
        var d = b.Definition;
        if (!IsHeadquartersType(d))
        {
            if (d.Military.TerritoryRange >= 1) PostMessage(b.Owner, "!Military building occupied!", 1, b);
            else if (d.Military.ExploreRadius >= 1) PostMessage(b.Owner, "!Watchtower occupied!", 1, b);
        }
        if (World.Wants<BuildingOccupied>()) World.Emit(new BuildingOccupied(b.Id, b.Owner, b.Type));
        ActivateTerritory(b, map, notify);
    }

    /// <summary>
    /// <c>Building::IsOccupied</c> S 0055c400: a type with a soldier limit needs a garrison with a present soldier
    /// (<c>Soldiers::CountPresentSoldiers</c>) or an active territory updater; then a type without workers is occupied; one with workers needs a
    /// worker count above 0 and, among the first <c>workerCount</c> slots (S 0055b4d0), a settler that has arrived (its test at
    /// vtable +0x24 answers false).
    /// </summary>
    public bool IsOccupied(Building b)
    {
        var d = b.Definition;
        if (d.Military.SoldierLimit != 0 && !b.TerritoryActive && !HasPresentSoldier(b)) return false;
        if (d.Production.WorkerLimit == 0) return true;
        if (b.WorkerCount <= 0) return false;
        for (int i = 0; i < b.WorkerCount && i < b.WorkerSlots.Count; i++)
            if (b.WorkerSlots[i].IsValid && !Workplaces.HasNotArrived(b.WorkerSlots[i])) return true;
        return false;
    }

    /// <summary>
    /// <c>TerritoryUpdater::Activate</c> S 00565350 (read 2026-10-16): a type with a territory range above 0 adds a territory
    /// source of <see cref="Building.TerritoryRange"/> at the anchor (<see cref="MapSystem.AddTerritorySource"/>, notifying)
    /// and detects border contacts (<see cref="DetectBorderContacts"/>); then the sight (<c>RevealSightArea(0)</c>
    /// S 00565100: for a type with an explore radius above 0, <c>ExploreArea(anchor, territory range)</c> when the range is
    /// larger, else <c>ExploreArea(anchor, explore radius)</c>); the updater is active. The land taken is announced as
    /// <see cref="BuildingTerritoryChanged"/>, made while wanted.
    /// </summary>
    public void ActivateTerritory(Building b, MapSystem map) => ActivateTerritory(b, map, notify: true);

    // notify false: the land taken quietly (PlaceOptions.QuietTerritory; the map's own buildings are there from the start:
    // none of them takes land from anybody)
    void ActivateTerritory(Building b, MapSystem map, bool notify)
    {
        var d = b.Definition;
        if (d.Military.TerritoryRange > 0)
        {
            map.AddTerritorySource(b.Cell, b.TerritoryRange, b.Owner, notify);
            if (World.Wants<BuildingTerritoryChanged>()) World.Emit(new BuildingTerritoryChanged(b.Id, b.Owner, b.Cell, b.TerritoryRange, true));
            DetectBorderContacts(b, map);
        }
        if (d.Military.ExploreRadius > 0)
        {
            int range = b.TerritoryRange;
            map.ExploreArea(b.Cell, d.Military.ExploreRadius < range ? range : d.Military.ExploreRadius, b.Owner);
        }
        b.TerritoryActive = true;
    }

    /// <summary>
    /// <c>TerritoryUpdater::DetectBorderContacts</c> S 005651e0 (read 2026-10-16): for a type with a territory range above 0,
    /// <see cref="MapSystem.DetectTerritoryContacts"/> around the anchor for the owner, first with the territory range
    /// (<see cref="Building.TerritoryRange"/>, the ring at range + 1), then with half of it (the ring at range / 2 + 1).
    /// [decision: closed — a step of the territory's activation and refresh (RefreshTerritory, open)]
    /// </summary>
    void DetectBorderContacts(Building b, MapSystem map)
    {
        int range = b.TerritoryRange;
        if (b.Definition.Military.TerritoryRange <= 0) return;
        map.DetectTerritoryContacts(b.Cell, range, b.Owner);
        map.DetectTerritoryContacts(b.Cell, range / 2, b.Owner);
    }

    /// <summary>
    /// <c>TerritoryUpdater::Refresh</c> S 00565300 (read 2026-10-16; its caller is <c>NVillage::System::RefreshTerritoryForPlayer</c>
    /// S 00558800, after the sacrifices changed the territory ranges): an active updater detects its border contacts again
    /// (<see cref="DetectBorderContacts"/>) and, when the territory range now exceeds the explore radius, explores the disc of
    /// the range for the owner.
    /// </summary>
    public void RefreshTerritory(Building b, MapSystem map)
    {
        if (!b.TerritoryActive) return;
        DetectBorderContacts(b, map);
        int range = b.TerritoryRange;
        if (b.Definition.Military.ExploreRadius < range) map.ExploreArea(b.Cell, range, b.Owner);
    }

    /// <summary>
    /// <c>TerritoryUpdater::dtor</c> S 00565270 (read 2026-10-16), from <c>Building::dtor</c> S 0055ce70 after the workers, the
    /// production and the settler spawn: an active updater of a type with a territory range above 0 gives its territory back
    /// (<see cref="MapSystem.RemoveTerritorySource"/> at the anchor with <see cref="Building.TerritoryRange"/>: the owner grid
    /// recomputed from the remaining sources without notification, then the border bits, the construction flags, the foreign
    /// streets and the buildings now outside their owner's territory marked, which the village's next update removes); then
    /// <see cref="BuildingTerritoryChanged"/>, made while wanted.
    /// [decision: closed — a step of the building's removal (RemoveBuilding, open); a territory source's change is BuildingTerritoryChanged]
    /// </summary>
    void RemoveTerritory(Building b, MapSystem map)
    {
        if (!b.TerritoryActive || b.Definition.Military.TerritoryRange <= 0) return;
        map.RemoveTerritorySource(b.Cell, b.TerritoryRange);
        if (World.Wants<BuildingTerritoryChanged>()) World.Emit(new BuildingTerritoryChanged(b.Id, b.Owner, b.Cell, b.TerritoryRange, false));
    }

    /// <summary>
    /// <c>Building_AttachEntranceFlag</c> S 00557660 (read 2026-10-16): the owner's flag on the anchor stepped once in direction 1,
    /// or a new one placed there (<see cref="StreetNetSystem.LogicPlaceFlag"/>), linked to the building
    /// (<c>VillageLink_LinkEntranceFlag</c>). The original has no bounds test; a flag cell outside the map gets no flag here.
    /// A mod places through <c>PlaceBuilding(owner, type, cell, options)</c>, whose options choose this step's branch.
    /// [decision: closed — invariant: a step of PlaceBuilding]
    /// </summary>
    void AttachEntranceFlag(Building b, MapSystem map, bool setUp = false)
    {
        var cell = HexGrid.Step(b.Cell, 1);
        if (!map.InMap(cell))
        {
            // only a building set up without the placement test can get here (a map's or a script's): it never gets a delivery
            Warn($"building {b.Type?.Key} at {b.Cell}: its flag cell {cell} lies outside the map, it has no flag");
            return;
        }
        if (!World.TryGetSystem<StreetNetSystem>(out var net)) return;
        // in set-up mode without the harbour on the cell, whose flag the map would keep
        var flag = net.FindFlagAt(b.Owner, cell) ?? (setUp ? net.PlaceFlag(b.Owner, cell) : net.LogicPlaceFlag(b.Owner, cell));
        b.EntranceFlag = flag.Id;
        flag.Building = b.Id;
    }
}

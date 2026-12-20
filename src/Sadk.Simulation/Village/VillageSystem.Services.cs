using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Transport;
using Core.Game.Work;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// The services the village owns, each a class of its own with its dependencies, made at the set-up (<see cref="Start"/>, once
/// the systems beside the village are resolved), and the interfaces through which the other systems find them on the village
/// (the first system in tick order that implements a side serves it): the village delegates each to its service.
/// </summary>
public sealed partial class VillageSystem : IWorkerJobs, IConstructorJobs, ISpecialistJobs, ISettlerHomes, ISettlerBuildings,
    ISettlerWorkplaces, ITransportVillage, IStreetNetHooks, IUpgradeQueries
{
    /// <summary>
    /// The worker's job (<see cref="VillageWorkerJobs"/>).
    /// </summary>
    public VillageWorkerJobs WorkerJobs { get; private set; } = null!;

    /// <summary>
    /// The gatherers' jobs (<see cref="VillageGathererJobs"/>).
    /// </summary>
    public VillageGathererJobs GathererJobs { get; private set; } = null!;

    /// <summary>
    /// The scholar's jobs (<see cref="VillageScholarJobs"/>).
    /// </summary>
    public VillageScholarJobs ScholarJobs { get; private set; } = null!;

    /// <summary>
    /// The builder's job (<see cref="VillageConstructorJobs"/>).
    /// </summary>
    public VillageConstructorJobs ConstructorJobs { get; private set; } = null!;

    /// <summary>
    /// The settlers' homes and the buildings' flags and doors (<see cref="VillageHomes"/>).
    /// </summary>
    public VillageHomes Homes { get; private set; } = null!;

    /// <summary>
    /// The settlers made at buildings and their workplace and site links (<see cref="VillageWorkplaces"/>).
    /// </summary>
    public VillageWorkplaces Workplaces { get; private set; } = null!;

    /// <summary>
    /// The village's side of the transport (<see cref="VillageTransport"/>).
    /// </summary>
    public VillageTransport Transport { get; private set; } = null!;

    /// <summary>
    /// The village's answers to the street net (<see cref="VillageStreetNetHooks"/>).
    /// </summary>
    public VillageStreetNetHooks StreetNetHooks { get; private set; } = null!;

    /// <summary>
    /// The building upgrades (<see cref="VillageUpgrades"/>).
    /// </summary>
    public VillageUpgrades Upgrades { get; private set; } = null!;

    /// <summary>
    /// The services made over the resolved systems (<see cref="ResolveServices"/>).
    /// </summary>
    void CreateServices()
    {
        WorkerJobs = new VillageWorkerJobs(this, TransportSys, MilitarySys, Sacrifices);
        GathererJobs = new VillageGathererJobs(this, ResourceSys);
        ScholarJobs = new VillageScholarJobs(this);
        ConstructorJobs = new VillageConstructorJobs(this);
        Homes = new VillageHomes(this, SettlerSys);
        Workplaces = new VillageWorkplaces(this, SettlerSys);
        Transport = new VillageTransport(this, SettlerSys);
        StreetNetHooks = new VillageStreetNetHooks(this);
        Upgrades = new VillageUpgrades(this, TransportSys);
    }

    /// <summary>
    /// The nearest home building of a list (<see cref="VillageHomes.FindNearest"/>).
    /// </summary>
    public HomeBuilding FindNearest(int player, MapPos pos, HomeList list, int maxDistance, HomeSearch mode) =>
        Homes.FindNearest(player, pos, list, maxDistance, mode);

    /// <summary>
    /// The nearest connected building of a list (<see cref="VillageHomes.FindNearestConnected"/>).
    /// </summary>
    public Building? FindNearestConnected(IReadOnlyList<Building> list, Flag from, int netKind) => Homes.FindNearestConnected(list, from, netKind);

    /// <summary>
    /// The reason the building cannot be upgraded now, 0 when it can (<see cref="VillageUpgrades.BlockReason"/>).
    /// </summary>
    public int UpgradeBlockReason(Building b) => Upgrades.BlockReason(b);

    IUpgradeTargetRule? upgradeTargetRule;

    /// <summary>
    /// The match's <c>village.upgradeTarget</c> (<see cref="IUpgradeTargetRule"/>), core.game's
    /// <see cref="CoreGameUpgradeTarget"/> unless a mod layers it.
    /// </summary>
    public IUpgradeTargetRule UpgradeTargetRule => upgradeTargetRule ??= World.Rules.TryGet<IUpgradeTargetRule>(out var r) ? r : new CoreGameUpgradeTarget();

    /// <summary>
    /// The building type <paramref name="b"/> is upgraded to (<see cref="UpgradeTargetRule"/>; by default its type's
    /// <c>upgrade</c>), null for none. A running upgrade's own target is <c>b.Upgrade.Target</c>.
    /// </summary>
    public RegistryEntry? UpgradeTargetOf(Building b) =>
        UpgradeTargetRule.Target(new UpgradeTargetQuery(b, b.Definition, b.Definition.Military.Upgrade is { IsResolved: true } r ? r.Entry : null));

    /// <summary>
    /// The building's upgrade started (<see cref="VillageUpgrades.Start"/>).
    /// </summary>
    public void StartUpgrade(Building b) => Upgrades.Start(b);

    MapPos IWorkerJobs.WorkplaceFlagCell(Worker worker) => WorkerJobs.WorkplaceFlagCell(worker);
    MapPos IWorkerJobs.WorkCell(Worker worker) => WorkerJobs.WorkCell(worker);
    bool IWorkerJobs.IsAtIdlePosition(Worker worker) => WorkerJobs.IsAtIdlePosition(worker);
    Movie IWorkerJobs.CreateLeaveFromIdle(Worker worker) => WorkerJobs.CreateLeaveFromIdle(worker);
    void IWorkerJobs.ChooseNextWork(Worker worker) => WorkerJobs.ChooseNextWork(worker);
    void IWorkerJobs.Update(Worker worker) => WorkerJobs.Update(worker);
    void IWorkerJobs.ReleaseLinks(Worker worker) => WorkerJobs.ReleaseLinks(worker);

    MapPos IConstructorJobs.SiteFlagCell(Constructor builder) => ConstructorJobs.SiteFlagCell(builder);
    void IConstructorJobs.Update(Constructor builder) => ConstructorJobs.Update(builder);

    MapPos ISpecialistJobs.TargetFlagCell(Specialist scholar) => ScholarJobs.TargetFlagCell(scholar);
    bool ISpecialistJobs.StartDigging(Specialist scholar) => ScholarJobs.StartDigging(scholar);
    void ISpecialistJobs.Update(Specialist scholar) => ScholarJobs.Update(scholar);
    void ISpecialistJobs.ReleaseLinks(Specialist scholar) => ScholarJobs.ReleaseLinks(scholar);

    HomeBuilding ISettlerHomes.Resolve(EntityId building) => Homes.Resolve(building);
    bool ISettlerHomes.CanAcceptSettler(MapPos cell, Settler settler) => Homes.CanAcceptSettler(cell, settler);
    void ISettlerHomes.OnSettlerEntered(EntityId building, Settler settler) => Homes.OnSettlerEntered(building, settler);
    void ISettlerHomes.UnlinkHome(Settler settler) => Homes.UnlinkHome(settler);
    EntityId ISettlerBuildings.FlagOfBuilding(EntityId building) => Homes.FlagOfBuilding(building);
    int ISettlerBuildings.EntranceDirection(EntityId building) => Homes.EntranceDirection(building);

    void ISettlerWorkplaces.SettlerDestroyed(Settler settler) => Workplaces.SettlerDestroyed(settler);

    IReadOnlyList<Building> ITransportVillage.Depots => Transport.Depots;
    Building? ITransportVillage.BuildingById(EntityId id) => Transport.BuildingById(id);
    IWorkBehaviour ITransportVillage.WorkOf(Building b) => Transport.WorkOf(b);
    bool ITransportVillage.IsGoodFlagEnabled(Building b, RegistryEntry good) => Transport.IsGoodFlagEnabled(b, good);
    int ITransportVillage.SpawnCooldown(Building b) => Transport.SpawnCooldown(b);
    bool ITransportVillage.IsReadyToSpawn(Building b) => Transport.IsReadyToSpawn(b);
    Carrier? ITransportVillage.SpawnCarrier(Building b, RegistryEntry carrierGood) => Transport.SpawnCarrier(b, carrierGood);
    void ITransportVillage.LinkSettlerToDepot(Building b, EntityId carrier) => Transport.LinkSettlerToDepot(b, carrier);
    void ITransportVillage.UnlinkSettlerFromDepot(Building b, EntityId carrier) => Transport.UnlinkSettlerFromDepot(b, carrier);
    void ITransportVillage.TakeFromStock(Building b, RegistryEntry good) => Transport.TakeFromStock(b, good);
    void ITransportVillage.AddToStock(Building b, RegistryEntry good) => Transport.AddToStock(b, good);
    void ITransportVillage.CollectGoods(Building b, RegistryEntry good) => Transport.CollectGoods(b, good);

    MapPos? IStreetNetHooks.BuildingCell(EntityId building) => StreetNetHooks.BuildingCell(building);
    void IStreetNetHooks.RemoveBuilding(EntityId building) => StreetNetHooks.RemoveBuilding(building);
    EntityId? IStreetNetHooks.CreateStreetOrder(Street street, RegistryEntry good) => StreetNetHooks.CreateStreetOrder(street, good);
    void IStreetNetHooks.RemoveOrder(EntityId order) => StreetNetHooks.RemoveOrder(order);
    int IStreetNetHooks.BuildingRemoveBlockReason(EntityId building) => StreetNetHooks.BuildingRemoveBlockReason(building);

    int IUpgradeQueries.GetUpgradeBlockReason(EntityId building) => Upgrades.GetUpgradeBlockReason(building);

    RegistryEntry? IUpgradeQueries.GetUpgradeTarget(EntityId building) => ById(building) is { } b ? UpgradeTargetOf(b) : null;
}

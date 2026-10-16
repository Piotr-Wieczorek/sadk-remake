using Core.Game.Logic;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// What the transport asks of the village (streets-transport.md §4 "Village"): the depot list, a building's stock, good flags
/// and settler spawn, the carrier a building sends out with a ware, and the delivery into a building. The first system in
/// tick order that implements it serves it; without one the transport uses <see cref="VillageStandIn"/>, which answers from
/// the village's buildings as they are on master (no settler spawn state, no good flags) until the village's own
/// implementation is merged.
/// </summary>
public interface ITransportVillage
{
    /// <summary>
    /// <c>NVillage::System+0x20</c>: the buildings whose type has <c>depot</c>, in the order they were indexed
    /// (<c>IndexBuilding</c> S 00559940): the list of every supplier, storehouse and home search.
    /// </summary>
    IReadOnlyList<Building> Depots { get; }

    /// <summary>
    /// A building by id, null when it is gone.
    /// </summary>
    Building? BuildingById(EntityId id);

    /// <summary>
    /// The depot's good flag for the good is enabled (<c>GoodFlags::IsEnabled</c>, after the second-carrier redirect).
    /// </summary>
    bool IsGoodFlagEnabled(Building b, RegistryEntry good);

    /// <summary>
    /// <c>SettlerSpawn+0x08</c> <c>spawnCooldown</c>.
    /// </summary>
    int SpawnCooldown(Building b);

    /// <summary>
    /// <c>SettlerSpawn::IsReadyToSpawn</c> S 00564580: the cooldown is 0 and fewer than 2 carriers the building sent out with a
    /// ware still exist (<c>Depot+0x74</c> <c>settlerRefs</c>).
    /// </summary>
    bool IsReadyToSpawn(Building b);

    /// <summary>
    /// <c>SettlerSpawn::SpawnCarrier</c> S 005644f0 with the carrier good: <c>ConsumeSettlerGood</c> S 00564360 (cooldown 10,
    /// one unit of the good from the output stock, made from its cost list first when there is none), then the carrier made at
    /// the building; null when no settler could be made.
    /// </summary>
    Carrier? SpawnCarrier(Building b, RegistryEntry carrierGood);

    /// <summary>
    /// <c>VillageLink_LinkSettlerToDepot</c> S 0053d2b0: the carrier into the depot's <c>settlerRefs</c>.
    /// </summary>
    void LinkSettlerToDepot(Building b, EntityId carrier);

    /// <summary>
    /// <c>VillageLink_UnlinkSettlerFromDepot</c> S 0053d2d0.
    /// </summary>
    void UnlinkSettlerFromDepot(Building b, EntityId carrier);

    /// <summary>
    /// One unit of the good leaves the building's output stock (<c>Depot+0x28</c>).
    /// </summary>
    void TakeFromStock(Building b, RegistryEntry good);

    /// <summary>
    /// One unit of the good enters the building's output stock (<c>Stock::AddOne</c> on <c>Depot+0x28</c>): a free package
    /// returned, a blocked package given up.
    /// </summary>
    void AddToStock(Building b, RegistryEntry good);

    /// <summary>
    /// <c>NVillage::Depot::CollectGoods(package)</c> S 0055aca0: a delivered unit taken in (a site's stock, a workshop's input,
    /// a store's stock) and the building's request for it removed (<see cref="TransportSystem.CancelRequest"/>).
    /// </summary>
    void CollectGoods(Building b, RegistryEntry good);

    /// <summary>
    /// A package is on its way for a request (<c>TransportLink_LinkPackageToOrder</c> S 0053c8c0 links it into the
    /// building's <c>NeedGoods</c> element): the village marks its request (<see cref="NeedGood.Request"/>) as served.
    /// </summary>
    void RequestServed(NeedGood need) { }
}

/// <summary>
/// The village side of transport over the village as it is on master (<see cref="VillageSystem"/>), used while no system
/// implements <see cref="ITransportVillage"/>: the depot list and stocks are the village's; the settler spawn's cooldown and
/// sent-carrier list, which master's buildings do not have yet, are kept here and counted down once per tick by the transport
/// (<c>SettlerSpawn::Update</c> S 00564780 counts it in the village's step); good flags are all off; a delivery into a site
/// goes into its construction stock, any other into the output stock, and removes the request. Replaced by the village's own
/// implementation when it is merged.
/// </summary>
public sealed class VillageStandIn : ITransportVillage
{
    readonly World world;
    readonly Dictionary<EntityId, int> cooldowns = new();
    readonly Dictionary<EntityId, List<EntityId>> sent = new();

    /// <summary>
    /// The stand-in over the world's village.
    /// </summary>
    public VillageStandIn(World world) => this.world = world;

    VillageSystem Village => world.System<VillageSystem>();

    public IReadOnlyList<Building> Depots => Village.DepotBuildings;

    public Building? BuildingById(EntityId id) => Village.ById(id);

    public bool IsGoodFlagEnabled(Building b, RegistryEntry good) => false;

    public int SpawnCooldown(Building b) => cooldowns.GetValueOrDefault(b.Id);

    public bool IsReadyToSpawn(Building b) => SpawnCooldown(b) == 0 && sent.GetValueOrDefault(b.Id)?.Count is null or < 2;

    public Carrier? SpawnCarrier(Building b, RegistryEntry carrierGood)
    {
        // ConsumeSettlerGood S 00564360: cooldown 10, the good from the output stock (made from its cost list when missing)
        cooldowns[b.Id] = Core.Game.Village.Kernels.BuildingTimings.SpawnCooldown;
        if (!b.OutputStock.HasGood(carrierGood))
            b.OutputStock.ExchangeCostForGood(carrierGood, (carrierGood.Definition as GoodDef)?.Costs ?? (IReadOnlyList<GoodAmount>)Array.Empty<GoodAmount>());
        b.OutputStock.RemoveOne(carrierGood);
        return world.TryGetSystem<SettlerSystem>(out var settlers)
            ? settlers.CreateSettler(b.Owner, b.Entrance, carrierGood, false) as Carrier
            : null;
    }

    public void LinkSettlerToDepot(Building b, EntityId carrier)
    {
        if (!sent.TryGetValue(b.Id, out var list)) sent[b.Id] = list = new();
        list.Add(carrier);
    }

    public void UnlinkSettlerFromDepot(Building b, EntityId carrier) => sent.GetValueOrDefault(b.Id)?.Remove(carrier);

    public void TakeFromStock(Building b, RegistryEntry good) => b.OutputStock.RemoveOne(good);

    public void AddToStock(Building b, RegistryEntry good) => b.OutputStock.AddOne(good);

    public void CollectGoods(Building b, RegistryEntry good)
    {
        if (b.Construction.IsUnderConstruction) b.Construction.Stock.AddOne(good);
        else b.OutputStock.AddOne(good);
        int i = b.NeedGoods.IndexOf(good);
        if (i >= 0) b.NeedGoods.RemoveAt(i);
        world.System<TransportSystem>().CancelRequest(b, good);
    }

    /// <summary>
    /// The spawn cooldowns counted down (<c>SettlerSpawn::Update</c> S 00564780), once per tick.
    /// </summary>
    internal void Tick()
    {
        foreach (var id in cooldowns.Keys.ToArray())
            if (cooldowns[id] > 0) cooldowns[id]--;
    }

    /// <summary>
    /// <c>NeedGoods::AddRequests</c> for the requests master's village keeps as data (<see cref="Building.NeedGoods"/>): one
    /// need per request in filing order. The village's placement calls it once its requests go through the transport.
    /// </summary>
    public void FileRequests(Building b)
    {
        var transport = world.System<TransportSystem>();
        foreach (var good in b.NeedGoods) transport.AddRequest(b, good);
    }
}

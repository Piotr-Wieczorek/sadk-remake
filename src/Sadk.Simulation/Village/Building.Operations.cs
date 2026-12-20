using Core.Game.Settlers;
using Core.Game.Village.Orders;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// The village's operations on a building's stocks and hit points that a mod calls (the SDK guide, "The village"), each the
/// original's stock or hit-point call with the change announced as the base game's own changes are.
/// </summary>
public sealed partial class VillageSystem
{
    /// <summary>
    /// <c>Stock::AddEntry</c> S 00539e10 on the building's output stock (<paramref name="input"/>: its input stock):
    /// <paramref name="amount"/> units of the good, announced (<see cref="BuildingStockChanged"/>). Nothing for an amount of
    /// 0 or less.
    /// </summary>
    [ModApi]
    public void AddToStock(Building b, RegistryEntry good, int amount, bool input = false)
    {
        if (amount <= 0) return;
        (input ? b.InputStock : b.OutputStock).AddEntry(good, amount);
        World.Emit(new BuildingStockChanged(b.Id));
    }

    /// <summary>
    /// <c>Stock::RemoveEntry</c> S 0053a2f0 on the building's output stock (<paramref name="input"/>: its input stock): false,
    /// and nothing taken, when it holds fewer than <paramref name="amount"/> units of the good; else they leave it, announced
    /// (<see cref="BuildingStockChanged"/>).
    /// </summary>
    [ModApi]
    public bool TakeFromStock(Building b, RegistryEntry good, int amount, bool input = false)
    {
        var stock = input ? b.InputStock : b.OutputStock;
        if (amount <= 0 || stock.GetCount(good) < amount) return false;
        stock.RemoveEntry(good, amount);
        World.Emit(new BuildingStockChanged(b.Id));
        return true;
    }

    /// <summary>
    /// The building's hit points raised by <paramref name="points"/>, at most to its type's health, through the change
    /// handler (<c>Hitpoints::OnChanged</c> S 0055b8b0, <see cref="OnHitpointsChanged"/>), as the regeneration's step does one
    /// point at a time (<c>Building::Update</c> S 0055e2f0). Nothing for a type without hit points or points of 0 or less.
    /// </summary>
    [ModApi]
    public void HealBuilding(Building b, int points)
    {
        int room = b.Definition.Health - b.Hitpoints;
        if (points <= 0 || room <= 0) return;
        b.Hitpoints += Math.Min(points, room);
        OnHitpointsChanged(b);
    }
}

/// <summary>
/// The friendly forms of the village's building operations (the SDK guide, "Friendly forms"), each calling the operation it
/// names on the building's village.
/// </summary>
public sealed partial class Building
{
    /// <summary>
    /// The units of the good in the output stock (a store's stock, a workshop's products).
    /// </summary>
    [ModApi]
    public int OutputOf(RegistryEntry good) => OutputStock.GetCount(good);

    /// <summary>
    /// The units of the good in the input stock (a workshop's inputs).
    /// </summary>
    [ModApi]
    public int InputOf(RegistryEntry good) => InputStock.GetCount(good);

    /// <summary>
    /// <see cref="VillageSystem.AddToStock"/>: units of the good into the output stock.
    /// </summary>
    [ModApi]
    public void AddOutput(RegistryEntry good, int amount = 1) => Village.AddToStock(this, good, amount);

    /// <summary>
    /// <see cref="VillageSystem.TakeFromStock"/>: units of the good out of the output stock, false when it holds fewer.
    /// </summary>
    [ModApi]
    public bool TakeOutput(RegistryEntry good, int amount = 1) => Village.TakeFromStock(this, good, amount);

    /// <summary>
    /// <see cref="VillageSystem.AddToStock"/> on the input stock.
    /// </summary>
    [ModApi]
    public void AddInput(RegistryEntry good, int amount = 1) => Village.AddToStock(this, good, amount, input: true);

    /// <summary>
    /// <see cref="VillageSystem.TakeFromStock"/> on the input stock.
    /// </summary>
    [ModApi]
    public bool TakeInput(RegistryEntry good, int amount = 1) => Village.TakeFromStock(this, good, amount, input: true);

    /// <summary>
    /// <c>RequestMissingInput</c> S 005654f0: single-unit ware requests for the good until the input stock and the open
    /// requests hold <paramref name="target"/> units together; the carriers bring them. Returns the requests filed.
    /// </summary>
    [ModApi]
    public int RequestInput(RegistryEntry good, int target) => Kernels.ProductionRules.RequestMissingInput(good, target, InputStock, Requests);

    /// <summary>
    /// <see cref="VillageSystem.SetProductionEnabled"/> (<c>Production::SetEnabled</c> S 00565ff0, command 0x2000a).
    /// </summary>
    [ModApi]
    public void SetProduction(bool enabled) => Village.SetProductionEnabled(this, enabled);

    /// <summary>
    /// <see cref="VillageSystem.CreateBuildingOrder(Building, RegistryEntry)"/> (<c>OrderSystem::CreateOrder</c> S 00562940): an order of a settler of
    /// the good for the building.
    /// </summary>
    [ModApi]
    public SettlerOrder Order(RegistryEntry settlerGood) => Village.CreateBuildingOrder(this, settlerGood);

    /// <summary>
    /// <see cref="VillageSystem.CancelAllOrders"/> (<c>OrderContainer::CancelAllOrders</c> S 0055bc10).
    /// </summary>
    [ModApi]
    public void CancelOrders() => Village.CancelAllOrders(this);

    /// <summary>
    /// <see cref="VillageSystem.LinkWorker"/> (<c>VillageLink_LinkWorker</c> S 0053c410): the settler joins the workers.
    /// </summary>
    [ModApi]
    public void AddWorker(Settler worker) => Village.LinkWorker(this, worker.Id);

    /// <summary>
    /// <see cref="VillageSystem.SpawnWorker"/> (<c>Workers::SpawnWorker</c> S 0055b6a0): the type's worker made inside and linked.
    /// </summary>
    [ModApi]
    public Settler? SpawnWorker() => Village.SpawnWorker(this);

    /// <summary>
    /// <see cref="VillageSystem.CompleteConstruction"/> (<c>Construction::Complete</c> S 0055ef00): the construction done.
    /// </summary>
    [ModApi]
    public void Complete() => Village.CompleteConstruction(this);

    /// <summary>
    /// <see cref="VillageSystem.StartUpgrade"/>, when <see cref="VillageSystem.UpgradeBlockReason"/> allows it; false otherwise.
    /// </summary>
    [ModApi]
    public bool StartUpgrade()
    {
        if (Village.UpgradeBlockReason(this) != 0) return false;
        Village.StartUpgrade(this);
        return true;
    }

    /// <summary>
    /// <see cref="VillageSystem.ApplyBuildingDamage"/> (<c>Hitpoints::ApplyDamage</c> S 0055b970): below 1 hit point the
    /// building is removed.
    /// </summary>
    [ModApi]
    public void Damage(int points) => Village.ApplyBuildingDamage(this, points);

    /// <summary>
    /// <see cref="VillageSystem.HealBuilding"/>: hit points back, up to the type's health.
    /// </summary>
    [ModApi]
    public void Heal(int points) => Village.HealBuilding(this, points);

    /// <summary>
    /// <see cref="VillageSystem.DestroyBuilding"/> (<c>System::DestroyBuilding</c> S 0055a7a0, command 0x20003): torn down as a
    /// player does it.
    /// </summary>
    [ModApi]
    public void Destroy() => Village.DestroyBuilding(this);

    /// <summary>
    /// <see cref="VillageSystem.TransferBuildingOwnership"/> (<c>NVillage::System::TransferBuildingOwnership</c> S 0055a210): the building handed over to
    /// <paramref name="newOwner"/> as a new building, which is returned (null when it cannot be).
    /// </summary>
    [ModApi]
    public Building? HandOver(int newOwner, bool notify = true) => Village.TransferBuildingOwnership(this, newOwner, notify);
}

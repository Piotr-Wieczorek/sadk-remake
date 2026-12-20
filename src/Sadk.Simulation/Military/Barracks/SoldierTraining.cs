using Core.Game.Logic;
using Core.Game.MapScript;
using Core.Game.Village;
using Core.Game.Village.Kernels;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Military.Barracks;

/// <summary>
/// The soldier training of a building (<c>ai::village::SoldierTraining</c>, 0x6c bytes, <c>Building+0x124</c>; military.md
/// §2.5, §3.4): two training slots (sword and bow, level 0), the promotion (<see cref="SoldierUpgrade"/>), the round-robin
/// slot index, the two good lists of <see cref="UpdateInputRequests"/> and whether a cycle runs. As in the original every
/// building has one (<c>Building::ctor_Place</c> S 0055d980 makes it unconditionally); only the production cycle of a
/// <c>casern</c> type calls into it, and the commands 0x20018 / 0x20019 switch it on any building.
/// <para>
/// The constructor (<c>SoldierTraining::ctor</c> S 00566740): slot index 1; the upgrade on with the owner tribe's coin; both
/// good lists empty; not running; each slot made off without a good, then given the owner tribe's level-0 soldier of its kind
/// (<c>MilitaryConfig::GetSoldierId(tribe, kind, 0)</c>) and switched on. The tribe is the owner's at placement; a conquered
/// building keeps the slots of the old tribe, while the promotion reads the current owner's tribe each time.
/// </para>
/// </summary>
public sealed partial class SoldierTraining
{
    readonly Building building;
    readonly MilitaryConfigDef config;
    readonly TrainingSlot[] slots = { new(), new() };

    /// <summary>
    /// A building's training, as its constructor makes it for the owner's tribe at placement.
    /// </summary>
    public SoldierTraining(Building building, MilitaryConfigDef config, RegistryEntry? ownerTribe)
    {
        this.building = building;
        this.config = config;
        Upgrade = new SoldierUpgrade((ownerTribe?.Definition as TribeDef)?.SoldierUpgradeGood);
        for (int kind = 0; kind < slots.Length; kind++)
        {
            slots[kind].Good = ownerTribe is null ? null : SoldierTable.GetSoldier(config, ownerTribe, kind, 0)?.Entry;
            slots[kind].Enabled = true;
        }
    }

    /// <summary>
    /// +0x04 / +0x08: slot 0 trains the kind-0 (sword) soldier, slot 1 the kind-1 (bow) soldier. The base game's barracks trains its
    /// own two kinds (decision 5 of docs/remake/mod-api.md §4); a mod's kind is trained by the mod
    /// (<see cref="Garrisons.SpawnSoldier(Village.Building, int, int)"/>, or a production of its own).
    /// </summary>
    public IReadOnlyList<TrainingSlot> Slots => slots;

    /// <summary>
    /// +0x0c: the slot the last start chose; 1 from the constructor, so the first start tries slot 0.
    /// </summary>
    public int CurrentSlotIndex { get; private set; } = 1;

    /// <summary>
    /// +0x10: the promotion.
    /// </summary>
    public SoldierUpgrade Upgrade { get; }

    /// <summary>
    /// +0x30: the cost goods of the switched-on slots and of the switched-on promotion, summed (rebuilt by
    /// <see cref="RebuildGoodLists"/>).
    /// </summary>
    public Stock RequiredGoods { get; } = new();

    /// <summary>
    /// +0x4c: the cost goods of the switched-off parts.
    /// </summary>
    public Stock UnrequiredGoods { get; } = new();

    /// <summary>
    /// +0x68: a cycle runs (set by <see cref="StartNext"/>, cleared by <see cref="Finish"/>).
    /// </summary>
    public bool Running { get; private set; }

    /// <summary>
    /// <c>SoldierTraining::IsAnyEnabled</c> S 005668b0: a slot or the promotion is switched on. For a <c>casern</c> type this is
    /// what <c>Production::IsEnabled</c> S 00565580 answers instead of the production's own switch.
    /// </summary>
    public bool IsAnyEnabled => slots[0].Enabled || slots[1].Enabled || Upgrade.Enabled;

    /// <summary>
    /// <c>VillageSoldierTraining_CanStart</c> S 005668e0: slot 0 or slot 1 can start (<see cref="TrainingSlot.CanStart"/>), else
    /// the promotion can (<see cref="SoldierUpgrade.CanStart"/>; <paramref name="ownerTribe"/> is the current owner's tribe,
    /// <paramref name="locks"/> the current owner's job locks, set by map scripts).
    /// </summary>
    public bool CanStart(RegistryEntry? ownerTribe, JobLocks locks) =>
        slots[0].CanStart(building.InputStock, locks) || slots[1].CanStart(building.InputStock, locks)
        || Upgrade.CanStart(config, ownerTribe, building.InputStock, building.OutputStock, locks);

    /// <summary>
    /// <c>VillageSoldierTraining_StartNext</c> S 00566920 (from <c>StartProductionCycle</c> S 005657c0): the slot index advances
    /// (<c>(index + 1) mod 2</c>) up to two times until a slot can start; that slot starts
    /// (<see cref="TrainingSlot.Start"/>). Independently, a promotion that can start becomes due. Then the cycle runs. So one
    /// cycle can train one soldier and promote one.
    /// </summary>
    public void StartNext(RegistryEntry? ownerTribe, JobLocks locks)
    {
        for (int tries = 0; ; )
        {
            CurrentSlotIndex = (CurrentSlotIndex + 1) % slots.Length;
            var slot = slots[CurrentSlotIndex];
            if (slot.CanStart(building.InputStock, locks))
            {
                slot.Start(building.InputStock, building.Requests);
                break;
            }
            if (++tries > 1) break;
        }
        if (Upgrade.CanStart(config, ownerTribe, building.InputStock, building.OutputStock, locks)) Upgrade.Active = true;
        Running = true;
    }

    /// <summary>
    /// <c>VillageSoldierTraining_Finish</c> S 00566990 (from <c>OnProductionFinished</c> S 00565f80): every running slot
    /// finishes (<see cref="TrainingSlot.Finish"/>), in slot order, each soldier trained announced (<see cref="SoldierTrained"/>);
    /// a due promotion finishes (<see cref="SoldierUpgrade.Finish"/>, from the first level <paramref name="upgrade"/> gives, in
    /// the order <paramref name="order"/> gives), the soldier it made announced (<see cref="SoldierPromoted"/>); the cycle stops.
    /// <paramref name="produced"/> receives each soldier good made, for the owner's statistics.
    /// </summary>
    public void Finish(RegistryEntry? ownerTribe, ISoldierUpgradeRule upgrade, IPromotionOrderRule order, Action<RegistryEntry> produced)
    {
        foreach (var slot in slots)
            if (slot.Running && slot.Finish(building.OutputStock, produced) is { } trained)
                Emit(new SoldierTrained(building.Id, building.Owner, trained));
        if (Upgrade.Active
            && Upgrade.Finish(config, ownerTribe, building.InputStock, building.OutputStock, building.Requests, produced, upgrade, order,
                building.Owner) is { } promoted)
            Emit(new SoldierPromoted(building.Id, building.Owner, promoted.From, promoted.To));
        Running = false;
    }

    /// <summary>
    /// A training slot given the soldier good it trains and switched on (<c>SoldierTrainingSlot::SetGoodIdAndEnable</c>
    /// S 00569c70), then the requests resynchronised (<see cref="UpdateInputRequests"/>, S 00566ba0), announced with
    /// <see cref="TrainingChanged"/> and <see cref="BuildingStockChanged"/> as the switches are
    /// (<see cref="VillageSystem.SetTrainingSlot"/>). A slot without a good (null) never starts.
    /// <para>
    /// A remake addition built from the original's steps: the original gives a slot its good only when the training is made
    /// (<c>SoldierTraining::ctor</c> S 00566740: the owner tribe's level-0 soldier of the slot's kind). Two steps are the
    /// remake's own, since the original never meets the case: a good of the old cost list that no part requires any more is
    /// treated as a switched-off part's (its requests cancelled, its units moved from the input to the output stock, as
    /// <see cref="UpdateInputRequests"/> does for those), and a cycle of the slot that runs finishes with the new good.
    /// </para>
    /// </summary>
    /// <param name="slot">The slot: 0 trains the sword, 1 the bow.</param>
    /// <param name="good">A good of the registry's good kind, or null.</param>
    [ModApi]
    public void SetSlotGood(int slot, RegistryEntry? good)
    {
        if ((uint)slot >= (uint)slots.Length) throw new ArgumentOutOfRangeException(nameof(slot), slot, "a training slot is 0 or 1");
        if (good is not null && good.Definition is not GoodDef)
            throw new ArgumentException($"{good.Kind.Name}:{good.Key} is not a good", nameof(good));
        var oldCosts = slots[slot].Costs;
        slots[slot].Good = good;
        slots[slot].Enabled = true;
        UpdateInputRequests();
        foreach (var entry in oldCosts)
        {
            if (GoodLists.GoodOf(entry) is not { } old || RequiredGoods.HasGood(old)) continue;
            building.Requests.CancelAll(old);
            building.InputStock.TransferEntry(building.OutputStock, old, building.InputStock.GetCount(old));
        }
        Emit(new TrainingChanged(building.Id));
        Emit(new BuildingStockChanged(building.Id));
    }

    /// <summary>
    /// An event of the training, emitted to its building's world (none for a building outside a village).
    /// </summary>
    void Emit(SimEvent e) => building.Village?.World.Emit(e);

    /// <summary>
    /// <c>SoldierTraining::SetSlotEnabled</c> S 00566db0: the slot switched, then <see cref="UpdateInputRequests"/>. The original
    /// indexes the slot unchecked; the commands refuse other indices (<see cref="ToggleCasernTraining"/>, a
    /// [deviation: crash]).
    /// </summary>
    public void SetSlotEnabled(int index, bool enabled)
    {
        slots[index].Enabled = enabled;
        UpdateInputRequests();
    }

    /// <summary>
    /// <c>SoldierTraining::SetUpgradeEnabled</c> S 00566dd0: the promotion switched, then <see cref="UpdateInputRequests"/>.
    /// </summary>
    public void SetUpgradeEnabled(bool enabled)
    {
        Upgrade.Enabled = enabled;
        UpdateInputRequests();
    }

    /// <summary>
    /// <c>VillageSoldierTraining_RebuildGoodLists</c> S 00566840: both lists emptied; the cost list of each slot, in slot order,
    /// added to <see cref="RequiredGoods"/> when the slot is on, else to <see cref="UnrequiredGoods"/>; then the promotion's cost
    /// the same way.
    /// [decision: closed — a step of the training's switches and slot goods (SetSlotGood, VillageSystem.SetTrainingSlot), which a mod calls]
    /// </summary>
    void RebuildGoodLists()
    {
        RequiredGoods.Clear();
        UnrequiredGoods.Clear();
        foreach (var slot in slots) (slot.Enabled ? RequiredGoods : UnrequiredGoods).AddList(slot.Costs);
        (Upgrade.Enabled ? RequiredGoods : UnrequiredGoods).AddList(Upgrade.Cost);
    }

    /// <summary>
    /// <c>VillageSoldierTraining_UpdateInputRequests</c> S 00566ba0, read 2026-10-16. It runs when a part is switched, and for a
    /// <c>casern</c> type in place of <c>Production::RequestAllInputs</c> (the first-occupancy latch, the production switched
    /// on):
    /// <list type="number">
    /// <item><description>the lists rebuilt (<see cref="RebuildGoodLists"/>);</description></item>
    /// <item><description>for every good of <see cref="RequiredGoods"/> in ascending (signed) good order: every unit of it in
    /// the output stock moves to the input stock (<c>Stock::TransferEntry</c>), then it is requested up to
    /// <c>GetHpScaledStockLimit × its amount in the list</c> (<c>RequestMissingInput</c> S 005654f0);</description></item>
    /// <item><description>for every good of <see cref="UnrequiredGoods"/> that is not also required: all its requests are
    /// cancelled, served or not, in filing order (<c>NeedGoods::CancelAllRequestsOfGood</c> S 0064e6d0), and every unit of it
    /// in the input stock moves to the output stock.</description></item>
    /// </list>
    /// </summary>
    public void UpdateInputRequests()
    {
        RebuildGoodLists();
        int limit = ProductionRules.HpScaledStockLimit(building.Definition, building.Hitpoints);
        foreach (var (good, amount) in RequiredGoods.Entries.ToArray())
        {
            building.OutputStock.TransferEntry(building.InputStock, good, building.OutputStock.GetCount(good));
            ProductionRules.RequestMissingInput(good, limit * amount, building.InputStock, building.Requests);
        }
        foreach (var (good, _) in UnrequiredGoods.Entries.ToArray())
        {
            if (RequiredGoods.HasGood(good)) continue;
            building.Requests.CancelAll(good);
            building.InputStock.TransferEntry(building.OutputStock, good, building.InputStock.GetCount(good));
        }
    }
}

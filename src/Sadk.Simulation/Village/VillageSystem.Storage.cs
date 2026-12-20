using Sadk.Engine;
using Core.Game.Settlers;
using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// Storage buildings and barracks (village-buildings.md §2.7, §3.10, §3.11): the good flags, the stock keeping of the ordering
/// component (S 00563f40, S 00563cc0), the settlers stored as goods (SettlerSpawn) and the carriers a store sends out.
/// </para>
/// </remarks>
public sealed partial class VillageSystem
{
    /// <summary>
    /// <c>GoodFlags</c> key redirect (S 00562e40, test S 00556020): a good with a positive amount in the cost list of the owner
    /// tribe's second carrier good (<c>tp_setSecondCarrierId</c>) is looked up as that carrier good.
    /// </summary>
    public RegistryEntry GoodFlagKey(Building b, RegistryEntry good)
    {
        if (OwnerTribeDef(b)?.SecondCarrier?.Entry is { Definition: GoodDef carrier } second)
        {
            var costs = carrier.Costs;                          // by index: the list's enumerator is an interface's, boxed
            for (int i = 0; i < costs.Count; i++)
                if (costs[i].Amount > 0 && ReferenceEquals(costs[i].Good?.Entry, good)) return second;
        }
        return good;
    }

    /// <summary>
    /// Whether the building's flag for the good is enabled (<c>GoodFlags::IsEnabled</c>, after the redirect).
    /// </summary>
    [ModApi]
    public bool IsGoodFlagEnabled(Building b, RegistryEntry good) => b.GoodFlags.GetValueOrDefault(GoodFlagKey(b, good));

    /// <summary>
    /// <c>GoodFlags::Toggle</c> S 00557630 (command 0x2001e, S 007817f0): a good without an entry or with a disabled one becomes
    /// enabled, an enabled one disabled; switching off runs the stock keeping at once.
    /// </summary>
    [ModApi]
    public void ToggleGoodFlag(Building b, RegistryEntry good)
    {
        var key = GoodFlagKey(b, good);
        bool enabled = !b.GoodFlags.GetValueOrDefault(key);
        b.GoodFlags[key] = enabled;
        World.Emit(new GoodFlagChanged(b.Id, key, enabled));
        if (!enabled) KeepStock(b);
    }

    /// <summary>
    /// The ordering component's update (S 00563f40) for a <c>depot</c> or <c>casern</c> type: once the building's own
    /// construction is done, when <c>(tick + unique id) mod 30 == 0</c>, <see cref="KeepStock"/>.
    /// [decision: closed — a step of Building::Update in the village's tick; the keeping itself is KeepStock]
    /// </summary>
    void UpdateStockKeeping(Building b)
    {
        if (b.Finished && BuildingTimings.IsStockKeepingTick(World.Tick, Unique(b), GameConfig.Buildings.StockKeepingPeriod)) KeepStock(b);
    }

    /// <summary>
    /// The stock keeping (S 00563cc0) over the good flags in ascending good id: a disabled ware cancels one unassigned request,
    /// a disabled settler good every open order of the building for it; an enabled ware files one request when none is
    /// unassigned, an enabled settler good one order when the building has none for it.
    /// </summary>
    public void KeepStock(Building b)
    {
        // the flags as they were at the start (the loop's orders may change them), in a list of the system's; a nested call
        // (a rule that keeps stock from inside) takes a list of its own
        var flags = keepStockFlags ?? new List<KeyValuePair<RegistryEntry, bool>>();
        keepStockFlags = null;
        if (b.GoodFlags.Count > 0)
            foreach (var flag in b.GoodFlags) flags.Add(flag);
        try
        {
            foreach (var (good, enabled) in flags) KeepStockOf(b, good, enabled);
        }
        finally
        {
            flags.Clear();
            keepStockFlags = flags;
        }
    }

    List<KeyValuePair<RegistryEntry, bool>>? keepStockFlags = new();

    void KeepStockOf(Building b, RegistryEntry good, bool enabled)
    {
        bool ware = good.Definition is GoodDef { Type: GoodType.Ware };
        if (!enabled)
        {
            if (ware) b.Requests.CancelUnassigned(good);
            else CancelOrdersForGood(b, good);
        }
        else if (ware)
        {
            if (b.Requests.CountUnassigned(good) == 0) b.Requests.AddRequest(good);
        }
        else if (!b.HasOrderFor(good)) CreateBuildingOrder(b, good);
    }

    /// <summary>
    /// <c>SettlerSpawn::CanAcceptSettler</c> S 00564520: barracks accept soldiers; a barracks that is not also a depot and a
    /// territory building accepts nothing else; otherwise a type with <c>spawn</c> accepts any settler but a soldier.
    /// </summary>
    public bool CanAcceptSettler(Building b, RegistryEntry settlerGood)
    {
        var d = b.Definition;
        bool soldier = settlerGood.Definition is GoodDef { SettlerType: SettlerType.Soldier };
        if (d.Military.Casern)
        {
            if (soldier) return true;
            if (!(d.Depot && d.Military.TerritoryBuilding)) return false;
        }
        return d.Spawn && !soldier;
    }

    /// <summary>
    /// <c>SettlerSpawn::OnSettlerEntered</c> S 00564eb0: nothing for a settler good with an empty cost list; a soldier becomes
    /// one unit of its own good in the output stock (its hit points remembered with the military); any other settler gives
    /// back its cost goods.
    /// </summary>
    public void OnSettlerEntered(Building b, RegistryEntry settlerGood) => OnSettlerEntered(b, settlerGood, null);

    /// <summary>
    /// <c>SettlerSpawn::OnSettlerEntered</c> S 00564eb0 with the settler: a soldier's life points below its health are remembered
    /// (<c>RememberSettlerValue</c> S 00564c40).
    /// </summary>
    public void OnSettlerEntered(Building b, RegistryEntry settlerGood, Settler? settler)
    {
        if (settlerGood.Definition is not GoodDef def || def.Costs.Count == 0) return;
        if (def.SettlerType == SettlerType.Soldier)
        {
            b.OutputStock.AddOne(settlerGood);
            if (settler is Soldier soldier) RememberSoldierValue(b, soldier);
        }
        else b.OutputStock.AddList(def.Costs);
        World.Emit(new BuildingStockChanged(b.Id));
    }

    /// <summary>
    /// <c>SettlerSpawn::SpawnCarrier</c> S 005644f0 (also the transport's <c>SpawnCarrierWithPackage</c> S 0064d020): the good
    /// taken from the output stock (<c>ConsumeSettlerGood</c>, the spawn cooldown set), then the carrier made at the entrance;
    /// its id, none without a settler system.
    /// </summary>
    public EntityId SpawnCarrier(Building b, RegistryEntry carrierGood) => SpawnSettlerOfGood(b, carrierGood);
}

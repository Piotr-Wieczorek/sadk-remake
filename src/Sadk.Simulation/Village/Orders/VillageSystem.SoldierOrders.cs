using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village.Orders;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The soldier side of the settler orders (village-buildings.md §2.6, §3.11, §3.12; military.md §3.2, §3.3), read in Ghidra
/// 2026-10-16: the slot orders (MilitaryOrderSlot::CreateSoldierOrder S 00568970), the soldier branches of the supplier search
/// (OrderSystem_FindSupplierBuilding S 00562280, FindNearestSupplierWithAnyGood S 00558330, the acceptable goods S 005619d0), the
/// supply test (S 00562440, S 005643c0), the soldier spawn (SpawnSoldierForOrder S 00565020, TakeSettlerValue S 00564c90), the
/// stored soldiers' memory (RememberSettlerValue S 00564c40, SettlerSpawn::Update S 00564780, HasHealthySettler S 005648d0).
/// </para>
/// </remarks>
public sealed partial class VillageSystem
{
    MilitarySystem? MilitarySys { get; set; }

    /// <summary>
    /// A player message of the military (type 1) with the building type's name, at the building's anchor.
    /// </summary>
    public void PostMilitaryMessage(int player, string key, Building b, bool refresh = false)
    {
        if (PlayerTable.IsSlot(player)) PostMessage(player, key, 1, b, refresh);
    }

    /// <summary>
    /// A player message of the military (type 1) with the building type's name, at another cell (the catapult's hit messages,
    /// S 0055e080).
    /// </summary>
    public void PostMilitaryMessage(int player, string key, Building b, MapPos cell, bool refresh = false)
    {
        if (PlayerTable.IsSlot(player))
            World.Emit(new MessagePosted(player, key, 1, cell) { Args = new[] { b.Definition.Name }, Refresh = refresh });
    }

    /// <summary>
    /// <c>OrderContainer::CancelAllOrders</c> S 0055bc10, for the military's kind toggle.
    /// </summary>
    public void CancelAllOrdersOf(Building b) => CancelAllOrders(b);

    /// <summary>
    /// <c>MilitaryOrderSlot::CreateSoldierOrder</c> S 00568970 → <c>OrderLink_LinkMilitarySlotSoldier</c> S 0053d2f0: a new order
    /// whose slot record holds the building and the old soldier; indexed under its category (1 also under 2).
    /// </summary>
    public SettlerOrder CreateSlotOrder(Building b, int slot, EntityId oldSoldier, RegistryEntry good)
    {
        var o = new SettlerOrder(World.Ids.NewId(), good, World.Tick) { SoldierSlot = slot, SlotBuilding = b, SlotSoldier = oldSoldier };
        orders.Add(o);
        IndexOrder(o, b.Owner);
        Announce(o);
        return o;
    }

    static bool IsSoldierGood(RegistryEntry good) => good.Definition is GoodDef { Type: GoodType.Settler, SettlerType: SettlerType.Soldier };

    /// <summary>
    /// <c>OrderSystem_GetAcceptableSoldierGoods(tribe, good, category)</c> S 005619d0: a promotion's category
    /// (<see cref="OrderCategory.PromotionZone"/>, the original's 1 and 2) the same kind from the requested level up to the
    /// maximum, a replacement's (<see cref="OrderCategory.Replacement"/>, 5) exactly the good, an expedition's
    /// (<see cref="OrderCategory.EverySoldierKind"/>, 6) every soldier of both kinds (of every kind of the military table), any other
    /// the tribe's soldiers of the
    /// good's kind. Into <paramref name="into"/>, emptied first: a list of the caller's own, which it keeps between calls (the
    /// orders ask every tick).
    /// [decision: closed — a step of the soldier supplier search under FindSupplierOriginal, which a mod calls]
    /// </summary>
    void AcceptableSoldierGoods(List<RegistryEntry> into, RegistryEntry? tribe, RegistryEntry good, OrderCategory category)
    {
        into.Clear();
        if (tribe is null || good.Definition is not GoodDef def) return;
        var config = MilitaryConfig;
        int kind = def.Soldier.Kind;
        if (category.PromotionZone != 0)
        {
            int max = SoldierTable.GetMaxSoldierLevel(config, tribe, kind);
            for (int level = SoldierTable.FindSoldierLevel(config, tribe, good); level >= 0 && level <= max; level++)
                if (SoldierTable.GetSoldier(config, tribe, kind, level)?.Entry is { } g) into.Add(g);
        }
        else if (category.Replacement) into.Add(good);
        else if (category.EverySoldierKind)
        {
            for (int k = 0; k < SoldierTable.KindCount(config); k++) AddSoldiersOfKind(into, config, tribe, k);
        }
        else AddSoldiersOfKind(into, config, tribe, kind);
    }

    // the tribe's soldiers of a kind, level 0 up to its maximum (SoldierLevelRange S 005703d0, ascending)
    // [decision: closed — a step of the soldier supplier search under FindSupplierOriginal, which a mod calls]
    static void AddSoldiersOfKind(List<RegistryEntry> into, MilitaryConfigDef config, RegistryEntry tribe, int kind)
    {
        int max = SoldierTable.GetMaxSoldierLevel(config, tribe, kind);
        for (int level = 0; level <= max; level++)
            if (SoldierTable.GetSoldier(config, tribe, kind, level)?.Entry is { } g) into.Add(g);
    }

    // the scratch lists of the acceptable soldier goods: the supplier search's and the supply test's (each grows with the
    // tribe's soldier levels)
    readonly List<RegistryEntry> supplierSoldierGoods = new(), supplySoldierGoods = new();

    /// <summary>
    /// The soldier branch of <c>OrderSystem_FindSupplierBuilding</c> S 00562280: categories other than a store's
    /// (<see cref="OrderCategory.Restock"/>, the original's 3) the nearest finished barracks (casern list) in the walking net
    /// holding an acceptable good (a replacement's, <see cref="OrderCategory.Replacement"/>, the original's 5, also a healthy
    /// one), a replacement's then rejected unless the flag path cost is below <c>mi_setHealthExchangeDistance</c>; a store's the
    /// nearest barracks holding the good whose good flag is off.
    /// [decision: closed — the soldier branch of FindSupplierOriginal, which a mod calls]
    /// </summary>
    Building? FindSoldierSupplier(int player, RegistryEntry good, MapPos pos, OrderCategory category)
    {
        if (!World.TryGetSystem<StreetNetSystem>(out var net) || net.FindFlagAt(player, pos) is not { } from) return null;
        var tribe = PlayerTable.IsSlot(player) ? World.System<PlayerTable>()[player].Tribe : null;
        Building? best = null;
        int bestCost = -1;
        var acceptable = supplierSoldierGoods;
        if (category.Restock)
        {
            acceptable.Clear();
            acceptable.Add(good);
        }
        else AcceptableSoldierGoods(acceptable, tribe, good, category);
        foreach (var b in casernBuildings)
        {
            if (!b.Finished || EntranceFlagOf(b) is not { } to || to.NetContinent(1) != from.NetContinent(1)) continue;
            bool has = false;
            foreach (var g in acceptable)
            {
                if (category.Restock && b.GoodFlags.GetValueOrDefault(GoodFlagKey(b, g))) continue;
                if (b.OutputStock.HasGood(g) && (!category.Replacement || HasHealthySettler(b, g)))
                {
                    has = true;
                    break;
                }
            }
            if (!has) continue;
            int cost = FlagPathCost(from, to, 1);
            if (cost < bestCost || bestCost == -1) (best, bestCost) = (b, cost);
        }
        if (best is null || !category.Replacement) return best;
        return EntranceFlagOf(best) is { } bf && FlagPathCost(from, bf, 1) < MilitaryConfig.HealthExchangeDistance ? best : null;
    }

    /// <summary>
    /// <c>SettlerSpawn::HasHealthySettler</c> S 005648d0: no remembered values for the good, or more units than values.
    /// </summary>
    public static bool HasHealthySettler(Building b, RegistryEntry good)
    {
        int count = b.OutputStock.GetCount(good);
        if (!b.WoundedMemory.TryGetValue(good, out var values)) return true;
        return values.Count < count;
    }

    /// <summary>
    /// <c>SettlerSpawn::SpawnSoldierForOrder(kind)</c> S 00565020: the highest level of the kind the stock holds (levels max..0)
    /// that the ordering building's garrison policy accepts (<c>IGarrisonPolicy.Accepts</c>; the original's accepts every one),
    /// taken from the stock (<c>ConsumeSettlerGood</c>), the soldier made at the entrance (state 1, not leaving) and given the
    /// highest remembered value when the stock now holds fewer units than values (<c>TakeSettlerValue</c> S 00564c90, through
    /// <c>Livepoints::Damage</c>).
    /// [decision: closed — the soldier branch of SpawnSettlerForOrderOriginal, which a mod calls; a stocked soldier is released by SpawnStockedSoldier]
    /// </summary>
    EntityId SpawnSoldierForOrder(Building supplier, SettlerOrder order, int kind)
    {
        if (OwnerTribe(supplier) is not { } tribe) return EntityId.None;
        RegistryEntry? good = null;
        var orderer = order.SlotBuilding ?? order.Building;
        var (policy, context) = orderer is not null && MilitarySys is { } military ? military.Garrisons.PolicyOf(orderer) : default;
        foreach (int level in SoldierTable.LevelRange(MilitaryConfig, tribe, kind, false))
            if (SoldierTable.GetSoldier(MilitaryConfig, tribe, kind, level)?.Entry is { } g && supplier.OutputStock.HasGood(g)
                && (policy?.Accepts(context, order, g) ?? true))
            {
                good = g;
                break;
            }
        return good is null ? EntityId.None : SpawnStockedSoldier(supplier, good)?.Id ?? EntityId.None;
    }

    /// <summary>
    /// A stocked soldier released: the good consumed, the soldier made at the entrance, its remembered value restored.
    /// </summary>
    public Soldier? SpawnStockedSoldier(Building b, RegistryEntry good)
    {
        ConsumeSettlerGood(b, good);
        if (SettlerSys?.CreateSettler(b.Owner, b.Entrance, good, false) is not Soldier s) return null;
        int own = s.HitPoints;
        s.Damage(own - TakeSettlerValue(b, s));
        return s;
    }

    // SettlerSpawn::TakeSettlerValue S 00564c90
    // [decision: closed — one side of the stocked soldiers' remembered values, under SpawnStockedSoldier]
    static int TakeSettlerValue(Building b, Soldier s)
    {
        if (!b.WoundedMemory.TryGetValue(s.Profession, out var values) || b.OutputStock.GetCount(s.Profession) >= values.Count) return s.HitPoints;
        int bestIndex = 0;
        for (int i = 1; i < values.Count; i++)
            if (values[bestIndex] < values[i]) bestIndex = i;
        int value = values[bestIndex];
        if (value <= 0) return s.HitPoints;
        values.RemoveAt(bestIndex);
        return value;
    }

    /// <summary>
    /// <c>SettlerSpawn::RememberSettlerValue</c> S 00564c40: a soldier entering below its health has its life points remembered.
    /// [decision: closed — one side of the stocked soldiers' remembered values, under the store's intake]
    /// </summary>
    static void RememberSoldierValue(Building b, Soldier s)
    {
        if (s.HitPoints == s.MaxHealth) return;
        if (!b.WoundedMemory.TryGetValue(s.Profession, out var values)) b.WoundedMemory[s.Profession] = values = new List<int>();
        values.Add(s.HitPoints);
    }

    /// <summary>
    /// The healing of <c>SettlerSpawn::Update</c> S 00564780: past <c>mi_setRegenerationRate</c> every remembered value grows by one,
    /// a value reaching the good's health is forgotten, and the timer restarts.
    /// [decision: closed — a step of the settler spawn's update in the village's tick]
    /// </summary>
    void HealStoredSoldiers(Building b)
    {
        if (b.RegenTimer <= MilitaryConfig.RegenerationRate) return;
        if (b.WoundedMemory.Count == 0)                     // no walk: a sorted dictionary's enumerator is an allocation
        {
            b.RegenTimer = 0;
            return;
        }
        foreach (var (good, values) in b.WoundedMemory)
        {
            int health = (good.Definition as GoodDef)?.Soldier.Health ?? 0;
            for (int i = 0; i < values.Count;)
            {
                values[i]++;
                if (values[i] < health) i++;
                else values.RemoveAt(i);
            }
        }
        b.RegenTimer = 0;
    }

    /// <summary>
    /// <c>OrderSystem::GetSupplyStatus</c> S 00562820 as the military asks it (<c>Military::Update</c> S 005609b0 at 00560b61): the
    /// owner, the good, the cell one step in direction 1 from the building's cell (<c>MapPos_StepDir1</c> S 0052d8e0, the door
    /// flag's cell); see <see cref="GetSupplyStatus(int, RegistryEntry, MapPos)"/>.
    /// </summary>
    public int GetSupplyStatus(Building b, RegistryEntry good) => GetSupplyStatus(b.Owner, good, HexGrid.Step(b.Cell, 1));

    /// <summary>
    /// <c>OrderIterator</c>'s choice for a promotion's category (<c>VillageOrderBucket_SelectLeastLoadedSoldierOrder</c>
    /// S 00569290): among the orders at the node's walking net whose slot building is in the category's zone
    /// (<see cref="OrderCategory.PromotionZone"/>: 2 for the original's category 1, 1 for its 2), each slot 0
    /// first accumulates its load weight (<c>(1 / A²) / open orders</c>, skipped while A is −1, S 00568910); the highest weight
    /// wins (strictly), and its weight is reset to 0.
    /// </summary>
    public SettlerOrder? SelectPromotionOrderOriginal(IReadOnlyList<SettlerOrder> candidates, Flag node, OrderCategory category)
    {
        int zone = category.PromotionZone;
        SettlerOrder? best = null;
        float bestWeight = 0f;
        foreach (var o in candidates)
        {
            if (o.SlotBuilding is not { } b || TargetFlag(o) is not { } f || f.NetContinent(1) != node.NetContinent(1)) continue;
            if (Garrisons.ProximityZoneA(b) != zone) continue;
            var slot = b.Military.Slots[0];
            int a = b.Military.EnemyDistanceA;
            if (a != -1) slot.LoadWeight += 1f / (a * a) / slot.Orders.Count;
            if (best is null || slot.LoadWeight > bestWeight) (best, bestWeight) = (o, slot.LoadWeight);
        }
        if (best?.SlotBuilding is { } winner) winner.Military.Slots[0].LoadWeight = 0f;
        return best;
    }

    /// <summary>
    /// <c>OrderSystem::Update</c> S 005626c0 without a supplier, a category that releases the unsupplied
    /// (<see cref="OrderCategory.ReleasesUnsupplied"/>, the original's 4) only: an order is selected for the node and, when its
    /// building's cooldown is 0, the waiting wrong-kind soldier (<c>order+0x100</c>) is released (<c>Military::ReleaseSoldier</c>
    /// S 0055fc40, cooldown 10).
    /// [decision: closed — a step of the order system's tick, for a category that releases the unsupplied]
    /// </summary>
    void ReleaseUnsuppliedExchange(OrderEntry entry, Flag node, OrderCategory category)
    {
        if (OrderService.Select(new OrderContext(this, node.Owner, entry.Good, category), entry.Orders, node) is not { SlotBuilding: { } b } order || b.Military.CooldownTicks != 0) return;
        if (MilitarySys is { } military && military.SoldierById(order.SlotSoldier) is { } old) military.Garrisons.ReleaseSoldier(b, old);
    }

    /// <summary>
    /// <c>Soldiers::CountPresentSoldiers</c> above 0 (<c>Building::IsOccupied</c> S 0055c400): a garrison soldier stands in the
    /// building.
    /// </summary>
    public bool HasPresentSoldier(Building b)
    {
        if (MilitarySys is not { } military) return false;
        // by index: the buildings' render inputs ask after every tick (no closure, no enumerator)
        var garrison = b.Military.Garrison;
        for (int i = 0; i < garrison.Count; i++)
            if (military.SoldierById(garrison[i]) is { } s && military.Garrisons.IsPresentInBuilding(s, true)) return true;
        return false;
    }

    /// <summary>
    /// <c>Player_CountStockedSoldiersOfClass</c> S 005324d0: the player's stock of the kind's soldier goods over all levels.
    /// </summary>
    public int CountStockedSoldiersOfKind(int player, int kind)
    {
        if (!PlayerTable.IsSlot(player) || World.System<PlayerTable>()[player] is not { Tribe: { } tribe } p) return 0;
        int total = 0;
        foreach (int level in SoldierTable.LevelRange(MilitaryConfig, tribe, kind, false))
            if (SoldierTable.GetSoldier(MilitaryConfig, tribe, kind, level)?.Entry is { Id: var id }) total += p.Stock.CountOf(id);
        return total;
    }
}

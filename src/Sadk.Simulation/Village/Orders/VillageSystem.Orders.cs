using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village.Orders;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The settler order system (NVillage::OrderSystem, VillageSystem+0xb8; village-buildings.md §2.6, §3.12), read in Ghidra
/// 2026-10-16: CreateOrder S 00562940, Order::ctor S 00568b80, Update S 005626c0, FindSupplierBuilding S 00562280,
/// BuildingList_FindNearestConnectedWithGood S 00557da0, FindNearestSupplierWithAllGoods S 00558510, CanBuildingSupply S
/// 00562440, SpawnSettlerForOrder S 005624f0, SpawnSettlerOfGood S 00564e00, ConsumeSettlerGood S 00564360, AssignOrderToSettler
/// S 00562580, LinkSettlerToDestination S 00561e20. Soldier goods (categories 1, 2, 4, 5 and the soldier branches of the supplier
/// search) and ships (category 6) come with the military and the navy. The categories are a kind (<see cref="OrderCategory"/>):
/// their flags, not their numbers, decide.
/// </para>
/// </remarks>
public sealed partial class VillageSystem
{
    readonly List<SettlerOrder> orders = new();
    OrderCategory[]? categories;
    List<OrderEntry>[,]? orderIndex;

    /// <summary>
    /// One bucket entry of the order index (<c>ai::village::OrderIndex</c>, S 0055fa90): a good and its open orders, in order of
    /// first use; an emptied entry keeps its place.
    /// </summary>
    sealed class OrderEntry(RegistryEntry good)
    {
        public RegistryEntry Good { get; } = good;
        public List<SettlerOrder> Orders { get; } = new();
    }

    // the order index (S 00568620): per player 0..7 a bucket per category, in the categories' order
    List<OrderEntry>[,] OrderIndex => orderIndex ??= NewOrderIndex(CategoryTable.Length);

    static List<OrderEntry>[,] NewOrderIndex(int categories)
    {
        var index = new List<OrderEntry>[8, categories];
        for (int p = 0; p < 8; p++)
            for (int c = 0; c < categories; c++) index[p, c] = new();
        return index;
    }

    // the entry of a good in a bucket, or null (a loop: a predicate capturing the good would be an allocation per call)
    static OrderEntry? EntryOf(List<OrderEntry> entries, RegistryEntry good)
    {
        foreach (var e in entries)
            if (ReferenceEquals(e.Good, good)) return e;
        return null;
    }

    OrderCategory[] CategoryTable => categories ??= OrderCategory.Resolve(World.Named);

    /// <summary>
    /// The order categories of the match (<see cref="IOrderCategory"/>, resolved once): the base game's seven buckets of the
    /// order index (S 00568620, the original's numbers 0..6 as their places) and a mod's after them, in the order of their ids,
    /// which is the order they are served in.
    /// </summary>
    public IReadOnlyList<OrderCategory> Categories => CategoryTable;

    /// <summary>
    /// The category registered under <paramref name="name"/> (<see cref="OrderCategoryNames"/>, a mod's own), or null.
    /// </summary>
    public OrderCategory? CategoryNamed(string name) => Array.Find(CategoryTable, c => c.Name == name);

    /// <summary>
    /// The order's category: the mod's (<see cref="SettlerOrder.OwnCategory"/>), else the target's
    /// (<see cref="SettlerOrder.Category"/>, a base game's number, which is its place).
    /// </summary>
    public OrderCategory CategoryOf(SettlerOrder o) => o.OwnCategory ?? CategoryTable[o.Category];

    /// <summary>
    /// <c>OrderSystem+0x0c</c>: every open order in creation order.
    /// </summary>
    public IReadOnlyList<SettlerOrder> Orders => orders;

    /// <summary>
    /// <c>OrderSystem::CreateOrder(good)</c> S 00562940 with <c>OrderLink_LinkBuilding</c>: a new order (its id drawn by
    /// <c>Order::ctor</c>) appended to the order vector, linked to the building (its order container and the index).
    /// </summary>
    public SettlerOrder CreateBuildingOrder(Building b, RegistryEntry good) => CreateBuildingOrder(b, good, null);

    /// <summary>
    /// <see cref="CreateBuildingOrder(Building, RegistryEntry)"/> under a category of the match's (<see cref="Categories"/>,
    /// a mod's own, <see cref="SettlerOrder.OwnCategory"/>); null: the building's own (<see cref="SettlerOrder.Category"/>).
    /// </summary>
    /// <exception cref="ArgumentException">the category is not one of this match's</exception>
    [ModApi(Since = "0.4")]
    public SettlerOrder CreateBuildingOrder(Building b, RegistryEntry good, OrderCategory? category)
    {
        if (category is not null && Array.IndexOf(CategoryTable, category) < 0)
            throw new ArgumentException($"the order category {category} is not one of this match's", nameof(category));
        var o = new SettlerOrder(World.Ids.NewId(), good, World.Tick) { OwnCategory = category };
        orders.Add(o);
        o.Building = b;
        b.Orders.Add(o);
        IndexOrder(o, b.Owner);
        Announce(o);
        return o;
    }

    /// <summary>
    /// <c>OrderSystem::CreateOrder(good)</c> linked to a street (<c>Street::Update</c> S 00668e10: a carrier for the street): the
    /// order's target flag is the street's flag (<c>street +0x38</c>), which the caller names; it is indexed for the flag's
    /// owner. On arrival the carrier is linked to the street (<c>StreetLink_LinkCarrierSlot98</c> when the first slot is taken,
    /// else <c>StreetLink_LinkCarrierSlot78</c>).
    /// </summary>
    public SettlerOrder CreateStreetOrder(EntityId street, Flag streetFlag, RegistryEntry good)
    {
        var o = new SettlerOrder(World.Ids.NewId(), good, World.Tick) { Street = street, StreetFlag = streetFlag.Id };
        orders.Add(o);
        IndexOrder(o, streetFlag.Owner);
        Announce(o);
        return o;
    }

    // a new order announced (not one a save brings back)
    void Announce(SettlerOrder o) => World.Emit(new SettlerOrderCreated(o.Id, o.Good, o.IndexCategory?.Id ?? -1));

    void IndexOrder(SettlerOrder o, int player)
    {
        if (player is < 0 or >= 8) return;
        var category = CategoryOf(o);
        AddToBucket(o, player, category);
        if (category.AlsoIndexedUnder is { } also) AddToBucket(o, player, also);
        o.IndexPlayer = player;
        o.IndexCategory = category;
    }

    // an order of a category that is also indexed under another (the original's 1 under 2, village-buildings.md §2.6) is
    // registered in both buckets
    void AddToBucket(SettlerOrder o, int player, OrderCategory category)
    {
        var entries = OrderIndex[player, category.Index];
        var entry = EntryOf(entries, o.Good);
        if (entry is null) entries.Add(entry = new OrderEntry(o.Good));
        entry.Orders.Add(o);
    }

    /// <summary>
    /// <c>OrderSystem::RemoveOrder(unique)</c> S 00562140 with the order's destructor S 00568c40: unlinked from its target
    /// (the building's container) and the index, erased from the vector. The index entry is found under the category the
    /// order was registered with.
    /// </summary>
    public void RemoveOrder(SettlerOrder o)
    {
        if (!orders.Remove(o)) return;
        if (o.UnservedMarks != 0)
        {
            o.UnservedMarks = 0;
            unservedOrders.Remove(o);
        }
        o.Building?.Orders.Remove(o);
        if (o.Street.IsValid) World.System<StreetNetSystem>().FindStreet(o.Street)?.Orders.Remove(o.Id);
        if (o.IndexPlayer >= 0 && o.IndexCategory is { } category)
        {
            EntryOf(OrderIndex[o.IndexPlayer, category.Index], o.Good)?.Orders.Remove(o);
            if (category.AlsoIndexedUnder is { } also) EntryOf(OrderIndex[o.IndexPlayer, also.Index], o.Good)?.Orders.Remove(o);
        }
        if (o.SoldierSlot >= 0) MilitarySys?.Garrisons.OnSlotOrderRemoved(o);
        if (o.Ship.IsValid && World.TryGetSystem<NavySystem>(out var navy)) navy.ShipById(o.Ship)?.ExpeditionOrders.Remove(o);
        o.Building = null;
        World.Emit(new SettlerOrderRemoved(o.Id, o.Good));
    }

    /// <summary>
    /// <c>OrderContainer::CancelAllOrders</c> S 0055bc10: every order of the building, last to first.
    /// </summary>
    public void CancelAllOrders(Building b)
    {
        for (int i = b.Orders.Count - 1; i >= 0; i--) RemoveOrder(b.Orders[i]);
    }

    /// <summary>
    /// <c>OrderContainer::CancelOrdersForGood</c> S 0055bcd0: every order of the building for the good, last to first.
    /// </summary>
    public void CancelOrdersForGood(Building b, RegistryEntry good)
    {
        for (int i = b.Orders.Count - 1; i >= 0; i--)
            if (ReferenceEquals(b.Orders[i].Good, good)) RemoveOrder(b.Orders[i]);
    }

    /// <summary>
    /// The order's target flag (S 00568e50): the linked flag; the requesting building's entrance flag; the linked street's
    /// flag; the slot building's entrance flag; the flag of the linked ship's harbour (ship +0x24 → +0x60 → harbour +0x38); null
    /// when none resolves.
    /// </summary>
    public Flag? TargetFlag(SettlerOrder o)
    {
        if (StreetNet is not { } net) return null;
        if (o.Flag.IsValid) return net.FlagById(o.Flag);
        if (o.Building is { } b) return net.FlagById(b.EntranceFlag);
        if (o.Street.IsValid) return net.FlagById(o.StreetFlag);
        if (o.SlotBuilding is { } slotBuilding) return net.FlagById(slotBuilding.EntranceFlag);
        if (o.Ship.IsValid && World.TryGetSystem<NavySystem>(out var navy)) return navy.HarbourFlagOf(o.Ship);
        return null;
    }

    /// <summary>
    /// <c>OrderSystem::Update</c> S 005626c0 (§3.12), its decisions asked of the match's settler orders (<see cref="OrderService"/>:
    /// the supplier, whether it can supply, the order, the spawn, the link), each served order announced
    /// (<see cref="SettlerOrderServed"/>): players 0..7, the categories in their order (<see cref="Categories"/>: the original's
    /// 0..6, a mod's after them; a bucket another category's orders are also indexed under is skipped once one of those was
    /// served in the player's pass, the original's 2 after 1), each bucket entry in creation order, and per
    /// entry its nodes: the target flags of its orders, one per goods network (net continent 0) in order of first occurrence
    /// (<c>OrderIterator::AddUniqueNode</c> S 005695b0). For each node: the supplier for the node's flag; when it can supply
    /// and its spawn cooldown is 0, an order of the entry is selected for the node, the supplier is searched again for that
    /// order's own flag, and when it can still supply it releases the settler, which is linked to the order's destination,
    /// and the order is deleted. The remake marks the orders of a node without a supplier (<see cref="SettlerOrder.IsUnserved"/>):
    /// an order's mark set is announced as <see cref="OrderUnserved"/>, cleared at the first visit that finds a supplier as
    /// <see cref="OrderSupplierFound"/>, each made while wanted; while the node's orders are all marked, or none is, a visit
    /// tests the node's summary and walks no order.
    /// [decision: closed — the order system's tick; its decisions are the piece village.orders (ISettlerOrders)]
    /// </summary>
    void UpdateOrders()
    {
        var service = OrderService;
        var table = CategoryTable;
        var index = OrderIndex;
        for (int player = 0; player < 8; player++)
        {
            OrderCategory? skipped = null;
            for (int c = 0; c < table.Length; c++)
            {
                var category = table[c];
                if (ReferenceEquals(category, skipped)) continue;
                var entries = index[player, c];
                for (int e = 0; e < entries.Count; e++)
                {
                    var entry = entries[e];
                    var nodes = Nodes(entry, category);
                    for (int k = 0; k < nodes.Count; k++)
                    {
                        var node = nodes[k];
                        var at = new OrderContext(this, node.Owner, entry.Good, category);
                        var supplier = service.FindSupplier(at, node.Cell);
                        if (supplier is null)
                        {
                            if ((orderNodeMarks[k] & NodeHasUnmarked) != 0) MarkUnserved(entry, node, category);
                            if (category.ReleasesUnsupplied) ReleaseUnsuppliedExchange(entry, node, category);
                            continue;
                        }
                        if ((orderNodeMarks[k] & NodeHasMarked) != 0) MarkSupplied(entry, node, category, supplier);
                        if (!service.CanSupply(at, supplier) || supplier.SpawnCooldown != 0) continue;
                        var order = service.Select(at, entry.Orders, node);
                        if (order is null || TargetFlag(order) is not { } flag) continue;
                        var to = at with { Player = flag.Owner };
                        supplier = service.FindSupplier(to, flag.Cell);
                        if (supplier is null || !service.CanSupply(to, supplier)) continue;
                        var settler = service.Spawn(to, supplier, order);
                        service.Deliver(to, settler, order);
                        World.Emit(new SettlerOrderServed(order.Id, order.Good, order.Building?.Id ?? EntityId.None, supplier.Id, settler));
                        RemoveOrder(order);
                        if (category.AlsoIndexedUnder is { } also) skipped = also;
                    }
                }
            }
        }
    }

    // the scratch list of Nodes, refilled for every entry (the orders are served every tick); it grows with the goods networks
    readonly List<Flag> orderNodes = new();
    // per node of orderNodes, whether some of its orders are marked unserved under the entry's category and whether some are not
    readonly List<byte> orderNodeMarks = new();
    const byte NodeHasMarked = 1, NodeHasUnmarked = 2;
    // the networks of orderNodes with each one's place in it; asked, never walked
    readonly Dictionary<EntityId, int> orderNetworks = new();

    /// <summary>
    /// The entry's nodes (<c>OrderIterator::AddUniqueNode</c> S 005695b0): the target flags of its orders, one per goods network in
    /// order of first occurrence, in a list of the system's own that the next entry refills, with each node's marks under the
    /// category (whether some of its orders wait without a supplier, whether some do not).
    /// A mod chooses the order through the settler orders' piece.
    /// [decision: closed — invariant: the scratch of one visit of UpdateOrders]
    /// </summary>
    List<Flag> Nodes(OrderEntry entry, OrderCategory category)
    {
        var nodes = orderNodes;
        var marks = orderNodeMarks;
        nodes.Clear();
        marks.Clear();
        orderNetworks.Clear();
        foreach (var o in entry.Orders)
        {
            if (TargetFlag(o) is not { } f) continue;
            var network = f.NetContinent(0);
            if (!orderNetworks.TryGetValue(network, out int k))
            {
                k = nodes.Count;
                orderNetworks.Add(network, k);
                nodes.Add(f);
                marks.Add(0);
            }
            marks[k] |= o.UnservedMarks != 0 && (o.UnservedMarks & o.UnservedMarkOf(category)) != 0 ? NodeHasMarked : NodeHasUnmarked;
        }
        return nodes;
    }

    // the orders marked unserved, in the order of their first mark: saved, hashed and checked by the remake's section
    readonly List<SettlerOrder> unservedOrders = new();

    /// <summary>
    /// The orders that wait without a supplier (<see cref="SettlerOrder.IsUnserved"/>) in the order they began to: the remake's
    /// state (saved in the extension section <c>core.game.village.remakestate</c>, in the state hash and the checksum), which the
    /// original does not keep.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IReadOnlyList<SettlerOrder> UnservedOrders => unservedOrders;

    // a visit of the node without a supplier: each of the entry's orders in the node's goods network not yet marked under the
    // category is marked and announced
    void MarkUnserved(OrderEntry entry, Flag node, OrderCategory category)
    {
        var network = node.NetContinent(0);
        var list = entry.Orders;
        for (int i = 0; i < list.Count; i++)
        {
            var o = list[i];
            byte mark = o.UnservedMarkOf(category);
            if ((o.UnservedMarks & mark) != 0 || TargetFlag(o) is not { } f || f.NetContinent(0) != network) continue;
            SetUnservedMarks(o, (byte)(o.UnservedMarks | mark));
            if (World.Wants<OrderUnserved>()) World.Emit(new OrderUnserved(o.Id, node.Owner, o.Good, category.Id, node.Id));
        }
    }

    // a visit of the node with a supplier: each of the entry's orders in the node's goods network marked under the category is
    // cleared and announced
    void MarkSupplied(OrderEntry entry, Flag node, OrderCategory category, Building supplier)
    {
        var network = node.NetContinent(0);
        var list = entry.Orders;
        for (int i = 0; i < list.Count; i++)
        {
            var o = list[i];
            byte mark = o.UnservedMarkOf(category);
            if ((o.UnservedMarks & mark) == 0 || TargetFlag(o) is not { } f || f.NetContinent(0) != network) continue;
            SetUnservedMarks(o, (byte)(o.UnservedMarks & ~mark));
            if (World.Wants<OrderSupplierFound>())
                World.Emit(new OrderSupplierFound(o.Id, node.Owner, o.Good, category.Id, node.Id, supplier.Id));
        }
    }

    /// <summary>
    /// The order's unserved marks set to <paramref name="marks"/>, the list of such orders kept with them: an order joins it at
    /// its first mark and leaves it at its last. The load restores the saved marks through it.
    /// </summary>
    internal void SetUnservedMarks(SettlerOrder o, byte marks)
    {
        if (o.UnservedMarks == marks) return;
        if (o.UnservedMarks == 0) unservedOrders.Add(o);
        else if (marks == 0) unservedOrders.Remove(o);
        o.UnservedMarks = marks;
    }

    /// <summary>
    /// <c>OrderIterator::SelectOrderForNode</c> S 00569430 (§3.12): a store's category (<see cref="OrderCategory.Restock"/>, the
    /// original's 3), among the orders whose building's entrance flag is in the node's goods network, the highest
    /// <c>(now − tick) − 10 × units of the good in that building's output stock</c> (a later order wins only when strictly
    /// greater; S 00652ab0, S 00651330); the others (the original's 0, 4, 5 and 6), the oldest order (smallest tick) whose target
    /// flag is in the node's goods network, the earlier on a tie.
    /// </summary>
    public SettlerOrder? SelectOrderOriginal(IReadOnlyList<SettlerOrder> candidates, RegistryEntry good, Flag node, OrderCategory category)
    {
        SettlerOrder? best = null;
        int bestScore = 0;
        foreach (var o in candidates)
        {
            if (TargetFlag(o) is not { } f || f.NetContinent(0) != node.NetContinent(0)) continue;
            if (category.Restock)
            {
                int score = (World.Tick - o.Tick) - OrderStockScoreFactor * (o.Building?.OutputStock.GetCount(good) ?? 0);
                if (best is null || score > bestScore) (best, bestScore) = (o, score);
            }
            else if (best is null || o.Tick < best.Tick) best = o;
        }
        return best;
    }

    ISettlerOrders? orderService;

    /// <summary>
    /// The match's settler orders, <see cref="VillageNames.Orders"/> (core.game's <see cref="SettlerOrderService"/>, the
    /// original's; a mod's over it): the order system's supplier search, its choice of order, the spawn and the link go through it.
    /// </summary>
    public ISettlerOrders OrderService => orderService ??=
        World.Named.TryGet<ISettlerOrders>(VillageNames.OrdersRegistry, VillageNames.Orders, out var service) ? service
            : throw new InvalidOperationException($"the village asks for {VillageNames.Orders}, which no mod of the set registers");

    /// <summary>
    /// The weight of a unit already in the requesting store in the restock score (S 00652ab0).
    /// </summary>
    public static int OrderStockScoreFactor => 10;

    /// <summary>
    /// <c>OrderSystem_FindSupplierBuilding(player, good, pos, 0, category)</c> S 00562280, asked through the match's settler
    /// orders (<see cref="ISettlerOrders.FindSupplier"/>; core.game's runs <see cref="FindSupplierOriginal"/>), for a non-soldier
    /// good: candidate 1,
    /// the nearest connected finished depot holding the good (its good flags ignored unless the category is a store's,
    /// <see cref="OrderCategory.Restock"/>); candidate 2
    /// (not for a store's category unless the good is the owner tribe's second carrier): with a cost list the nearest depot holding
    /// every cost good, else the nearest connected depot at all. Both found and different: the one nearer by hex distance to
    /// the position, candidate 1 on a tie. Soldier goods come with the military (none found).
    /// </summary>
    public Building? FindSupplierBuilding(int player, RegistryEntry good, MapPos pos, OrderCategory category) =>
        OrderService.FindSupplier(new OrderContext(this, player, good, category), pos);

    /// <summary>
    /// The base game's supplier search (<see cref="SettlerOrderService.FindSupplier"/>), S 00562280 as
    /// <see cref="FindSupplierBuilding"/> describes it.
    /// </summary>
    public Building? FindSupplierOriginal(int player, RegistryEntry good, MapPos pos, OrderCategory category)
    {
        if (good.Definition is not GoodDef def) return null;
        if (IsSoldierGood(good)) return FindSoldierSupplier(player, good, pos, category);
        if (!World.TryGetSystem<StreetNetSystem>(out var net) || net.FindFlagAt(player, pos) is not { } from) return null;
        bool ignoreFlags = !category.Restock;
        var first = FindNearestConnectedWithGood(from, good, ignoreFlags);
        Building? second = null;
        if (!category.Restock || ReferenceEquals(SecondCarrierOf(player), good))
            second = def.Costs.Count > 0 ? FindNearestSupplierWithAllGoods(from, def.Costs, ignoreFlags) : FindNearestConnectedWithGood(from, null, ignoreFlags);
        if (first is null) return second;
        if (second is null || second == first) return first;
        return HexGrid.Distance(first.Cell, pos) <= HexGrid.Distance(second.Cell, pos) ? first : second;
    }

    RegistryEntry? SecondCarrierOf(int player) =>
        PlayerTable.IsSlot(player) && World.System<PlayerTable>()[player].Tribe?.Definition is TribeDef t ? t.SecondCarrier?.Entry : null;

    /// <summary>
    /// <c>BuildingList_FindNearestConnectedWithGood(depots, from, good, kind 1, ignoreGoodFlags)</c> S 00557da0: of the finished
    /// depot buildings in list order whose entrance flag is in the walking net of <paramref name="from"/>, those holding the good
    /// in the output stock (any building for a null good; a building whose flag for the good is enabled is skipped unless the
    /// flags are ignored), the lowest path cost; the first on a tie (<c>cost &lt; best || best == −1</c>).
    /// <para>
    /// The list holds every player's depots. Another owner's depot is passed over before its flag is looked up: its entrance
    /// flag is never in the walking net of <paramref name="from"/> (a net continent's id is drawn new for each flag and each
    /// re-flood, <see cref="StreetNetSystem.CreateFlag"/>, and a link joins two flags of the street's owner, S 006662f0), so
    /// the original's test rejects it as well.
    /// </para>
    /// </summary>
    public Building? FindNearestConnectedWithGood(Flag from, RegistryEntry? good, bool ignoreGoodFlags)
    {
        if (!World.TryGetSystem<StreetNetSystem>(out var net)) return null;
        var continent = from.NetContinent(1);
        int owner = from.Owner;
        Building? best = null;
        int bestCost = -1;
        foreach (var b in depotBuildings)
        {
            if (b.Owner != owner || !b.Finished || net.FlagById(b.EntranceFlag) is not { } to || to.NetContinent(1) != continent) continue;
            if (good is not null)
            {
                if (!ignoreGoodFlags && b.GoodFlags.GetValueOrDefault(GoodFlagKey(b, good))) continue;
                if (!b.OutputStock.HasGood(good)) continue;
            }
            int cost = net.GetFlagPathCost(from, to, 1);
            if (cost < bestCost || bestCost == -1) (best, bestCost) = (b, cost);
        }
        return best;
    }

    /// <summary>
    /// <c>System::FindNearestSupplierWithAllGoods</c> S 00558510: as <see cref="FindNearestConnectedWithGood"/>, the building
    /// holding at least one unit of every listed good (a listed good whose flag is enabled disqualifies it unless the flags are
    /// ignored); another owner's depot is passed over first, as there.
    /// </summary>
    public Building? FindNearestSupplierWithAllGoods(Flag from, IReadOnlyList<GoodAmount> goods, bool ignoreGoodFlags)
    {
        if (!World.TryGetSystem<StreetNetSystem>(out var net)) return null;
        var continent = from.NetContinent(1);
        int owner = from.Owner;
        Building? best = null;
        int bestCost = -1;
        foreach (var b in depotBuildings)
        {
            if (b.Owner != owner || !b.Finished || net.FlagById(b.EntranceFlag) is not { } to || to.NetContinent(1) != continent) continue;
            bool all = true;
            for (int i = 0; i < goods.Count; i++)                   // by index: an interface's enumerator is an allocation
            {
                var g = goods[i].Good?.Entry;
                if (g is null || (!ignoreGoodFlags && b.GoodFlags.GetValueOrDefault(GoodFlagKey(b, g))) || !b.OutputStock.HasGood(g))
                {
                    all = false;
                    break;
                }
            }
            if (!all) continue;
            int cost = net.GetFlagPathCost(from, to, 1);
            if (cost < bestCost || bestCost == -1) (best, bestCost) = (b, cost);
        }
        return best;
    }

    /// <summary>
    /// <c>NNet::System::GetFlagPathCost(from, to, kind)</c> S 00667f30 (kind 0 goods, 1 walking).
    /// </summary>
    public int FlagPathCost(Flag from, Flag to, int kind) => (StreetNet ?? World.System<StreetNetSystem>()).GetFlagPathCost(from, to, kind);

    /// <summary>
    /// The building's entrance flag (<c>building +0x38</c>), null for none or without a street net.
    /// </summary>
    public Flag? EntranceFlagOf(Building b) =>
        b.EntranceFlag.IsValid && StreetNet is { } net ? net.FlagById(b.EntranceFlag) : null;

    // the street net, held after the first question (a world's systems never change); asked per order and per supplier
    // candidate every tick, so held as the other systems are (ResolveServices) but on first use, which may come before Start
    StreetNetSystem? StreetNet
    {
        get
        {
            if (!streetNetAsked)
            {
                streetNet = World.TryGetSystem<StreetNetSystem>(out var net) ? net : null;
                streetNetAsked = true;
            }
            return streetNet;
        }
    }

    StreetNetSystem? streetNet;
    bool streetNetAsked;

    /// <summary>
    /// <c>OrderSystem_CanBuildingSupply</c> S 00562440: not while the spawn cooldown runs; a store's category
    /// (<see cref="OrderCategory.Restock"/>, the original's 3) with a good other than the owner tribe's second carrier: the
    /// output stock holds it; otherwise <c>SettlerSpawn::CanSupplyGood</c> S 005643c0 (the
    /// output stock holds it or can afford its cost list, an empty list always). Soldier goods come with the military.
    /// </summary>
    public bool CanBuildingSupplyOriginal(Building b, RegistryEntry good, OrderCategory category)
    {
        if (b.SpawnCooldown != 0) return false;
        if (IsSoldierGood(good))
        {
            AcceptableSoldierGoods(supplySoldierGoods, OwnerTribe(b), good, category);
            foreach (var g in supplySoldierGoods)
                if (b.OutputStock.HasGood(g)) return true;
            return false;
        }
        if (category.Restock && !ReferenceEquals(SecondCarrierOf(b.Owner), good)) return b.OutputStock.HasGood(good);
        return CanSupplyGood(b, good);
    }

    public static bool CanSupplyGood(Building b, RegistryEntry good) =>
        b.OutputStock.HasGood(good) || b.OutputStock.CanAffordCost((good.Definition as GoodDef)?.Costs ?? (IReadOnlyList<GoodAmount>)Array.Empty<GoodAmount>());

    /// <summary>
    /// <c>OrderSystem_SpawnSettlerForOrder</c> S 005624f0 for a non-soldier good: <c>SettlerSpawn::SpawnSettlerOfGood</c>
    /// S 00564e00 on the supplier: the good taken from its output stock (<see cref="ConsumeSettlerGood"/>), then the settler
    /// made at its entrance for its owner, leaving the building (carriers and soldiers have creators of their own).
    /// </summary>
    public EntityId SpawnSettlerForOrderOriginal(Building supplier, SettlerOrder order)
    {
        if ((!CategoryOf(order).Restock || ReferenceEquals(SecondCarrierOf(supplier.Owner), order.Good)) && IsSoldierGood(order.Good))
            return SpawnSoldierForOrder(supplier, order, ((GoodDef)order.Good.Definition!).Soldier.Kind);
        return SpawnSettlerOfGood(supplier, order.Good);
    }

    public EntityId SpawnSettlerOfGood(Building supplier, RegistryEntry good)
    {
        ConsumeSettlerGood(supplier, good);
        var type = (good.Definition as GoodDef)?.SettlerType ?? SettlerType.None;
        return Workplaces.CreateSettler(supplier.Owner, supplier.Entrance, good, type is not (SettlerType.Carrier or SettlerType.Soldier));
    }

    /// <summary>
    /// <c>SettlerSpawn::ConsumeSettlerGood</c> S 00564360: unless the spawn is busy, the cooldown is set to 10 and one unit of
    /// the good leaves the output stock; a stock without the good first exchanges its cost list for one
    /// (<c>Stock::ExchangeCostForGood</c>).
    /// [decision: closed — a step of the settler's release (SpawnSettlerForOrderOriginal, SpawnStockedSoldier), which a mod calls]
    /// </summary>
    void ConsumeSettlerGood(Building b, RegistryEntry good)
    {
        if (b.SpawnBusy) return;
        b.SpawnCooldown = GameConfig.Buildings.SpawnCooldown;
        if (!b.OutputStock.HasGood(good))
            b.OutputStock.ExchangeCostForGood(good, (good.Definition as GoodDef)?.Costs ?? (IReadOnlyList<GoodAmount>)Array.Empty<GoodAmount>());
        b.OutputStock.RemoveOne(good);
        World.Emit(new BuildingStockChanged(b.Id));
    }

    /// <summary>
    /// <c>VillageOrder_LinkSettlerToDestination</c> S 00561e20: a store's category (<see cref="OrderCategory.Restock"/>, the
    /// original's 3), the building becomes the settler's destination;
    /// otherwise by settler type, a worker joins the building's worker slots, a builder is bound to the site.
    /// </summary>
    public void LinkSettlerToDestinationOriginal(EntityId settler, SettlerOrder order)
    {
        if (!settler.IsValid) return;
        if (order.SoldierSlot >= 0)
        {
            if (SettlerSys?.ById(settler) is Soldier soldier) MilitarySys?.Garrisons.LinkSlotSoldier(soldier, order);
            return;
        }
        // category 6: Settler_LinkShip S 0053bfb0, the settler joins the expedition's units
        if (order.Ship.IsValid)
        {
            if (SettlerSys?.ById(settler) is { } unit && World.TryGetSystem<NavySystem>(out var navy)) navy.LinkShipUnit(unit, order.Ship);
            return;
        }
        if (order.Building is not { } b)
        {
            if (order.Street.IsValid && (order.Good.Definition as GoodDef)?.SettlerType == SettlerType.Carrier
                && World.System<StreetNetSystem>().FindStreet(order.Street) is { } street)
                World.System<StreetNetSystem>().LinkCarrier(street, settler, street.Carrier.IsValid ? 2 : 1);
            return;
        }
        if (CategoryOf(order).Restock)
        {
            Homes.SetDestination(settler, b.Id);
            return;
        }
        switch ((order.Good.Definition as GoodDef)?.SettlerType)
        {
            case SettlerType.Worker:
                LinkWorker(b, settler);
                break;
            case SettlerType.Constructor:
                LinkBuilder(b, settler);
                break;
            case SettlerType.Soldier when SettlerSys?.ById(settler) is Soldier soldier && MilitarySys is { } military:
                military.Garrisons.LinkSoldier(b, soldier);
                break;
        }
    }

    /// <summary>
    /// <c>VillageLink_LinkWorker</c> S 0053c410: <c>Workers::AddWorker</c> and the settler's workplace.
    /// </summary>
    public void LinkWorker(Building b, EntityId settler)
    {
        if (b.AddWorker(settler)) Workplaces.SetWorkplace(settler, b.Id);
    }

    /// <summary>
    /// <c>VillageLink_UnlinkWorker</c> S 0053c440 (a worker's destructor, <c>ReleaseAllWorkers</c>): its slot cleared and the
    /// settler's workplace.
    /// </summary>
    public void UnlinkWorker(Building b, EntityId settler)
    {
        if (b.RemoveWorker(settler)) Workplaces.SetWorkplace(settler, EntityId.None);
    }

    /// <summary>
    /// <c>VillageLink_LinkBuilder</c> S 0053c460: the builder bound to the effective construction and its site set.
    /// </summary>
    public void LinkBuilder(Building b, EntityId settler)
    {
        b.Builder = settler;
        Workplaces.SetSite(settler, b.Id);
    }
}

using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Transport;
using Core.Game.Village.Orders;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The village's section of the logic part (save-format.md §3.3 item 3, village-buildings.md §7): NVillage::System::Store S
/// 00557cc0 with StoreBuildings S 00557a20, StoreRemains S 00557b60 and OrderSystem::Store S 00561f90; the load mirrors them and
/// System::PostLoad S 00559cd0 re-registers, indexes and announces (save-format.md §3.6 step 2). Read in Ghidra 2026-10-16.
/// </para>
/// </remarks>
[SaveSection(SavePart.Logic, After = "core.game.players")]
public sealed partial class VillageSystem : ISaveSection
{
    List<(Building Building, Building.LoadLinks Links)>? loaded;

    /// <summary>
    /// <c>NVillage::System::Store</c> S 00557cc0 (<c>VillageSystem</c> v0): <c>flagBC</c>; the buildings (i32 count, per building
    /// in vector order its type's property id, its owner and its record, <see cref="Building.Save"/>); the remains (i32 count,
    /// per remains in ascending id the remains type's and the building type's property ids and the record,
    /// <see cref="Remains.Save"/>); the order system.
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("VillageSystem", 0);
        w.Bool(Initialized);
        w.Int32(buildings.Count);
        foreach (var b in buildings)
        {
            w.Entry(b.Type);
            w.Int32(b.Owner);
            b.Save(w, WorkOf(b));
        }
        WriteRemains(w);
        SaveOrders(w);
    }

    /// <summary>
    /// The remains (<c>StoreRemains</c> S 00557b60; <c>StoreRemainsBody</c> S 00557c10 in the checksum writes the same): the
    /// count, per remains in ascending id the remains type's and the building type's property ids and the record
    /// (<see cref="Remains.Save"/>).
    /// [decision: closed — format: the original's record, written and read in its layout]
    /// </summary>
    void WriteRemains(SaveWriter w)
    {
        w.Int32(remains.Count);
        foreach (var r in remains.Values)
        {
            w.Entry(r.Type);
            w.Entry(r.BuildingType);
            r.Save(w);
        }
    }

    /// <summary>
    /// <c>OrderSystem::Store</c> S 00561f90 (<c>Order System</c> v1): the enabled flag (the remake has none: always set), the
    /// count, each order's record (<see cref="SettlerOrder.Save"/>). The order index follows in the order system's tail
    /// (<see cref="OrderIndexTail"/>).
    /// [decision: closed — format: the original's record, written and read in its layout]
    /// </summary>
    void SaveOrders(SaveWriter w)
    {
        w.Section("Order System", 1);
        w.Bool(true);
        w.Count(orders.Count);
        foreach (var o in orders) o.Save(w);
        if (w.Tails is null) return;
        SaveOrderIndex(w.Tail(OrderIndexTail, 0));
        if (CategoryTable.Length > OrderCategory.BaseCount || orders.Exists(o => o.OwnCategory is not null))
            SaveOrderCategories(w.Tail(OrderCategoriesTail, 0));
    }

    /// <summary>
    /// The kind of the order system's record tail (<see cref="RecordTails"/>): the order index as it stands, per player 0..7 and
    /// category 0..6 the bucket's entries in their order, each its good and the ids of its orders in their order, emptied entries
    /// included.
    /// <para>
    /// [original-bug] S 005625c0: the original does not save the index and rebuilds it at a load from the order vector, so an
    /// emptied entry loses its place and the entries come in the order of the oldest open order of each good. The order update
    /// serves the entries in their order (<see cref="UpdateOrders"/>), so a continued game served a supplier's settlers to other
    /// orders than the uninterrupted one. core.game saves the index and a load restores it; a save without the tail (the
    /// original's, or one from before it) rebuilds it as the original does.
    /// </para>
    /// </summary>
    public const string OrderIndexTail = "village.orderindex";

    /// <summary>
    /// The kind of the order system's second record tail, written only when the match has a mod's order category
    /// (<see cref="OrderCategory"/>) or an order a mod placed under a category (<see cref="SettlerOrder.OwnCategory"/>), so the
    /// base game's saves do not change: the mods' categories by name, each with its buckets of players 0..7 as
    /// <see cref="OrderIndexTail"/> holds the base game's, then the orders with a category of their own (id, category name).
    /// </summary>
    public const string OrderCategoriesTail = "village.ordercategories";

    void SaveOrderIndex(SaveWriter t)
    {
        var index = OrderIndex;
        for (int player = 0; player < 8; player++)
            for (int c = 0; c < OrderCategory.BaseCount; c++) SaveBucket(t, index[player, c]);
    }

    static void SaveBucket(SaveWriter t, List<OrderEntry> entries)
    {
        t.Count(entries.Count);
        foreach (var e in entries)
        {
            t.Entry(e.Good);
            t.Count(e.Orders.Count);
            foreach (var o in e.Orders) t.Int64(o.Id.Value);
        }
    }

    void SaveOrderCategories(SaveWriter t)
    {
        var table = CategoryTable;
        var index = OrderIndex;
        t.Count(table.Length - OrderCategory.BaseCount);
        for (int c = OrderCategory.BaseCount; c < table.Length; c++)
        {
            t.String(table[c].Name);
            for (int player = 0; player < 8; player++) SaveBucket(t, index[player, c]);
        }
        var own = orders.FindAll(o => o.OwnCategory is not null);
        t.Count(own.Count);
        foreach (var o in own)
        {
            t.Int64(o.Id.Value);
            t.String(o.OwnCategory!.Name);
        }
    }

    // the index a save's tail holds, by bucket in the array's order (player-major): each entry's good and order ids
    List<(RegistryEntry Good, long[] Orders)>[]? savedIndex;

    // the second tail: the mods' categories with their buckets (player-major), and the orders' own categories by order id
    (List<(string Name, List<(RegistryEntry Good, long[] Orders)>[] Buckets)> Categories, List<(long Order, string Category)> Own)? savedCategories;

    static List<(RegistryEntry Good, long[] Orders)>[] LoadOrderIndex(SaveReader t)
    {
        var buckets = new List<(RegistryEntry, long[])>[8 * OrderCategory.BaseCount];
        for (int i = 0; i < buckets.Length; i++) buckets[i] = LoadBucket(t);
        return buckets;
    }

    static List<(RegistryEntry Good, long[] Orders)> LoadBucket(SaveReader t)
    {
        var list = new List<(RegistryEntry, long[])>();
        for (int n = t.Count(8); n > 0; n--)
        {
            var good = t.Entry(BaseKinds.Good) ?? throw t.Fail("an entry of the order index without a good");
            var ids = new long[t.Count(8)];
            for (int k = 0; k < ids.Length; k++) ids[k] = t.Int64();
            list.Add((good, ids));
        }
        return list;
    }

    static (List<(string, List<(RegistryEntry, long[])>[])>, List<(long, string)>) LoadOrderCategories(SaveReader t)
    {
        var categories = new List<(string, List<(RegistryEntry, long[])>[])>();
        for (int n = t.Count(4); n > 0; n--)
        {
            string name = t.String();
            var buckets = new List<(RegistryEntry, long[])>[8];
            for (int player = 0; player < 8; player++) buckets[player] = LoadBucket(t);
            categories.Add((name, buckets));
        }
        var own = new List<(long, string)>();
        for (int n = t.Count(8); n > 0; n--) own.Add((t.Int64(), t.String()));
        return (categories, own);
    }

    // the orders' own categories as the second tail names them (before the post-load indexes them)
    void RestoreOwnCategories(List<(long Order, string Category)> own, SaveLoad load)
    {
        foreach (var (id, name) in own)
        {
            if (orders.Find(o => o.Id.Value == id) is not { } o) load.Warn($"the order {id} of category {name} is not in the order system");
            else if (CategoryNamed(name) is not { } category) load.Warn($"order {id}: its category {name} is not registered (a mod is off); its target decides");
            else o.OwnCategory = category;
        }
    }

    // the order index as the save's tail holds it, after the original's rebuild (which resolved the street orders' flags): every
    // bucket emptied and filled again in the saved order; an order is registered under the first bucket it is in (category 1
    // before its copy in category 2)
    void RestoreOrderIndex(List<(RegistryEntry Good, long[] Orders)>[] saved,
        List<(string Name, List<(RegistryEntry Good, long[] Orders)>[] Buckets)>? savedMods, SaveLoad load)
    {
        var byId = new Dictionary<long, SettlerOrder>(orders.Count);
        foreach (var o in orders)
        {
            byId[o.Id.Value] = o;
            o.IndexPlayer = -1;
            o.IndexCategory = null;
        }
        var index = OrderIndex;
        foreach (var bucket in index) bucket.Clear();
        var table = CategoryTable;
        for (int player = 0; player < 8; player++)
            for (int c = 0; c < OrderCategory.BaseCount; c++)
                RestoreBucket(index[player, c], saved[player * OrderCategory.BaseCount + c], player, table[c], byId, load);
        foreach (var (name, buckets) in savedMods ?? new())
        {
            if (CategoryNamed(name) is not { } category)
            {
                load.Warn($"the order index holds the category {name}, which no mod of the match registers");
                continue;
            }
            for (int player = 0; player < 8; player++)
                RestoreBucket(index[player, category.Index], buckets[player], player, category, byId, load);
        }
    }

    // a bucket filled again in the saved order; an order is registered under the first bucket it is in, in the categories'
    // order (the original's 1 before its copy in 2: a category is also indexed only under a later one)
    static void RestoreBucket(List<OrderEntry> entries, List<(RegistryEntry Good, long[] Orders)> saved, int player, OrderCategory category,
        Dictionary<long, SettlerOrder> byId, SaveLoad load)
    {
        foreach (var (good, ids) in saved)
        {
            var entry = new OrderEntry(good);
            entries.Add(entry);
            foreach (long id in ids)
            {
                if (!byId.TryGetValue(id, out var o))
                {
                    load.Warn($"the order index names the order {id}, which the order system does not have");
                    continue;
                }
                entry.Orders.Add(o);
                if (o.IndexPlayer >= 0) continue;
                o.IndexPlayer = player;
                o.IndexCategory = category;
            }
        }
    }

    /// <summary>
    /// <c>NVillage::System::Load</c>: the system cleared, the buildings made with their stored type and owner (<c>ctor_Load</c>:
    /// the components of a placement without an id, the soldier training the owner's) and read
    /// (<see cref="Building.Load"/>), the entrance cell computed from the owner's tribe (village-buildings.md §7), the remains
    /// (S 00559b90, S 00563fc0), the orders (<c>OrderSystem::Load</c> S 005629c0, <c>Order::Load</c> S 00568f90: v0 of
    /// <c>Order System</c> has one more count after the orders; <c>Village Order</c> v1 one slot without a count, v0 none). The
    /// orders' building references and the order containers of the buildings and the military slots are the village's own and
    /// resolved here; the index is rebuilt in the post-load.
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        buildings.Clear();
        byId.Clear();
        depotBuildings.Clear();
        territoryBuildings.Clear();
        catapultBuildings.Clear();
        casernBuildings.Clear();
        sacrificeBuildings.Clear();
        remains.Clear();
        orders.Clear();
        foreach (var bucket in OrderIndex) bucket.Clear();
        loaded = new();

        r.Section("VillageSystem", 0);
        Initialized = r.Bool();
        // a remake save without the remake-state section is from before it (2026-10-26): the buildings carry that state
        bool remakeTail = load.Save.RemakeOffset >= 0 && !load.Save.Extensions.ContainsKey(VillageRemakeStateSystem.SystemId);
        var players = World.System<PlayerTable>();
        int count = r.Int32();
        if (count < 0) throw r.Fail($"{count} buildings");
        for (int i = 0; i < count; i++)
        {
            var type = r.Entry(BaseKinds.Building) ?? throw r.Fail("a building without a type");
            int owner = r.Int32();
            if (!PlayerTable.IsSlot(owner)) throw r.Fail($"a building of the player {owner}");
            var player = players[owner];
            var b = new Building { Village = this, Type = type, TypeId = type.Id, Owner = owner };
            b.Requests.Transport = TransportSys;
            CreateTraining(b, player);
            var links = b.Load(r, load.Registry, WorkOf(b), remakeTail);
            var tribe = b.Tribe;
            b.Tribe = player.Tribe;
            b.Entrance = EntrancePosition(b);
            b.Tribe = tribe;
            if (!byId.TryAdd(b.Id, b)) throw r.Fail($"the building id {b.Id} twice");
            buildings.Add(b);
            loaded.Add((b, links));
        }

        count = r.Int32();
        if (count < 0) throw r.Fail($"{count} remains");
        for (int i = 0; i < count; i++)
        {
            var type = r.Entry(BaseKinds.Remains) ?? throw r.Fail("remains without a type");
            var buildingType = r.Entry(BaseKinds.Building);
            var rem = Remains.Load(r, type, buildingType, load.Registry);
            if (!remains.TryAdd(rem.Id, rem)) throw r.Fail($"the remains id {rem.Id} twice");
        }

        LoadOrders(r, load);
        var byOrderId = orders.ToDictionary(o => o.Id);
        foreach (var (b, links) in loaded)
        {
            b.Orders.Clear();
            foreach (var id in links.Orders)
                if (byOrderId.TryGetValue(id, out var o)) b.Orders.Add(o);
                else load.Warn($"building {b.Id}: its order {id} is not in the order system");
            for (int slot = 0; slot < b.Military.Slots.Length; slot++)
            {
                var list = b.Military.Slots[slot].Orders;
                list.Clear();
                foreach (var id in links.SlotOrders[slot])
                    if (byOrderId.TryGetValue(id, out var o)) list.Add(o);
                    else load.Warn($"building {b.Id}: the order {id} of its military slot {slot} is not in the order system");
            }
        }
    }

    void LoadOrders(SaveReader r, SaveLoad load)
    {
        int version = r.Section("Order System", 0, 1);
        r.Bool();
        int n = r.Count(40);
        for (int i = 0; i < n; i++) orders.Add(SettlerOrder.Load(r, ById, load));
        if (version == 0) r.UInt32();
        savedIndex = r.Tails is not null && r.Tail(OrderIndexTail, 0) is { } tail ? LoadOrderIndex(tail) : null;
        savedCategories = r.Tails is not null && r.Tail(OrderCategoriesTail, 0) is { } more ? LoadOrderCategories(more) : null;
    }

    /// <summary>
    /// The open order with an id, or null (the other systems' relinks resolve their order references with it: a soldier's
    /// order, military.md §7).
    /// </summary>
    public SettlerOrder? OrderById(EntityId id) => orders.Find(o => o.Id == id);

    /// <summary>
    /// The sacrifices' territory bonus of every building (the table's value, <see cref="Building.TerritoryBonus"/>).
    /// </summary>
    public void Relink(SaveLoad load)
    {
        foreach (var b in buildings) b.TerritoryBonus = Sacrifices?.TerritoryBonus(b.Owner) ?? 0;
    }

    /// <summary>
    /// <c>NVillage::System::PostLoad</c> S 00559cd0: per building in vector order its post-load (the anchor marked in object layer
    /// 1 and "building added", S 0055c260; the ware requests checked against the transport's needs of the building, which hold the
    /// serving packages) and its category lists (<c>IndexBuilding</c>); every remains object; the order system (the street
    /// orders' target flags, the index rebuilt from the order vector, S 005625c0, then put back as the save's tail holds it,
    /// <see cref="OrderIndexTail"/>). Then the presentation's state events: a
    /// paused site, a running upgrade, the production and the training of a finished building.
    /// </summary>
    public void PostLoad(SaveLoad load)
    {
        var map = World.System<MapSystem>();
        var transport = TransportSys;
        foreach (var (b, links) in loaded ?? new())
        {
            if (map.InMap(b.Cell)) map.SetObject(b.Cell, EntityKind.Building, b.Id);
            PairRequests(b, links, transport, load);
            IndexBuilding(b);
        }
        var net = World.TryGetSystem<StreetNetSystem>(out var n) ? n : null;
        if (savedCategories is { } more) RestoreOwnCategories(more.Own, load);
        foreach (var o in orders)
        {
            int player = -1;
            if (o.Building is { } b) player = b.Owner;
            else if (o.Street.IsValid)
            {
                if (net?.FindStreet(o.Street)?.Start is { } flag)
                {
                    o.StreetFlag = flag.Id;
                    player = flag.Owner;
                }
                else load.Warn($"order {o.Id}: its street {o.Street} or the street's flag is not loaded");
            }
            else if (o.SlotBuilding is { } slotBuilding) player = slotBuilding.Owner;
            else if (o.Flag.IsValid)
            {
                if (net?.FlagById(o.Flag) is { } flag) player = flag.Owner;
                else load.Warn($"order {o.Id}: its flag {o.Flag} is not loaded");
            }
            IndexOrder(o, player);
        }
        if (savedIndex is { } index) RestoreOrderIndex(index, savedCategories?.Categories, load);
        savedIndex = null;
        savedCategories = null;
        foreach (var b in buildings)
        {
            World.Emit(b.Added(AddReason.Loaded));
            if (b.Construction.IsUnderConstruction)
            {
                if (b.Construction.Paused) World.Emit(new ConstructionChanged(b.Id, b.Construction.RemainingA, b.Construction.RemainingB, true));
                continue;
            }
            if (b.Upgrade.Active)
            {
                World.Emit(new UpgradeStarted(b.Id, b.Upgrade.Target));
                World.Emit(new UpgradeChanged(b.Id, b.Upgrade.Site.RemainingA, b.Upgrade.Site.RemainingB, b.Upgrade.Site.Paused));
            }
            World.Emit(new ProductionChanged(b.Id, b.ProductionEnabled, b.Production.CycleRunning));
            if (b.Definition.Military.Casern && b.Training is not null) World.Emit(new TrainingChanged(b.Id));
        }
        foreach (var r in remains.Values) World.Emit(r.Added(AddReason.Loaded));
        loaded = null;
    }

    /// <summary>
    /// A building's ware requests hold their own package references (<c>NeedGoods::Load</c>); the transport's needs of the
    /// building are its own record and are not paired with them (<see cref="WareRequest"/>). Checked only: a request whose
    /// package no need of the building is served by is reported.
    /// </summary>
    static void PairRequests(Building b, Building.LoadLinks links, TransportSystem? transport, SaveLoad load)
    {
        var requests = b.Requests.All;
        if (requests.Count == 0) return;
        if (transport is null)
        {
            load.Warn($"building {b.Id}: {requests.Count} ware requests without a transport system");
            return;
        }
        var served = transport.NeedsOf(b).Where(n => n.Serving is not null).Select(n => n.Serving!.Id).ToHashSet();
        for (int i = 0; i < requests.Count; i++)
            if (requests[i].Assigned && !served.Contains(requests[i].Package))
                load.Warn($"building {b.Id}: ware request {i} ({requests[i].Good.Key}) holds package {links.RequestPackages[i]}, which no need of the building is served by");
    }

    // ── checksum and state ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NVillage::System::StoreChecksum</c> S 00557d10, item 3 of <c>nGame::System::ComputeChecksum</c> S 00784080, as a
    /// record hashed untagged (<see cref="ChecksumWriter.Record{T}"/>, <see cref="WriteChecksumRecord"/>).
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w) =>
        w.Record((Village: this, Next: World.Ids.Next), static (s, x) => x.Village.WriteChecksumRecord(s, x.Next));

    /// <summary>
    /// <c>NVillage::System::StoreChecksum</c> S 00557d10: <see cref="Save"/> without <c>flagBC</c>: <c>StoreBuildingsBody</c>
    /// S 00557ac0 (the count, per building its type's id, its owner and <c>Building::StoreForChecksum</c> S 0055c690,
    /// <see cref="Building.WriteChecksumRecord"/>, given the global next-id counter <paramref name="next"/>);
    /// <c>StoreRemainsBody</c> S 00557c10 (the remains as the save writes them, <c>Remains::StoreBody</c> S 005641c0 being
    /// <c>Remains::Store</c> S 005640e0 without its tag); <c>OrderSystem::WriteOrders</c> S 00562030 (the orders without the
    /// enabled flag).
    /// [decision: closed — format: the original's record, written and read in its layout]
    /// </summary>
    void WriteChecksumRecord(SaveWriter w, ulong next)
    {
        w.Int32(buildings.Count);
        foreach (var b in buildings)
        {
            w.Entry(b.Type);
            w.Int32(b.Owner);
            b.WriteChecksumRecord(w, WorkOf(b), next);
        }
        WriteRemains(w);
        w.Count(orders.Count);
        foreach (var o in orders) o.Save(w);
    }

    /// <summary>
    /// The whole state: the checksum, the save's record (with the buildings' own ids and what the checksum leaves out), then
    /// per building in vector order its remainder (<see cref="Building.WriteState"/>) and per order its remainder
    /// (<see cref="SettlerOrder.WriteState"/>).
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        WriteChecksum(w);
        w.Record(this, static (s, v) => v.Save(s));
        foreach (var b in buildings) b.WriteState(w, WorkOf(b));
        foreach (var o in orders) o.WriteState(w);
    }
}

using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

// The village's section of the logic part (save-format.md §3.3 item 3, village-buildings.md §7): NVillage::System::Store
// S 00557cc0 with StoreBuildings S 00557a20, StoreRemains S 00557b60 and OrderSystem::Store S 00561f90; the load mirrors them
// and System::PostLoad S 00559cd0 re-registers, indexes and announces (save-format.md §3.6 step 2). Read in Ghidra 2026-10-16.
[SaveSection(SavePart.Logic, After = "core.game.players")]
public sealed partial class VillageSystem : ISaveSection
{
    List<(Building Building, Building.LoadLinks Links)>? loaded;

    /// <summary>
    /// <c>NVillage::System::Store</c> S 00557cc0 (<c>VillageSystem</c> v0): <c>flagBC</c>; the buildings (i32 count, per building
    /// in vector order its type's property id, its owner and its record, <see cref="Building.Save"/>); the remains (i32 count,
    /// per remains in ascending id the remains type's and the building type's property ids and the record,
    /// <c>Remains::Store</c> S 005640e0); the order system.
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
            b.Save(w);
        }
        w.Int32(remains.Count);
        foreach (var r in remains.Values)
        {
            w.Entry(r.Type);
            w.Entry(r.BuildingType);
            w.Section("VillageRemains", 0);
            w.Unique(r.Id);
            w.Cell(r.Cell);
            w.Int32(r.BurnTicks);
            w.Section("Blocking", 1);
            w.Bool(true);
            w.Cell(r.Cell);
            w.Int32(r.Size);
            w.Int32(r.VariantKey);
        }
        SaveOrders(w);
    }

    /// <summary>
    /// <c>OrderSystem::Store</c> S 00561f90 (<c>Order System</c> v1): the enabled flag (the remake has none: always set), the
    /// count, each order (<c>Order::Store</c> S 00568f00, <c>Village Order</c> v2): unique, flag, street, 3 and per soldier slot
    /// its building and old soldier, then the <c>NLogic::Need</c> base (<c>Need::Store</c> S 00775740, <c>Logic Need</c> v0:
    /// building, ship, good id, creation tick).
    /// </summary>
    void SaveOrders(SaveWriter w)
    {
        w.Section("Order System", 1);
        w.Bool(true);
        w.Count(orders.Count);
        foreach (var o in orders)
        {
            w.Section("Village Order", 2);
            w.Unique(o.Id);
            w.Unique(o.Flag);
            w.Unique(o.Street);
            w.Count(3);
            for (int slot = 0; slot < 3; slot++)
            {
                bool mine = slot == o.SoldierSlot;
                w.Unique(mine ? o.SlotBuilding?.Id ?? EntityId.None : EntityId.None);
                w.Unique(mine ? o.SlotSoldier : EntityId.None);
            }
            w.Section("Logic Need", 0);
            w.Unique(o.Building?.Id ?? EntityId.None);
            w.Unique(o.Ship);
            w.Entry(o.Good);
            w.UInt32(unchecked((uint)o.Tick));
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
        foreach (var bucket in orderIndex) bucket.Clear();
        loaded = new();

        r.Section("VillageSystem", 0);
        Initialized = r.Bool();
        var players = World.System<PlayerTable>();
        int count = r.Int32();
        if (count < 0) throw r.Fail($"{count} buildings");
        for (int i = 0; i < count; i++)
        {
            var type = r.Entry(BaseKinds.Building) ?? throw r.Fail("a building without a type");
            int owner = r.Int32();
            if (!PlayerTable.IsSlot(owner)) throw r.Fail($"a building of the player {owner}");
            var player = players[owner];
            var b = new Building { Type = type, TypeId = type.OriginalId ?? -1, Owner = owner };
            b.Requests.Transport = TransportSys;
            CreateTraining(b, player);
            var links = b.Load(r, load.Registry);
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
            r.Section("VillageRemains", 0);
            var rem = new Remains { Type = type, TypeId = type.OriginalId ?? -1, Owner = -1, BuildingType = buildingType };
            rem.Id = r.Unique();
            rem.Cell = r.Cell();
            rem.FinePos = rem.Cell.SampleVertex;
            rem.BurnTicks = r.Int32();
            int blocking = r.Section("Blocking", 0, 1);
            r.Bool();
            r.Cell();
            int size = r.Int32();
            rem.Size = blocking == 0 ? size switch { 0 => 7, 1 => 6, 2 => 4, 3 => 8, 4 => 16, _ => size } : size;
            rem.VariantKey = r.Int32();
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
        for (int i = 0; i < n; i++)
        {
            int v = r.Section("Village Order", 0, 1, 2);
            var id = r.Unique();
            var flag = r.Unique();
            var street = r.Unique();
            int slots = v >= 2 ? r.Count(40) : v == 1 ? 1 : 0;
            int soldierSlot = -1;
            var slotBuilding = EntityId.None;
            var slotSoldier = EntityId.None;
            for (int s = 0; s < slots; s++)
            {
                var building = r.Unique();
                var soldier = r.Unique();
                if (building.IsValid && soldierSlot < 0) (soldierSlot, slotBuilding, slotSoldier) = (s, building, soldier);
            }
            r.Section("Logic Need", 0);
            var needBuilding = r.Unique();
            var ship = r.Unique();
            var good = r.Entry(BaseKinds.Good) ?? throw r.Fail($"the order {id} without a good");
            int tick = unchecked((int)r.UInt32());
            var o = new SettlerOrder(id, good, tick) { Flag = flag, Street = street, Ship = ship };
            if (needBuilding.IsValid && (o.Building = ById(needBuilding)) is null)
                load.Warn($"order {id}: its building {needBuilding} is not in the save");
            if (soldierSlot >= 0)
            {
                o.SoldierSlot = soldierSlot;
                o.SlotSoldier = slotSoldier;
                if ((o.SlotBuilding = ById(slotBuilding)) is null) load.Warn($"order {id}: its military building {slotBuilding} is not in the save");
            }
            orders.Add(o);
        }
        if (version == 0) r.UInt32();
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
    /// 1 and "building added", S 0055c260; the ware requests paired with the transport's needs of the building, which hold the
    /// serving packages) and its category lists (<c>IndexBuilding</c>); every remains object; the order system (the street
    /// orders' target flags, the index rebuilt from the order vector, S 005625c0). Then the presentation's state events: a
    /// paused site, a running upgrade, the production and the training of a finished building.
    /// </summary>
    public void PostLoad(SaveLoad load)
    {
        var map = World.System<MapSystem>();
        var transport = TransportSys;
        foreach (var (b, links) in loaded ?? new())
        {
            if (map.InMap(b.Cell)) map.SetObject(b.Cell, CellLayer.Building, b.Id);
            PairRequests(b, links, transport, load);
            IndexBuilding(b);
        }
        var net = World.TryGetSystem<StreetNetSystem>(out var n) ? n : null;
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
    /// A building's ware requests and the transport's needs of the building are parallel lists (both appended by
    /// <c>NeedGoods::AddRequest</c> S 0064eb80 and erased together): the i-th request is the i-th need. A good or a serving
    /// package that differs, or a count that differs, leaves the rest unpaired with a warning.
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
        var needs = transport.NeedsOf(b);
        if (needs.Count != requests.Count)
            load.Warn($"building {b.Id}: {requests.Count} ware requests, but the transport holds {needs.Count} needs of it");
        for (int i = 0; i < requests.Count && i < needs.Count; i++)
        {
            var (r, need) = (requests[i], needs[i]);
            if (!ReferenceEquals(r.Good, need.Good) || (need.Serving?.Id ?? EntityId.None) != links.RequestPackages[i])
            {
                load.Warn($"building {b.Id}: ware request {i} ({r.Good.Key}, package {links.RequestPackages[i]}) does not match the transport's need ({need.Good.Key}, package {need.Serving?.Id ?? EntityId.None})");
                return;
            }
            r.Need = need;
            need.Request = r;
        }
    }
}

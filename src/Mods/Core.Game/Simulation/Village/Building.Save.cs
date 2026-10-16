using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

// A building's savegame record (village-buildings.md §7): Building::StoreSavegame S 0055c470 and its mirror Building::Load
// S 0055d290 with every component's Store and Load, read in Ghidra 2026-10-16.
public sealed partial class Building
{
    /// <summary>
    /// <c>Building::StoreSavegame</c> S 0055c470 (<c>VillageBuilding</c> v2), in this order: unique, position; ticker; depot;
    /// workers; deposit and animal references; construction; production; blocking; <c>reserved38</c>, <c>variantKey</c>; the
    /// entrance flag; settler spawn; field connection; territory updater; bulldozing; order container;
    /// <c>initialInputsRequested</c>; the military (only a <c>territoryBuilding</c> type); good flags; the two search counters;
    /// the catapult (only a <c>catapult</c> type); the upgrade; the ordering component (only a <c>depot</c> or <c>casern</c>
    /// type); hit points; projectile references; the soldier training (only a <c>casern</c> type); the sacrifice component and
    /// the research reference (only working mode 9); <c>markedOutsideTerritory</c>.
    /// <para>
    /// The remake's tail after the original's last field (a deviation, the original does not store them and starts them anew
    /// on a load): <c>Hitpoints+0x10</c> <c>lastRegenTick</c> (the original's 0 makes the first regeneration step due at once
    /// after a load) and, for working mode 9, <c>VillageSacrifice.freeTicket</c> and <c>.targetPlayer</c> (quests-sacrifices-stats.md
    /// §7: not saved by the original).
    /// </para>
    /// <para>
    /// Not kept by the remake and written empty: the depot's returning packages (<c>Returning Good System</c>), the ordering
    /// component's settler references and the projectile references; a ship-building site's ship reference is the navy's.
    /// </para>
    /// </summary>
    internal void Save(SaveWriter w)
    {
        var d = Definition;
        w.Section("VillageBuilding", 2);
        w.Unique(Id);
        w.Cell(Cell);
        Ticker.Save(w);
        SaveDepot(w);
        w.Section("VillageWorkers", 0);                         // Workers::Store S 0055b510
        w.Int32(WorkerCount);
        foreach (var s in workerSlots)
            if (s.IsValid) w.Unique(s);
        w.Unique(Deposit);
        w.Unique(Animal);
        SaveConstruction(w, Construction, ownBuilder, ConstructionType);
        w.Section("VillageProduction", 1);                      // Production::Store S 005655a0
        w.Bool(Production.Enabled);
        w.Bool(Production.CycleRunning);
        w.Section("Blocking", 1);                               // Blocking::Store (Load S 00566ee0)
        w.Bool(true);
        w.Cell(Cell);
        w.Int32(BlockingSize);
        w.Int32(0);                                             // +0x38 reserved38
        w.Int32(VariantKey);
        w.Unique(EntranceFlag);
        SaveSettlerSpawn(w);
        w.Cell(FieldConnection);                                // FieldConnection::Store S 0055c890: the cell only
        w.Section("Village Territory Updater", 0);              // TerritoryUpdater::Store S 00565180
        w.Bool(TerritoryActive);
        w.Section("VillageBulldozing", 0);                      // Bulldozing::Serialize S 00567e10
        w.Entry(Type);
        SaveOrderRefs(w, Orders);
        w.Bool(Production.InitialInputsRequested);
        if (d.Military.TerritoryBuilding) SaveMilitary(w);
        w.Section("VillageGoodFlags", 0);                       // GoodFlags::Store S 00562d20
        w.Count(GoodFlags.Count);
        foreach (var (good, enabled) in GoodFlags)
        {
            w.Entry(good);
            w.Bool(enabled);
        }
        w.Int32(TickCounter);
        w.Int32(ResourceSearchCounter);
        if (d.Military.Catapult) SaveCatapult(w);
        SaveUpgrade(w);
        if (d.Depot || d.Military.Casern)
        {
            w.Section("Village Ordering", 0);                   // BuildingOrderingComp::Store S 00563b90
            SaveIds(w, "Settlers Container", Array.Empty<EntityId>());
        }
        w.Section("Village Hitpoints", 0);                      // Hitpoints::Save S 0055b7d0
        w.Int32(Hitpoints);
        SaveIds(w, "Logic ReferncesProjectile", Array.Empty<EntityId>());
        if (d.Military.Casern) (Training ?? new SoldierTraining(this, new MilitaryConfigDef(), null)).Save(w);
        bool sacrifice = d.Production.WorkingMode == BuildingWorkingMode.Sacrifice;
        if (sacrifice)
        {
            var s = Sacrifice;
            w.Section("VillageSacrifice", 0);                   // VillageSacrifice::StoreSavegame S 00560c30
            w.Int32(s.State);
            w.Unique(s.Active);
            w.Int32(s.SacrificeDefId);
            w.Unique(new EntityId(SacrificeResearchRef));
        }
        w.Bool(MarkedOutsideTerritory);
        w.Int32(LastRegenTick);
        if (sacrifice)
        {
            w.Bool(Sacrifice.FreeTicket);
            w.Int32(Sacrifice.TargetPlayer);
        }
    }

    /// <summary>
    /// <c>Depot::Save</c> S 0055ad30 (<c>VillageDepot</c> v3): <c>flag08</c>, the input and output stocks, the ware requests
    /// (<c>NeedGoods::Store</c> S 0064e310: per element the good id and the serving package, S 0064e0d0), the returning packages
    /// (<c>ReturningGoodSystem::Store</c> S 0055f080) and the carriers sent out.
    /// </summary>
    void SaveDepot(SaveWriter w)
    {
        w.Section("VillageDepot", 3);
        w.Bool(DepotFlag08);
        InputStock.Save(w);
        OutputStock.Save(w);
        w.Section("Transport Need Goods", 0);
        w.Count(Requests.Count);
        foreach (var r in Requests.All)
        {
            w.Entry(r.Good);
            w.Unique(r.Package);
        }
        SaveIds(w, "Returning Good System", Array.Empty<EntityId>());
        SaveIds(w, "Settlers Container", DepotSettlers);
    }

    /// <summary>
    /// <c>Construction::Store</c> S 0055e720 (<c>VillageConstruction</c> v2): the two remaining fractions, the builder, the site
    /// stock, the type being built, the ship reference (the navy's; none here) and <c>paused</c>.
    /// </summary>
    static void SaveConstruction(SaveWriter w, ConstructionSite site, EntityId builder, RegistryEntry? type)
    {
        w.Section("VillageConstruction", 2);
        w.Single(site.RemainingA);
        w.Single(site.RemainingB);
        w.Unique(builder);
        site.Stock.Save(w);
        w.Entry(type);
        w.Unique(EntityId.None);
        w.Bool(site.Paused);
    }

    /// <summary>
    /// <c>SettlerSpawn::Store</c> S 005645b0 (<c>Village SettlerSpawn</c> v2): the cooldown, the stored soldiers' memory (per
    /// good in ascending id: the good, the value count, the values), the regeneration timer.
    /// </summary>
    void SaveSettlerSpawn(SaveWriter w)
    {
        w.Section("Village SettlerSpawn", 2);
        w.Int32(SpawnCooldown);
        w.Count(WoundedMemory.Count);
        foreach (var (good, values) in WoundedMemory)
        {
            w.Entry(good);
            w.Count(values.Count);
            foreach (int v in values) w.Int32(v);
        }
        w.Int32(RegenTimer);
    }

    /// <summary>
    /// <c>Military::Store</c> S 005603f0 (<c>Village Military</c> v9, military.md §7): the garrison (<c>VillageSoldiers</c> over a
    /// settler container, S 005660b0), the attackers, <c>enemyDistanceA</c>, the cooldown, the defenders, the soldier kind, the
    /// fight, the destroy countdown, <c>enemyDistanceB</c>, the defence fraction, 3 and the three order slots
    /// (<c>MilitaryOrderSlot::Store</c> S 00568880: soldiers, orders, load weight), <c>unconnectedTicks</c>.
    /// </summary>
    void SaveMilitary(SaveWriter w)
    {
        var m = Military;
        w.Section("Village Military", 9);
        w.Section("VillageSoldiers", 0);
        SaveIds(w, "Settlers Container", m.Garrison);
        SaveIds(w, "Soldiers Container", m.Attackers);
        w.Int32(m.EnemyDistanceA);
        w.Int32(m.CooldownTicks);
        SaveIds(w, "Soldiers Container", m.Defenders);
        w.Int32(SoldierKind);
        w.Unique(Fight);
        w.Int32(DestroyCountdown);
        w.Int32(m.EnemyDistanceB);
        w.Single(m.DefenceFraction);
        w.Count(m.Slots.Length);
        foreach (var slot in m.Slots)
        {
            w.Section("Soldier Exchange", 0);
            SaveIds(w, "Soldiers Container", slot.Waiting);
            SaveOrderRefs(w, slot.Orders);
            w.Single(slot.LoadWeight);
        }
        w.Int32(m.UnconnectedTicks);
    }

    /// <summary>
    /// <c>Catapult::Serialize</c> S 00567770 (<c>Village Catapult</c> v1): the target and aim cells, the rotation start and last
    /// fire stamps, the direction, the pending direction, the projectile, the target seed.
    /// </summary>
    void SaveCatapult(SaveWriter w)
    {
        var c = Military.Catapult;
        w.Section("Village Catapult", 1);
        w.Cell(c.Target);
        w.Cell(c.Aim);
        w.Single(c.RotationStartStamp);
        w.Single(c.LastFireStamp);
        w.Int32(c.Direction);
        w.Int32(c.PendingDirection);
        w.Unique(c.Projectile);
        w.Int32(c.TargetSeed);
    }

    /// <summary>
    /// <c>Upgrade::Serialize</c> S 00567410 (<c>VillageUpgrade</c> v0): <c>bActive</c>; while active the target type, the upgrade
    /// construction and the bulldozing helper (its type).
    /// </summary>
    void SaveUpgrade(SaveWriter w)
    {
        var up = Upgrade;
        w.Section("VillageUpgrade", 0);
        w.Bool(up.Active);
        if (!up.Active) return;
        w.Entry(up.Target);
        SaveConstruction(w, up.Site, up.Builder, up.SiteTypeEntry);
        w.Section("VillageBulldozing", 0);
        w.Entry(up.BulldozingType);
    }

    /// <summary>
    /// An order container (<c>OrderContainer::Store</c> S 0055ba50, <c>Order Container</c> v0): the count, then each order's id.
    /// </summary>
    internal static void SaveOrderRefs(SaveWriter w, IReadOnlyCollection<SettlerOrder> orders)
    {
        w.Section("Order Container", 0);
        w.Count(orders.Count);
        foreach (var o in orders) w.Unique(o.Id);
    }

    /// <summary>
    /// A reference container (<c>ReferencesSettler::Store</c> S 0053d8c0, <c>ReferencesSoldier::Store</c> S 0053d500,
    /// <c>ReferencesProjectile::Store</c> S 0053de50, <c>ReturningGoodSystem::Store</c> S 0055f080): its tag, the count, each
    /// reference as a unique id.
    /// </summary>
    internal static void SaveIds(SaveWriter w, string tag, IReadOnlyCollection<EntityId> ids)
    {
        w.Section(tag, 0);
        w.Count(ids.Count);
        foreach (var id in ids) w.Unique(id);
    }

    internal static List<EntityId> LoadIds(SaveReader r, string tag)
    {
        r.Section(tag, 0);
        int n = r.Count(20);
        var list = new List<EntityId>(n);
        for (int i = 0; i < n; i++) list.Add(r.Unique());
        return list;
    }

    /// <summary>
    /// The order ids of a container, resolved by the village's relink.
    /// </summary>
    internal static List<EntityId> LoadOrderRefs(SaveReader r) => LoadIds(r, "Order Container");

    /// <summary>
    /// What <see cref="Load"/> reads that the village resolves in its relink and post-load: the ids of the building's orders and
    /// of each military slot's orders, the serving package of each ware request.
    /// </summary>
    internal sealed class LoadLinks
    {
        public List<EntityId> Orders { get; set; } = new();
        public List<EntityId>[] SlotOrders { get; } = { new(), new(), new() };
        public List<EntityId> RequestPackages { get; } = new();
    }

    /// <summary>
    /// <c>Building::Load</c> S 0055d290: the record of <see cref="Save"/> into a building made by the village's load with its type
    /// and owner (<c>Building::ctor_Load</c>), with the original's version gates: <c>VillageBuilding</c> v ≥ 2 the research
    /// reference, v ≥ 1 <c>markedOutsideTerritory</c>; the components' own gates as their loaders have them. The entrance cell is
    /// the village's (<see cref="VillageSystem"/>'s load). The ware requests are filed without their transport needs (paired in
    /// the post-load).
    /// </summary>
    internal LoadLinks Load(SaveReader r, Sadk.Engine.Registry.Registry registry)
    {
        var d = Definition;
        var links = new LoadLinks();
        int version = r.Section("VillageBuilding", 0, 1, 2);
        Id = r.Unique();
        Cell = r.Cell();
        FinePos = Cell.SampleVertex;
        Ticker.LoadFrom(r);
        LoadDepot(r, links);
        r.Section("VillageWorkers", 0);                         // Workers::Load S 0055b6f0: the holes are closed
        int workers = r.Int32();
        if (workers < 0 || workers > workerSlots.Length) throw r.Fail($"a building with {workers} workers");
        Array.Fill(workerSlots, EntityId.None);
        for (int i = 0; i < workers; i++) workerSlots[i] = r.Unique();
        WorkerCount = workers;
        Deposit = r.Unique();
        Animal = r.Unique();
        ownBuilder = LoadConstruction(r, Construction, out var constructionType);
        ConstructionType = constructionType;
        int production = r.Section("VillageProduction", 0, 1);   // Production::Load S 005655e0
        Production.Enabled = r.Bool();
        Production.CycleRunning = production >= 1 && r.Bool();
        int blocking = r.Section("Blocking", 0, 1);              // Blocking::Deserialize S 00566ee0
        r.Bool();
        r.Cell();
        int pattern = r.Int32();
        if (blocking == 0) pattern = pattern switch { 0 => 7, 1 => 6, 2 => 4, 3 => 8, 4 => 16, _ => pattern };
        if (pattern != d.Size) BlockingSize = pattern;
        r.Int32();                                              // +0x38 reserved38
        VariantKey = r.Int32();
        Tribe = VariantKey == -1 ? null : registry.TryGetByOriginalId(BaseKinds.Tribe, VariantKey, out var tribe) ? tribe : null;
        EntranceFlag = r.Unique();
        LoadSettlerSpawn(r);
        FieldConnection = r.Cell();
        r.Section("Village Territory Updater", 0);
        TerritoryActive = r.Bool();
        r.Section("VillageBulldozing", 0);
        r.Entry(BaseKinds.Building);
        links.Orders = LoadOrderRefs(r);
        Production.InitialInputsRequested = r.Bool();
        if (d.Military.TerritoryBuilding) LoadMilitary(r, links);
        r.Section("VillageGoodFlags", 0);
        int flags = r.Count(8);
        GoodFlags.Clear();
        for (int i = 0; i < flags; i++)
        {
            var good = r.Entry(BaseKinds.Good) ?? throw r.Fail("a good flag without a good");
            GoodFlags[good] = r.Bool();
        }
        TickCounter = r.Int32();
        ResourceSearchCounter = r.Int32();
        if (d.Military.Catapult) LoadCatapult(r);
        LoadUpgrade(r);
        if (d.Depot || d.Military.Casern)
        {
            r.Section("Village Ordering", 0);
            if (LoadIds(r, "Settlers Container").Count > 0) throw r.Fail("the ordering component holds settlers, which the remake does not keep");
        }
        r.Section("Village Hitpoints", 0);
        Hitpoints = r.Int32();
        LoadIds(r, "Logic ReferncesProjectile");                // not kept: the military's projectiles know their target
        if (d.Military.Casern) Training!.Load(r);
        bool sacrifice = d.Production.WorkingMode == BuildingWorkingMode.Sacrifice;
        if (sacrifice)
        {
            var s = Sacrifice;
            r.Section("VillageSacrifice", 0);                   // VillageSacrifice::Load S 00560df0
            s.State = r.Int32();
            s.Active = r.Unique();
            s.SacrificeDefId = r.Int32();
            SacrificeResearchRef = version >= 2 ? (int)r.Unique().Value : -1;
        }
        MarkedOutsideTerritory = version >= 1 && r.Bool();
        LastRegenTick = r.Int32();
        if (sacrifice)
        {
            Sacrifice.FreeTicket = r.Bool();
            Sacrifice.TargetPlayer = r.Int32();
        }
        return links;
    }

    /// <summary>
    /// <c>Depot::Load</c> S 0055ada0: v &lt; 3 has no <c>flag08</c> (true); v0 has one legacy bool instead of the carriers; the
    /// carriers from v2.
    /// </summary>
    void LoadDepot(SaveReader r, LoadLinks links)
    {
        int v = r.Section("VillageDepot", 0, 1, 2, 3);
        DepotFlag08 = v < 3 || r.Bool();
        InputStock.LoadFrom(r);
        OutputStock.LoadFrom(r);
        r.Section("Transport Need Goods", 0);
        int n = r.Count(24);
        var transport = Requests.Transport;
        Requests.Transport = null;
        for (int i = 0; i < n; i++)
        {
            var good = r.Entry(BaseKinds.Good) ?? throw r.Fail("a ware request without a good");
            Requests.AddRequest(good);
            links.RequestPackages.Add(r.Unique());
        }
        Requests.Transport = transport;
        if (LoadIds(r, "Returning Good System").Count > 0) throw r.Fail("returning packages, which the remake does not keep");
        DepotSettlers.Clear();
        if (v == 0) r.Bool();
        else if (v > 1) DepotSettlers.AddRange(LoadIds(r, "Settlers Container"));
    }

    /// <summary>
    /// <c>Construction::Load</c> S 0055e7a0: the ship reference from v1, <c>paused</c> from v2. Returns the builder.
    /// </summary>
    static EntityId LoadConstruction(SaveReader r, ConstructionSite site, out RegistryEntry? type)
    {
        int v = r.Section("VillageConstruction", 0, 1, 2);
        site.RemainingA = r.Single();
        site.RemainingB = r.Single();
        var builder = r.Unique();
        site.Stock.LoadFrom(r);
        type = r.Entry(BaseKinds.Building);
        if (v >= 1) r.Unique();
        site.Paused = v >= 2 && r.Bool();
        return builder;
    }

    /// <summary>
    /// <c>SettlerSpawn::Load</c> S 00564af0: the memory from v1, the regeneration timer from v2.
    /// </summary>
    void LoadSettlerSpawn(SaveReader r)
    {
        int v = r.Section("Village SettlerSpawn", 0, 1, 2);
        SpawnCooldown = r.Int32();
        WoundedMemory.Clear();
        if (v >= 1)
        {
            int n = r.Count(8);
            for (int i = 0; i < n; i++)
            {
                var good = r.Entry(BaseKinds.Good) ?? throw r.Fail("a settler memory without a good");
                int m = r.Count(4);
                var values = new List<int>(m);
                for (int k = 0; k < m; k++) values.Add(r.Int32());
                WoundedMemory[good] = values;
            }
        }
        RegenTimer = v >= 2 ? r.Int32() : 0;
    }

    /// <summary>
    /// <c>Military::Load</c> S 005604d0 for the current layout (v9); the older layouts of military.md §7 are refused.
    /// </summary>
    void LoadMilitary(SaveReader r, LoadLinks links)
    {
        var m = Military;
        r.Section("Village Military", 9);
        r.Section("VillageSoldiers", 0);
        Replace(m.Garrison, LoadIds(r, "Settlers Container"));
        Replace(m.Attackers, LoadIds(r, "Soldiers Container"));
        m.EnemyDistanceA = r.Int32();
        m.CooldownTicks = r.Int32();
        Replace(m.Defenders, LoadIds(r, "Soldiers Container"));
        SoldierKind = r.Int32();
        Fight = r.Unique();
        DestroyCountdown = r.Int32();
        m.EnemyDistanceB = r.Int32();
        m.DefenceFraction = r.Single();
        int slots = r.Int32();
        if (slots < 0 || slots > m.Slots.Length) throw r.Fail($"{slots} military order slots");
        for (int i = 0; i < slots; i++)
        {
            var slot = m.Slots[i];
            r.Section("Soldier Exchange", 0);
            Replace(slot.Waiting, LoadIds(r, "Soldiers Container"));
            links.SlotOrders[i] = LoadOrderRefs(r);
            slot.LoadWeight = r.Single();
        }
        m.UnconnectedTicks = r.Int32();

        static void Replace(List<EntityId> list, List<EntityId> ids)
        {
            list.Clear();
            list.AddRange(ids);
        }
    }

    /// <summary>
    /// <c>Catapult</c> load (S 00567770's mirror): the target seed from v1.
    /// </summary>
    void LoadCatapult(SaveReader r)
    {
        var c = Military.Catapult;
        int v = r.Section("Village Catapult", 0, 1);
        c.Target = r.Cell();
        c.Aim = r.Cell();
        c.RotationStartStamp = r.Single();
        c.LastFireStamp = r.Single();
        c.Direction = r.Int32();
        c.PendingDirection = r.Int32();
        c.Projectile = r.Unique();
        c.TargetSeed = v >= 1 ? r.Int32() : 0;
    }

    /// <summary>
    /// <c>Upgrade</c> load (S 00567410's mirror): while active, a fresh construction and bulldozing helper read back.
    /// </summary>
    void LoadUpgrade(SaveReader r)
    {
        var up = Upgrade;
        r.Section("VillageUpgrade", 0);
        up.Active = r.Bool();
        up.Site = new ConstructionSite();
        up.Target = up.SiteTypeEntry = up.BulldozingType = null;
        up.Builder = EntityId.None;
        if (!up.Active) return;
        up.Target = r.Entry(BaseKinds.Building);
        up.Builder = LoadConstruction(r, up.Site, out var siteType);
        up.SiteTypeEntry = siteType;
        r.Section("VillageBulldozing", 0);
        up.BulldozingType = r.Entry(BaseKinds.Building);
    }
}

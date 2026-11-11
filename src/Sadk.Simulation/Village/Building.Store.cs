using Core.Game.Logic;
using Core.Game.Military;
using Core.Game.Military.Barracks;
using Core.Game.Sacrifices;
using Core.Game.Village.Kernels;
using Core.Game.Village.Orders;
using Core.Game.Work;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// A building's serialisation, all four forms in one place (village-buildings.md §7): the savegame record
/// (Building::StoreSavegame S 0055c470, <see cref="Save"/>) and its mirror Building::Load S 0055d290 (<see cref="Load"/>) with
/// every component's Store and Load, read in Ghidra 2026-10-16; the lockstep checksum (Building::StoreForChecksum S 0055c690,
/// <see cref="WriteChecksum"/>); the remake's state hash (<see cref="WriteState"/>); the remake's extension entry
/// (<see cref="SaveRemakeState"/>). Each component's Save, Load and checksum part follow one another.
/// </para>
/// </remarks>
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
    /// The state the original does not store (<c>Hitpoints+0x10</c> <c>lastRegenTick</c>, <c>VillageSacrifice.freeTicket</c> and
    /// <c>.targetPlayer</c>) is the remake's extension (<see cref="VillageRemakeStateSystem"/>).
    /// </para>
    /// <para>
    /// Not kept by the remake and written empty: the projectile references; a ship-building site's ship reference is the
    /// navy's.
    /// </para>
    /// </summary>
    internal void Save(SaveWriter w, IWorkBehaviour work)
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
            SaveIds(w, "Settlers Container", HomeSettlers);
        }
        w.Section("Village Hitpoints", 0);                      // Hitpoints::Save S 0055b7d0
        w.Int32(Hitpoints);
        SaveIds(w, "Logic ReferncesProjectile", Array.Empty<EntityId>());
        if (d.Military.Casern) (Training ?? new SoldierTraining(this, new MilitaryConfigDef(), null)).Save(w);
        if (work.IsSacrifice) SaveSacrifice(w);
        w.Bool(MarkedOutsideTerritory);
    }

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
    /// the post-load). <paramref name="remakeTail"/>: a remake save from before <see cref="VillageRemakeStateSystem"/>, whose
    /// records end with that system's state (<see cref="VillageSystem"/>'s load decides by the save's sections).
    /// </summary>
    internal LoadLinks Load(SaveReader r, Sadk.Engine.Registry.Registry registry, IWorkBehaviour work, bool remakeTail = false)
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
        Tribe = VariantKey == -1 ? null : registry.TryGetById(BaseKinds.Tribe, VariantKey, out var tribe) ? tribe : null;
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
            HomeSettlers.Clear();
            HomeSettlers.AddRange(LoadIds(r, "Settlers Container"));
        }
        r.Section("Village Hitpoints", 0);
        Hitpoints = r.Int32();
        LoadIds(r, "Logic ReferncesProjectile");                // not kept: the military's projectiles know their target
        if (d.Military.Casern) Training!.Load(r);
        if (work.IsSacrifice) LoadSacrifice(r, version);
        MarkedOutsideTerritory = version >= 1 && r.Bool();
        // a remake save written before core.game.village.remakestate (2026-10-26) kept that state here, after the
        // original's last field: lastRegenTick and, for a sacrifice building, freeTicket and targetPlayer
        if (remakeTail)
        {
            LastRegenTick = r.Int32();
            if (work.IsSacrifice)
            {
                Sacrifice.FreeTicket = r.Bool();
                Sacrifice.TargetPlayer = r.Int32();
            }
        }
        return links;
    }

    /// <summary>
    /// The building's part of <c>NVillage::System</c>'s checksum (village-buildings.md §7) after its type id and owner:
    /// <c>Building::StoreForChecksum</c> S 0055c690 in its order (the components that exist; the original's section tags are
    /// left out, the remake's checksum is its own form).
    /// <list type="number">
    /// <item><description>unique, position; ticker; depot (byte +8, input stock, output stock, requests, the returning packages
    /// <see cref="ReturningPackages"/>, the settler references <see cref="DepotSettlers"/>, as <c>Depot::StoreUntagged</c>
    /// S 0055ae70 writes them); workers (count, the valid slots); deposit and animal references; construction (remainingA,
    /// remainingB, builder, site stock, type, aborted); production (enabled, running);</description></item>
    /// <item><description>reserved +0x38, <c>variantKey</c>, the entrance flag; settler spawn (cooldown, regeneration timer);
    /// field connection; territory updater; order container (the order ids); <c>initialInputsRequested</c>;</description></item>
    /// <item><description>military (<see cref="WriteMilitaryChecksum"/>, with the catapult); good flags; the two search
    /// counters; upgrade (<see cref="WriteUpgradeChecksum"/>); the ordering component's home settlers
    /// (<see cref="HomeSettlers"/>, <c>BuildingOrderingComp</c> +4 through S 00563c00); hit points; the soldier training of a
    /// <c>casern</c> type (<see cref="SoldierTraining.WriteChecksum"/>); for working mode 9 the sacrifice component and the
    /// research reference (<see cref="WriteSacrificeChecksum"/>); the outside mark.</description></item>
    /// </list>
    /// </summary>
    internal void WriteChecksum(ChecksumWriter w, IWorkBehaviour work)
    {
        w.Int64(Id.Value);
        w.Int32(Cell.X);
        w.Int32(Cell.Y);
        Ticker.WriteChecksum(w);
        w.Bool(DepotFlag08);
        InputStock.WriteChecksum(w);
        OutputStock.WriteChecksum(w);
        w.Int32(Requests.Count);
        foreach (var r in Requests.All)
        {
            GoodOrder.WriteId(w, r.Good);
            w.Int64(r.Package.Value);
        }
        w.Int32(ReturningPackages.Count);
        foreach (var id in ReturningPackages) w.Int64(id.Value);
        // Depot::StoreUntagged S 0055ae70: the settler references (+0x74) last
        w.Int32(DepotSettlers.Count);
        foreach (var id in DepotSettlers) w.Int64(id.Value);
        w.Int32(WorkerCount);
        foreach (var s in WorkerSlots)
            if (s.IsValid) w.Int64(s.Value);
        w.Int64(Deposit.Value);
        w.Int64(Animal.Value);
        w.Single(Construction.RemainingA);
        w.Single(Construction.RemainingB);
        w.Int64(OwnBuilder.Value);
        Construction.Stock.WriteChecksum(w);
        w.Int32(ConstructionType?.Id ?? -1);
        w.Bool(Construction.Paused);
        w.Bool(Production.Enabled);
        w.Bool(Production.CycleRunning);
        w.Int32(0);
        w.Int32(VariantKey);
        w.Int64(EntranceFlag.Value);
        w.Int32(SpawnCooldown);
        w.Int32(RegenTimer);
        w.Int32(FieldConnection.X);
        w.Int32(FieldConnection.Y);
        w.Bool(TerritoryActive);
        w.Int32(Orders.Count);
        foreach (var o in Orders) w.Int64(o.Id.Value);
        w.Bool(Production.InitialInputsRequested);
        WriteMilitaryChecksum(w);
        w.Int32(GoodFlags.Count);
        foreach (var (good, enabled) in GoodFlags)
        {
            GoodOrder.WriteId(w, good);
            w.Bool(enabled);
        }
        w.Int32(TickCounter);
        w.Int32(ResourceSearchCounter);
        WriteUpgradeChecksum(w);
        w.Int32(HomeSettlers.Count);
        foreach (var id in HomeSettlers) w.Int64(id.Value);
        w.Int32(Hitpoints);
        if (Definition.Military.Casern) Training?.WriteChecksum(w);
        if (work.IsSacrifice) WriteSacrificeChecksum(w);
        w.Bool(MarkedOutsideTerritory);
    }

    /// <summary>
    /// The building's part of the state hash beyond <see cref="WriteChecksum"/> (the village writes it after its whole
    /// checksum): the entrance cell, <c>lastRegenTick</c> (<see cref="SaveRemakeState"/>), the two stocks' totals, the spawn's
    /// busy flag, the destroyed mark, the blocking size, the stored soldiers' memory (<see cref="SaveSettlerSpawn"/>), and for
    /// working mode 9 the sacrifice component's save-only and remake fields (<see cref="WriteSacrificeState"/>).
    /// </summary>
    internal void WriteState(ChecksumWriter w, IWorkBehaviour work)
    {
        w.Int32(Entrance.X);
        w.Int32(Entrance.Y);
        w.Int32(LastRegenTick);
        w.Int32(InputStock.TotalUnits);
        w.Int32(OutputStock.TotalUnits);
        w.Bool(SpawnBusy);
        w.Bool(Destroyed);
        w.Int32(BlockingSize);
        foreach (var (good, values) in WoundedMemory)
        {
            GoodOrder.WriteId(w, good);
            w.Int32(values.Count);
            foreach (int v in values) w.Int32(v);
        }
        if (work.IsSacrifice) WriteSacrificeState(w);
    }

    /// <summary>
    /// The building's entry of the remake's record <c>Remake Buildings</c> (<see cref="VillageRemakeStateSystem"/>, the state
    /// the original does not save): its id, <c>Hitpoints+0x10</c> <c>lastRegenTick</c>, whether it is a sacrifice building and,
    /// when it is, <c>VillageSacrifice.freeTicket</c> and <c>.targetPlayer</c>.
    /// </summary>
    internal void SaveRemakeState(SaveWriter w, IWorkBehaviour work)
    {
        w.Unique(Id);
        w.Int32(LastRegenTick);
        bool sacrifice = work.IsSacrifice;
        w.Bool(sacrifice);
        if (!sacrifice) return;
        w.Bool(Sacrifice.FreeTicket);
        w.Int32(Sacrifice.TargetPlayer);
    }

    /// <summary>
    /// Reads one entry of <see cref="SaveRemakeState"/> into the building of its id (<paramref name="byId"/>); an id the
    /// village does not hold is read and reported.
    /// </summary>
    internal static void LoadRemakeState(SaveReader r, Func<EntityId, Building?> byId, SaveLoad load)
    {
        var id = r.Unique();
        int lastRegenTick = r.Int32();
        bool sacrifice = r.Bool();
        bool freeTicket = sacrifice && r.Bool();
        int targetPlayer = sacrifice ? r.Int32() : -1;
        if (byId(id) is not { } b)
        {
            load.Warn($"the building {id} of the remake's building state is not in the village");
            return;
        }
        b.LastRegenTick = lastRegenTick;
        if (!sacrifice) return;
        b.Sacrifice.FreeTicket = freeTicket;
        b.Sacrifice.TargetPlayer = targetPlayer;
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
        SaveIds(w, "Returning Good System", ReturningPackages);
        SaveIds(w, "Settlers Container", DepotSettlers);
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
        for (int i = 0; i < n; i++)
        {
            var good = r.Entry(BaseKinds.Good) ?? throw r.Fail("a ware request without a good");
            var package = r.Unique();
            Requests.AddLoaded(good, package);
            links.RequestPackages.Add(package);
        }
        ReturningPackages.Clear();
        ReturningPackages.AddRange(LoadIds(r, "Returning Good System"));
        DepotSettlers.Clear();
        if (v == 0) r.Bool();
        else if (v > 1) DepotSettlers.AddRange(LoadIds(r, "Settlers Container"));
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
    /// <c>NVillage::Military::Store</c> S 005603f0 (<c>Village Military</c> v9, military.md §7) in the checksum, in place 4 for
    /// every type (the save writes it for a <c>territoryBuilding</c> type only): the garrison, the attackers, distance A, the
    /// cooldown, the defenders, the kind, the fight, the destroy countdown, distance B, the defence fraction, 3 and the three
    /// slots (waiting soldiers, orders, load weight), the unconnected counter; then the catapult (<c>Village Catapult</c>
    /// S 00567770: target, aim, the two stamps, direction, pending direction, projectile, seed).
    /// </summary>
    void WriteMilitaryChecksum(ChecksumWriter w)
    {
        var m = Military;
        w.Int32(m.Garrison.Count);
        foreach (var id in m.Garrison) w.Int64(id.Value);
        w.Int32(m.Attackers.Count);
        foreach (var id in m.Attackers) w.Int64(id.Value);
        w.Int32(m.EnemyDistanceA);
        w.Int32(m.CooldownTicks);
        w.Int32(m.Defenders.Count);
        foreach (var id in m.Defenders) w.Int64(id.Value);
        w.Int32(SoldierKind);
        w.Int64(Fight.Value);
        w.Int32(DestroyCountdown);
        w.Int32(m.EnemyDistanceB);
        w.Single(m.DefenceFraction);
        w.UInt32(3);
        foreach (var slot in m.Slots)
        {
            w.Int32(slot.Waiting.Count);
            foreach (var id in slot.Waiting) w.Int64(id.Value);
            w.Int32(slot.Orders.Count);
            foreach (var o in slot.Orders) w.Int64(o.Id.Value);
            w.Single(slot.LoadWeight);
        }
        w.Int32(m.UnconnectedTicks);
        var c = m.Catapult;
        w.Int32(c.Target.X); w.Int32(c.Target.Y);
        w.Int32(c.Aim.X); w.Int32(c.Aim.Y);
        w.Single(c.RotationStartStamp);
        w.Single(c.LastFireStamp);
        w.Int32(c.Direction);
        w.Int32(c.PendingDirection);
        w.Int64(c.Projectile.Value);
        w.Int32(c.TargetSeed);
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

    /// <summary>
    /// The upgrade's part of the checksum (<c>Upgrade::Serialize</c> S 00567410 in <c>StoreForChecksum</c> order):
    /// <c>bActive</c>; when active the target type id, the upgrade construction (remainingA, remainingB, builder, site stock,
    /// type, paused) and the bulldozing helper's type.
    /// </summary>
    void WriteUpgradeChecksum(ChecksumWriter w)
    {
        var up = Upgrade;
        w.Bool(up.Active);
        if (!up.Active) return;
        w.Int32(up.Target?.Id ?? -1);
        w.Single(up.Site.RemainingA);
        w.Single(up.Site.RemainingB);
        w.Int64(up.Builder.Value);
        up.Site.Stock.WriteChecksum(w);
        w.Int32(up.SiteTypeEntry?.Id ?? -1);
        w.Bool(up.Site.Paused);
        w.Int32(up.BulldozingType?.Id ?? -1);
    }

    /// <summary>
    /// <c>VillageSacrifice::StoreSavegame</c> S 00560c30 (<c>VillageSacrifice</c> v0, working mode 9 only): the state, the
    /// running sacrifice, the definition id, then the building's research reference (+0x12c,
    /// <c>NLogic::ReferenceSacrificeDataReseach::Store</c> S 007753b0: a plain i32 index, no tag).
    /// </summary>
    void SaveSacrifice(SaveWriter w)
    {
        var s = Sacrifice;
        w.Section("VillageSacrifice", 0);
        w.Int32(s.State);
        w.Unique(s.Active);
        w.Int32(s.SacrificeDefId);
        w.Int32(s.ResearchRef);
    }

    /// <summary>
    /// <c>VillageSacrifice::Load</c> S 00560df0, then from <c>VillageBuilding</c> v2 the research reference
    /// (<c>ReferenceSacrificeDataReseach::Load</c> S 007753d0: an i32). A remake save written before that was known carries it as
    /// a tagged unique id and is still read.
    /// </summary>
    void LoadSacrifice(SaveReader r, int buildingVersion)
    {
        var s = Sacrifice;
        r.Section("VillageSacrifice", 0);
        s.State = r.Int32();
        s.Active = r.Unique();
        s.SacrificeDefId = r.Int32();
        s.ResearchRef = buildingVersion < 2 ? -1 : r.AtSection("logic UniqueId") ? (int)r.Unique().Value : r.Int32();
    }

    /// <summary>
    /// The sacrifice part of <c>Building::StoreForChecksum</c> S 0055c690, for working mode 9 only, after the soldier training and
    /// before the outside mark: <c>VillageSacrifice::StoreForChecksum</c> S 00560c80 (state and the running sacrifice's
    /// reference, not the definition id), then the research reference.
    /// </summary>
    void WriteSacrificeChecksum(ChecksumWriter w)
    {
        var s = Sacrifice;
        w.Int32(s.State);
        w.Int64(s.Active.Value);
        w.Int32(s.ResearchRef);
    }

    /// <summary>
    /// The save-only part of the sacrifice component (<c>VillageSacrifice::StoreSavegame</c> S 00560c30: the definition id) and
    /// the fields the original does not save (<c>freeTicket</c>, <c>targetPlayer</c>, <see cref="SaveRemakeState"/>), for the
    /// state hash.
    /// </summary>
    void WriteSacrificeState(ChecksumWriter w)
    {
        var s = Sacrifice;
        w.Int32(s.SacrificeDefId);
        w.Bool(s.FreeTicket);
        w.Int32(s.TargetPlayer);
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
    /// The order ids of a container, resolved by the village's relink.
    /// </summary>
    internal static List<EntityId> LoadOrderRefs(SaveReader r) => LoadIds(r, "Order Container");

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
}

using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// The military's section of the logic part (save-format.md §3.3 item 6, military.md §7): <c>NMilitary::System::Store</c>
/// S 0056ffe0, <c>Load</c> S 00570050 and the post-load pass <c>ResolveReferences</c> S 005700e0 (step 11 of
/// <c>NLogic::System::PostLoad</c> S 005273d0). The soldiers' fight states, the buildings' military parts and their catapults are
/// saved with the soldiers and the buildings; they refer to the fights, groups and projectiles by id and resolve them through
/// <see cref="FightById"/>, <see cref="GroupById"/> and <see cref="ProjectileById"/>, which answer right after <see cref="Load"/>.
/// </summary>
[SaveSection(SavePart.Logic, After = "core.game.transport")]
public sealed partial class MilitarySystem : ISaveSection
{
    /// <summary>
    /// <c>FightList::FindById</c> S 00573720: the fight with the id, linear over the fight list; null when none.
    /// </summary>
    public Fight? FightById(EntityId id)
    {
        if (!id.IsValid) return null;
        foreach (var f in fights)
            if (f.Id == id) return f;
        return null;
    }

    /// <summary>
    /// <c>FightGroupList::FindById</c> S 005742f0: the fight group with the id, linear; null when none.
    /// </summary>
    public FightGroup? GroupById(EntityId id)
    {
        if (!id.IsValid) return null;
        foreach (var g in groups)
            if (g.Id == id) return g;
        return null;
    }

    /// <summary>
    /// <c>ProjectileList::FindById</c> S 00573de0: the projectile with the id, linear; null when none.
    /// </summary>
    public Projectile? ProjectileById(EntityId id)
    {
        if (!id.IsValid) return null;
        foreach (var p in projectiles)
            if (p.Id == id) return p;
        return null;
    }

    // ── store ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NMilitary::System::Store</c> S 0056ffe0: the tag <c>MilitarySystem</c> v0, the initialised bool, <c>Military
    /// Distances</c> (S 00574dc0), <c>Military Allocation</c> (S 00574920), <c>Military Attack</c> (S 00575740), the projectiles
    /// (S 00573e50), the fights (S 00573790), the fight groups (S 00574360). Each list: its tag, a bool (the list's byte, true in
    /// a running game as <see cref="WriteChecksum"/> writes it), the count, the records in list order.
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("MilitarySystem", 0);
        w.Bool(Initialised);
        w.Section("Military Distances", 0);
        w.Int32(DistancesCountdown);
        w.Section("Military Allocation", 0);
        w.Int32(AllocationCountdown);
        persistentCache.Save(w);
        w.Section("Military Projectiles", 0);
        w.Bool(true);
        w.Count(projectiles.Count);
        foreach (var p in projectiles) SaveProjectile(w, p);
        w.Section("Military Fights", 0);
        w.Bool(true);
        w.Count(fights.Count);
        foreach (var f in fights) SaveFight(w, f);
        w.Section("Military FightGroups", 0);
        w.Bool(true);
        w.Count(groups.Count);
        foreach (var g in groups) SaveGroup(w, g);
    }

    /// <summary>
    /// <c>MilitaryProjectile::Store</c> S 00572e50: tag <c>Military Projectile</c> v1, unique, i32 type, u32 flight ticks, u32
    /// elapsed ticks, the target (<c>StoreAsTarget</c> S 005730a0: the tag <c>Military Projectile Target</c> v0 before the owner
    /// record), the source, i32 damage.
    /// </summary>
    static void SaveProjectile(SaveWriter w, Projectile p)
    {
        w.Section("Military Projectile", 1);
        w.Unique(p.Id);
        w.Int32(p.Type);
        w.UInt32(unchecked((uint)p.FlightTicks));
        w.UInt32(unchecked((uint)p.ElapsedTicks));
        w.Section("Military Projectile Target", 0);
        SaveOwner(w, p.Target);
        SaveOwner(w, p.Source);
        w.Int32(p.Damage);
    }

    /// <summary>
    /// <c>ProjectileOwner::Store</c> S 00570560: tag <c>Military Projectile Owner</c> v0, i32 kind, the building reference, the
    /// settler reference, the cell, i32 player.
    /// </summary>
    static void SaveOwner(SaveWriter w, ProjectileOwner o)
    {
        w.Section("Military Projectile Owner", 0);
        w.Int32(o.Kind);
        w.Unique(o.Building);
        w.Unique(o.Settler);
        w.Cell(o.Cell);
        w.Int32(o.Player);
    }

    /// <summary>
    /// <c>NMilitary::Fight::Store</c> S 00570d20: tag <c>Military Fight</c> v8, unique, i32 attacker, bool assignDirty, u32 start
    /// countdown, the target reference, the target cell; per side its group references (<c>Logic ReferncesFightGroup</c>
    /// S 0053e370), its soldier list (<see cref="SaveSide"/>) and its contact bool; the gathering mode
    /// (<c>Military GatheringPositionState</c> S 00577240), the three gathering cells (<c>Military GatheringPositions</c>
    /// S 00576bc0), i32 end countdown, bool ending, i32 defender, the ship references (<c>Logic ReferncesShip</c> S 007757f0).
    /// </summary>
    static void SaveFight(SaveWriter w, Fight f)
    {
        w.Section("Military Fight", 8);
        w.Unique(f.Id);
        w.Int32(f.AttackerPlayer);
        w.Bool(f.AssignDirty);
        w.UInt32(unchecked((uint)f.StartCountdown));
        w.Unique(f.Target);
        w.Cell(f.TargetCell);
        for (int side = 0; side < 2; side++)
        {
            References(w, "Logic ReferncesFightGroup", f.Groups[side].Select(g => g.Id).ToList());
            SaveSide(w, f.Sides[side]);
            w.Bool(f.Contact[side]);
        }
        w.Section("Military GatheringPositionState", 0);
        w.Int32(f.GatheringMode);
        w.Section("Military GatheringPositions", 0);
        foreach (var c in f.Gathering) w.Cell(c);
        w.Int32(f.EndCountdown);
        w.Bool(f.Ending);
        w.Int32(f.DefenderPlayer);
        References(w, "Logic ReferncesShip", f.Ships);
    }

    /// <summary>
    /// <c>FightSoldierList::Store</c> S 005767d0: tag <c>Military FightSoldierList</c> v2, the soldier references
    /// (<c>Soldiers Container</c> S 0053d500), i32 gathering slot, <c>everAddedByKind</c> as two i32 (S 00574f10). The current
    /// counts are not stored: the post-load pass recounts them.
    /// </summary>
    static void SaveSide(SaveWriter w, FightSoldierList list)
    {
        w.Section("Military FightSoldierList", 2);
        References(w, "Soldiers Container", list.Soldiers);
        w.Int32(list.GatheringSlot);
        w.Int32(list.EverAddedByKind[0]);
        w.Int32(list.EverAddedByKind[1]);
    }

    /// <summary>
    /// <c>FightGroup::Store</c> S 00573230: tag <c>Military FightGroup</c> v1, unique, the fight reference, the cell, the target
    /// soldier reference, the member references (<c>Soldiers Container</c>), i32 side, i32 kind.
    /// </summary>
    static void SaveGroup(SaveWriter w, FightGroup g)
    {
        w.Section("Military FightGroup", 1);
        w.Unique(g.Id);
        w.Unique(g.Fight.Id);
        w.Cell(g.Cell);
        w.Unique(g.Target);
        References(w, "Soldiers Container", g.Members);
        w.Int32(g.Side);
        w.Int32(g.Kind);
    }

    /// <summary>
    /// A reference container (<c>NLogic::References*::Store</c>, S 0053d500 and its siblings): its tag v0, the u32 count, each
    /// reference's unique (S 00538db0).
    /// </summary>
    static void References(SaveWriter w, string tag, IReadOnlyCollection<EntityId> ids)
    {
        w.Section(tag, 0);
        w.Count(ids.Count);
        foreach (var id in ids) w.Unique(id);
    }

    static List<EntityId> ReadReferences(SaveReader r, string tag)
    {
        r.Section(tag, 0);
        int n = r.Count(20);
        var ids = new List<EntityId>(n);
        for (int i = 0; i < n; i++) ids.Add(r.Unique());
        return ids;
    }

    // ── load ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NMilitary::System::Load</c> S 00570050: the three lists cleared, then the fields in <see cref="Save"/>'s order. Every
    /// object comes back with its stored id; the fights' group lists are resolved once the groups are read, so that
    /// <see cref="FightById"/>, <see cref="GroupById"/> and <see cref="ProjectileById"/> answer for the other sections' relinks.
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        projectiles.Clear();
        groups.Clear();
        fights.Clear();
        r.Section("MilitarySystem", 0);
        Initialised = r.Bool();
        r.Section("Military Distances", 0);
        DistancesCountdown = r.Int32();
        r.Section("Military Allocation", 0);
        AllocationCountdown = r.Int32();
        persistentCache.LoadFrom(r, World.Tick);

        r.Section("Military Projectiles", 0);
        r.Bool();
        int n = r.Count(16);
        for (int i = 0; i < n; i++) projectiles.Add(LoadProjectile(r));

        r.Section("Military Fights", 0);
        r.Bool();
        n = r.Count(16);
        var groupIds = new List<(Fight Fight, List<EntityId>[] Ids)>(n);
        for (int i = 0; i < n; i++)
        {
            var f = LoadFight(r, out var ids);
            fights.Add(f);
            groupIds.Add((f, ids));
        }

        r.Section("Military FightGroups", 0);
        r.Bool();
        n = r.Count(16);
        for (int i = 0; i < n; i++)
            if (LoadGroup(r, load) is { } g) groups.Add(g);

        foreach (var (f, ids) in groupIds)
            for (int side = 0; side < 2; side++)
                foreach (var id in ids[side])
                {
                    if (GroupById(id) is { } g) f.Groups[side].Add(g);
                    else load.Warn($"the fight {f.Id} names the fight group {id}, which is not in the save");
                }
    }

    static Projectile LoadProjectile(SaveReader r)
    {
        r.Section("Military Projectile", 1);
        var p = new Projectile(r.Unique())
        {
            Type = r.Int32(),
            FlightTicks = unchecked((int)r.UInt32()),
            ElapsedTicks = unchecked((int)r.UInt32()),
        };
        r.Section("Military Projectile Target", 0);
        LoadOwner(r, p.Target);
        LoadOwner(r, p.Source);
        p.Damage = r.Int32();
        return p;
    }

    static void LoadOwner(SaveReader r, ProjectileOwner o)
    {
        r.Section("Military Projectile Owner", 0);
        o.Kind = r.Int32();
        o.Building = r.Unique();
        o.Settler = r.Unique();
        o.Cell = r.Cell();
        o.Player = r.Int32();
    }

    /// <summary>
    /// <c>NMilitary::Fight::Load</c> S 00570e30 with its version gates (military.md §7): the target cell from v8; a v1 fight has
    /// one group list before the sides, read into side 0; per side the group list from v2 and the contact bool from v7; the
    /// gathering state from v3; the end countdown and ending from v4; the defender from v5 (before it, the target's owner when
    /// the target resolves, set in <see cref="Relink"/>); the ships from v6.
    /// </summary>
    Fight LoadFight(SaveReader r, out List<EntityId>[] groupIds)
    {
        int v = r.Section("Military Fight", 1, 2, 3, 4, 5, 6, 7, 8);
        var id = r.Unique();
        int attacker = r.Int32();
        bool dirty = r.Bool();
        int start = unchecked((int)r.UInt32());
        var f = new Fight(id, attacker, start)
        {
            AssignDirty = dirty,
            Target = r.Unique(),
        };
        if (v >= 8) f.TargetCell = r.Cell();
        groupIds = new[] { new List<EntityId>(), new List<EntityId>() };
        if (v == 1) groupIds[0].AddRange(ReadReferences(r, "Logic ReferncesFightGroup"));
        for (int side = 0; side < 2; side++)
        {
            if (v >= 2) groupIds[side].AddRange(ReadReferences(r, "Logic ReferncesFightGroup"));
            LoadSide(r, f.Sides[side]);
            if (v >= 7) f.Contact[side] = r.Bool();
        }
        if (v >= 3)
        {
            r.Section("Military GatheringPositionState", 0);
            f.GatheringMode = r.Int32();
            r.Section("Military GatheringPositions", 0);
            for (int i = 0; i < 3; i++) f.Gathering[i] = r.Cell();
        }
        if (v >= 4)
        {
            f.EndCountdown = r.Int32();
            f.Ending = r.Bool();
        }
        if (v >= 5) f.DefenderPlayer = r.Int32();
        else legacyDefender.Add(f);
        if (v >= 6) f.Ships.AddRange(ReadReferences(r, "Logic ReferncesShip"));
        return f;
    }

    /// <summary>
    /// <c>FightSoldierList::Load</c> S 00576810: the soldier references; below v2 one int read and discarded; the gathering slot;
    /// <c>everAddedByKind</c> from v1. The counts by kind start at 0 and are recounted in <see cref="Relink"/>.
    /// </summary>
    static void LoadSide(SaveReader r, FightSoldierList list)
    {
        int v = r.Section("Military FightSoldierList", 0, 1, 2);
        list.Soldiers.Clear();
        list.Soldiers.AddRange(ReadReferences(r, "Soldiers Container"));
        if (v < 2) r.Int32();
        list.GatheringSlot = r.Int32();
        list.CountByKind[0] = list.CountByKind[1] = 0;
        list.EverAddedByKind[0] = list.EverAddedByKind[1] = 0;
        if (v >= 1)
        {
            list.EverAddedByKind[0] = r.Int32();
            list.EverAddedByKind[1] = r.Int32();
        }
    }

    /// <summary>
    /// The load of a fight group (the reader of <c>FightGroup::Store</c> S 00573230): the record, then the group made with its
    /// fight, which the fight list just read must hold (a group never outlives its fight); a group without one is dropped.
    /// </summary>
    FightGroup? LoadGroup(SaveReader r, SaveLoad load)
    {
        r.Section("Military FightGroup", 1);
        var id = r.Unique();
        var fightId = r.Unique();
        var cell = r.Cell();
        var target = r.Unique();
        var members = ReadReferences(r, "Soldiers Container");
        int side = r.Int32(), kind = r.Int32();
        if (FightById(fightId) is not { } fight)
        {
            load.Warn($"the fight group {id} names the fight {fightId}, which is not in the save: dropped");
            return null;
        }
        var g = new FightGroup(id, fight, side, kind, cell) { Target = target };
        g.Members.AddRange(members);
        return g;
    }

    readonly List<Fight> legacyDefender = new();

    /// <summary>
    /// The post-load resolution of <c>Fight::ResolveReferences</c> S 00570920 that needs the other systems' objects: the counts
    /// by kind of each side recounted from the soldiers its list names (<c>MilitaryFightSoldierList_RecountByKind</c>
    /// S 00576aa0; a soldier the settlers do not have is not counted and is reported), the defender of a fight older than v5
    /// taken from its target's owner, and the phase the fight's change notices start from (<see cref="PhaseOf"/>; the remake's
    /// own, not stored). The soldiers' links into the fights, groups and projectiles are the settlers' relinks.
    /// </summary>
    public void Relink(SaveLoad load)
    {
        foreach (var f in fights)
        {
            for (int side = 0; side < 2; side++)
            {
                var list = f.Sides[side];
                list.CountByKind[0] = list.CountByKind[1] = 0;
                foreach (var id in list.Soldiers)
                {
                    if (SoldierById(id) is { } s) list.CountByKind[s.SoldierKind]++;
                    else load.Warn($"the fight {f.Id} names the soldier {id}, which the settlers do not have");
                }
            }
            if (legacyDefender.Contains(f) && BuildingById(f.Target) is { } target) f.DefenderPlayer = target.Owner;
            if (f.Target.IsValid && BuildingById(f.Target) is null) load.Warn($"the fight {f.Id} targets the building {f.Target}, which the village does not have");
            f.Phase = PhaseOf(f);
        }
        legacyDefender.Clear();
        foreach (var g in groups)
        {
            if (g.Target.IsValid && SoldierById(g.Target) is null) load.Warn($"the fight group {g.Id} targets the soldier {g.Target}, which the settlers do not have");
            foreach (var id in g.Members)
                if (SoldierById(id) is null) load.Warn($"the fight group {g.Id} names the soldier {id}, which the settlers do not have");
        }
    }

    /// <summary>
    /// <c>NMilitary::System::ResolveReferences</c> S 005700e0 (post-load step 11): the distances' and the allocation's slots do
    /// nothing; the attack's (S 00575800) empties the transient path cache and stamps it with the tick; every projectile with
    /// flight ticks is announced again (<c>ProjectileList::ResolveReferences</c>, the callback slot +0x98), then every fight
    /// (<c>Fight::ResolveReferences</c> S 00570920 → <c>NotifyFightAdded</c>), in list order, with <see cref="AddReason.Loaded"/>;
    /// each fight's state follows as <see cref="FightChanged"/>.
    /// <para>
    /// The transient cache is left as <see cref="SimSystem.Start"/> made it (empty, stamp 0) instead of stamped with the load
    /// tick: it serves only the attack menu's queries (<see cref="Availability"/>, <see cref="MinAttackerFraction"/>,
    /// <see cref="CountAttackers"/>), so it changes no simulation state, but <see cref="WriteState"/> hashes it, and a stamp the
    /// uninterrupted run does not have would make every loaded game differ from it (a deviation of the presentation only).
    /// </para>
    /// </summary>
    public void PostLoad(SaveLoad load)
    {
        foreach (var p in projectiles)
        {
            if (p.FlightTicks == 0) continue;
            // the source's figure position as the launch passes it (Shoot, FireCatapult); the cell's vertex once the source is gone
            var fine = p.Source.Kind switch
            {
                0 when SoldierById(p.Source.Settler) is { } shooter => shooter.FinePos,
                1 when BuildingById(p.Source.Building) is { } catapult => catapult.FinePos,
                _ => p.Source.Cell.IsNone ? new FinePos(-1, -1) : p.Source.Cell.SampleVertex,
            };
            var source = p.Source.Kind == 1 ? p.Source.Building : p.Source.Settler;
            var target = p.Target.Kind switch { 0 => p.Target.Settler, 1 => p.Target.Building, _ => EntityId.None };
            int launch = World.Tick - p.ElapsedTicks;
            World.Emit(new ProjectileAdded(p.Id, p.Source.Player, p.Source.Cell, fine, p.Type, source, target, p.Target.Cell, launch,
                launch + p.FlightTicks) { Reason = AddReason.Loaded });
        }
        foreach (var f in fights)
        {
            var fine = f.TargetCell.IsNone ? new FinePos(-1, -1) : f.TargetCell.SampleVertex;
            World.Emit(new EntityAdded(f.Id, EntityKind.Fight, null, f.AttackerPlayer, f.TargetCell, fine, AddReason.Loaded));
            World.Emit(new FightChanged(f.Id));
        }
    }
}

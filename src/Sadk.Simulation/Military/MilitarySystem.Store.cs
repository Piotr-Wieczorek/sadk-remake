using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// The military's section of the logic part (save-format.md §3.3 item 6, military.md §7): <c>NMilitary::System::Store</c>
/// S 0056ffe0, <c>Load</c> S 00570050 and the post-load pass <c>ResolveReferences</c> S 005700e0 (step 11 of
/// <c>NLogic::System::PostLoad</c> S 005273d0). The soldiers' fight states, the buildings' military parts and their catapults are
/// saved with the soldiers and the buildings; they refer to the fights, groups and projectiles by id and resolve them through
/// <see cref="FightController.FightById"/>, <see cref="FightController.GroupById"/> and <see cref="ProjectileList.ProjectileById"/>, which answer right after <see cref="Load"/>.
/// </summary>
[SaveSection(SavePart.Logic, After = "core.game.transport")]
public sealed partial class MilitarySystem : ISaveSection
{
    // ── store ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NMilitary::System::Store</c> S 0056ffe0: the tag <c>MilitarySystem</c> v0, the initialised bool, <c>Military
    /// Distances</c> (S 00574dc0), <c>Military Allocation</c> (S 00574920), <c>Military Attack</c> (S 00575740), the projectiles
    /// (S 00573e50), the fights (S 00573790), the fight groups (S 00574360). Each list: its tag, a bool (the list's byte, true in
    /// a running game as <see cref="WriteChecksum"/> writes it), the count, the records in list order.
    /// </summary>
    public void Save(SaveWriter w) => WriteRecord(w, null);

    /// <summary>
    /// The record of <see cref="Save"/>; with <paramref name="next"/> the checksum's form, <c>NMilitary::System::StoreUntagged</c>
    /// S 00570120 (each projectile, fight and group with the global next-id counter in place of its own id).
    /// [decision: closed — format]
    /// </summary>
    void WriteRecord(SaveWriter w, ulong? next)
    {
        w.Section("MilitarySystem", 0);
        w.Bool(Initialised);
        w.Section("Military Distances", 0);
        w.Int32(EnemyDistances.Countdown);
        w.Section("Military Allocation", 0);
        w.Int32(GarrisonAllocation.Countdown);
        AttackDispatch.PersistentCache.Save(w);
        w.Section("Military Projectiles", 0);
        w.Bool(true);
        w.Count(ProjectileList.List.Count);
        foreach (var p in ProjectileList.List) p.Save(w, next);
        w.Section("Military Fights", 0);
        w.Bool(true);
        w.Count(FightController.List.Count);
        foreach (var f in FightController.List) f.Save(w, next);
        w.Section("Military FightGroups", 0);
        w.Bool(true);
        w.Count(FightController.GroupList.Count);
        foreach (var g in FightController.GroupList) g.Save(w, next);
    }

    // ── load ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NMilitary::System::Load</c> S 00570050: the three lists cleared, then the fields in <see cref="Save"/>'s order. Every
    /// object comes back with its stored id; the fights' group lists are resolved once the groups are read, so that
    /// <see cref="FightController.FightById"/>, <see cref="FightController.GroupById"/> and <see cref="ProjectileList.ProjectileById"/> answer for the other sections' relinks.
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        ProjectileList.List.Clear();
        FightController.GroupList.Clear();
        FightController.List.Clear();
        r.Section("MilitarySystem", 0);
        Initialised = r.Bool();
        r.Section("Military Distances", 0);
        EnemyDistances.Countdown = r.Int32();
        r.Section("Military Allocation", 0);
        GarrisonAllocation.Countdown = r.Int32();
        AttackDispatch.PersistentCache.LoadFrom(r, World.Tick);

        r.Section("Military Projectiles", 0);
        r.Bool();
        int n = r.Count(16);
        for (int i = 0; i < n; i++) ProjectileList.List.Add(Projectile.Load(r));

        r.Section("Military Fights", 0);
        r.Bool();
        n = r.Count(16);
        var groupIds = new List<(Fight Fight, List<EntityId>[] Ids)>(n);
        for (int i = 0; i < n; i++)
        {
            var f = Fight.Load(r, KindCount, out var ids, out bool noDefender);
            if (noDefender) legacyDefender.Add(f);
            FightController.List.Add(f);
            groupIds.Add((f, ids));
        }

        r.Section("Military FightGroups", 0);
        r.Bool();
        n = r.Count(16);
        for (int i = 0; i < n; i++)
            if (FightGroup.Load(r, FightController.FightById, load) is { } g) FightController.GroupList.Add(g);

        foreach (var (f, ids) in groupIds)
            for (int side = 0; side < 2; side++)
                foreach (var id in ids[side])
                {
                    if (FightController.GroupById(id) is { } g) f.GroupsOf(side).Add(g);
                    else load.Warn($"the fight {f.Id} names the fight group {id}, which is not in the save");
                }
    }

    readonly List<Fight> legacyDefender = new();

    /// <summary>
    /// The post-load resolution of <c>Fight::ResolveReferences</c> S 00570920 that needs the other systems' objects: the counts
    /// by kind of each side recounted from the soldiers its list names (<c>MilitaryFightSoldierList_RecountByKind</c>
    /// S 00576aa0; a soldier the settlers do not have is not counted and is reported), the defender of a fight older than v5
    /// taken from its target's owner, and the phase the fight's change notices start from (<see cref="FightController.PhaseOf"/>; the remake's
    /// own, not stored). The soldiers' links into the fights, groups and projectiles are the settlers' relinks.
    /// </summary>
    public void Relink(SaveLoad load)
    {
        foreach (var f in FightController.List)
        {
            for (int side = 0; side < 2; side++)
            {
                var list = f.Sides[side];
                var kinds = new List<int>();
                foreach (var id in list.SoldierList)
                {
                    if (SoldierById(id) is { } s) kinds.Add(s.SoldierKind);
                    else load.Warn($"the fight {f.Id} names the soldier {id}, which the settlers do not have");
                }
                list.Recount(kinds);
            }
            if (legacyDefender.Contains(f) && BuildingById(f.Target) is { } target) f.DefenderPlayer = target.Owner;
            if (f.Target.IsValid && BuildingById(f.Target) is null) load.Warn($"the fight {f.Id} targets the building {f.Target}, which the village does not have");
            f.Phase = FightController.PhaseOf(f);
        }
        legacyDefender.Clear();
        foreach (var g in FightController.GroupList)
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
    /// </summary>
    public void PostLoad(SaveLoad load)
    {
        AttackDispatch.TransientCache.Flush(World.Tick);
        foreach (var p in ProjectileList.List)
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
            var target = ProjectileEndOf(p.Target.Kind).TargetOf(p);
            int launch = World.Tick - p.ElapsedTicks;
            World.Emit(new ProjectileAdded(p.Id, p.Source.Player, p.Source.Cell, fine, p.Type, source, target, p.Target.Cell, launch,
                launch + p.FlightTicks) { Reason = AddReason.Loaded });
        }
        foreach (var f in FightController.List)
        {
            var fine = f.TargetCell.IsNone ? new FinePos(-1, -1) : f.TargetCell.SampleVertex;
            World.Emit(new EntityAdded(f.Id, EntityKind.Fight, null, f.AttackerPlayer, f.TargetCell, fine, AddReason.Loaded));
            World.Emit(new FightChanged(f.Id));
        }
    }

    // ── checksum and state ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NMilitary::System::StoreUntagged</c> S 00570120 (military.md §7), item 6 of <c>nGame::System::ComputeChecksum</c>
    /// S 00784080: the system's Store (S 0056ffe0) without its tags, each projectile, fight and group with the global next-id
    /// counter in place of its own id (<c>LogicId_StoreGlobal</c> S 00538760), a fight without its contact bytes
    /// (<c>Fight::StoreUntagged</c> S 00570fb0) and a side without its counts by kind (<c>FightSoldierList::StoreUntagged</c>
    /// S 00576870). The record of <see cref="WriteRecord"/> hashed untagged (<see cref="ChecksumWriter.Record{T}"/>).
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w) =>
        w.Record((System: this, Next: World.Ids.Next), static (s, x) => x.System.WriteRecord(s, x.Next));

    /// <summary>
    /// The whole state: the checksum, then the own ids and what the checksum leaves out (the contact bytes, the counts by kind).
    /// <para>
    /// The transient path cache (<see cref="AttackDispatch.TransientCache"/>) is not state: only the attack menu's queries fill it
    /// (<see cref="Availability(int, EntityId)"/>, <see cref="MinAttackerFraction(int, EntityId)"/>,
    /// <see cref="CountAttackersByKind(int, EntityId, float, bool)"/>), which one machine asks for its own player and which no
    /// command, save or replay carries; no rule of the simulation reads it. In the state hash it would make the military's part of
    /// the lockstep check (<see cref="World.ComputeNetTickCheck"/>) differ between the players of a network match as soon as one of
    /// them looked at an attack, and a world loaded from a save differ from the uninterrupted one.
    /// </para>
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        WriteChecksum(w);
        foreach (var p in Projectiles) w.Int64(p.Id.Value);
        foreach (var f in Fights) f.WriteState(w);
        foreach (var g in Groups) w.Int64(g.Id.Value);
    }
}

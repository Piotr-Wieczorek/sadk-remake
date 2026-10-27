using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <remarks>
/// <para>
/// The fight's serialisation (military.md §7), in one place: the save record (<c>NMilitary::Fight::Store</c> S
/// 00570d20), its load with the version gates, the checksum part (<c>Fight::StoreUntagged</c> S 00570fb0) and the state
/// hash's part; the sides' and the groups' records follow theirs.
/// </para>
/// </remarks>
public sealed partial class Fight
{
    /// <summary>
    /// <c>NMilitary::Fight::Store</c> S 00570d20: tag <c>Military Fight</c> v8, unique, i32 attacker, bool assignDirty, u32 start
    /// countdown, the target reference, the target cell; per side its group references (<c>Logic ReferncesFightGroup</c>
    /// S 0053e370), its soldier list (<see cref="FightSoldierList.Save"/>) and its contact bool; the gathering mode
    /// (<c>Military GatheringPositionState</c> S 00577240), the three gathering cells (<c>Military GatheringPositions</c>
    /// S 00576bc0), i32 end countdown, bool ending, i32 defender, the ship references (<c>Logic ReferncesShip</c> S 007757f0).
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Military Fight", 8);
        w.Unique(Id);
        w.Int32(AttackerPlayer);
        w.Bool(AssignDirty);
        w.UInt32(unchecked((uint)StartCountdown));
        w.Unique(Target);
        w.Cell(TargetCell);
        for (int side = 0; side < 2; side++)
        {
            SaveRefs(w, "Logic ReferncesFightGroup", GroupsOf(side).Select(g => g.Id).ToList());
            Sides[side].Save(w);
            w.Bool(Contact[side]);
        }
        w.Section("Military GatheringPositionState", 0);
        w.Int32(GatheringMode);
        w.Section("Military GatheringPositions", 0);
        foreach (var c in Gathering) w.Cell(c);
        w.Int32(EndCountdown);
        w.Bool(Ending);
        w.Int32(DefenderPlayer);
        SaveRefs(w, "Logic ReferncesShip", Ships);
    }

    /// <summary>
    /// <c>NMilitary::Fight::Load</c> S 00570e30 with its version gates (military.md §7): the target cell from v8; a v1 fight has
    /// one group list before the sides, read into side 0; per side the group list from v2 and the contact bool from v7; the
    /// gathering state from v3; the end countdown and ending from v4; the defender from v5 (before it, the target's owner when
    /// the target resolves, set in the military's relink: <paramref name="noDefender"/>); the ships from v6.
    /// </summary>
    internal static Fight Load(SaveReader r, out List<EntityId>[] groupIds, out bool noDefender)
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
        if (v == 1) groupIds[0].AddRange(ReadRefs(r, "Logic ReferncesFightGroup"));
        for (int side = 0; side < 2; side++)
        {
            if (v >= 2) groupIds[side].AddRange(ReadRefs(r, "Logic ReferncesFightGroup"));
            f.Sides[side].Load(r);
            if (v >= 7) f.SetContact(side, r.Bool());
        }
        if (v >= 3)
        {
            r.Section("Military GatheringPositionState", 0);
            f.GatheringMode = r.Int32();
            r.Section("Military GatheringPositions", 0);
            for (int i = 0; i < 3; i++) f.SetGathering(i, r.Cell());
        }
        if (v >= 4)
        {
            f.EndCountdown = r.Int32();
            f.Ending = r.Bool();
        }
        noDefender = v < 5;
        if (!noDefender) f.DefenderPlayer = r.Int32();
        if (v >= 6)
            foreach (var ship in ReadRefs(r, "Logic ReferncesShip")) f.AddShip(ship);
        return f;
    }

    /// <summary>
    /// <c>Fight::StoreUntagged</c> S 00570fb0: the global id counter, attacker, assignDirty, start countdown, target, target cell,
    /// per side its group references, soldier references and gathering slot, the gathering mode and cells, the end countdown,
    /// ending, the defender, the ships.
    /// </summary>
    internal void WriteChecksum(ChecksumWriter w, ulong next)
    {
        w.UInt64(next);
        w.Int32(AttackerPlayer);
        w.Bool(AssignDirty);
        w.UInt32((uint)StartCountdown);
        w.Int64(Target.Value);
        w.Int32(TargetCell.X); w.Int32(TargetCell.Y);
        for (int side = 0; side < 2; side++)
        {
            w.Int32(groups[side].Count);
            foreach (var g in groups[side]) w.Int64(g.Id.Value);
            w.Int32(sides[side].SoldierList.Count);
            foreach (var s in sides[side].SoldierList) w.Int64(s.Value);
            w.Int32(sides[side].GatheringSlot);
        }
        w.Int32(GatheringMode);
        foreach (var c in gathering) { w.Int32(c.X); w.Int32(c.Y); }
        w.Int32(EndCountdown);
        w.Bool(Ending);
        w.Int32(DefenderPlayer);
        w.Int32(ships.Count);
        foreach (var s in ships) w.Int64(s.Value);
    }

    /// <summary>
    /// The fight's part of the state hash beyond the checksum (the military writes it per fight after the projectiles' ids): its
    /// own id, the two contact bytes, per side the counts by kind and <c>everAddedByKind</c>.
    /// </summary>
    internal void WriteState(ChecksumWriter w)
    {
        w.Int64(Id.Value);
        w.Bool(Contact[0]);
        w.Bool(Contact[1]);
        for (int side = 0; side < 2; side++)
        {
            w.Int32(Sides[side].CountByKind[0]); w.Int32(Sides[side].CountByKind[1]);
            w.Int32(Sides[side].EverAddedByKind[0]); w.Int32(Sides[side].EverAddedByKind[1]);
        }
    }

    /// <summary>
    /// A reference container (<c>NLogic::References*::Store</c>, S 0053d500 and its siblings): its tag v0, the u32 count, each
    /// reference's unique (S 00538db0).
    /// </summary>
    internal static void SaveRefs(SaveWriter w, string tag, IReadOnlyCollection<EntityId> ids)
    {
        w.Section(tag, 0);
        w.Count(ids.Count);
        foreach (var id in ids) w.Unique(id);
    }

    /// <summary>
    /// The load of a reference container of <see cref="SaveRefs"/>.
    /// </summary>
    internal static List<EntityId> ReadRefs(SaveReader r, string tag)
    {
        r.Section(tag, 0);
        int n = r.Count(20);
        var ids = new List<EntityId>(n);
        for (int i = 0; i < n; i++) ids.Add(r.Unique());
        return ids;
    }
}

/// <remarks>
/// <para>
/// The fight side's serialisation: the save record and its load (its checksum part is the fight's).
/// </para>
/// </remarks>
public sealed partial class FightSoldierList
{
    /// <summary>
    /// <c>FightSoldierList::Store</c> S 005767d0: tag <c>Military FightSoldierList</c> v2, the soldier references
    /// (<c>Soldiers Container</c> S 0053d500), i32 gathering slot, <c>everAddedByKind</c> as two i32 (S 00574f10). The current
    /// counts are not stored: the post-load pass recounts them.
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Military FightSoldierList", 2);
        Fight.SaveRefs(w, "Soldiers Container", SoldierList);
        w.Int32(GatheringSlot);
        w.Int32(EverAddedByKind[0]);
        w.Int32(EverAddedByKind[1]);
    }

    /// <summary>
    /// <c>FightSoldierList::Load</c> S 00576810: the soldier references; below v2 one int read and discarded; the gathering slot;
    /// <c>everAddedByKind</c> from v1. The counts by kind start at 0 and are recounted in the military's relink.
    /// </summary>
    internal void Load(SaveReader r)
    {
        int v = r.Section("Military FightSoldierList", 0, 1, 2);
        var soldiers = Fight.ReadRefs(r, "Soldiers Container");
        if (v < 2) r.Int32();
        GatheringSlot = r.Int32();
        int everSword = 0, everBow = 0;
        if (v >= 1)
        {
            everSword = r.Int32();
            everBow = r.Int32();
        }
        Restore(soldiers, everSword, everBow);
    }
}

/// <remarks>
/// <para>
/// The fight group's serialisation: the save record, its load and the checksum part (<c>FightGroup::StoreUntagged</c>
/// S 00573320).
/// </para>
/// </remarks>
public sealed partial class FightGroup
{
    /// <summary>
    /// <c>FightGroup::Store</c> S 00573230: tag <c>Military FightGroup</c> v1, unique, the fight reference, the cell, the target
    /// soldier reference, the member references (<c>Soldiers Container</c>), i32 side, i32 kind.
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Military FightGroup", 1);
        w.Unique(Id);
        w.Unique(Fight.Id);
        w.Cell(Cell);
        w.Unique(Target);
        Fight.SaveRefs(w, "Soldiers Container", Members);
        w.Int32(Side);
        w.Int32(Kind);
    }

    /// <summary>
    /// The load of a fight group (the reader of <c>FightGroup::Store</c> S 00573230): the record, then the group made with its
    /// fight, which the fight list just read must hold (a group never outlives its fight); a group without one is dropped.
    /// </summary>
    internal static FightGroup? Load(SaveReader r, Func<EntityId, Fight?> fightById, SaveLoad load)
    {
        r.Section("Military FightGroup", 1);
        var id = r.Unique();
        var fightId = r.Unique();
        var cell = r.Cell();
        var target = r.Unique();
        var members = Fight.ReadRefs(r, "Soldiers Container");
        int side = r.Int32(), kind = r.Int32();
        if (fightById(fightId) is not { } fight)
        {
            load.Warn($"the fight group {id} names the fight {fightId}, which is not in the save: dropped");
            return null;
        }
        var g = new FightGroup(id, fight, side, kind, cell) { Target = target };
        g.Members.AddRange(members);
        return g;
    }

    /// <summary>
    /// <c>FightGroup::StoreUntagged</c> S 00573320.
    /// </summary>
    internal void WriteChecksum(ChecksumWriter w, ulong next)
    {
        w.UInt64(next);
        w.Int64(Fight.Id.Value);
        w.Int32(Cell.X); w.Int32(Cell.Y);
        w.Int64(Target.Value);
        w.Int32(Members.Count);
        foreach (var m in Members) w.Int64(m.Value);
        w.Int32(Side);
        w.Int32(Kind);
    }
}

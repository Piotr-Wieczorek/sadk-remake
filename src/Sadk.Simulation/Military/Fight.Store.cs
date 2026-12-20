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
    /// [decision: closed — format]
    /// </summary>
    internal void Save(SaveWriter w, ulong? next = null)
    {
        w.Section("Military Fight", 8);
        if (next is { } global) w.Int64(unchecked((long)global));     // Fight::StoreUntagged S 00570fb0
        else w.Unique(Id);
        w.Int32(AttackerPlayer);
        w.Bool(AssignDirty);
        w.UInt32(unchecked((uint)StartCountdown));
        w.Unique(Target);
        w.Cell(TargetCell);
        for (int side = 0; side < 2; side++)
        {
            SaveRefs(w, "Logic ReferncesFightGroup", GroupsOf(side).Select(g => g.Id).ToList());
            Sides[side].Save(w, checksum: next.HasValue);
            if (next is null) w.Bool(Contact[side]);
        }
        w.Section("Military GatheringPositionState", 0);
        w.Int32(GatheringMode);
        w.Section("Military GatheringPositions", 0);
        foreach (var c in Gathering) w.Cell(c);
        w.Int32(EndCountdown);
        w.Bool(Ending);
        w.Int32(DefenderPlayer);
        SaveRefs(w, "Logic ReferncesShip", Ships);
        if (next is null && w.Tails is not null && Sides[0].EverAddedByKind.Count > SoldierKind.BaseCount) SaveKindsTail(w.Tail(KindsTail, Id.Value));
    }

    /// <summary>
    /// The kind of the fight's record tail (<see cref="RecordTails"/>), written only when the match has a mod's soldier kind
    /// (<see cref="MilitarySystem.Kinds"/>), so the base game's saves do not change: the count of the kinds beyond the base game's
    /// two, then per side their counts ever added, the original's record holding the base game's (S 00574f10).
    /// </summary>
    public const string KindsTail = "military.fightkinds";

    void SaveKindsTail(SaveWriter t)
    {
        int more = Sides[0].EverAddedByKind.Count - SoldierKind.BaseCount;
        t.Count(more);
        for (int side = 0; side < 2; side++)
            for (int k = 0; k < more; k++) t.Int32(Sides[side].EverAddedByKind[SoldierKind.BaseCount + k]);
    }

    void LoadKindsTail(SaveReader t)
    {
        int more = t.Count(8);          // per kind two Int32, one per side
        for (int side = 0; side < 2; side++)
            for (int k = 0; k < more; k++) Sides[side].RestoreEverAdded(SoldierKind.BaseCount + k, t.Int32());
    }

    /// <summary>
    /// <c>NMilitary::Fight::Load</c> S 00570e30 with its version gates (military.md §7): the target cell from v8; a v1 fight has
    /// one group list before the sides, read into side 0; per side the group list from v2 and the contact bool from v7; the
    /// gathering state from v3; the end countdown and ending from v4; the defender from v5 (before it, the target's owner when
    /// the target resolves, set in the military's relink: <paramref name="noDefender"/>); the ships from v6; the counts ever added
    /// of a mod's soldier kinds from the record tail (<see cref="KindsTail"/>). <paramref name="kinds"/> is the match's number of
    /// soldier kinds. [decision: closed — the load path: the military's load resolves the groups and recounts the sides after it]
    /// </summary>
    internal static Fight Load(SaveReader r, int kinds, out List<EntityId>[] groupIds, out bool noDefender)
    {
        int v = r.Section("Military Fight", 1, 2, 3, 4, 5, 6, 7, 8);
        var id = r.Unique();
        int attacker = r.Int32();
        bool dirty = r.Bool();
        int start = unchecked((int)r.UInt32());
        var f = new Fight(id, attacker, start, kinds)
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
        if (r.Tails is not null && r.Tail(KindsTail, id.Value) is { } tail) f.LoadKindsTail(tail);
        return f;
    }

    /// <summary>
    /// The fight's part of the state hash beyond the checksum (the military writes it per fight after the projectiles' ids): its
    /// own id, the two contact bytes, per side the counts by kind and <c>everAddedByKind</c> of the base game's two kinds; then,
    /// only in a match with a mod's soldier kind, per side both counts of each further kind.
    /// </summary>
    internal void WriteState(ChecksumWriter w)
    {
        w.Int64(Id.Value);
        w.Bool(Contact[0]);
        w.Bool(Contact[1]);
        for (int side = 0; side < 2; side++)
        {
            w.Int32(Sides[side].CountByKind[SoldierKind.Sword]); w.Int32(Sides[side].CountByKind[SoldierKind.Bow]);
            w.Int32(Sides[side].EverAddedByKind[SoldierKind.Sword]); w.Int32(Sides[side].EverAddedByKind[SoldierKind.Bow]);
        }
        for (int side = 0; side < 2; side++)
            for (int k = SoldierKind.BaseCount; k < Sides[side].CountByKind.Count; k++)
            {
                w.Int32(Sides[side].CountByKind[k]);
                w.Int32(Sides[side].EverAddedByKind[k]);
            }
    }

    /// <summary>
    /// A reference container (<c>NLogic::References*::Store</c>, S 0053d500 and its siblings): its tag v0, the u32 count, each
    /// reference's unique (S 00538db0).
    /// [decision: closed — format]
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
    /// (<c>Soldiers Container</c> S 0053d500), i32 gathering slot, <c>everAddedByKind</c> of the base game's two kinds as two i32
    /// (S 00574f10; a mod's kinds in the fight's record tail, <see cref="Fight.KindsTail"/>). The current counts are not stored:
    /// the post-load pass recounts them.
    /// [decision: closed — format]
    /// </summary>
    internal void Save(SaveWriter w, bool checksum = false)
    {
        w.Section("Military FightSoldierList", 2);
        Fight.SaveRefs(w, "Soldiers Container", SoldierList);
        w.Int32(GatheringSlot);
        if (checksum) return;                                   // FightSoldierList::StoreUntagged S 00576870
        w.Int32(EverAddedByKind[SoldierKind.Sword]);
        w.Int32(EverAddedByKind[SoldierKind.Bow]);
    }

    /// <summary>
    /// <c>FightSoldierList::Load</c> S 00576810: the soldier references; below v2 one int read and discarded; the gathering slot;
    /// <c>everAddedByKind</c> from v1. The counts by kind start at 0 and are recounted in the military's relink.
    /// [decision: closed — format]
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
    /// [decision: closed — format]
    /// </summary>
    internal void Save(SaveWriter w, ulong? next = null)
    {
        w.Section("Military FightGroup", 1);
        if (next is { } global) w.Int64(unchecked((long)global));     // FightGroup::StoreUntagged S 00573320
        else w.Unique(Id);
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
    /// [decision: closed — format]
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
        g.MemberList.AddRange(members);
        return g;
    }

}

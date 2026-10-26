using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// <c>NMilitary::Fight</c> (0xd0, S 00570ae0; military.md §2.7): an attack on one building, with the two side lists
/// (0 attackers, 1 defenders), their groups, the gathering positions and the end countdown.
/// </summary>
public sealed class Fight : IFightView
{
    internal Fight(EntityId id, int attacker, int startCountdown)
    {
        Id = id;
        AttackerPlayer = attacker;
        StartCountdown = startCountdown;
    }

    public EntityId Id { get; }
    public EntityKind Kind => EntityKind.Fight;
    Sadk.Engine.Registry.RegistryEntry? IEntityView.Type => null;
    int IEntityView.Owner => AttackerPlayer;
    MapPos IEntityView.Cell => TargetCell;
    FinePos IEntityView.FinePos => TargetCell.X == -1 ? new FinePos(-1, -1) : TargetCell.SampleVertex;

    /// <summary>
    /// <c>+0x18</c>.
    /// </summary>
    public int AttackerPlayer { get; }

    /// <summary>
    /// <c>+0x1c</c>: −1 until the target is bound; written only while −1 (a capture keeps the old owner).
    /// </summary>
    public int DefenderPlayer { get; internal set; } = -1;

    /// <summary>
    /// <c>+0x20</c>: run the assignment pass at the next update.
    /// </summary>
    public bool AssignDirty { get; internal set; }

    /// <summary>
    /// <c>+0x24</c>: ticks until the fight starts (<c>mi_setWaitForTacticTime</c>).
    /// </summary>
    public int StartCountdown { get; internal set; }

    /// <summary>
    /// <c>+0x28</c>: the target building; none when it went.
    /// </summary>
    public EntityId Target { get; internal set; } = EntityId.None;

    /// <summary>
    /// <c>+0x48</c>: the target's cell when it was bound.
    /// </summary>
    public MapPos TargetCell { get; internal set; } = MapPos.None;

    /// <summary>
    /// <c>+0x50/+0x64</c>: the groups of each side.
    /// </summary>
    public List<FightGroup>[] Groups { get; } = { new(), new() };

    /// <summary>
    /// <c>+0x78/+0x7c</c>: side 0 attackers, side 1 defenders.
    /// </summary>
    public FightSoldierList[] Sides { get; } = { new(), new() };

    /// <summary>
    /// <c>FightAssigner+8/+0xc</c>: the kind each side fights (0 sword, 1 bow).
    /// </summary>
    public int[] TargetKind { get; } = new int[2];

    /// <summary>
    /// <c>+0x94</c>: the gathering mode 0..3 (S 00577210).
    /// </summary>
    public int GatheringMode { get; internal set; }

    /// <summary>
    /// <c>+0x98</c>: the gathering cells: 0 centre, 1 far, 2 near.
    /// </summary>
    public MapPos[] Gathering { get; } = { MapPos.None, MapPos.None, MapPos.None };

    /// <summary>
    /// <c>+0xb4</c>: −1 idle.
    /// </summary>
    public int EndCountdown { get; internal set; } = -1;

    /// <summary>
    /// <c>+0xb8</c>.
    /// </summary>
    public bool Ending { get; internal set; }

    /// <summary>
    /// <c>+0xbc</c>: the ships carrying its soldiers (<c>ReferencesShip</c>): added by <c>Fight::AddShip</c> S 005706f0 from
    /// <c>NavyLink_LinkMilitaryFight</c> S 0053c130 (a sea attack's ship), removed by <c>Fight::RemoveShip</c> S 00571500.
    /// </summary>
    public List<EntityId> Ships { get; } = new();

    /// <summary>
    /// <c>+0xcc/+0xcd</c>: always set together; the archers may shoot.
    /// </summary>
    public bool[] Contact { get; } = new bool[2];

    /// <summary>
    /// The phase (<c>GetPhase</c> S 005708a0): Gathering while the countdown runs, Ending, NoTarget, TargetCaptured (owned by the
    /// attacker), else Fighting.
    /// </summary>
    public FightPhase Phase { get; internal set; } = FightPhase.Gathering;

    IReadOnlyList<EntityId> IFightView.SideSoldiers(int side) => Sides[side].Soldiers;

    MapPos IFightView.GatheringCell(int slot) => Gathering[slot];

    /// <summary>
    /// <c>Fight::IsActive</c> S 00571090 [known]: not (countdown +0x24 running and no target +0x3c), and a side list (+0x78/+0x7c)
    /// or the ship list (+0xc0) is not empty.
    /// </summary>
    public bool IsActive(MilitarySystem m) => Active;

    /// <summary>
    /// <c>Fight::IsActive</c> S 00571090 (<see cref="IsActive"/>).
    /// </summary>
    public bool Active =>
        !(StartCountdown != 0 && !Target.IsValid) && (Sides[0].Soldiers.Count > 0 || Sides[1].Soldiers.Count > 0 || Ships.Count > 0);

    int IFightView.CountByKind(int side, int kind) => Sides[side].CountByKind[kind];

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
            w.Int32(Groups[side].Count);
            foreach (var g in Groups[side]) w.Int64(g.Id.Value);
            w.Int32(Sides[side].Soldiers.Count);
            foreach (var s in Sides[side].Soldiers) w.Int64(s.Value);
            w.Int32(Sides[side].GatheringSlot);
        }
        w.Int32(GatheringMode);
        foreach (var c in Gathering) { w.Int32(c.X); w.Int32(c.Y); }
        w.Int32(EndCountdown);
        w.Bool(Ending);
        w.Int32(DefenderPlayer);
        w.Int32(Ships.Count);
        foreach (var s in Ships) w.Int64(s.Value);
    }
}

/// <summary>
/// <c>ai::military::FightSoldierList</c> (0x2c, S 00576710): a side's soldiers, its gathering slot and the counts by kind.
/// </summary>
public sealed class FightSoldierList
{
    /// <summary>
    /// <c>+0x04</c>: the soldiers in adding order.
    /// </summary>
    public List<EntityId> Soldiers { get; } = new();

    /// <summary>
    /// <c>+0x18</c>: 0 centre, 1 far, 2 near, −1.
    /// </summary>
    public int GatheringSlot { get; internal set; } = -1;

    /// <summary>
    /// <c>+0x1c</c>: the current soldiers per kind ([known] <c>FightSoldierList::Add</c> S 00576710; the fight box
    /// <c>InfoBoxFight::Update</c> S 006382e0 reads +0x1c/+0x20 of both sides).
    /// </summary>
    public int[] CountByKind { get; } = new int[2];

    /// <summary>
    /// <c>+0x24</c>: the soldiers ever added per kind (never decremented; [known] S 00576710).
    /// </summary>
    public int[] EverAddedByKind { get; } = new int[2];

    /// <summary>
    /// <c>Military_IsSubObjEmpty</c> S 00570980 on the defender list: nobody was ever added.
    /// </summary>
    public bool NeverHadMembers => EverAddedByKind[0] == 0 && EverAddedByKind[1] == 0;
}

/// <summary>
/// <c>ai::military::FightGroup</c> (0x78, S 00573420): soldiers of one side and one kind who fight the same enemy soldier.
/// </summary>
public sealed class FightGroup
{
    internal FightGroup(EntityId id, Fight fight, int side, int kind, MapPos cell)
    {
        Id = id;
        Fight = fight;
        Side = side;
        Kind = kind;
        Cell = cell;
    }

    /// <summary>
    /// <c>+0x00</c>.
    /// </summary>
    public EntityId Id { get; }

    /// <summary>
    /// <c>+0x10</c>.
    /// </summary>
    public Fight Fight { get; }

    /// <summary>
    /// <c>+0x30</c>: the group's cell, (−1, −1) none.
    /// </summary>
    public MapPos Cell { get; internal set; }

    /// <summary>
    /// <c>+0x38</c>: the enemy soldier the group fights.
    /// </summary>
    public EntityId Target { get; internal set; } = EntityId.None;

    /// <summary>
    /// <c>+0x58</c>: the members in joining order.
    /// </summary>
    public List<EntityId> Members { get; } = new();

    /// <summary>
    /// <c>+0x6c</c>.
    /// </summary>
    public int Side { get; }

    /// <summary>
    /// <c>+0x70</c>: the members' kind.
    /// </summary>
    public int Kind { get; }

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

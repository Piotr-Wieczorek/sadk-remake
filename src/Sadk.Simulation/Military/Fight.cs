using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// <c>NMilitary::Fight</c> (0xd0, S 00570ae0; military.md §2.7): an attack on one building, with the two side lists
/// (0 attackers, 1 defenders), their groups, the gathering positions and the end countdown. Its state is read here and
/// changed by the military (<see cref="FightController"/>); its end is announced by <see cref="FightEnded"/>, its outcome so far
/// is <see cref="FightController.OutcomeOf"/>.
/// <para>
/// Its state by role (mod-surface.md P14): <see cref="DefenderPlayer"/> and <see cref="TargetCell"/> are identity, written when
/// the target is bound; <see cref="Target"/> is a link (<see cref="FightController.LinkFightToTarget"/>,
/// <see cref="FightController.ReleaseTargetBuilding"/>), as are the sides' soldiers (<see cref="FightController.LinkToFight"/>,
/// <see cref="FightController.UnlinkFromFight"/>) and the groups (<see cref="FightController.CreateGroup"/>,
/// <see cref="FightController.LinkMember"/>, <see cref="FightController.LinkGroupTarget"/>); <see cref="Phase"/>,
/// <see cref="Ending"/> and <see cref="EndCountdown"/> are transitions (the controller's update,
/// <see cref="FightController.RequestCancel"/>, <see cref="FightEnded"/> at the end); <see cref="AssignDirty"/> is a request
/// (<see cref="FightController.RequestReassign"/>); <see cref="StartCountdown"/> is a timer whose duration is data
/// (<c>mi_setWaitForTacticTime</c>); <see cref="GatheringMode"/> and the gathering slots are cursors
/// (<see cref="FightController.UpdateGatheringSlots"/>, the kinds' <c>GatheringSlot</c>). None is free state, so none has a
/// public setter.
/// </para>
/// </summary>
[ModApi]
public sealed partial class Fight : IFightView
{
    internal Fight(EntityId id, int attacker, int startCountdown, int kinds)
    {
        Id = id;
        AttackerPlayer = attacker;
        StartCountdown = startCountdown;
        sides = new[] { new FightSoldierList(kinds), new FightSoldierList(kinds) };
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

    readonly List<FightGroup>[] groups = { new(), new() };
    readonly FightSoldierList[] sides;
    readonly int[] targetKind = new int[2];
    readonly MapPos[] gathering = { MapPos.None, MapPos.None, MapPos.None };
    readonly List<EntityId> ships = new();
    readonly bool[] contact = new bool[2];

    /// <summary>
    /// <c>+0x50/+0x64</c>: the groups of each side. The military changes them (<see cref="FightController"/>).
    /// </summary>
    public IReadOnlyList<IReadOnlyList<FightGroup>> Groups => groups;

    /// <summary>
    /// The groups of a side as the military changes them.
    /// </summary>
    internal List<FightGroup> GroupsOf(int side) => groups[side];

    /// <summary>
    /// <c>+0x78/+0x7c</c>: side 0 attackers, side 1 defenders.
    /// </summary>
    public IReadOnlyList<FightSoldierList> Sides => sides;

    /// <summary>
    /// <c>FightAssigner+8/+0xc</c>: the kind each side fights (a number of <see cref="MilitarySystem.Kinds"/>: the original's 0 sword,
    /// 1 bow), set by the assignment pass (<see cref="FightAssigner"/>).
    /// </summary>
    public IReadOnlyList<int> TargetKind => targetKind;

    internal void SetTargetKind(int side, int kind) => targetKind[side] = kind;

    /// <summary>
    /// <c>+0x94</c>: the gathering mode 0..3 (S 00577210).
    /// </summary>
    public int GatheringMode { get; internal set; }

    /// <summary>
    /// <c>+0x98</c>: the gathering cells: 0 centre, 1 far, 2 near (<see cref="FightCellSearch"/>).
    /// </summary>
    public IReadOnlyList<MapPos> Gathering => gathering;

    internal void SetGathering(int slot, MapPos cell) => gathering[slot] = cell;

    /// <summary>
    /// <c>+0xb4</c>: −1 idle.
    /// </summary>
    public int EndCountdown { get; internal set; } = -1;

    /// <summary>
    /// <c>+0xb8</c>.
    /// </summary>
    public bool Ending { get; internal set; }

    /// <summary>
    /// <c>+0xbc</c>: the ships carrying its soldiers (<c>ReferencesShip</c>): added by <see cref="AddShip"/> from
    /// <c>NavyLink_LinkMilitaryFight</c> S 0053c130 (a sea attack's ship), removed by <see cref="RemoveShip"/>.
    /// </summary>
    public IReadOnlyList<EntityId> Ships => ships;

    /// <summary>
    /// <c>Fight::AddShip</c> S 005706f0: the ship appended.
    /// </summary>
    public void AddShip(EntityId ship) => ships.Add(ship);

    /// <summary>
    /// <c>Fight::RemoveShip</c> S 00571500: the ship out of the list.
    /// </summary>
    public void RemoveShip(EntityId ship) => ships.Remove(ship);

    /// <summary>
    /// The last ship out of the list (the fight's destructor while a ship's link cannot be resolved).
    /// </summary>
    public void RemoveLastShip() => ships.RemoveAt(ships.Count - 1);

    /// <summary>
    /// <c>+0xcc/+0xcd</c>: always set together (<see cref="OpenFire"/>); the archers may shoot.
    /// </summary>
    public IReadOnlyList<bool> Contact => contact;

    /// <summary>
    /// Both contact flags set: the first melee contact, or a side without sword soldiers at the start (military.md §3.6.2).
    /// </summary>
    internal void OpenFire() => contact[0] = contact[1] = true;

    internal void SetContact(int side, bool value) => contact[side] = value;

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
        !(StartCountdown != 0 && !Target.IsValid) && (sides[0].SoldierList.Count > 0 || sides[1].SoldierList.Count > 0 || ships.Count > 0);

    int IFightView.CountByKind(int side, int kind) => Sides[side].CountByKind[kind];
}

/// <summary>
/// <c>ai::military::FightSoldierList</c> (0x2c, S 00576710): a side's soldiers, its gathering slot and the counts by kind, one per
/// soldier kind of the match (<see cref="MilitarySystem.Kinds"/>; the original's two).
/// </summary>
[ModApi]
public sealed partial class FightSoldierList
{
    readonly int[] countByKind, everAddedByKind;

    internal FightSoldierList(int kinds)
    {
        countByKind = new int[kinds];
        everAddedByKind = new int[kinds];
    }

    /// <summary>
    /// <c>+0x04</c>: the soldiers in adding order.
    /// </summary>
    public IReadOnlyList<EntityId> Soldiers => SoldierList;

    /// <summary>
    /// The soldiers as the military iterates and loads them.
    /// </summary>
    internal List<EntityId> SoldierList { get; } = new();

    /// <summary>
    /// <c>+0x18</c>: 0 centre, 1 far, 2 near, −1.
    /// </summary>
    public int GatheringSlot { get; internal set; } = -1;

    /// <summary>
    /// <c>+0x1c</c>: the current soldiers per kind ([known] <c>FightSoldierList::Add</c> S 00576710; the fight box
    /// <c>InfoBoxFight::Update</c> S 006382e0 reads +0x1c/+0x20 of both sides).
    /// </summary>
    public IReadOnlyList<int> CountByKind => countByKind;

    /// <summary>
    /// <c>+0x24</c>: the soldiers ever added per kind (never decremented; [known] S 00576710).
    /// </summary>
    public IReadOnlyList<int> EverAddedByKind => everAddedByKind;

    /// <summary>
    /// <c>Military_IsSubObjEmpty</c> S 00570980 on the defender list: nobody was ever added.
    /// </summary>
    public bool NeverHadMembers
    {
        get
        {
            foreach (int n in everAddedByKind)
                if (n != 0) return false;
            return true;
        }
    }

    /// <summary>
    /// <c>FightSoldierList::Add</c> S 00576710: the soldier appended, its kind counted now and ever.
    /// [decision: closed — one side of the fight link; LinkToFight sets both]
    /// </summary>
    internal void Add(EntityId soldier, int kind)
    {
        SoldierList.Add(soldier);
        countByKind[kind]++;
        everAddedByKind[kind]++;
    }

    /// <summary>
    /// The soldier out of the list, its kind's current count down when it was in it.
    /// </summary>
    internal void Remove(EntityId soldier, int kind)
    {
        if (SoldierList.Remove(soldier)) countByKind[kind]--;
    }

    /// <summary>
    /// A loaded list: the soldiers, no current counts (<see cref="Recount"/>), the counts ever added of the base game's two kinds
    /// (the others come from the fight's record tail, <see cref="RestoreEverAdded"/>).
    /// </summary>
    internal void Restore(IEnumerable<EntityId> soldiers, int everSword, int everBow)
    {
        SoldierList.Clear();
        SoldierList.AddRange(soldiers);
        Array.Clear(countByKind);
        Array.Clear(everAddedByKind);
        everAddedByKind[SoldierKind.Sword] = everSword;
        everAddedByKind[SoldierKind.Bow] = everBow;
    }

    /// <summary>
    /// The count ever added of a kind beyond the base game's, from the fight's record tail; a kind the match does not have is
    /// left out.
    /// </summary>
    internal void RestoreEverAdded(int kind, int count)
    {
        if ((uint)kind < (uint)everAddedByKind.Length) everAddedByKind[kind] = count;
    }

    /// <summary>
    /// The current counts from the kinds of the soldiers that resolve.
    /// </summary>
    internal void Recount(IEnumerable<int> kinds)
    {
        Array.Clear(countByKind);
        foreach (int kind in kinds) countByKind[kind]++;
    }
}

/// <summary>
/// <c>ai::military::FightGroup</c> (0x78, S 00573420): soldiers of one side and one kind who fight the same enemy soldier.
/// </summary>
[ModApi]
public sealed partial class FightGroup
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
    public IReadOnlyList<EntityId> Members => MemberList;

    /// <summary>
    /// The members as the military changes and loads them.
    /// </summary>
    internal List<EntityId> MemberList { get; } = new();

    /// <summary>
    /// <c>+0x6c</c>.
    /// </summary>
    public int Side { get; }

    /// <summary>
    /// <c>+0x70</c>: the members' kind (a number of <see cref="MilitarySystem.Kinds"/>).
    /// </summary>
    public int Kind { get; }
}

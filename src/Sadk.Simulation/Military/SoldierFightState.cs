using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// <c>ai::military::SoldierFightState</c> (0x104, <c>Soldier+0x230</c>; military.md §2.6): the soldier's part in a fight. The
/// original's references are kept as ids for the soldiers and buildings and as object references for the fight and its groups,
/// which the military owns and unlinks before it deletes them.
/// </summary>
public sealed class SoldierFightState
{
    /// <summary>
    /// <c>+0x04</c>: −1 from the constructor (S 0065bbc0), read only by the stores; kept for the checksum.
    /// </summary>
    public int Unused04 { get; set; } = -1;

    /// <summary>
    /// <c>+0x08</c>: the soldiers whose opponent this soldier is.
    /// </summary>
    public List<EntityId> Attackers { get; } = new();

    /// <summary>
    /// <c>+0x20</c>: the building this soldier is linked to as a defender ("list 44").
    /// </summary>
    public EntityId DefendedBuilding { get; set; } = EntityId.None;

    /// <summary>
    /// <c>+0x40</c>: drop the opponent at the next decision.
    /// </summary>
    public bool Retarget { get; set; }

    /// <summary>
    /// <c>+0x48</c>: the enemy soldier this one fights.
    /// </summary>
    public EntityId Opponent
    {
        get => opponent;
        set
        {
            if (opponent == value) return;
            opponent = value;
            Changed?.Invoke();
        }
    }

    EntityId opponent = EntityId.None;

    /// <summary>
    /// Called when <see cref="Opponent"/>, <see cref="Fight"/> or <see cref="InFight"/> changes, what the presentation draws of
    /// the soldier and its building reads (docs/remake/sim-boundary.md §4.4): the soldier marks them for the announcement after
    /// the tick. Presentation bookkeeping: the simulation's results do not depend on it.
    /// </summary>
    internal Action? Changed { get; set; }

    /// <summary>
    /// <c>+0x68</c>: the building this soldier is linked to as an attacker ("list 30").
    /// </summary>
    public EntityId AttackedBuilding { get; set; } = EntityId.None;

    /// <summary>
    /// <c>+0x88</c>: the gathering cell of the soldier's side.
    /// </summary>
    public MapPos CellA { get; set; } = MapPos.None;

    /// <summary>
    /// <c>+0x90</c>: the cell it stands on or walks to in the fight.
    /// </summary>
    public MapPos CellB { get; set; } = MapPos.None;

    /// <summary>
    /// <c>+0x98</c>: the fine position next to the opponent.
    /// </summary>
    public FinePos CellC { get; set; } = new(-1, -1);

    /// <summary>
    /// <c>+0xa0</c>: leaving or has left the fight.
    /// </summary>
    public bool LeftFight { get; set; }

    /// <summary>
    /// <c>+0xa8</c>: the fight.
    /// </summary>
    public Fight? Fight
    {
        get => fight;
        set
        {
            if (fight == value) return;
            fight = value;
            Changed?.Invoke();
        }
    }

    Fight? fight;

    /// <summary>
    /// <c>+0xc8</c>: the enemy groups targeting this soldier.
    /// </summary>
    public List<FightGroup> TargetedBy { get; } = new();

    /// <summary>
    /// <c>+0xe0</c>: the group the soldier is a member of.
    /// </summary>
    public FightGroup? Group { get; set; }

    /// <summary>
    /// <c>+0x100</c>: the running strike will hit.
    /// </summary>
    public bool StrikeHits { get; set; }

    /// <summary>
    /// <c>+0x101</c>: inside a fight (entered after leaving the building).
    /// </summary>
    public bool InFight
    {
        get => inFight;
        set
        {
            if (inFight == value) return;
            inFight = value;
            Changed?.Invoke();
        }
    }

    bool inFight;

    /// <summary>
    /// <c>SoldierFightState::IsInFight</c> S 00566110: the fight reference is valid or <see cref="InFight"/> is set.
    /// </summary>
    public bool IsInFight => Fight is not null || InFight;

    /// <summary>
    /// <c>SoldierFightState::Store</c> S 0065b8b0: the tag <c>Settlers Fight</c> v3, the fight reference and, only when it is
    /// valid, the rest (<see cref="SaveRest"/>). The remake keeps the rest also without a fight (a soldier on its way to attack
    /// a building holds the building before any fight exists): then it goes into the soldier's tail (<paramref name="tail"/>),
    /// after the base's part (<see cref="SaveDeferred"/>; the load learns the soldier's id only from the base). A writer that
    /// keeps its tails inline (<paramref name="tail"/> is <paramref name="w"/>) writes it in place, as remake saves before the
    /// tails did.
    /// [decision: closed — format]
    /// </summary>
    internal void Save(SaveWriter w, SaveWriter tail)
    {
        w.Section("Settlers Fight", 3);
        w.Unique(Fight?.Id ?? EntityId.None);
        if (Fight is not null || ReferenceEquals(tail, w)) SaveRest(w);
    }

    /// <summary>
    /// The rest of a record without a fight into the soldier's tail, after the base (see <see cref="Save"/>).
    /// </summary>
    internal void SaveDeferred(SaveWriter w, SaveWriter tail)
    {
        if (Fight is null && !ReferenceEquals(tail, w)) SaveRest(tail);
    }

    /// <summary>
    /// The fields after the fight reference: int <c>+4</c>, the attackers (<c>ReferencesSoldier::Store</c> S 0053d500: the tag
    /// <c>Soldiers Container</c> v0, count, references), the defended building, bool retarget, the opponent, the attacked
    /// building, cells A and B, vertex C, bool left fight, the groups that target the soldier (<c>Logic ReferncesFightGroup</c>
    /// v0), the group reference, bools strike hits and in fight.
    /// [decision: closed — format]
    /// </summary>
    void SaveRest(SaveWriter w)
    {
        w.Int32(Unused04);
        w.Section("Soldiers Container", 0);
        w.Count(Attackers.Count);
        foreach (var a in Attackers) w.Unique(a);
        w.Unique(DefendedBuilding);
        w.Bool(Retarget);
        w.Unique(Opponent);
        w.Unique(AttackedBuilding);
        w.Cell(CellA);
        w.Cell(CellB);
        w.Fine(CellC);
        w.Bool(LeftFight);
        w.Section("Logic ReferncesFightGroup", 0);
        w.Count(TargetedBy.Count);
        foreach (var g in TargetedBy) w.Unique(g.Id);
        w.Unique(Group?.Id ?? EntityId.None);
        w.Bool(StrikeHits);
        w.Bool(InFight);
    }

    /// <summary>
    /// The load of <see cref="Save"/>: the fields; the fight, the groups that target the soldier and the group come back as ids
    /// for the soldier's relink. Returns whether the rest is still to read from the soldier's tail (<see cref="LoadDeferred"/>):
    /// a record without a fight of a save with tails apart. One of the original's saves has no rest without a fight (the
    /// fields keep the constructor's values).
    /// [decision: closed — format]
    /// </summary>
    internal bool Load(SaveReader r, out EntityId fight, out List<EntityId> targetedBy, out EntityId group)
    {
        r.Section("Settlers Fight", 3);
        fight = r.Unique();
        targetedBy = new List<EntityId>();
        group = EntityId.None;
        Attackers.Clear();
        if (!fight.IsValid)
        {
            if (r.OriginalSave) return false;   // S 0065b8b0: the original writes the rest only with a fight
            if (r.Tails is not null) return true;
        }
        LoadRest(r, targetedBy, out group);
        return false;
    }

    /// <summary>
    /// The rest of a record without a fight from the soldier's tail (<see cref="SaveDeferred"/>); none when the save has no
    /// tail for the soldier.
    /// </summary>
    internal void LoadDeferred(SaveReader? tail, List<EntityId> targetedBy, ref EntityId group)
    {
        if (tail is not null) LoadRest(tail, targetedBy, out group);
    }

    void LoadRest(SaveReader r, List<EntityId> targetedBy, out EntityId group)
    {
        Unused04 = r.Int32();
        r.Section("Soldiers Container", 0);
        int n = r.Count(20);
        for (int i = 0; i < n; i++) Attackers.Add(r.Unique());
        DefendedBuilding = r.Unique();
        Retarget = r.Bool();
        Opponent = r.Unique();
        AttackedBuilding = r.Unique();
        CellA = r.Cell();
        CellB = r.Cell();
        CellC = r.Fine();
        LeftFight = r.Bool();
        r.Section("Logic ReferncesFightGroup", 0);
        n = r.Count(20);
        for (int i = 0; i < n; i++) targetedBy.Add(r.Unique());
        group = r.Unique();
        StrikeHits = r.Bool();
        InFight = r.Bool();
    }

    /// <summary>
    /// <c>StoreUntagged</c> S 0065ba40: int <c>+4</c> first, then the fight reference and the rest whatever the validity;
    /// <c>leftFight</c> as an int.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        w.Int32(Unused04);
        w.Int64(Fight?.Id.Value ?? -1);
        w.Int32(Attackers.Count);
        foreach (var a in Attackers) w.Int64(a.Value);
        w.Int64(DefendedBuilding.Value);
        w.Bool(Retarget);
        w.Int64(Opponent.Value);
        w.Int64(AttackedBuilding.Value);
        w.Int32(CellA.X); w.Int32(CellA.Y);
        w.Int32(CellB.X); w.Int32(CellB.Y);
        w.Int32(CellC.X); w.Int32(CellC.Y);
        w.Int32(LeftFight ? 1 : 0);
        w.Int32(TargetedBy.Count);
        foreach (var g in TargetedBy) w.Int64(g.Id.Value);
        w.Int64(Group?.Id.Value ?? -1);
        w.Bool(StrikeHits);
        w.Bool(InFight);
    }
}

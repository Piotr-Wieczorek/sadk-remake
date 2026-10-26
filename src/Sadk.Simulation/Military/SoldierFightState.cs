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
    public EntityId Opponent { get; set; } = EntityId.None;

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
    public Fight? Fight { get; set; }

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
    public bool InFight { get; set; }

    /// <summary>
    /// <c>SoldierFightState::IsInFight</c> S 00566110: the fight reference is valid or <see cref="InFight"/> is set.
    /// </summary>
    public bool IsInFight => Fight is not null || InFight;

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

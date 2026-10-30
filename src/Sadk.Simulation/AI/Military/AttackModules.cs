using Core.Game.AI.Needs;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Military;

/// <summary>
/// <c>NAI::AttackTarget</c> (0x1c, three in the target selection; store S 005a9a20): a low-res target area, its radius (the field
/// the original names <c>kind</c>; its only writer passes 12), the game time it was chosen and the enemy player.
/// </summary>
/// <remarks>
/// <para>
/// The attack modules of the computer player's MilitarySystem (ai-player.md §2.1, §3.12, §3.13; read 2026-10-25): the
/// AttackSystem (+0x84) with its target selection (+0xc) and execution (+0x6c), the MilitaryLimiter (+0x28c), the attack
/// watches (+0x26c) and the fight history (+0x278). The rules that need the player live in AiPlayer.Military.cs.
/// </para>
/// </remarks>
public sealed class AttackTarget
{
    /// <summary>
    /// +0x08 / +0x0c: the low-res cell; x &lt; 0 = a free slot.
    /// </summary>
    public GridPos Pos { get; internal set; } = GridPos.None;

    /// <summary>
    /// +0x10: the candidate radius in map cells around the area's map position (cell × 8); 0 from the constructor.
    /// </summary>
    public int Radius { get; internal set; }

    /// <summary>
    /// +0x14: <c>GameSystem.nextTickTime</c> when set.
    /// </summary>
    public float Time { get; internal set; }

    /// <summary>
    /// +0x18: the enemy player; −1 from the constructor.
    /// </summary>
    public int Player { get; internal set; } = -1;

    public bool IsSet => Pos.X >= 0;

    /// <summary>
    /// <c>AttackTarget::Set(pos, kind, player)</c> S 005a9ae0.
    /// </summary>
    internal void Set(GridPos pos, int radius, int player, float now)
    {
        Pos = pos;
        Radius = radius;
        Time = now;
        Player = player;
    }

    /// <summary>
    /// <c>Generic_ResetPair_08</c>: only the position goes back to (−1, −1); radius, time and player stay.
    /// </summary>
    internal void ResetPos() => Pos = GridPos.None;

    internal void Write(ChecksumWriter w)
    {
        AiState.Pos(w, Pos);
        w.Int32(Radius);
        w.Single(Time);
        w.Int32(Player);
    }
}

/// <summary>
/// <c>NAI::AttackTargetSelection</c> (<c>AttackSystem+0x0c</c>; store S 005a85b0): the three target areas the execution works on.
/// <see cref="AiMilitarySystem.ChooseNewAttackTarget"/> fills a free one.
/// </summary>
public sealed class AttackTargetSelection
{
    public bool Active { get; internal set; }

    public AttackTarget[] Targets { get; } = { new(), new(), new() };

    /// <summary>
    /// <c>AttackTargetSelection::IsTargetCell</c> S 005a84d0: a set slot holds this low-res cell.
    /// </summary>
    public bool IsTargetCell(GridPos p)
    {
        foreach (var t in Targets)
            if (t.Pos.X >= 0 && t.Pos.X == p.X && t.Pos.Y == p.Y) return true;
        return false;
    }

    /// <summary>
    /// <c>AiCellSlots3_ResetAll</c> S 005a84a0 (from <c>AttackSystem::Deactivate</c>): every set slot's position reset, inactive.
    /// </summary>
    internal void Reset()
    {
        foreach (var t in Targets)
            if (t.Pos.X >= 0) t.ResetPos();
        Active = false;
    }

    internal void Write(ChecksumWriter w)
    {
        w.Bool(Active);
        foreach (var t in Targets) t.Write(w);
    }
}

/// <summary>
/// <c>NAI::AttackExecution</c> (<c>AttackSystem+0x6c</c>; store S 005a0620): per slot of the target selection the primary target
/// (the building of the started attack) and the secondary target (a weakly defended building attacked with the minimum
/// fraction), as map positions; the fallback expansion request (+0x40) is <see cref="AiMilitarySystem.AttackExpansionTarget"/>.
/// <see cref="AiMilitarySystem.UpdateAttackExecution"/> runs it.
/// </summary>
public sealed class AttackExecution
{
    public bool Active { get; internal set; }

    /// <summary>
    /// +0x10 + slot × 0x10: the primary target positions.
    /// </summary>
    public MapPos[] Primary { get; } = { MapPos.None, MapPos.None, MapPos.None };

    /// <summary>
    /// +0x18 + slot × 0x10: the secondary target positions.
    /// </summary>
    public MapPos[] Secondary { get; } = { MapPos.None, MapPos.None, MapPos.None };

    /// <summary>
    /// The hex distance below which a position is near a slot's (<c>IsNearAnySlotCell</c>: <c>CMP EAX,0x10; JL</c> at S 005a07ce).
    /// </summary>
    public const int NearSlotDistance = 16;

    /// <summary>
    /// <c>AttackExecution::IsNearAnySlotCell(pos, which)</c> S 005a07b0: a set position (x ≠ −1) of the three slots, the primary
    /// ones for <paramref name="secondary"/> false, the secondary ones else, lies at hex distance below 16.
    /// </summary>
    public bool IsNearAnySlotCell(MapPos pos, bool secondary)
    {
        var list = secondary ? Secondary : Primary;
        foreach (var p in list)
            if (p.X != -1 && HexGrid.Distance(pos, p) < NearSlotDistance) return true;
        return false;
    }
}

/// <summary>
/// <c>NAI::AttackSystem</c> (<c>MilitarySystem+0x84</c>; store S 00599ad0): active, the target selection, the execution and the
/// attack budget (+0xc0, <c>MilitarySystem+0x144</c>: −1 unlimited, else the evaluation rounds left; the limiter and the map
/// script's <c>ai_setAllowedAttackCount</c> / <c>ai_setAttackEnable</c> write it).
/// </summary>
public sealed class AttackSystem
{
    public bool Active { get; internal set; }

    public AttackTargetSelection Selection { get; } = new();

    public AttackExecution Execution { get; } = new();

    /// <summary>
    /// +0xc0 <c>delayTicks</c> (§3.12 "budget"): −1 from <c>Activate</c>.
    /// </summary>
    public int Budget { get; set; } = -1;

    /// <summary>
    /// <c>AttackSystem::Activate</c> S 00599a40: the selection and the execution active, the budget −1, active.
    /// </summary>
    internal void Activate()
    {
        Selection.Active = true;
        Execution.Active = true;
        Budget = -1;
        Active = true;
    }

    internal void Write(ChecksumWriter w, ExpansionTarget request)
    {
        w.Bool(Active);
        Selection.Write(w);
        w.Bool(Execution.Active);
        for (int i = 0; i < 3; i++)
        {
            AiState.Pos(w, Execution.Primary[i]);
            AiState.Pos(w, Execution.Secondary[i]);
        }
        request.Write(w);
        w.Int32(Budget);
    }
}

/// <summary>
/// <c>NAI::MilitaryLimiter</c> (<c>MilitarySystem+0x28c</c>; store S 00597c00): the clock of the next attack budget grant.
/// </summary>
public sealed class MilitaryLimiter
{
    /// <summary>
    /// +0x08: set by <c>MilitarySystem::Activate</c> (S 005a43e0), cleared by <c>Deactivate</c>; no rule reads it.
    /// </summary>
    public bool Active { get; internal set; }

    /// <summary>
    /// +0x0c: the AI tick (<c>tick + 5 · index</c>) after which the next budget is granted; 0 from <c>Activate</c>.
    /// </summary>
    public uint NextTick { get; internal set; }

    internal void Write(ChecksumWriter w)
    {
        w.Bool(Active);
        w.UInt32(NextTick);
    }
}

/// <summary>
/// <c>ai::ai_military::AttackWatch</c> (0x40; <c>AiAttackWatch_Init</c> S 0059b230, store S 0059b170): one per fight the computer
/// player attacks or defends, keyed by the fight's Unique.
/// </summary>
public sealed class AttackWatch
{
    /// <summary>
    /// +0x04 <c>bInitialized</c>: set by <c>AiAttackWatch_InitFromAttack</c> S 0059b3f0.
    /// </summary>
    public bool Initialized { get; internal set; }

    /// <summary>
    /// +0x08 the Unique and +0x18 the reference: the fight.
    /// </summary>
    public EntityId Fight { get; internal set; } = EntityId.None;

    /// <summary>
    /// +0x38 <c>bHandled</c>: the retreat or self-destruction roll was made.
    /// </summary>
    public bool Handled { get; internal set; }

    internal void Write(ChecksumWriter w)
    {
        w.Bool(Initialized);
        w.Int64(Fight.Value);
        w.Int64(Fight.Value);
        w.Bool(Handled);
    }
}

/// <summary>
/// <c>ai::ai_military::AiFightData</c> (0x18; <c>InitFromWatch</c> S 0059b5b0, store S 0059b650): a fight of the computer
/// player as it stood when its start countdown ran out.
/// </summary>
public sealed class AiFightRecord
{
    /// <summary>
    /// +0x00: the other party.
    /// </summary>
    public int Opponent { get; internal set; } = -1;

    /// <summary>
    /// +0x04: 1 when the computer player defended (the fight's attacker is another player), 0 when it attacked.
    /// </summary>
    public int WeDefend { get; internal set; }

    /// <summary>
    /// +0x08 / +0x0c: the sizes of the fight's side lists (+0x78 attackers, +0x7c defenders) at that moment.
    /// </summary>
    public uint AttackerCount { get; internal set; }

    /// <inheritdoc cref="AttackerCount"/>
    public uint DefenderCount { get; internal set; }

    /// <summary>
    /// +0x10 / +0x14: the target building's cell.
    /// </summary>
    public MapPos Pos { get; internal set; } = MapPos.None;

    /// <summary>
    /// <c>AiFightData::GetOwnSideCount</c> S 0059b490: the count of the computer player's own side.
    /// </summary>
    public uint OwnSideCount => WeDefend == 0 ? AttackerCount : DefenderCount;

    /// <summary>
    /// <c>AiFightData::GetCountOtherSide</c> S 0059b4a0: the other side's count.
    /// </summary>
    public uint OtherSideCount => WeDefend == 0 ? DefenderCount : AttackerCount;

    internal void CopyFrom(AiFightRecord o)
    {
        Opponent = o.Opponent;
        WeDefend = o.WeDefend;
        AttackerCount = o.AttackerCount;
        DefenderCount = o.DefenderCount;
        Pos = o.Pos;
    }

    internal void Write(ChecksumWriter w)
    {
        w.Int32(Opponent);
        w.Int32(WeDefend);
        w.UInt32(AttackerCount);
        w.UInt32(DefenderCount);
        AiState.Pos(w, Pos);
    }
}

/// <summary>
/// <c>ai::ai_military::StrengthTally</c> (§3.12 "Strength ratio"): per soldier kind the summed strength (+0x00) and the count
/// (+0x08). All arithmetic is float32 in the original's order: the x87 runs at 24-bit precision (<see cref="Logic.X87Single"/>),
/// so every operation rounds to a float.
/// </summary>
[Sadk.Engine.ModApi]
public sealed class StrengthTally
{
    public float[] Strength { get; } = new float[2];

    public int[] Count { get; } = new int[2];

    /// <summary>
    /// <c>StrengthTally::GetEffectiveKind(opponent, kind)</c> S 0059efe0 [known: disassembly]: kind 1 its strength; kind 0 its
    /// strength times <see cref="SuperiorityFactor"/> of <c>count[0] / n</c>, <c>n</c> the opponent's kind-0 count, else its kind-1
    /// count, else 0.1 (S 007e02a8).
    /// </summary>
    public float EffectiveKind(StrengthTally opponent, int kind)
    {
        if (kind == 1) return Strength[1];
        float own = Count[0];
        float n = opponent.Count[0];
        if (n == 0f)
        {
            n = opponent.Count[1];
            if (n == 0f) n = 0.1f;
        }
        float ratio = own / n;
        return Strength[0] * SuperiorityFactor(ratio);
    }

    /// <summary>
    /// <c>StrengthTally::GetEffectiveTotal(opponent)</c> S 0059f070: <c>(0 + effective(0)) + effective(1)</c>.
    /// </summary>
    public float EffectiveTotal(StrengthTally opponent)
    {
        float sum = 0f;
        for (int kind = 0; kind < 2; kind++) sum = EffectiveKind(opponent, kind) + sum;
        return sum;
    }

    /// <summary>
    /// <c>AiStrengthTally_ComputeRatioSquared(ours, theirs)</c> S 0059f0b0 (inlined in S 0059f100) [known: disassembly]: 1000
    /// (S 007e34fc) unless their effective total is above 0.5, else <c>(ours / theirs)²</c>, the quotient rounded to a float first.
    /// </summary>
    public static float RatioSquared(StrengthTally ours, StrengthTally theirs)
    {
        float t = theirs.EffectiveTotal(ours);
        if (!(0.5f < t)) return 1000f;
        float q = ours.EffectiveTotal(theirs) / t;
        return q * q;
    }

    /// <summary>
    /// <c>Military_GetNumericSuperiorityFactor(x)</c> S 0052de30 with <c>MilitaryConfig::ComputeRatioBonus</c> S 00553f70
    /// [known: disassembly]: <c>r = x &gt; 1 ? x : 1</c>, <c>b = (r − 1) × 0.2</c> (the f32 0.2 widened, S 007e6d70), 0 unless above
    /// 0, then <c>(b + 1) / r</c>, each step rounded to a float.
    /// </summary>
    public static float SuperiorityFactor(float x)
    {
        float r = x > 1f ? x : 1f;
        float b = (r - 1f) * 0.2f;
        if (!(b > 0f)) b = 0f;
        return (b + 1f) / r;
    }
}

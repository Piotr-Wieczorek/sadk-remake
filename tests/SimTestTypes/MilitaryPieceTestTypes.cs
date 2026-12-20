using Core.Game.Military;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// The military pieces' test mods (Simulation/MilitaryFightTacticsTests, MilitaryAttackPolicyTests, CatapultTests), as a mod of
// owner "test" brings them: a layer over every step of military.fight that counts each step asked and, when the world's probe
// says so, fights without groups (every group plan one soldier against one target), and one over every step of military.attack
// and of military.catapult that answers a step itself when the test says so; each through a system of the world (pieces keep
// no match state).

/// <summary>
/// What the fight layer (<see cref="ProbeFightTactics"/>) saw: per step the times it was asked, and whether it makes every group
/// one soldier.
/// </summary>
[SimSystem("test.fightProbe")]
public sealed class FightTacticsProbe : SimSystem
{
    public Dictionary<string, int> Asked { get; } = new();

    public bool Singles { get; set; }

    public void Count(string step) => Asked[step] = Asked.GetValueOrDefault(step) + 1;
}

/// <summary>
/// A mod's fight over core.game's that counts its steps and, with <see cref="FightTacticsProbe.Singles"/>, plans groups of one.
/// </summary>
[SlotImplementation(MilitaryNames.Fight)]
public sealed class ProbeFightTactics(IFightTactics below) : FightTactics(below)
{
    static FightTacticsProbe? Probe(in FightContext c, string step)
    {
        if (!c.Military.World.TryGetSystem<FightTacticsProbe>(out var p)) return null;
        p.Count(step);
        return p;
    }

    public override int TargetKind(in FightContext c, int side)
    {
        Probe(c, nameof(TargetKind));
        return base.TargetKind(c, side);
    }

    public override int Score(in FightContext c, Soldier candidate, MapPos from)
    {
        Probe(c, nameof(Score));
        return base.Score(c, candidate, from);
    }

    public override FightGroupSizePlan GroupPlan(in FightContext c, int side, int kind, int own, int enemy) =>
        Probe(c, nameof(GroupPlan)) is { Singles: true } ? new FightGroupSizePlan(1, 1, 0, Math.Min(own, enemy)) : base.GroupPlan(c, side, kind, own, enemy);

    public override MapPos GatheringCell(in FightContext c, int side, Soldier s, MapPos exempt)
    {
        Probe(c, nameof(GatheringCell));
        return base.GatheringCell(c, side, s, exempt);
    }

    public override MapPos GroupCell(in FightContext c, int side, int kind, MapPos exempt)
    {
        Probe(c, nameof(GroupCell));
        return base.GroupCell(c, side, kind, exempt);
    }

    public override MapPos FightCell(in FightContext c, Soldier s)
    {
        Probe(c, nameof(FightCell));
        return base.FightCell(c, s);
    }

    public override FinePos FightSlot(in FightContext c, Soldier s)
    {
        Probe(c, nameof(FightSlot));
        return base.FightSlot(c, s);
    }

    public override bool ShouldLeave(in FightContext c, Soldier s)
    {
        Probe(c, nameof(ShouldLeave));
        return base.ShouldLeave(c, s);
    }

    public override void Conquer(in FightContext c, Soldier s, Building target)
    {
        Probe(c, nameof(Conquer));
        base.Conquer(c, s, target);
    }
}

/// <summary>
/// What the attack layer (<see cref="ProbeAttackPolicy"/>) saw and what it answers: per step the times it was asked, and the
/// answers a test set (by step name; a step without one asks the attack below).
/// </summary>
[SimSystem("test.attackProbe")]
public sealed class AttackPolicyProbe : SimSystem
{
    public Dictionary<string, int> Asked { get; } = new();

    public Dictionary<string, object?> Answers { get; } = new();

    public bool Answer<T>(string step, out T answer)
    {
        Asked[step] = Asked.GetValueOrDefault(step) + 1;
        if (Answers.TryGetValue(step, out var a))
        {
            answer = (T)a!;
            return true;
        }
        answer = default!;
        return false;
    }
}

/// <summary>
/// A mod's attack over core.game's that changes nothing unless its world's <see cref="AttackPolicyProbe"/> holds an answer.
/// </summary>
[SlotImplementation(MilitaryNames.Attack)]
public sealed class ProbeAttackPolicy(IAttackPolicy below) : AttackPolicy(below)
{
    static AttackPolicyProbe? Probe(in AttackContext c) => c.Military.World.TryGetSystem<AttackPolicyProbe>(out var p) ? p : null;

    public override int TargetState(in AttackContext c, Building target) =>
        Probe(c) is { } p && p.Answer(nameof(TargetState), out int a) ? a : base.TargetState(c, target);

    public override int Availability(in AttackContext c, int player, Building target) =>
        Probe(c) is { } p && p.Answer(nameof(Availability), out int a) ? a : base.Availability(c, player, target);

    public override bool ProvidesAttackers(in AttackContext c, Building b) =>
        Probe(c) is { } p && p.Answer(nameof(ProvidesAttackers), out bool a) ? a : base.ProvidesAttackers(c, b);

    public override Soldier? PickAttacker(in AttackContext c, Building b, int level) =>
        Probe(c) is { } p && p.Answer(nameof(PickAttacker), out Soldier? a) ? a : base.PickAttacker(c, b, level);
}

/// <summary>
/// What the catapult layer (<see cref="ProbeCatapultPolicy"/>) saw and what it answers: per step the times it was asked, and the
/// answers a test set (by step name; <c>OnHit</c> answered <c>true</c> lands the stone without effect).
/// </summary>
[SimSystem("test.catapultProbe")]
public sealed class CatapultPolicyProbe : SimSystem
{
    public Dictionary<string, int> Asked { get; } = new();

    public Dictionary<string, object?> Answers { get; } = new();

    public bool Answer<T>(string step, out T answer)
    {
        Asked[step] = Asked.GetValueOrDefault(step) + 1;
        if (Answers.TryGetValue(step, out var a))
        {
            answer = (T)a!;
            return true;
        }
        answer = default!;
        return false;
    }
}

/// <summary>
/// A mod's catapult over core.game's that changes nothing unless its world's <see cref="CatapultPolicyProbe"/> holds an answer.
/// </summary>
[SlotImplementation(MilitaryNames.Catapult)]
public sealed class ProbeCatapultPolicy(ICatapultPolicy below) : CatapultPolicy(below)
{
    static CatapultPolicyProbe? Probe(in CatapultContext c) => c.Military.World.TryGetSystem<CatapultPolicyProbe>(out var p) ? p : null;

    public override bool IsValidTarget(in CatapultContext c, Building target) =>
        Probe(c) is { } p && p.Answer(nameof(IsValidTarget), out bool a) ? a : base.IsValidTarget(c, target);

    public override void Candidates(in CatapultContext c, MapPos centre, int range, List<Building> into)
    {
        Probe(c)?.Answer(nameof(Candidates), out object? _);
        base.Candidates(c, centre, range, into);
    }

    public override Building? Select(in CatapultContext c, List<Building> candidates) =>
        Probe(c) is { } p && p.Answer(nameof(Select), out Building? a) ? a : base.Select(c, candidates);

    public override void OnHit(in CatapultContext c, Building target, Projectile p)
    {
        if (Probe(c) is { } probe && probe.Answer(nameof(OnHit), out bool skip) && skip) return;
        base.OnHit(c, target, p);
    }
}

/// <summary>
/// What the soldier layer (<see cref="ResterSoldiers"/>) does: with <see cref="Rest"/> a garrisoned soldier outside every fight
/// rests (the mod's state <see cref="ResterSoldiers.Resting"/>), without it a resting one is back in its building; per state
/// handled, the times the layer was asked.
/// </summary>
[SimSystem("test.soldierProbe")]
public sealed class SoldierStatesProbe : SimSystem
{
    public bool Rest { get; set; }

    public int RestingTicks { get; set; }

    public int InBuildingTicks { get; set; }
}

/// <summary>
/// A mod's soldier states over core.game's: one state of its own, entered from the base state 0xc.
/// </summary>
[SlotImplementation(MilitaryNames.SoldierJobs)]
public sealed class ResterSoldiers(ISoldierStateMachine below) : SoldierStateMachine(below)
{
    public static readonly ModState Resting = new("test.resting");

    static SoldierStatesProbe? Probe(in SoldierContext c) => c.Military.World.TryGetSystem<SoldierStatesProbe>(out var p) ? p : null;

    public override void Declare(SoldierStateTable table)
    {
        base.Declare(table);
        table.Set(Resting, OnResting);
    }

    protected override void OnInBuilding(in SoldierContext c)
    {
        if (Probe(c) is { } p)
        {
            p.InBuildingTicks++;
            if (p.Rest && !c.Soldier.FightState.IsInFight)
            {
                c.Enter(Resting);
                return;
            }
        }
        base.OnInBuilding(c);
    }

    void OnResting(in SoldierContext c)
    {
        if (Probe(c) is not { } p) return;
        p.RestingTicks++;
        if (!p.Rest || c.Soldier.FightState.IsInFight) c.Enter(MilitarySystem.States.InBuilding);
    }
}

/// <summary>
/// A mod's <c>military.regeneration</c> over core.game's: a soldier in its building regains three points every other tick (a
/// rule serves every match of the mod set, so it answers from the query alone).
/// </summary>
[SlotImplementation]
public sealed class FastRegeneration(IRegenerationRule below) : RegenerationLayer(below)
{
    public override Regeneration Regenerate(in RegenerationQuery query) =>
        base.Regenerate(query) is { Points: > 0 } r ? new Regeneration(0, r.Points * 3) : base.Regenerate(query);
}

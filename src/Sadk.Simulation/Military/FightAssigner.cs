using Core.Game.Settlers;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// <c>FightGroupSizePlan::Init</c> S 00578aa0 (military.md §3.6.2): <c>own</c> soldiers against <c>enemy</c> targets at
/// <c>ratio = own / enemy</c> (f32): floor and ceil of the ratio (both 1 below 1); for swords from 6 up both 6 with one ceil group
/// per enemy; else <c>ceilGroups = own − floor × enemy</c> when positive and <c>floorGroups = (own − ceilGroups × ceil) / floor</c>
/// (unsigned division).
/// </summary>
public readonly record struct FightGroupSizePlan(int Floor, int Ceil, int CeilGroups, int FloorGroups)
{
    /// <summary>
    /// The sword group cap (S 00578aa0).
    /// </summary>
    public const int SwordCap = 6;

    public static FightGroupSizePlan Create(int kind, int own, int enemy)
    {
        float ratio = (float)own / enemy;
        int floor = (int)MathF.Floor(ratio), ceil = (int)MathF.Ceiling(ratio);
        if (ratio < 1f) floor = ceil = 1;
        if (kind == 0 && floor >= SwordCap) return new FightGroupSizePlan(SwordCap, SwordCap, enemy, 0);
        int ceilGroups = own > floor * enemy ? own - floor * enemy : 0;
        int floorGroups = (int)((uint)(own - ceilGroups * ceil) / (uint)floor);
        return new FightGroupSizePlan(floor, ceil, ceilGroups, floorGroups);
    }
}

// The assignment pass (FightAssigner::Update S 00577ec0; military.md §3.6.2): target kinds, trim, retarget to attackers,
// counter-attack, join, new group.
public sealed partial class MilitarySystem
{
    /// <summary>
    /// The score weights of <c>MilitaryFightAssign_PickBestTargetInGroup</c> S 00577340.
    /// </summary>
    public const int ScoreHealth = 100, ScoreDistance = 50, ScoreInBuilding = 100;

    /// <summary>
    /// The target score (S 00577340, S 00577420): <c>life × 100 / health + 50 × (distance + (present in a building ? 100 : 0))</c>,
    /// lower is better.
    /// </summary>
    int Score(Soldier c, MapPos p)
    {
        int health = c.MaxHealth <= 0 ? 1 : c.MaxHealth;
        return c.HitPoints * ScoreHealth / health + ScoreDistance * (HexGrid.Distance(c.Cell, p) + (IsPresentInBuilding(c, true) ? ScoreInBuilding : 0));
    }

    Soldier? PickBest(IEnumerable<Soldier> candidates, MapPos p)
    {
        Soldier? best = null;
        int bestScore = 0;
        foreach (var c in candidates)
        {
            int score = Score(c, p);
            if (best is null || score < bestScore)
            {
                best = c;
                bestScore = score;
            }
        }
        return best;
    }

    IEnumerable<Soldier> SideSoldiers(Fight f, int side)
    {
        foreach (var id in f.Sides[side].Soldiers.ToArray())
            if (SoldierById(id) is { } s) yield return s;
    }

    static bool Conforms(FightGroup g, FightGroupSizePlan plan, ref int ceilSeen, ref int floorSeen)
    {
        if (g.Members.Count == plan.Ceil && ceilSeen < plan.CeilGroups)
        {
            ceilSeen++;
            return true;
        }
        if (g.Members.Count == plan.Floor && floorSeen < plan.FloorGroups)
        {
            floorSeen++;
            return true;
        }
        return false;
    }

    /// <summary>
    /// <c>FightAssigner::Update</c> S 00577ec0.
    /// </summary>
    void Assign(Fight f)
    {
        for (int side = 0; side < 2; side++) f.TargetKind[side] = f.Sides[1 - side].CountByKind[0] == 0 ? 1 : 0;
        Trim(f);
        RetargetToAttackers(f);
        for (int kind = 0; kind < 2; kind++)
            for (int side = 0; side < 2; side++)
                AssignSide(f, side, kind);
    }

    // TrimAllGroups S 00577c90 / TrimOversizedGroups S 005777b0 / RemoveExcessMembers S 00577670
    void Trim(Fight f)
    {
        for (int kind = 0; kind < 2; kind++)
            for (int side = 0; side < 2; side++)
            {
                int own = f.Sides[side].CountByKind[kind], enemy = f.Sides[1 - side].CountByKind[f.TargetKind[side]];
                if (own <= 0 || enemy <= 0) continue;
                var plan = FightGroupSizePlan.Create(kind, own, enemy);
                int ceilSeen = 0, floorSeen = 0;
                var remaining = new List<FightGroup>();
                foreach (var g in f.Groups[side].Where(g => g.Kind == kind).ToArray())
                {
                    if (Conforms(g, plan, ref ceilSeen, ref floorSeen) || g.Members.Count < plan.Floor) continue;
                    remaining.Add(g);
                }
                foreach (var g in remaining)
                {
                    if (g.Members.Count < plan.Ceil) continue;
                    int size;
                    if (ceilSeen < plan.CeilGroups)
                    {
                        ceilSeen++;
                        size = plan.Ceil;
                    }
                    else
                    {
                        floorSeen++;
                        size = plan.Floor;
                    }
                    Shrink(f, g, size, f.TargetKind[side]);
                }
            }
    }

    void Shrink(Fight f, FightGroup g, int size, int targetKind)
    {
        foreach (var id in g.Members.ToArray())
        {
            if (g.Members.Count <= size) return;
            if (SoldierById(id) is not { } m || m.FightState.LeftFight) continue;
            if (m.FightState.TargetedBy.Any(t => t.Kind == targetKind)) continue;
            UnlinkMember(g, m);
            if (m.FightState.Opponent.IsValid) m.FightState.Retarget = true;
        }
    }

    // RetargetToAttackers S 00577a10
    void RetargetToAttackers(Fight f)
    {
        for (int side = 0; side < 2; side++)
            foreach (var g in f.Groups[side].ToArray())
            {
                if (g.Members.Count <= 1 || g.Kind != f.TargetKind[1 - side]) continue;
                if (SoldierById(g.Target) is not { } t) continue;
                var tf = t.FightState;
                if (tf.Fight != f || tf.Group is null || !tf.Opponent.IsValid || IsPresentInBuilding(t, true) || t.Movement.IsBusy
                    || tf.CellB.X == -1 || tf.Retarget) continue;
                var members = g.Members.Select(SoldierById).OfType<Soldier>();
                if (PickBest(members, tf.CellB) is not { } picked || picked.Id == tf.Opponent) continue;
                var old = tf.Opponent;
                tf.Retarget = true;
                if (tf.Group is { } tg && tg.Target == old && SoldierById(old) is { } oldSoldier)
                {
                    oldSoldier.FightState.TargetedBy.Remove(tg);
                    LinkGroupTarget(tg, picked);
                }
            }
    }

    void AssignSide(Fight f, int side, int kind)
    {
        int own = f.Sides[side].CountByKind[kind], enemy = f.Sides[1 - side].CountByKind[f.TargetKind[side]];
        if (own <= 0 || enemy <= 0) return;
        var plan = FightGroupSizePlan.Create(kind, own, enemy);
        var unassigned = SideSoldiers(f, side).Where(s => s.SoldierKind == kind && !s.FightState.LeftFight && s.FightState.Group is null).ToList();
        int targetKind = f.TargetKind[side];
        // counter-attack: an enemy group of the target kind targets the soldier
        foreach (var s in unassigned.ToArray())
        {
            var enemyGroup = s.FightState.TargetedBy.FirstOrDefault(g => g.Side != side && g.Kind == targetKind);
            if (enemyGroup is null) continue;
            unassigned.Remove(s);
            var members = enemyGroup.Members.Select(SoldierById).OfType<Soldier>().Where(m => !m.FightState.LeftFight);
            if (PickBest(members, s.Cell) is not { } enemySoldier) continue;
            var g = CreateGroup(f, side, kind, FindFreeGroupCell(f, side, kind, enemyGroup.Cell));
            LinkMember(g, s);
            LinkGroupTarget(g, enemySoldier);
        }
        foreach (var s in unassigned)
        {
            if (FindJoinableGroup(f, side, kind, plan, s) is { } join)
            {
                LinkMember(join, s);
                if (kind == 0 && join.Members.Count == 2 && SoldierById(join.Target) is { SoldierKind: 0 } target)
                {
                    if (target.FightState.Opponent.IsValid) target.FightState.Retarget = true;
                    if (SoldierById(join.Members[0]) is { } first && first.FightState.Opponent.IsValid) first.FightState.Retarget = true;
                }
                continue;
            }
            var candidates = SideSoldiers(f, 1 - side).Where(t => t.SoldierKind == targetKind && !t.FightState.LeftFight
                && !t.FightState.TargetedBy.Any(g => g.Kind == kind) && (t.FightState.Group is null || f.TargetKind[1 - side] != kind)).ToList();
            if (candidates.Count == 0) continue;
            var cell = FindFreeGroupCell(f, side, kind, MapPos.None);
            if (PickBest(candidates, cell) is not { } pick) continue;
            var group = CreateGroup(f, side, kind, cell);
            LinkMember(group, s);
            LinkGroupTarget(group, pick);
        }
    }

    /// <summary>
    /// <c>FightAssigner::FindJoinableGroup</c> S 005774d0: of the side's groups of the kind that do not conform to the plan, those
    /// below the ceil size while ceil groups are left or below the floor size while floor groups are left; the nearest to the
    /// soldier by the group's cell, the first on a tie.
    /// </summary>
    FightGroup? FindJoinableGroup(Fight f, int side, int kind, FightGroupSizePlan plan, Soldier s)
    {
        int ceilSeen = 0, floorSeen = 0;
        var open = new List<FightGroup>();
        foreach (var g in f.Groups[side])
            if (g.Kind == kind && !Conforms(g, plan, ref ceilSeen, ref floorSeen)) open.Add(g);
        FightGroup? best = null;
        int bestDistance = int.MaxValue;
        foreach (var g in open)
        {
            bool joinable = g.Members.Count < plan.Ceil && ceilSeen < plan.CeilGroups || g.Members.Count < plan.Floor && floorSeen < plan.FloorGroups;
            if (!joinable) continue;
            int d = HexGrid.Distance(g.Cell, s.Cell);
            if (d < bestDistance)
            {
                best = g;
                bestDistance = d;
            }
        }
        return best;
    }
}

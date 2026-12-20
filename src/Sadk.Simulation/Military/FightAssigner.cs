using Sadk.Engine.Content;
using Core.Game.Settlers;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// The assignment pass of a fight (<c>FightAssigner::Update</c> S 00577ec0; military.md §3.6.2), owned by
/// <see cref="MilitarySystem"/>: the target kinds, the trim to the group size plan (<see cref="FightGroupSizePlan"/>), the retarget
/// to the attackers, the counter-attack, joining a group and the new group.
/// </summary>
public sealed class FightAssigner : MilitaryPart
{
    internal FightAssigner(MilitarySystem military) : base(military) { }

    // the sibling parts it uses
    FightController FightController => Military.FightController;

    Garrisons Garrisons => Military.Garrisons;

    /// <summary>
    /// The target score (S 00577340, S 00577420): <c>life × 100 / health + 50 × (distance + (present in a building ? 100 : 0))</c>,
    /// lower is better; the weights are <see cref="MilitaryLimitsSection.TargetScoreHealth"/>,
    /// <see cref="MilitaryLimitsSection.TargetScoreDistance"/> and <see cref="MilitaryLimitsSection.TargetScoreInBuilding"/>.
    /// </summary>
    public int Score(Soldier c, MapPos p, MilitaryLimitsSection limits)
    {
        int health = c.MaxHealth <= 0 ? 1 : c.MaxHealth;
        return c.HitPoints * limits.TargetScoreHealth / health
            + limits.TargetScoreDistance * (HexGrid.Distance(c.Cell, p) + (Garrisons.IsPresentInBuilding(c, true) ? limits.TargetScoreInBuilding : 0));
    }

    // the first of the lowest scores (military.fight's Score) in the candidates' order
    Soldier? PickBest(in FightContext fc, IFightTactics? stacked, IEnumerable<Soldier> candidates, MapPos p)
    {
        Soldier? best = null;
        int bestScore = 0;
        var limits = Config.Limits;
        foreach (var c in candidates)
        {
            int score = stacked is null ? Score(c, p, limits) : stacked.Score(fc, c, p);
            if (best is null || score < bestScore)
            {
                best = c;
                bestScore = score;
            }
        }
        return best;
    }

    // military.fight's group plan, the base game's (FightGroupSizePlan.Create with the kind's cap) without a mod's layer
    FightGroupSizePlan PlanFor(in FightContext fc, IFightTactics? stacked, int side, int kind, int own, int enemy) =>
        stacked is null ? FightGroupSizePlan.Create(Military.KindTable[kind].GroupCap, own, enemy) : stacked.GroupPlan(fc, side, kind, own, enemy);

    // military.fight's group cell, the base game's (FightCellSearch.FindFreeGroupCell) without a mod's layer
    MapPos GroupCellFor(in FightContext fc, IFightTactics? stacked, int side, int kind, MapPos exempt) =>
        stacked is null ? Military.FightCellSearch.FindFreeGroupCell(fc.Fight, side, kind, exempt) : stacked.GroupCell(fc, side, kind, exempt);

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
    /// <c>FightAssigner::Update</c> S 00577ec0: each side's target kind (<see cref="IFightTactics.TargetKind"/>: the enemy's
    /// swords, else its bows), the trim, the retarget, then per kind (in the order of their numbers) and side the assignment; the
    /// scores and the group plans are <c>military.fight</c>'s (<see cref="MilitarySystem.Tactics"/>).
    /// </summary>
    public void Assign(Fight f)
    {
        // the base game's steps are called directly when no mod stacks the fight (U7: its own class at the top; a mod's layer
        // derives from it)
        var tactics = Military.Tactics;
        var stacked = tactics.GetType() == typeof(FightTactics) ? null : tactics;
        var fc = new FightContext(Military, f);
        for (int side = 0; side < 2; side++)
            f.SetTargetKind(side, stacked is null ? Military.TargetKindAgainst(f.Sides[1 - side]) : stacked.TargetKind(fc, side));
        Trim(fc, stacked);
        RetargetToAttackers(fc, stacked);
        int kinds = Military.KindCount;
        for (int kind = 0; kind < kinds; kind++)
            for (int side = 0; side < 2; side++)
                AssignSide(fc, stacked, side, kind);
    }

    /// <summary>
    /// <c>TrimAllGroups</c> S 00577c90 / <c>TrimOversizedGroups</c> S 005777b0 / <c>RemoveExcessMembers</c> S 00577670: per kind
    /// and side the groups beyond the plan shrunk to its sizes.
    /// </summary>
    public void Trim(in FightContext fc, IFightTactics? stacked)
    {
        var f = fc.Fight;
        int kinds = Military.KindCount;
        for (int kind = 0; kind < kinds; kind++)
            for (int side = 0; side < 2; side++)
            {
                int own = f.Sides[side].CountByKind[kind], enemy = f.Sides[1 - side].CountByKind[f.TargetKind[side]];
                if (own <= 0 || enemy <= 0) continue;
                var plan = PlanFor(fc, stacked, side, kind, own, enemy);
                int ceilSeen = 0, floorSeen = 0;
                var remaining = new List<FightGroup>();
                foreach (var g in f.GroupsOf(side).Where(g => g.Kind == kind).ToArray())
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
            FightController.UnlinkMember(g, m);
            if (m.FightState.Opponent.IsValid) m.FightState.Retarget = true;
        }
    }

    /// <summary>
    /// <c>RetargetToAttackers</c> S 00577a10: a group's target standing at its cell is retargeted to the best of the group's
    /// members.
    /// </summary>
    public void RetargetToAttackers(in FightContext fc, IFightTactics? stacked)
    {
        var f = fc.Fight;
        for (int side = 0; side < 2; side++)
            foreach (var g in f.GroupsOf(side).ToArray())
            {
                if (g.Members.Count <= 1 || g.Kind != f.TargetKind[1 - side]) continue;
                if (SoldierById(g.Target) is not { } t) continue;
                var tf = t.FightState;
                if (tf.Fight != f || tf.Group is null || !tf.Opponent.IsValid || Garrisons.IsPresentInBuilding(t, true) || t.Movement.IsBusy
                    || tf.CellB.X == -1 || tf.Retarget) continue;
                var members = g.Members.Select(SoldierById).OfType<Soldier>();
                if (PickBest(fc, stacked, members, tf.CellB) is not { } picked || picked.Id == tf.Opponent) continue;
                var old = tf.Opponent;
                tf.Retarget = true;
                if (tf.Group is { } tg && tg.Target == old && SoldierById(old) is { } oldSoldier)
                {
                    oldSoldier.FightState.TargetedBy.Remove(tg);
                    FightController.LinkGroupTarget(tg, picked);
                }
            }
    }

    /// <summary>
    /// The assignment of one side's unassigned soldiers of one kind (S 00577ec0): the counter-attack on an enemy group of the
    /// target kind that targets the soldier, else joining a group (<see cref="FindJoinableGroup"/>), else a new group against the
    /// best target that no group of the kind targets.
    /// </summary>
    public void AssignSide(in FightContext fc, IFightTactics? stacked, int side, int kind)
    {
        var f = fc.Fight;
        int own = f.Sides[side].CountByKind[kind], enemy = f.Sides[1 - side].CountByKind[f.TargetKind[side]];
        if (own <= 0 || enemy <= 0) return;
        var plan = PlanFor(fc, stacked, side, kind, own, enemy);
        var unassigned = FightController.SideSoldiers(f, side).Where(s => s.SoldierKind == kind && !s.FightState.LeftFight && s.FightState.Group is null).ToList();
        int targetKind = f.TargetKind[side];
        // counter-attack: an enemy group of the target kind targets the soldier
        foreach (var s in unassigned.ToArray())
        {
            var enemyGroup = s.FightState.TargetedBy.FirstOrDefault(g => g.Side != side && g.Kind == targetKind);
            if (enemyGroup is null) continue;
            unassigned.Remove(s);
            var members = enemyGroup.Members.Select(SoldierById).OfType<Soldier>().Where(m => !m.FightState.LeftFight);
            if (PickBest(fc, stacked, members, s.Cell) is not { } enemySoldier) continue;
            var g = FightController.CreateGroup(f, side, kind, GroupCellFor(fc, stacked, side, kind, enemyGroup.Cell));
            FightController.LinkMember(g, s);
            FightController.LinkGroupTarget(g, enemySoldier);
        }
        foreach (var s in unassigned)
        {
            if (FindJoinableGroup(f, side, kind, plan, s) is { } join)
            {
                FightController.LinkMember(join, s);
                // a sword group's second member against a sword: both retarget (kinds that fight at close quarters)
                if (join.Members.Count == 2 && Military.IsMeleeKind(kind) && SoldierById(join.Target) is { } target
                    && Military.IsMeleeKind(target.SoldierKind))
                {
                    if (target.FightState.Opponent.IsValid) target.FightState.Retarget = true;
                    if (SoldierById(join.Members[0]) is { } first && first.FightState.Opponent.IsValid) first.FightState.Retarget = true;
                }
                continue;
            }
            var candidates = FightController.SideSoldiers(f, 1 - side).Where(t => t.SoldierKind == targetKind && !t.FightState.LeftFight
                && !t.FightState.TargetedBy.Any(g => g.Kind == kind) && (t.FightState.Group is null || f.TargetKind[1 - side] != kind)).ToList();
            if (candidates.Count == 0) continue;
            var cell = GroupCellFor(fc, stacked, side, kind, MapPos.None);
            if (PickBest(fc, stacked, candidates, cell) is not { } pick) continue;
            var group = FightController.CreateGroup(f, side, kind, cell);
            FightController.LinkMember(group, s);
            FightController.LinkGroupTarget(group, pick);
        }
    }

    /// <summary>
    /// <c>FightAssigner::FindJoinableGroup</c> S 005774d0: of the side's groups of the kind that do not conform to the plan, those
    /// below the ceil size while ceil groups are left or below the floor size while floor groups are left; the nearest to the
    /// soldier by the group's cell, the first on a tie.
    /// </summary>
    public FightGroup? FindJoinableGroup(Fight f, int side, int kind, FightGroupSizePlan plan, Soldier s)
    {
        int ceilSeen = 0, floorSeen = 0;
        var open = new List<FightGroup>();
        foreach (var g in f.GroupsOf(side))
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

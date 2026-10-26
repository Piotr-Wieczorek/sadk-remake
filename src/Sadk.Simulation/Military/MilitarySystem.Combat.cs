using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Statistics;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

// The soldier in a fight (Soldier::Update S 006594a0 states 0x28..0x30, read 2026-10-16; military.md §3.6.2, §3.7): the
// decisions, the cells it stands on, the strike with its hit roll and damage (NMovie::Fight S 007798d0 / S 00779a70 /
// S 00779980, TakeDamage S 00659260, ComputeSoldierStrikeValue S 005721a0, FightGroup::GetStrikeMultiplier S 005735b0).
public sealed partial class MilitarySystem
{
    /// <summary>
    /// The moving-target penalty of the hit threshold (S 007798d0).
    /// </summary>
    public const int MovingPenalty = 50;

    /// <summary>
    /// The superiority per extra group member, the f32 0.2 widened (S 007e6d70).
    /// </summary>
    public const double Superiority = 0.2f;

    /// <summary>
    /// The strike value's rounding, the f32 0.99 widened (S 007dee80).
    /// </summary>
    public const double StrikeRounding = 0.99f;

    /// <summary>
    /// <c>SettlerMovement::IsAboardShip</c> S 005b9d00: a cargo link, no flag it waits at, wait state 4.
    /// </summary>
    static bool IsAboardShip(Soldier s) => s.Movement.IsAboard && !s.Movement.IsQueued;

    // states 0x28..0x37 of Soldier::Update (0x28 with its ship branch, 0x33, 0x34 and 0x37 the sea transport into the fight:
    // navy-and-military.md §5.3)
    void UpdateFightState(Soldier s)
    {
        var fs = s.FightState;
        switch (s.State)
        {
            case States.EnteredFight:
                if (fs.Fight is not { } entered)
                {
                    s.State = States.LeavingFight;
                    return;
                }
                fs.CellA = GatheringCellFor(entered, s);
                if (!s.Ship.IsValid)
                {
                    s.State = States.Decide;
                    return;
                }
                // a ship link: walk to the ship's harbour (stay while the ship has none)
                if (Navy?.ShipTargetHarbourCell(s.Ship) is { X: >= 0 } boarding
                    && !s.SetStateAndStartMovie(s.MoveToPositionMovie, MapGrid.Of(boarding), States.FightToShip))
                    s.State = States.LeavingFight;
                return;
            case States.FightToShip:
                if (s.MoveToPositionMovie.Update() || IsAboardShip(s) || fs.LeftFight || fs.Fight is null) s.State = States.FightAtShip;
                return;
            case States.FightAtShip:
                if ((fs.LeftFight || fs.Fight is null) && !IsAboardShip(s))
                {
                    if (s.Ship.IsValid) Navy?.UnlinkMilitarySoldier(s);
                    s.State = States.LeavingFight;
                    return;
                }
                if (IsAboardShip(s)) s.State = States.FightAboard;
                return;
            case States.FightAboard:
                if (!IsAboardShip(s)) s.State = States.Decide;
                return;
            case States.Decide:
                Decide(s);
                return;
            case States.WalkToCell:
                if (fs.Fight is not { } walking)
                {
                    s.State = States.LeavingFight;
                    return;
                }
                if (s.MoveToPositionMovie.Update())
                {
                    if (s.Movement.HasStopDistance)
                    {
                        s.Movement.ClearStopDistance();
                        s.State = States.AtCell;
                        return;
                    }
                    RequestReassign(walking, s);
                    s.State = States.Fighting;
                    return;
                }
                if (!OpposingSideHasEngageable(walking, s) || !fs.Opponent.IsValid && GroupTargetOf(walking, s) is not null)
                    s.Movement.HoldStep = true;
                return;
            case States.AtCell:
                if (s.Movement.HasStopDistance) s.Movement.ClearStopDistance();
                if (fs.Fight is not { } standing)
                {
                    s.State = States.LeavingFight;
                    return;
                }
                if (!fs.Opponent.IsValid)
                {
                    s.State = States.Decide;
                    return;
                }
                if (IsMeleeGroupNotOutnumbered(standing, s))
                {
                    var slot = PickSoldierFightSlot(standing, s);
                    fs.CellC = slot;
                    s.SetStateAndStartMovie(s.MoveToFinePositionMovie, MapGrid.Of(slot), States.StepToSlot);
                    return;
                }
                if (!s.Movement.StopAndIsCellCentered())
                {
                    s.SetStateAndStartMovie(s.ReturnToLogicGridMovie, States.BackToGrid);
                    return;
                }
                if (!s.SetStateAndStartMovie(s.MoveToPositionMovie, MapGrid.Of(fs.CellB), States.WalkToCell))
                {
                    s.Movement.Rough.Path.Free.AstarMode = true;
                    s.SetStateAndStartMovie(s.MoveToPositionMovie, MapGrid.Of(fs.CellB), States.WalkToCell);
                }
                return;
            case States.StepToSlot:
                if (fs.Fight is not { } stepping)
                {
                    s.State = States.LeavingFight;
                    return;
                }
                if (s.MoveToFinePositionMovie.Update())
                {
                    RequestReassign(stepping, s);
                    s.State = States.Fighting;
                }
                return;
            case States.LeavingFight:
                if (s.Movement.IsBusy)
                {
                    s.Movement.HoldStep = true;
                    return;
                }
                LeaveFight(s);
                if (!s.Movement.StopAndIsCellCentered())
                {
                    s.SetStateAndStartMovie(s.ReturnToLogicGridMovie, States.BackToGrid);
                    return;
                }
                s.State = States.GoHome;
                return;
            case States.Fighting:
                UpdateFighting(s);
                return;
            case States.BackToGrid:
                if (!s.ReturnToLogicGridMovie.Update()) return;
                if (ShouldLeaveFight(s))
                {
                    s.State = States.LeavingFight;
                    return;
                }
                if (fs.Opponent.IsValid && fs.Fight is { } back && IsMeleeGroupNotOutnumbered(back, s)) s.Movement.SetStopDistance(1);
                if (!s.SetStateAndStartMovie(s.MoveToPositionMovie, MapGrid.Of(fs.CellB), States.WalkToCell)) s.State = States.LeavingFight;
                return;
            case States.Striking:
                if (!s.StrikeMovie.Update()) return;
                s.State = States.Fighting;
                int pause = (s.SoldierGood?.AttackWaitTime ?? 0) + (int)(World.Random.Next() % 10);
                s.Timer.Start(ActionKinds.AlternativeWork, pause);
                return;
        }
    }

    // state 0x29 (military.md §3.6.2 "Soldier decisions")
    void Decide(Soldier s)
    {
        var fs = s.FightState;
        if (fs.Fight is not { } f || ShouldLeaveFight(s))
        {
            s.State = States.LeavingFight;
            return;
        }
        if (!OpposingSideHasEngageable(f, s))
        {
            if (fs.AttackedBuilding.IsValid && CanSoldierEnterTargetBuilding(f, s))
                s.SetStateAndStartMovie(s.MoveToAttackBuildingMovie, States.ToTargetFlag);
            else s.State = States.LeavingFight;
            return;
        }
        var old = fs.CellB;
        if (GroupTargetOf(f, s) is not { } target)
        {
            fs.CellB = MapPos.None;
            fs.CellB = FindFreeGatheringCell(f, SideOf(f, s), s.SoldierKind, MapPos.None);
        }
        else
        {
            LinkOpponent(s, target);
            fs.CellB = ComputeSoldierFightCell(f, s);
            if (IsMeleeGroupNotOutnumbered(f, s)) s.Movement.SetStopDistance(1);
        }
        if (fs.CellB == old)
        {
            if (IsMeleeOutnumberedAndNotCentered(s)) s.SetStateAndStartMovie(s.ReturnToLogicGridMovie, States.BackToGrid);
            else s.State = States.AtCell;
            return;
        }
        if (!s.Movement.StopAndIsCellCentered())
        {
            s.SetStateAndStartMovie(s.ReturnToLogicGridMovie, States.BackToGrid);
            return;
        }
        if (!s.SetStateAndStartMovie(s.MoveToPositionMovie, MapGrid.Of(fs.CellB), States.WalkToCell)) s.State = States.LeavingFight;
    }

    // state 0x2e (military.md §3.7)
    void UpdateFighting(Soldier s)
    {
        var fs = s.FightState;
        if (fs.Fight is not { } f)
        {
            if (s.Timer.Remaining > 0f) s.Timer.Reset();
            s.State = States.LeavingFight;
            return;
        }
        if (fs.Retarget)
        {
            if (fs.Opponent.IsValid) UnlinkOpponent(s, fs.Opponent);
            fs.Retarget = false;
        }
        if (SoldierById(fs.Opponent) is not { } o)
        {
            if (fs.Opponent.IsValid) fs.Opponent = EntityId.None;
            if (s.Timer.Remaining > 0f) s.Timer.Reset();
            s.State = States.Decide;
            return;
        }
        if (s.Timer.Remaining > 0f) return;
        if (s.SoldierKind == 0)
        {
            if (!o.Movement.IsBusy && HexGrid.Distance(o.FinePos, s.FinePos) < 2)
            {
                s.SetStateAndStartMovie(s.StrikeMovie, States.Striking);
                return;
            }
            if (o.FightState.CellB.X != -1 && o.FightState.CellB != fs.CellB || o.FightState.LeftFight || IsMeleeOutnumberedAndNotCentered(s))
                UnlinkOpponent(s, o.Id);
            return;
        }
        if (!o.FightState.LeftFight && !(f.Contact[0] && f.Contact[1])) return;
        if (HexGrid.Distance(o.Cell, s.Cell) <= (s.SoldierGood?.BowRange ?? 0) && !o.Movement.IsAboard && !IsPresentInBuilding(o, true))
        {
            s.SetStateAndStartMovie(s.StrikeMovie, States.Striking);
            return;
        }
        if (o.FightState.LeftFight || !o.Movement.IsBusy) UnlinkOpponent(s, o.Id);
    }

    /// <summary>
    /// <c>Soldier::IsMeleeOutnumberedAndNotCentered</c> S 00658db0: the melee group is outnumbered and the movement is not on a
    /// cell centre (the test stops the movement).
    /// </summary>
    bool IsMeleeOutnumberedAndNotCentered(Soldier s) =>
        s.FightState.Fight is { } f && !IsMeleeGroupNotOutnumbered(f, s) && !s.Movement.StopAndIsCellCentered();

    /// <summary>
    /// <c>Fight::RequestReassignForSoldier</c> S 00570c90: assignDirty; a sword soldier whose opponent stands still sets both
    /// contact flags (the first melee contact opens fire for the archers).
    /// </summary>
    void RequestReassign(Fight f, Soldier s)
    {
        f.AssignDirty = true;
        if (s.SoldierKind == 0 && SoldierById(s.FightState.Opponent) is { } o && !o.Movement.IsBusy) f.Contact[0] = f.Contact[1] = true;
    }

    // ── groups as the soldier sees them ───────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Fight::FindGroupContainingSoldier</c> S 00571e50 / <c>_B</c> S 00571f20: the first group of the side with the soldier as a
    /// member.
    /// </summary>
    static FightGroup? GroupContaining(Fight f, int side, Soldier s)
    {
        foreach (var g in f.Groups[side])
            if (g.Members.Contains(s.Id)) return g;
        return null;
    }

    /// <summary>
    /// <c>Fight::FindGroupOfSoldier</c> S 00571c60: the first group of the side with the soldier as a member or as its target.
    /// </summary>
    static FightGroup? GroupOf(Fight f, int side, Soldier s)
    {
        foreach (var g in f.Groups[side])
            if (g.Members.Contains(s.Id) || g.Target == s.Id) return g;
        return null;
    }

    /// <summary>
    /// <c>Fight::FindGroupByMemberAndAnchor</c> S 00571d60: the first group of the side with <paramref name="member"/> as a member
    /// and <paramref name="target"/> as its target.
    /// </summary>
    static FightGroup? GroupByMemberAndTarget(Fight f, int side, EntityId member, EntityId target)
    {
        foreach (var g in f.Groups[side])
            if (g.Target == target && g.Members.Contains(member)) return g;
        return null;
    }

    /// <summary>
    /// <c>Fight::GetSoldierGroupTarget</c> S 00572020: the target of the group containing the soldier, null without.
    /// </summary>
    Soldier? GroupTargetOf(Fight f, Soldier s) => GroupContaining(f, SideOf(f, s), s) is { } g ? SoldierById(g.Target) : null;

    /// <summary>
    /// <c>Fight::IsMeleeGroupNotOutnumbered</c> S 00572060.
    /// </summary>
    bool IsMeleeGroupNotOutnumbered(Fight f, Soldier s)
    {
        if (s.SoldierKind != 0) return false;
        int side = SideOf(f, s);
        if (GroupContaining(f, side, s) is not { } own) return false;
        var g = GroupByMemberAndTarget(f, 1 - side, own.Target, s.Id);
        if (g is null || g.Kind != 0) return true;
        if (own.Members.Count < g.Members.Count) return false;
        if (own.Members.Count > g.Members.Count) return true;
        return side == 0;
    }

    /// <summary>
    /// <c>Fight::ComputeSoldierFightCell</c> S 005728e0 (military.md §3.6.2 step 3).
    /// </summary>
    MapPos ComputeSoldierFightCell(Fight f, Soldier s)
    {
        int side = SideOf(f, s);
        var own = GroupOf(f, side, s);
        var target = own is null ? null : SoldierById(own.Target);
        if (target is null) return own?.Cell ?? MapPos.None;
        var g = GroupByMemberAndTarget(f, 1 - side, target.Id, s.Id);
        if (s.SoldierKind == 0)
        {
            if (target.FightState.CellB.X != -1 && !target.FightState.Retarget) return target.FightState.CellB;
            return g?.Cell ?? own!.Cell;
        }
        var anchor = target.FightState.CellB.X != -1 && g is null ? target.FightState.CellB
            : f.Sides[side].GatheringSlot is var slot and >= 0 and < 3 ? f.Gathering[slot] : MapPos.None;
        return RingSearch(f, own!.Cell, anchor, s.SoldierGood?.BowRange ?? 0, s.Cell);
    }

    /// <summary>
    /// <c>Fight::PickSoldierFightSlot</c> S 00572130 / <c>FightSlotSearch::PickNearestFreeNeighbour</c> S 00578400: the six fine
    /// neighbours of the soldier's <c>cellB</c> as a fine position in direction order, those that are the <c>cellC</c> of a
    /// member of its group skipped (unless it is its own), the nearest to the soldier's fine position, the first on a tie.
    /// </summary>
    FinePos PickSoldierFightSlot(Fight f, Soldier s)
    {
        var centre = s.FightState.CellB.SampleVertex;
        var own = GroupContaining(f, SideOf(f, s), s);
        FinePos best = centre;
        int bestDistance = int.MaxValue;
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(centre, dir);
            bool taken = false;
            if (own is not null && n != s.FightState.CellC)
                foreach (var id in own.Members)
                    if (SoldierById(id) is { } m && m.FightState.CellC == n)
                    {
                        taken = true;
                        break;
                    }
            if (taken) continue;
            int d = HexGrid.Distance(n, s.FinePos);
            if (d < bestDistance)
            {
                best = n;
                bestDistance = d;
            }
        }
        return best;
    }

    // ── strike (military.md §3.7) ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NMovie::Fight::Start</c> S 007798d0: duration, threshold, one draw <c>% 100</c>, the hit flag, the timer (kind 4).
    /// </summary>
    internal void StartStrike(Soldier s)
    {
        var good = s.SoldierGood;
        int attackTime = good?.AttackTime ?? 0;
        int duration = s.SoldierKind == 0 ? attackTime : (int)(attackTime * (double)(Sacrifices?.ArcherAttackSpeedFactor(s.Player) ?? 1f));
        bool moving = SoldierById(s.FightState.Opponent) is { } o && o.Movement.IsBusy;
        int threshold = HitThreshold(good?.BlockingChance ?? 0, moving, s.SoldierKind == 1, Sacrifices?.ArcherHitChanceFactor(s.Player) ?? 1f);
        int roll = (int)(World.Random.Next() % 100);
        if (threshold < roll) s.FightState.StrikeHits = true;
        s.Timer.Start(ActionKinds.Work, duration);
    }

    /// <summary>
    /// <c>NMovie::Fight::TryApplyStrike</c> S 00779980: a hit time of the good in <c>(from, to]</c> fires: a sword soldier with the
    /// hit flag and an opponent deals its strike value (<see cref="TakeDamage"/>, the strike event at its figure); a bow shoots
    /// at its opponent (<see cref="Shoot"/>), the projectile unlinked at once when the hit flag is clear.
    /// </summary>
    internal void TryApplyStrike(Soldier s, float from, float to)
    {
        var good = s.SoldierGood;
        if (good is null) return;
        bool fires = false;
        foreach (int h in good.HitTimes)
            if (from < h && h <= to)
            {
                fires = true;
                break;
            }
        if (!fires || SoldierById(s.FightState.Opponent) is not { } o) return;
        if (s.SoldierKind == 0)
        {
            if (!s.FightState.StrikeHits || s.FightState.Fight is not { } f) return;
            int value = StrikeValue(f, s);
            int dealt = TakeDamage(o, s.Player, value);
            World.Emit(new StrikeLanded(s.Id, o.Id, s.FinePos, dealt));
            return;
        }
        Shoot(s, o, !s.FightState.StrikeHits);
    }

    /// <summary>
    /// <c>Soldier::GetHitDamage</c> S 00658f20 (<c>SacrificeModifiers::GetSoldierHitDamage</c> S 00663610): the good's hit damage
    /// times its owner's damage bonus, + 0.5, truncated.
    /// </summary>
    public int HitDamageOf(Soldier s) => (int)((s.SoldierGood?.HitDamage ?? 0) * (double)(Sacrifices?.SoldierDamageFactor(s.Player) ?? 1f) + 0.5);

    /// <summary>
    /// <c>Soldier::GetArmor</c> S 00658f00 (<c>SacrificeModifiers::GetArmorForProperty</c> S 00663370): the good's armour times its
    /// owner's armour bonus, + 0.5, truncated.
    /// </summary>
    public int ArmorOf(Soldier s) => (int)((s.SoldierGood?.Armor ?? 0) * (double)(Sacrifices?.SoldierArmorFactor(s.Player) ?? 1f) + 0.5);

    /// <summary>
    /// <c>Fight::ComputeSoldierStrikeValue</c> S 005721a0: <c>trunc(f32(base × m) + 0.99)</c>, <c>base</c> the hit damage times the
    /// owner's damage bonus (+0.5, truncated; S 00658f20), <c>m</c> the group multiplier of a sword soldier in a group, else 1.
    /// </summary>
    public int StrikeValue(Fight f, Soldier s)
    {
        var good = s.SoldierGood!;
        int baseValue = HitDamageOf(s);
        float m = 1f;
        if (GroupContaining(f, SideOf(f, s), s) is { } g)
        {
            int standing = 0;
            foreach (var id in g.Members)
                if (SoldierById(id) is { } member && !member.Movement.IsBusy) standing++;
            var target = SoldierById(g.Target);
            m = StrikeMultiplier(s.SoldierKind, standing, good.HitDamage, target?.SoldierGood?.Armor, target is not null);
        }
        return StrikeValue(baseValue, m);
    }

    /// <summary>
    /// <c>trunc(f32(base × m) + 0.99)</c> (S 005721a0).
    /// </summary>
    public static int StrikeValue(int baseValue, float m)
    {
        float product = (float)(baseValue * (double)m);
        return (int)(product + StrikeRounding);
    }

    /// <summary>
    /// The hit threshold of a strike (S 007798d0): the striker's blocking chance, +50 against a moving opponent; a bow's
    /// <c>threshold − trunc(hitChanceFactor × 100) + 100</c>. The strike hits when the threshold is below the roll <c>% 100</c>.
    /// </summary>
    public static int HitThreshold(int blockingChance, bool opponentMoving, bool bow, float archerHitChanceFactor)
    {
        int threshold = blockingChance + (opponentMoving ? MovingPenalty : 0);
        if (bow) threshold = threshold - (int)(archerHitChanceFactor * 100.0) + 100;
        return threshold;
    }

    /// <summary>
    /// <c>FightGroup::GetStrikeMultiplier</c> S 005735b0: 1 for a bow; for a sword with <paramref name="standing"/> members not
    /// moving: <c>r = max(n, 1)</c>, <c>f = (max((r − 1) × 0.2, 0) + 1) / r</c> (S 0052de30), then with a valid target
    /// <c>(A + (D − A) × f) / D</c> (<c>D</c> the striker's hit damage, <c>A</c> the target's armor).
    /// </summary>
    public static float StrikeMultiplier(int kind, int standing, int hitDamage, int? targetArmor, bool targetValid)
    {
        if (kind == 1) return 1f;
        double r = Math.Max(standing, 1);
        float f = (float)((Math.Max((r - 1) * Superiority, 0) + 1) / r);
        if (!targetValid) return f;
        double d = hitDamage, a = targetArmor ?? 0;
        return (float)((a + (d - a) * f) / d);
    }

    /// <summary>
    /// <c>Soldier::TakeDamage</c> S 00659260: armor <c>trunc(armor × factor + 0.5)</c>, <c>max(1, value − armor)</c> taken (not
    /// while the cinematic flag is set); below 1 life point afterwards the attacker's player is credited a kill
    /// (<see cref="StatisticsSystem.AddKill"/>, whatever the soldier's life points before, so an overkill counts again) and the
    /// fight state is released. Returns the net damage.
    /// </summary>
    public int TakeDamage(Soldier victim, int attackerPlayer, int value)
    {
        int armor = ArmorOf(victim);
        int net = value - armor;
        if (net < 1) net = 1;
        victim.Damage(net);
        LifeChanged(victim);
        if (victim.HitPoints < 1)
        {
            if (PlayerTable.IsSlot(attackerPlayer) && World.TryGetSystem<StatisticsSystem>(out var stats)) stats.AddKill(attackerPlayer);
            if (victim.FightState.IsInFight) ReleaseAll(victim);
        }
        return net;
    }

    // ── cell searches (military.md §3.6.1 "The three cell searches") ───────────────────────────────────────────────────

    FloodFill? flood;

    FloodFill Flood => flood ??= new FloodFill(Map.Grid);

    bool IsFightCellUsable(MapPos n) =>
        Map.InMap(n) && (Map.GridStateAt(n) & GridBits.Street) == 0 && !Map.ObjectAt(n, CellLayer.Flag).IsValid;

    /// <summary>
    /// <c>Fight::IsCellFree</c> S 005711e0: no soldier of either side has <c>cellB</c> on it and no sword group has its cell on it.
    /// </summary>
    bool IsCellFree(Fight f, MapPos n)
    {
        for (int side = 0; side < 2; side++)
        {
            foreach (var id in f.Sides[side].Soldiers)
                if (SoldierById(id) is { } s && s.FightState.CellB == n) return false;
            foreach (var g in f.Groups[side])
                if (g.Kind == 0 && g.Cell == n) return false;
        }
        return true;
    }

    /// <summary>
    /// <c>Fight::IsCellFreeForGroup</c> S 00571300: no group has its cell on it and no member of a bow group has <c>cellB</c> on it.
    /// </summary>
    bool IsCellFreeForGroup(Fight f, MapPos n)
    {
        for (int side = 0; side < 2; side++)
            foreach (var g in f.Groups[side])
            {
                if (g.Cell == n) return false;
                if (g.Kind != 1) continue;
                foreach (var id in g.Members)
                    if (SoldierById(id) is { } m && m.FightState.CellB == n) return false;
            }
        return true;
    }

    sealed class CellSearch(MilitarySystem m, Fight f, MapPos exempt, bool forGroup) : IFloodFillPredicate
    {
        public MapPos Result = MapPos.None;

        public bool CanExpand(GridCell from, GridCell to) => from == to || m.Map.Grid.IsWalkable(to);

        public bool Visit(GridCell cell)
        {
            var n = MapGrid.Of(cell);
            Result = n;
            if (!m.IsFightCellUsable(n)) return false;
            return n == exempt || (forGroup ? m.IsCellFreeForGroup(f, n) : m.IsCellFree(f, n));
        }
    }

    /// <summary>
    /// <c>Fight::FindFreeGatheringCell</c> S 00572810 (a soldier without a group): the flood fill from the gathering cell of the
    /// soldier's slot (<see cref="PickGatheringSlot"/>); the result is the last cell tested when none is accepted.
    /// </summary>
    MapPos FindFreeGatheringCell(Fight f, int side, int kind, MapPos exempt)
    {
        int slot = PickGatheringSlot(f, side, kind);
        var start = slot is >= 0 and < 3 ? f.Gathering[slot] : MapPos.None;
        if (!Map.InMap(start)) return start;
        var search = new CellSearch(this, f, exempt, false);
        Flood.Run(MapGrid.Of(start), search);
        return search.Result;
    }

    /// <summary>
    /// <c>Fight::FindFreeGatheringCellForGroup</c> S 00572ab0.
    /// </summary>
    MapPos FindFreeGroupCell(Fight f, int side, int kind, MapPos exempt)
    {
        int slot = PickGatheringSlot(f, side, kind);
        var start = slot is >= 0 and < 3 ? f.Gathering[slot] : MapPos.None;
        if (!Map.InMap(start)) return start;
        var search = new CellSearch(this, f, exempt, true);
        Flood.Run(MapGrid.Of(start), search);
        return search.Result;
    }

    sealed class RingPredicate(MilitarySystem m, Fight f, MapPos anchor, int range, MapPos own) : IFloodFillPredicate
    {
        readonly bool near = HexGrid.Distance(own, anchor) < range;
        public MapPos Result = MapPos.None;
        int bestScore = int.MaxValue;
        bool any;

        public bool CanExpand(GridCell from, GridCell to) =>
            from == to || m.Map.Grid.IsWalkable(to) && HexGrid.Distance(MapGrid.Of(to), anchor) <= 2 * range;

        public bool Visit(GridCell cell)
        {
            var n = MapGrid.Of(cell);
            if (!any)
            {
                any = true;
                Result = n;
            }
            if (!m.IsFightCellUsable(n) || n != own && !m.IsCellFree(f, n)) return false;
            int score = Math.Abs(HexGrid.Distance(n, anchor) - range / 2) + (near ? HexGrid.Distance(own, n) : 0);
            if (score < bestScore)
            {
                bestScore = score;
                Result = n;
            }
            return score == 0;
        }
    }

    /// <summary>
    /// <c>Fight::ComputeSoldierFightCell</c>'s archer ring (<c>FightRingSearch</c> S 00578650 / S 00578600 / S 005786a0): the
    /// cell about half the range from the anchor, preferring one near the archer when it is already within range.
    /// </summary>
    MapPos RingSearch(Fight f, MapPos start, MapPos anchor, int range, MapPos own)
    {
        if (!Map.InMap(start)) return start;
        var search = new RingPredicate(this, f, anchor, range, own);
        Flood.Run(MapGrid.Of(start), search);
        return search.Result;
    }

    // ── gathering positions (military.md §3.6.1) ───────────────────────────────────────────────────────────────────────

    AStar? search;

    /// <summary>
    /// <c>MilitaryGatheringPositions_Compute</c> S 00576fb0 with <c>Military_GetAttackOriginCell</c> S 00576d00: the path from the
    /// target's entrance flag cell <c>F</c> to the attackers' origin (non-random); <c>d</c> = hex distance origin–<c>F</c>; on the
    /// path, every cell tested in order and the last match kept: centre at <c>d / 2</c> from <c>F</c>, far at
    /// <c>min(d/2 + r/2, d)</c>, near at <c>max(d/2 − r/2, 0)</c> (<c>r</c> the smallest bow range of both sides; with no bow
    /// soldier far = <c>d</c>, near = 0). [deviation: crash] S 00576fb0: where the original dereferences a null harbour (no
    /// path and no water-body harbour) the positions are left as they are.
    /// </summary>
    void ComputeGatheringPositions(Fight f)
    {
        var flag = EntranceFlagCell(f.Target);
        if (flag.X == -1) return;
        var origin = AttackOriginCell(f, flag);
        if (origin.X == -1 || !Map.InMap(origin) || !Map.InMap(flag)) return;
        var path = new List<GridCell>();
        if (origin == flag) path.Add(MapGrid.Of(flag));
        else
        {
            search ??= new AStar(Map.Grid);
            if (search.FindPath(MapGrid.Of(flag), MapGrid.Of(origin), new FreeWalkStepCost(Map.Grid, Map.Grid), 0) != AStarState.Found) return;
            search.BuildPath(path, false, World.Random);
        }
        int r = int.MaxValue;
        for (int side = 0; side < 2; side++)
            foreach (var id in f.Sides[side].Soldiers)
                if (SoldierById(id) is { SoldierKind: 1 } bow && (bow.SoldierGood?.BowRange ?? int.MaxValue) < r) r = bow.SoldierGood!.BowRange;
        int d = HexGrid.Distance(origin, flag);
        int half = d / 2;
        int far = r == int.MaxValue ? d : Math.Min(half + r / 2, d);
        int near = r == int.MaxValue ? 0 : Math.Max(half - r / 2, 0);
        foreach (var c in path)
        {
            var p = MapGrid.Of(c);
            int dist = HexGrid.Distance(p, flag);
            if (dist == half) f.Gathering[0] = p;
            if (dist == far) f.Gathering[1] = p;
            if (dist == near) f.Gathering[2] = p;
        }
        World.Emit(new FightChanged(f.Id));
    }

    /// <summary>
    /// <c>Military_GetAttackOriginCell</c> S 00576d00: the attackers' homes on <c>F</c>'s continent, the nearest to <c>F</c> (strict);
    /// none → the first attacker's owner's nearest finished territory building from that soldier's cell; the landing harbour of
    /// that owner at <c>F</c> for the target's owner (<see cref="IMilitaryNavy.FindNearestWithPlayerShipRoute"/>, the mission flag
    /// set) wins unless the building's entrance (with no building the first soldier's cell) is at least as close to <c>F</c> and the
    /// building stands on <c>F</c>'s continent; the building's entrance flag cell, else the first soldier's cell.
    /// [deviation: crash] S 00576d00: the original reads the first attacker unchecked (an empty list gives none here) and,
    /// with a harbour, no building and the soldier at least as close, the null building (here: the soldier's cell).
    /// </summary>
    MapPos AttackOriginCell(Fight f, MapPos flag)
    {
        var map = Map;
        int continent = map.InMap(flag) ? map.ContinentAt(flag) : -1;
        Building? best = null;
        int bestDistance = int.MaxValue;
        Soldier? first = null;
        foreach (var id in f.Sides[0].Soldiers)
        {
            if (SoldierById(id) is not { } s) continue;
            first ??= s;
            if (BuildingById(s.Building) is not { } home || !map.InMap(home.Cell) || map.ContinentAt(home.Cell) != continent) continue;
            int d = HexGrid.Distance(home.Cell, flag);
            if (d < bestDistance)
            {
                best = home;
                bestDistance = d;
            }
        }
        if (first is null) return MapPos.None;
        if (best is null)
        {
            int bd = int.MaxValue;
            foreach (var b in Village.TerritoryBuildings)
            {
                if (b.Owner != first.Player || !b.Finished) continue;
                int d = HexGrid.Distance(b.Cell, first.Cell);
                if (d < bd)
                {
                    best = b;
                    bd = d;
                }
            }
        }
        int targetOwner = BuildingById(f.Target)?.Owner ?? f.DefenderPlayer;
        int status = 0;
        var harbour = Navy?.FindNearestWithPlayerShipRoute(flag, first.Player, targetOwner, true, ref status) ?? MapPos.None;
        if (harbour.X >= 0)
        {
            var near = best is not null ? EntranceFlagCell(best.Id) : first.Cell;
            bool buildingWins = HexGrid.Distance(near, flag) <= HexGrid.Distance(harbour, flag)
                && (best is null || map.InMap(best.Cell) && map.ContinentAt(best.Cell) == continent);
            if (!buildingWins) return harbour;
        }
        return best is not null ? EntranceFlagCell(best.Id) : first.Cell;
    }
}

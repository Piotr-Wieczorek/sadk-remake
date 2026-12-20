using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Statistics;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// The cells of a fight (military.md §3.6.1, §3.6.2), owned by <see cref="MilitarySystem"/>: the three cell searches
/// (<c>FightSlotSearch</c>, <c>FightRingSearch</c>), a soldier's fight cell and fight slot, and the gathering positions
/// (<c>MilitaryGatheringPositions_Compute</c> S 00576fb0).
/// </summary>
public sealed class FightCellSearch : MilitaryPart
{
    internal FightCellSearch(MilitarySystem military) : base(military) { }

    // the sibling parts it uses
    FightController FightController => Military.FightController;

    Garrisons Garrisons => Military.Garrisons;

    /// <summary>
    /// <c>Fight::ComputeSoldierFightCell</c> S 005728e0 (military.md §3.6.2 step 3).
    /// </summary>
    public MapPos ComputeSoldierFightCell(Fight f, Soldier s)
    {
        int side = FightController.SideOf(f, s);
        var own = FightController.GroupOf(f, side, s);
        var target = own is null ? null : SoldierById(own.Target);
        if (target is null) return own?.Cell ?? MapPos.None;
        var g = FightController.GroupByMemberAndTarget(f, 1 - side, target.Id, s.Id);
        if (Military.IsMeleeKind(s.SoldierKind))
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
    public FinePos PickSoldierFightSlot(Fight f, Soldier s)
    {
        var centre = s.FightState.CellB.SampleVertex;
        var own = FightController.GroupContaining(f, FightController.SideOf(f, s), s);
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

    // ── cell searches (military.md §3.6.1 "The three cell searches") ───────────────────────────────────────────────────

    FloodFill? flood;

    FloodFill Flood => flood ??= new FloodFill(Map.Grid);

    public bool IsFightCellUsable(MapPos n) =>
        Map.InMap(n) && (Map.GridStateAt(n) & GridBits.Street) == 0 && !Map.ObjectAt(n, EntityKind.Flag).IsValid;

    /// <summary>
    /// <c>Fight::IsCellFree</c> S 005711e0: no soldier of either side has <c>cellB</c> on it and no sword group (a group of a kind that
    /// fights at close quarters) has its cell on it.
    /// </summary>
    public bool IsCellFree(Fight f, MapPos n)
    {
        for (int side = 0; side < 2; side++)
        {
            foreach (var id in f.Sides[side].SoldierList)
                if (SoldierById(id) is { } s && s.FightState.CellB == n) return false;
            foreach (var g in f.GroupsOf(side))
                if (g.Cell == n && Military.IsMeleeKind(g.Kind)) return false;
        }
        return true;
    }

    /// <summary>
    /// <c>Fight::IsCellFreeForGroup</c> S 00571300: no group has its cell on it and no member of a bow group (a group of a kind that
    /// fights from afar) has <c>cellB</c> on it.
    /// </summary>
    public bool IsCellFreeForGroup(Fight f, MapPos n)
    {
        for (int side = 0; side < 2; side++)
            foreach (var g in f.GroupsOf(side))
            {
                if (g.Cell == n) return false;
                if (Military.KindOf(g.Kind) is not { Ranged: true }) continue;
                foreach (var id in g.Members)
                    if (SoldierById(id) is { } m && m.FightState.CellB == n) return false;
            }
        return true;
    }

    sealed class CellSearch(FightCellSearch m, Fight f, MapPos exempt, bool forGroup) : IFloodFillPredicate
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
    /// soldier's slot (<see cref="FightController.PickGatheringSlot"/> of its kind, with its own reach); the result is the last cell
    /// tested when none is accepted.
    /// </summary>
    public MapPos FindFreeGatheringCell(Fight f, int side, Soldier s, MapPos exempt)
    {
        int slot = FightController.PickGatheringSlot(f, side, s.SoldierKind, s.IsRanged);
        var start = slot is >= 0 and < 3 ? f.Gathering[slot] : MapPos.None;
        if (!Map.InMap(start)) return start;
        var search = new CellSearch(this, f, exempt, false);
        Flood.Run(MapGrid.Of(start), search);
        return search.Result;
    }

    /// <summary>
    /// <c>Fight::FindFreeGatheringCellForGroup</c> S 00572ab0: from the slot of a group of the kind (the original passes
    /// <c>kind != 0</c>, the bow's, as whether it fights from afar: <see cref="ISoldierKind.Ranged"/>).
    /// </summary>
    public MapPos FindFreeGroupCell(Fight f, int side, int kind, MapPos exempt)
    {
        int slot = FightController.PickGatheringSlot(f, side, kind, Military.KindTable[kind].Ranged);
        var start = slot is >= 0 and < 3 ? f.Gathering[slot] : MapPos.None;
        if (!Map.InMap(start)) return start;
        var search = new CellSearch(this, f, exempt, true);
        Flood.Run(MapGrid.Of(start), search);
        return search.Result;
    }

    sealed class RingPredicate(FightCellSearch m, Fight f, MapPos anchor, int range, MapPos own) : IFloodFillPredicate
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
    public MapPos RingSearch(Fight f, MapPos start, MapPos anchor, int range, MapPos own)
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
    /// <c>min(d/2 + r/2, d)</c>, near at <c>max(d/2 − r/2, 0)</c> (<c>r</c> the smallest bow range of the soldiers of both sides
    /// whose kind fights from afar; with no such soldier far = <c>d</c>, near = 0). [deviation: crash] S 00576fb0: where the original dereferences a null harbour (no
    /// path and no water-body harbour) the positions are left as they are.
    /// </summary>
    public void ComputeGatheringPositions(Fight f)
    {
        var flag = Garrisons.EntranceFlagCell(f.Target);
        if (flag.X == -1) return;
        var origin = AttackOriginCell(f, flag);
        if (origin.X == -1 || !Map.InMap(origin) || !Map.InMap(flag)) return;
        var path = new List<GridCell>();
        if (origin == flag) path.Add(MapGrid.Of(flag));
        else
        {
            search ??= new AStar(Map.Grid, Map.SearchNodes);
            if (search.FindPath(MapGrid.Of(flag), MapGrid.Of(origin), new FreeWalkStepCost(Map.Grid, Map.Grid), 0) != AStarState.Found) return;
            search.BuildPath(path, false, World.Random);
        }
        int r = int.MaxValue;
        for (int side = 0; side < 2; side++)
            foreach (var id in f.Sides[side].SoldierList)
                if (SoldierById(id) is { } bow && Military.KindOf(bow.SoldierKind) is { Ranged: true } && (bow.SoldierGood?.BowRange ?? int.MaxValue) < r)
                    r = bow.SoldierGood!.BowRange;
        int d = HexGrid.Distance(origin, flag);
        int half = d / 2;
        int far = r == int.MaxValue ? d : Math.Min(half + r / 2, d);
        int near = r == int.MaxValue ? 0 : Math.Max(half - r / 2, 0);
        foreach (var c in path)
        {
            var p = MapGrid.Of(c);
            int dist = HexGrid.Distance(p, flag);
            if (dist == half) f.SetGathering(0, p);
            if (dist == far) f.SetGathering(1, p);
            if (dist == near) f.SetGathering(2, p);
        }
        World.Emit(new FightChanged(f.Id));
    }

    /// <summary>
    /// <c>Military_GetAttackOriginCell</c> S 00576d00: the attackers' homes on <c>F</c>'s continent, the nearest to <c>F</c> (strict);
    /// none → the first attacker's owner's nearest finished territory building from that soldier's cell; the landing harbour of
    /// that owner at <c>F</c> for the target's owner
    /// (<see cref="Navy.NavySystem.FindNearestWithPlayerShipRoute(MapPos, int, int, bool, ref int)"/>, the mission flag set; the
    /// navy's own search, not the sea link's: the original passes 1 here, outside every dispatch) wins unless the building's entrance (with no building the first soldier's cell) is at least as close to <c>F</c> and the
    /// building stands on <c>F</c>'s continent; the building's entrance flag cell, else the first soldier's cell.
    /// [deviation: crash] S 00576d00: the original reads the first attacker unchecked (an empty list gives none here) and,
    /// with a harbour, no building and the soldier at least as close, the null building (here: the soldier's cell).
    /// </summary>
    public MapPos AttackOriginCell(Fight f, MapPos flag)
    {
        var map = Map;
        int continent = map.InMap(flag) ? map.ContinentAt(flag) : -1;
        Building? best = null;
        int bestDistance = int.MaxValue;
        Soldier? first = null;
        foreach (var id in f.Sides[0].SoldierList)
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
        var harbour = Military.NavySystem?.FindNearestWithPlayerShipRoute(flag, first.Player, targetOwner, true, ref status)?.Cell ?? MapPos.None;
        if (harbour.X >= 0)
        {
            var near = best is not null ? Garrisons.EntranceFlagCell(best.Id) : first.Cell;
            bool buildingWins = HexGrid.Distance(near, flag) <= HexGrid.Distance(harbour, flag)
                && (best is null || map.InMap(best.Cell) && map.ContinentAt(best.Cell) == continent);
            if (!buildingWins) return harbour;
        }
        return best is not null ? Garrisons.EntranceFlagCell(best.Id) : first.Cell;
    }
}

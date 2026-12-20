using Sadk.Engine;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Sacrifices;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// The ships' navigation (navy.md §3.4, §3.5; <c>NNavy::Movement</c>, vftable S 007eb4ec, on <c>NMovement::Base</c>, with
/// <c>NNavy::Path</c>): the steps from cell to cell, the path planning (the stored route segment or the ship A*), the route legs,
/// the docking moves and the anchorage. Read 2026-10-16: S 005b97f0, S 005b99d0, S 005b9b90, S 005b92e0, S 005b9340, S 005b9220,
/// S 005b9260, S 005bdb30, S 005bd900, S 00772b00, S 00772950, S 007728d0, slots 4..10.
/// </summary>
public sealed class ShipNavigation(NavySystem navy) : NavyPart(navy)
{
    readonly List<GridCell> scratch = new();
    AStar? search;
    ShipStepCost? stepCost;

    HarbourLinks HarbourLinks => Navy.HarbourLinks;

    CoastQueries Coast => Navy.Coast;

    // pPathfinderA (+0x10), the free ship movement's A*; made for the map on first use as NNavy::System::Init S 005b3360 does
    AStar Search => search ??= new AStar(Map.Grid, Map.SearchNodes);

    ShipStepCost StepCost => stepCost ??= new ShipStepCost(Map);

    /// <summary>
    /// Slot 10, <c>Movement::GetSpeed</c> S 005b93b0: <c>ShipConfig::GetSpeed(tribe of the owner)</c> (of the ship's type,
    /// <see cref="Ship.Type"/>) times the owner's effective
    /// sacrifice modifier 9 (<c>SacrificeModifiers::GetShipSpeed</c> S 006632d0), a float32 product. A tribe without a speed (fatal in
    /// the original) gives 0: the ship does not move.
    /// </summary>
    public float Speed(Ship s)
    {
        float speed = 0f;
        if (PlayerTable.IsSlot(s.Owner) && Players[s.Owner].Tribe is { } tribe
            && s.Type.Values.Speed.TryGetValue(Sadk.Engine.Registry.Ref<Sadk.Engine.Content.TribeDef>.To(tribe), out var v)) speed = v;
        float factor = World.TryGetSystem<SacrificeSystem>(out var sacrifices) ? sacrifices.ShipSpeedFactor(s.Owner) : 1f;
        return speed * factor;
    }

    /// <summary>
    /// <c>NMovement::Base::BeginStep</c> S 007728d0: <c>progress = carry</c>; the step goes to <paramref name="next"/>; false for
    /// distance 0; else <c>stepRate = 1 / ((float)distance / speed)</c>, the speed read here once per cell.
    /// [decision: closed — a step of the movement's step, once per cell; the speed is Speed's]
    /// </summary>
    bool BeginStep(Ship s, MapPos next)
    {
        var m = s.Movement;
        m.Interpolator.SyncValue();
        m.Next = next;
        int distance = HexGrid.Distance(next, m.Cell);
        if (distance == 0) return false;
        float steps = distance / Speed(s);
        m.Interpolator.StepRate = 1f / steps;
        m.Heading = HexGrid.DirectionTo(m.Cell, next);
        return true;
    }

    // slot 6, Movement::HasNextCell S 005b9690: the path valid, cells left, not interrupted
    // [decision: closed — a step of the movement's path walk]
    static bool HasNextCell(ShipMovement m) => m.PathValid && m.PathIndex != 0 && !m.Interrupted;

    // slot 7, PopNextCell S 005436d0
    // [decision: closed — a step of the movement's path walk]
    static MapPos PopNextCell(ShipMovement m) => m.Path[(int)--m.PathIndex];

    // slot 4, ClearPath S 00543690 (PathBase::Reset S 00772d30)
    // [decision: closed — a step of the movement's stop and of the ship's removal]
    internal static void ClearPath(ShipMovement m)
    {
        m.Path.Clear();
        m.PathValid = false;
        m.PathIndex = 0;
        m.PathNew = false;
        m.PathActive = false;
    }

    /// <summary>
    /// <c>NMovement::Base::StartMoveTo(target)</c> S 00772b00: nothing when already there; else the path is planned (slot 5,
    /// <see cref="PlanPath"/>); with a cell to pop the interpolator is zeroed, the target stored and cells popped until a step
    /// begins; else the path is cleared (slot 4) and false.
    /// </summary>
    public bool StartMoveTo(Ship s, MapPos target)
    {
        var m = s.Movement;
        if (HexGrid.Distance(target, m.Cell) == 0) return false;
        // [deviation: crash] S 00772b00: the original searches toward the static empty docking position (−1, −1) unchecked
        // (navy.md §3.1 rule 4); not reached
        if (!Map.InMap(target) || !Map.InMap(m.Cell))
        {
            ClearPath(m);
            return false;
        }
        PlanPath(s, m.Cell, target);
        if (!HasNextCell(m))
        {
            ClearPath(m);
            return false;
        }
        m.Interpolator.Zero();
        m.Target = target;
        while (true)
        {
            if (BeginStep(s, PopNextCell(m))) return true;
            // the original pops on past the first cell; a path of cells equal to the ship's cell ends here instead
            if (m.PathIndex == 0)
            {
                m.Interpolator.Reset();
                ClearPath(m);
                return false;
            }
        }
    }

    /// <summary>
    /// Slot 5, <c>Movement::PlanPath</c> S 005b9670: <c>PathBase::Build</c> S 00772c50 with <c>NNavy::Path::FindPath</c> S 005bdb30,
    /// then the stop request cleared. Route state 3: the stored route's cells between the two cells (<see cref="ExtractSegment"/>),
    /// always a path; otherwise the ship A* (<see cref="ShipStepCost"/>) and, when found, the cells read back randomised in the
    /// order destination..start (<c>BuildPathReversed</c>, appending for neighbouring ends). The cells are popped from the end.
    /// [decision: closed — a step of StartMoveTo, which is open]
    /// </summary>
    void PlanPath(Ship s, MapPos from, MapPos to)
    {
        var m = s.Movement;
        m.PathActive = true;
        m.PathValid = false;
        bool found;
        if (m.State == ShipMoveStates.ToDock && RouteById(m.Route) is { } route)
        {
            ExtractSegment(route.Path, from, to, m.Path);
            found = true;
        }
        else
        {
            found = Search.FindPath(MapGrid.Of(from), MapGrid.Of(to), StepCost, 0) == AStarState.Found;
            if (found)
            {
                scratch.Clear();
                foreach (var c in m.Path) scratch.Add(MapGrid.Of(c));
                Search.BuildPathReversed(scratch, true, World.Random);
                m.Path.Clear();
                foreach (var c in scratch) m.Path.Add(MapGrid.Of(c));
            }
        }
        if (found)
        {
            m.PathNew = true;
            m.PathIndex = (uint)Math.Max(0, m.Path.Count - 1);
            m.PathValid = true;
        }
        m.Interrupted = false;
    }

    /// <summary>
    /// <c>MapPosVector_ExtractSegment(path, from, to, out)</c> S 005bd900: appends the cells between <paramref name="to"/> and
    /// <paramref name="from"/> (both included) in the order to..from. When <c>from</c> comes first in the path, the path is walked
    /// back from its end to <c>to</c> and then down to <c>from</c>; otherwise from the first <c>to</c> forward until <c>from</c>,
    /// up to the path's end when <c>from</c> is not on it; nothing when <c>to</c> is not on it.
    /// </summary>
    public static void ExtractSegment(IReadOnlyList<MapPos> path, MapPos from, MapPos to, List<MapPos> output)
    {
        int i = 0;
        for (; i < path.Count; i++)
        {
            if (path[i] == from)
            {
                // backward: from the end, the cell before which is 'to'
                int j = path.Count;
                while (j > 0 && path[j - 1] != to) j--;
                while (j > 0)
                {
                    var c = path[j - 1];
                    output.Add(c);
                    if (c == from) return;
                    j--;
                }
                return;
            }
            if (path[i] == to) break;
        }
        int k = 0;
        while (k < path.Count && path[k] != to) k++;
        for (; k < path.Count; k++)
        {
            output.Add(path[k]);
            if (path[k] == from) return;
        }
    }

    /// <summary>
    /// <c>NMovement::Base::Update</c> S 00772950: only while under way; the interpolator advances; past 1 the next cell becomes the
    /// current one, the path's new flag is cleared (slot 8, <c>OnCellReached</c> S 005b96b0), and the next cell begins a step while
    /// one is left and the ship is not interrupted; otherwise the interpolator is reset and the path cleared.
    /// [decision: closed — a step of the navy's tick, one call per moving ship per tick]
    /// </summary>
    void UpdateStep(Ship s)
    {
        var m = s.Movement;
        if (!m.Interpolator.IsMoving) return;
        m.Interpolator.Advance();
        if (!(m.Interpolator.Progress > 1f)) return;
        m.Cell = m.Next;
        s.SyncCell();
        m.PathNew = false;
        if (HasNextCell(m))
        {
            BeginStep(s, PopNextCell(m));
            return;
        }
        m.Interpolator.Reset();
        ClearPath(m);
    }

    /// <summary>
    /// <c>NNavy::Movement::Update</c> S 005b9b90 (navy.md §3.4), finished ships only: under way, a ship with neither anchorage nor
    /// route is told to stop at the next cell, then the step advances. Lying with a route: an interrupted ship turns to state 4, any
    /// other state than 4 goes on with <see cref="AdvanceRouteLeg"/>. Lying without a route: an anchored ship re-tests its anchorage
    /// when <c>(tick + id) % 111 == 0</c> (released when the cell is no longer at the owner's coast); without one, after the
    /// cooldown, the nearest anchorage within 30 cells (<see cref="CoastQueries.FloodSearchShipTile"/>) is reserved and sailed to, and the
    /// cooldown set to 100.
    /// [decision: closed — a step of the navy's tick, one call per ship per tick; the ship's behaviour is navy.ferry]
    /// </summary>
    internal void UpdateMovement(Ship s)
    {
        var m = s.Movement;
        if (m.UnderWay)
        {
            if (m.MarkedTile.IsNone && !m.Route.IsValid) m.Interrupted = true;
            UpdateStep(s);
            return;
        }
        if (m.Route.IsValid)
        {
            if (m.Interrupted) m.State = ShipMoveStates.AtHarbour;
            if (m.State != ShipMoveStates.AtHarbour) AdvanceRouteLeg(s);
            return;
        }
        if (!m.MarkedTile.IsNone)
        {
            if (Phase(s, 111) && !Coast.IsWaterCellAtPlayerCoast(m.Cell, s.Owner, true))
            {
                UnmarkTile(s);
                m.AnchorSearchCooldown = 0;
            }
            if (!m.MarkedTile.IsNone) return;
        }
        if (m.AnchorSearchCooldown != 0)
        {
            m.AnchorSearchCooldown--;
            return;
        }
        var cell = Coast.FloodSearchShipTile(m.Cell, 30, s.Owner);
        if (!cell.IsNone) MarkTileAndMoveTo(s, cell);
        m.AnchorSearchCooldown = 100;
    }

    /// <summary>
    /// <c>Movement::MarkTile</c> S 005b9220: the anchorage stored, its bit 0x10000 set, the construction flags around it invalidated
    /// (<c>MapUpdateBatch::InvalidateConstructionAroundCell</c> S 00532400).
    /// </summary>
    public void MarkTile(Ship s, MapPos cell)
    {
        s.Movement.MarkedTile = cell;
        if (!Map.InMap(cell)) return;
        Map.SetBits(cell, GridBits.ShipTile);
        World.MapBatch.InvalidateConstructionAround(cell, Map.Width, Map.Height);
    }

    /// <summary>
    /// <c>Movement::UnmarkTile</c> S 005b9260: the bit cleared, the construction flags invalidated, the anchorage (−1, −1).
    /// </summary>
    public void UnmarkTile(Ship s)
    {
        var cell = s.Movement.MarkedTile;
        if (Map.InMap(cell))
        {
            Map.ClearBits(cell, GridBits.ShipTile);
            World.MapBatch.InvalidateConstructionAround(cell, Map.Width, Map.Height);
        }
        s.Movement.MarkedTile = MapPos.None;
    }

    /// <summary>
    /// <c>Movement::MarkTileAndMoveTo</c> S 005b98a0: the anchorage reserved, then the move started.
    /// </summary>
    public void MarkTileAndMoveTo(Ship s, MapPos cell)
    {
        MarkTile(s, cell);
        StartMoveTo(s, cell);
    }

    /// <summary>
    /// <c>Movement::SetRoute</c> S 005b92e0: the route stored, a reserved anchorage released, state 4.
    /// </summary>
    public void SetRoute(Ship s, ShipRoute r)
    {
        s.Movement.Route = r.Id;
        if (!s.Movement.MarkedTile.IsNone) UnmarkTile(s);
        s.Movement.State = ShipMoveStates.AtHarbour;
    }

    /// <summary>
    /// <c>Movement::ClearRoute</c> S 005b9340: the route cleared, a referenced harbour's docking position released, the anchorage
    /// cooldown 0, the stop request set when the ship is under way or in a route state other than 0 and 4, state 0.
    /// </summary>
    public void ClearRoute(Ship s)
    {
        var m = s.Movement;
        m.Route = EntityId.None;
        if (HarbourById(m.TargetHarbour) is { } h) HarbourLinks.UnlinkMovementDocking(s, h);
        m.AnchorSearchCooldown = 0;
        if (m.UnderWay || (m.State != ShipMoveStates.Idle && m.State != ShipMoveStates.AtHarbour)) m.Interrupted = true;
        m.State = ShipMoveStates.Idle;
    }

    /// <summary>
    /// <c>Movement::MoveToHarbor(h)</c> S 005b97f0: state 4; a valid harbour reference that is another harbour gives state 1, and the
    /// old docking position is released either way; a docking position at <paramref name="h"/> is reserved; already on it → true;
    /// state 1 → <see cref="AdvanceRouteLeg"/>; else a plain move to the docking cell.
    /// </summary>
    public bool MoveToHarbour(Ship s, Harbour h)
    {
        var m = s.Movement;
        m.State = ShipMoveStates.AtHarbour;
        if (m.TargetHarbour.IsValid)
        {
            if (m.TargetHarbour != h.Id) m.State = ShipMoveStates.ToRouteEntry;
            if (HarbourById(m.TargetHarbour) is { } old) HarbourLinks.UnlinkMovementDocking(s, old);
        }
        HarbourLinks.LinkMovementDocking(s, h);
        var dock = HarbourLinks.DockCellOf(h, s);
        if (m.Cell == dock) return true;
        if (m.State == ShipMoveStates.ToRouteEntry) return AdvanceRouteLeg(s);
        return StartMoveTo(s, dock);
    }

    /// <summary>
    /// <c>Movement::SailToOppositeRouteEnd</c> S 005b9990: to B when the ship's harbour is A, else to A.
    /// </summary>
    public void SailToOppositeRouteEnd(Ship s)
    {
        if (RouteById(s.Movement.Route) is not { } r) return;
        if (HarbourById(r.Opposite(s.Movement.TargetHarbour)) is { } h) MoveToHarbour(s, h);
    }

    /// <summary>
    /// <c>Movement::AdvanceRouteLeg</c> S 005b99d0 (navy.md §3.4): state 1 → 2, to <c>path[1]</c> when the first cell is strictly
    /// nearer than the last, else to <c>path[n−2]</c> (A*); state 2 → 3, to <c>path[1]</c> unless the ship is there, then
    /// <c>path[n−2]</c> (the stored route segment); state 3 → 4, to the docking cell reserved at the target harbour (A*).
    /// [decision: closed — a step of the movement's update on a route (UpdateMovement)]
    /// </summary>
    bool AdvanceRouteLeg(Ship s)
    {
        var m = s.Movement;
        switch (m.State)
        {
            case ShipMoveStates.ToRouteEntry:
            {
                m.State = ShipMoveStates.AlongRoute;
                if (RouteById(m.Route) is not { Path.Count: >= 2 } r) return false;
                var path = r.Path;
                bool nearFirst = HexGrid.Distance(path[0], m.Cell) < HexGrid.Distance(path[^1], m.Cell);
                return MoveToWaypoint(s, nearFirst ? path[1] : path[^2]);
            }
            case ShipMoveStates.AlongRoute:
            {
                m.State = ShipMoveStates.ToDock;
                if (RouteById(m.Route) is not { Path.Count: >= 2 } r) return false;
                var path = r.Path;
                return MoveToWaypoint(s, m.Cell != path[1] ? path[1] : path[^2]);
            }
            case ShipMoveStates.ToDock:
            {
                var dock = HarbourLinks.DockCellOf(HarbourById(m.TargetHarbour), s);
                m.State = ShipMoveStates.AtHarbour;
                if (m.Cell == dock) return true;
                return StartMoveTo(s, dock);
            }
            default:
                return false;
        }
    }

    /// <summary>
    /// <c>Movement::MoveToWaypoint</c> S 005b92a0: already there → true without moving (the next tick's update goes on with the next
    /// leg); else <see cref="StartMoveTo"/>.
    /// </summary>
    public bool MoveToWaypoint(Ship s, MapPos cell) => s.Movement.Cell == cell || StartMoveTo(s, cell);

    /// <summary>
    /// <c>NNavy::Movement::MoveToTile(target)</c> S 005b9920 (<c>logic.na_sendShip</c>): the ship's anchorage released when it has
    /// one (<c>UnmarkTile</c>, inlined), then the target reserved as its anchorage and sailed to (<c>MarkTileAndMoveTo</c>
    /// S 005b98a0). Nothing tests that the target is water or reachable.
    /// </summary>
    [ModApi]
    public void MoveToTile(Ship s, MapPos target)
    {
        if (!s.Movement.MarkedTile.IsNone) UnmarkTile(s);
        MarkTileAndMoveTo(s, target);
    }
}

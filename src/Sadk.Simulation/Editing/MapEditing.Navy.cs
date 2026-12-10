using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Navy;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

/// <summary>
/// Why a harbour cannot stand on a cell (<see cref="MapEditing.CheckHarbour"/>), the rules of map-format.md §6.4.
/// </summary>
[ModApi(Since = "0.3")]
public enum HarbourCheck
{
    /// <summary>It can.</summary>
    Ok,

    /// <summary>H1: the cell lies outside the map.</summary>
    OutsideMap,

    /// <summary>H2: the cell is water, a border, a cliff, a logic object, blocked, a deposit, a building or a harbour.</summary>
    Blocked,

    /// <summary>H4: a harbour stands on a neighbouring cell.</summary>
    HarbourNextToIt,

    /// <summary>H5: the cell is on no land continent (an island's land).</summary>
    NotOnLand,

    /// <summary>H6: no direction of the facing has a way out to free water (E1..E4).</summary>
    NoWayOut,
}

public sealed partial class MapEditing
{
    NavySystem? navy;
    AStar? routeSearch;

    NavySystem Navy => navy ??= World.System<NavySystem>();

    // ── Harbours (map-editor.md §4.3, Harbours; map-format.md §6.4) ─────────────────────────────────────────────────────

    /// <summary>
    /// The harbours on the map, in list order.
    /// </summary>
    public IReadOnlyList<Harbour> Harbours => Navy.Harbours;

    /// <summary>
    /// The sea routes on the map, in list order.
    /// </summary>
    public IReadOnlyList<ShipRoute> Routes => Navy.Routes;

    /// <summary>
    /// The harbour facings (the registry's <c>harbour</c> entries, <see cref="HarbourDef"/>), in definition order.
    /// </summary>
    public IReadOnlyList<RegistryEntry> HarbourFacings => World.Registry?.Entries(BaseKinds.Harbour) ?? [];

    /// <summary>
    /// <c>ai::game::GameQuery::CanPlaceHarborAt(type, cell)</c> S 0052eda0 (read 2026-12-10), the original editor's test before
    /// it places a harbour (map-format.md §6.4): H1 the cell in the map; H2 none of the bits 0x2000, 0x20, 0x4, 0x40, 0x400, 0x1,
    /// 0x80, 0x100 on it (buildable ground is not required, H3); H4 no harbour on the six cells around it; H6 one of the
    /// facing's four directions passes <see cref="IsHarbourOrientationValid"/>. And H5, which the draft asks and the original
    /// editor does not test: the cell lies on a land continent (≥ 0; <c>Navy_AreContinentsConnectedForPlayer</c> S 0052eba0 joins
    /// harbours by it), so the continents must be current (<see cref="MapSystem.RebuildContinents"/>).
    /// <para>
    /// [original-bug] S 0052eda0: the loop over the six neighbours reads the centre cell's bits every time, so the original's
    /// "no other harbour next to it" (H4) has no effect; the remake tests the ring
    /// (<c>NMap::GridStates::AnyRingCellHasMask</c> S 0052e780, as the flag's test S 0052f8a0 does).
    /// </para>
    /// </summary>
    public HarbourCheck CheckHarbour(RegistryEntry type, MapPos cell)
    {
        if (!Map.InMap(cell)) return HarbourCheck.OutsideMap;
        uint blocked = GridBits.Harbour | GridBits.Border | GridBits.Water | GridBits.Cliff | GridBits.LogicObject | GridBits.Blocked
            | GridBits.Deposit | GridBits.Building;
        if (Map.HasBits(cell, blocked)) return HarbourCheck.Blocked;
        foreach (var n in HexGrid.Neighbours(cell))
            if (Map.InMap(n) && Map.HasBits(n, GridBits.Harbour)) return HarbourCheck.HarbourNextToIt;
        if (Map.ContinentAt(cell) < 0) return HarbourCheck.NotOnLand;
        var def = type.As<HarbourDef>();
        for (int dir = 0; dir < 4; dir++)
            if (IsHarbourOrientationValid(def, cell, dir)) return HarbourCheck.Ok;
        return HarbourCheck.NoWayOut;
    }

    /// <summary>
    /// Whether a harbour may stand on the cell (<see cref="CheckHarbour"/> is <see cref="HarbourCheck.Ok"/>).
    /// </summary>
    public bool CanPlaceHarbour(RegistryEntry type, MapPos cell) => CheckHarbour(type, cell) == HarbourCheck.Ok;

    /// <summary>
    /// <c>ai::game::GameQuery::IsHarborOrientationValid(type, cell, dir)</c> S 0052e8f0 (read 2026-12-10; map-format.md §6.4
    /// E1..E4): the direction's exit offset is not (0, 0); its exit cell lies in the map, is free water (0x4 without 0x400,
    /// <c>IsFreeWaterCell</c> S 0052e360) and carries neither an exit (0x4000) nor a route (0x8000); each dock the facing has for
    /// the direction (<c>HasShipPosition</c> S 00554860: an offset not (0, 0)) lies in the map, is free water and carries neither.
    /// The remake adds E3, which <c>Harbor::CreateExits</c> S 005b5850 applies after the placement (<c>HarborExit::IsValid</c>
    /// S 005bbf40): both docks on the exit's continent, so a direction that passes here gives the harbour its exit.
    /// <para>
    /// [original-bug] S 0052e8f0: the docks' test of the exit and route bits reads the exit cell's bits again, not the dock's
    /// (E4); the remake reads the dock's.
    /// </para>
    /// </summary>
    public bool IsHarbourOrientationValid(HarbourDef def, MapPos cell, int dir)
    {
        if (NavySystem.ExitOf(def, cell, dir) is not { } e) return false;
        bool Free(MapPos c) => Map.InMap(c) && (Map.GridStateAt(c) & (GridBits.Water | GridBits.LogicObject)) == GridBits.Water
            && !Map.HasBits(c, GridBits.HarbourExit | GridBits.ShipRoute);
        if (!Free(e.Exit)) return false;
        int continent = Map.ContinentAt(e.Exit);
        for (int k = 0; k < 2; k++)
        {
            var o = def.ShipPositions[dir * 2 + k];
            if (o.X == 0 && o.Y == 0) continue;
            var dock = k == 0 ? e.Docks.A : e.Docks.B;
            if (!Free(dock) || Map.ContinentAt(dock) != continent) return false;
        }
        return true;
    }

    /// <summary>
    /// The facing a harbour on the cell turns to (map-editor.md §4.3, Harbours: the remake's own, the maintainer 2026-12-10):
    /// among the facings that may stand there (<see cref="CheckHarbour"/>), the one whose exits point most nearly towards the
    /// closest deep water (a water cell whose six neighbours are all water; the closest water at all when there is none within
    /// 16 cells), more open directions deciding a tie, then the definition order. Null when no facing may stand there.
    /// </summary>
    public RegistryEntry? HarbourFacing(MapPos cell)
    {
        RegistryEntry? best = null;
        double bestScore = double.NegativeInfinity;
        int bestOpen = -1;
        var target = ClosestDeepWater(cell);
        foreach (var type in HarbourFacings)
        {
            if (CheckHarbour(type, cell) != HarbourCheck.Ok) continue;
            var def = type.As<HarbourDef>();
            double sx = 0, sy = 0;
            int open = 0;
            for (int dir = 0; dir < 4; dir++)
            {
                if (!IsHarbourOrientationValid(def, cell, dir) || NavySystem.ExitOf(def, cell, dir) is not { } e) continue;
                var (dx, dy) = Plane(e.Exit, cell);
                double len = Math.Sqrt(dx * dx + dy * dy);
                sx += dx / len;
                sy += dy / len;
                open++;
            }
            double score = 0;
            if (target is { } t)
            {
                var (tx, ty) = Plane(t, cell);
                double tl = Math.Sqrt(tx * tx + ty * ty), sl = Math.Sqrt(sx * sx + sy * sy);
                score = tl == 0 || sl == 0 ? 0 : (sx * tx + sy * ty) / (tl * sl);
            }
            if (score > bestScore + 1e-9 || (Math.Abs(score - bestScore) <= 1e-9 && open > bestOpen))
            {
                best = type;
                bestScore = score;
                bestOpen = open;
            }
        }
        return best;
    }

    // a cell's centre relative to another's on the plane (the rows half a cell apart, √3/2 of a column step from each other)
    static (double X, double Y) Plane(MapPos c, MapPos from) =>
        (c.X + 0.5 * (c.Y & 1) - (from.X + 0.5 * (from.Y & 1)), (c.Y - from.Y) * Math.Sqrt(3) / 2);

    MapPos? ClosestDeepWater(MapPos cell)
    {
        MapPos? water = null;
        foreach (var c in HexGrid.Spiral(cell, 16))
        {
            if (!Map.InMap(c) || !Map.HasBits(c, GridBits.Water)) continue;
            water ??= c;
            bool deep = true;
            foreach (var n in HexGrid.Neighbours(c))
                if (Map.InMap(n) && !Map.HasBits(n, GridBits.Water)) { deep = false; break; }
            if (deep) return c;
        }
        return water;
    }

    /// <summary>
    /// The original editor's Harbors tool, left button (<c>nMenu::Debug::HandleToolClick</c> S 00604dd0, mode 14): when the
    /// harbour may stand there (<see cref="CheckHarbour"/>), a new harbour of the facing (<see cref="NavySystem.CreateHarbour"/>:
    /// its exits, docks and bits). Returns its id, or none when it may not.
    /// </summary>
    public EntityId AddHarbour(RegistryEntry type, MapPos cell)
    {
        var r = Require();
        if (CheckHarbour(type, cell) != HarbourCheck.Ok) return EntityId.None;
        CaptureCells(GridRect.Around(cell, 6));
        var h = Navy.CreateHarbour(type, cell);
        r.Steps.Add(new EditRecord.ObjectStep(EditObjectKinds.Harbours, h.Id, added: true, null));
        return h.Id;
    }

    /// <summary>
    /// The original editor's Harbors tool, right button (S 00604dd0, mode 14: <c>HarborList::EraseByUnique</c> S 005b6620): the
    /// harbour taken off the map with the routes that end at it (and so its buoys). False when there is no such harbour.
    /// </summary>
    public bool RemoveHarbour(EntityId id)
    {
        var r = Require();
        if (Navy.HarbourById(id) is not { } h) return false;
        CaptureCells(GridRect.Around(h.Cell, 6));
        foreach (var route in Navy.RoutesOf(id))
            foreach (var c in route.Path) CaptureCell(c);
        var kind = EditObjectKinds.Harbours;
        var token = kind.Capture(World, id)!;
        kind.Detach(World, token);
        r.Steps.Add(new EditRecord.ObjectStep(kind, id, added: false, token));
        return true;
    }

    /// <summary>
    /// The harbour on the cell, or the one with an exit or a dock on it; null for none.
    /// </summary>
    public Harbour? HarbourAt(MapPos cell)
    {
        if (Navy.HarbourAt(cell) is { } h) return h;
        foreach (var x in Navy.Harbours)
            foreach (var e in x.Exits)
                if (e.Cell == cell || e.Docks.Any(d => d.Cell == cell)) return x;
        return null;
    }

    // ── Routes (map-editor.md §4.3, Routes; map-editor-devtools.md §3.6; map-format.md §6.4 R1..R10) ──────────────────────

    /// <summary>
    /// <c>ai::game::GameQuery::IsFreeHarborExitAt</c> S 0052dbb0: the cell lies in the map and is an exit of a harbour without a
    /// route.
    /// </summary>
    public bool IsFreeHarbourExit(MapPos cell) =>
        Map.InMap(cell) && Navy.HarbourByExit(cell) is { } h && h.Exits.First(e => e.Cell == cell).Route == EntityId.None;

    /// <summary>
    /// <c>ai::game::GameQuery::CheckHarborExitPair(a, b)</c> S 0052d920 (R1, R2, R7): both cells are exits of harbours, of two
    /// different ones, neither exit has a route, and they are more than two cells apart.
    /// </summary>
    public bool CheckHarbourExitPair(MapPos a, MapPos b)
    {
        var ha = Navy.HarbourByExit(a);
        var hb = Navy.HarbourByExit(b);
        return ha is not null && hb is not null && ha != hb && IsFreeHarbourExit(a) && IsFreeHarbourExit(b) && HexGrid.Distance(a, b) > 2;
    }

    /// <summary>
    /// One leg of a route found by the navy's route search (<c>NNavy::ShipRouteAStar</c>, <c>NNavy::System + 0x14</c>), as the
    /// original's route tool runs it (<c>DebugShipRouteTool::AddPoint</c> S 0078d960, read 2026-12-10): the search from
    /// <paramref name="start"/> (the route's end so far) to <paramref name="end"/> (the clicked cell), the ends on one continent
    /// with the start free water (<c>NNavy::AStar::CanTraverse</c> S 005bb9a0); a step only onto free water without the route bit
    /// 0x8000 (<c>ShipRouteAStar::GetStepCost</c> S 005bb9d0 over <c>NNavy::AStar::GetStepCost</c> S 005bba90,
    /// <see cref="ShipStepCost"/>); the path read back randomised (<c>BuildPathReversed</c>), from a generator of the editor's own
    /// with a fixed seed, so the world's generator is not drawn and the same click finds the same path. The cells of
    /// <paramref name="own"/> (a route being reshaped) do not stop it, the cells of <paramref name="blocked"/> do (the legs
    /// already found). Returns the cells from start to end, or null when there is no way.
    /// </summary>
    public List<MapPos>? FindRouteLeg(MapPos start, MapPos end, ShipRoute? own = null, IReadOnlySet<MapPos>? blocked = null)
    {
        if (!Map.InMap(start) || !Map.InMap(end)) return null;
        if (start == end) return [start];
        routeSearch ??= new AStar(Map.Grid);
        var cost = new RouteStepCost(new ShipStepCost(Map), Map, own is null ? null : new HashSet<MapPos>(own.Path), blocked);
        if (routeSearch.FindPath(MapGrid.Of(end), MapGrid.Of(start), cost, 0) != AStarState.Found) return null;
        var cells = new List<GridCell>();
        routeSearch.BuildPathReversed(cells, true, new SimRandom(SimRandom.DefaultSeed));
        return cells.Select(MapGrid.Of).ToList();
    }

    /// <summary>
    /// A route from exit <paramref name="a"/> to exit <paramref name="b"/> through the waypoints in order (map-editor.md §4.3,
    /// Routes: the remake's shaping by hand), each leg found by <see cref="FindRouteLeg"/> without crossing the legs before it.
    /// Null when a leg has no way.
    /// </summary>
    public List<MapPos>? FindRoute(MapPos a, MapPos b, IReadOnlyList<MapPos> waypoints, ShipRoute? own = null)
    {
        var points = new List<MapPos> { a };
        points.AddRange(waypoints);
        points.Add(b);
        var path = new List<MapPos> { a };
        var used = new HashSet<MapPos> { a };
        for (int i = 1; i < points.Count; i++)
        {
            used.Remove(points[i - 1]);
            var leg = FindRouteLeg(points[i - 1], points[i], own, used);
            if (leg is null) return null;
            for (int k = 1; k < leg.Count; k++)
            {
                path.Add(leg[k]);
                used.Add(leg[k]);
            }
            used.Add(points[i - 1]);
        }
        return path;
    }

    /// <summary>
    /// The route between two harbours (map-editor.md §4.3, Routes: a click on one harbour and then on another): among the pairs
    /// of their free exits that may be joined (<see cref="CheckHarbourExitPair"/>), the one with the shortest path
    /// (<see cref="FindRoute"/>), the first pair in exit order on a tie. Null when no pair has a way.
    /// </summary>
    public List<MapPos>? FindRouteBetween(Harbour a, Harbour b)
    {
        List<MapPos>? best = null;
        foreach (var ea in a.Exits)
            foreach (var eb in b.Exits)
            {
                if (!CheckHarbourExitPair(ea.Cell, eb.Cell)) continue;
                if (FindRoute(ea.Cell, eb.Cell, []) is { } path && (best is null || path.Count < best.Count)) best = path;
            }
        return best;
    }

    /// <summary>
    /// Whether a path may be a route's (map-format.md §6.4): at least two cells (R9), each the next one's neighbour and none twice
    /// (R3), every cell free water (R4) without another route's bit (R5; the cells of <paramref name="own"/> excepted).
    /// </summary>
    public bool IsRoutePath(IReadOnlyList<MapPos> path, ShipRoute? own = null)
    {
        if (path.Count < 2) return false;
        var seen = new HashSet<MapPos>();
        var mine = own is null ? null : new HashSet<MapPos>(own.Path);
        for (int i = 0; i < path.Count; i++)
        {
            var c = path[i];
            if (!seen.Add(c) || !Map.InMap(c)) return false;
            if ((Map.GridStateAt(c) & (GridBits.Water | GridBits.LogicObject)) != GridBits.Water) return false;
            if (Map.HasBits(c, GridBits.ShipRoute) && mine?.Contains(c) != true) return false;
            if (i > 0 && HexGrid.Distance(path[i - 1], c) != 1) return false;
        }
        return true;
    }

    /// <summary>
    /// A new route along a path between two free exits (the original's route tool, left button, finished:
    /// <c>DebugShipRouteTool_Finish</c> S 0078d880 with <see cref="NavySystem.CreateRoute"/>): when the ends pass
    /// <see cref="CheckHarbourExitPair"/> and the path <see cref="IsRoutePath"/>, the route with a buoy at each end, harbour A the
    /// one at its first cell. Returns its id, or none.
    /// </summary>
    public EntityId AddRoute(IReadOnlyList<MapPos> path)
    {
        var r = Require();
        if (path.Count < 2 || !CheckHarbourExitPair(path[0], path[^1]) || !IsRoutePath(path)) return EntityId.None;
        foreach (var c in path) CaptureCell(c);
        var route = Navy.CreateRoute(path, Navy.HarbourByExit(path[0])!, Navy.HarbourByExit(path[^1])!);
        r.Steps.Add(new EditRecord.ObjectStep(EditObjectKinds.ShipRoutes, route.Id, added: true, null));
        return route.Id;
    }

    /// <summary>
    /// A route's path replaced by another between the same two exits (map-editor.md §4.3, Routes: shaping it by hand;
    /// <c>NavyShipRoute::SetPath</c> S 005b74e0). False when there is no such route, the ends differ or the path may not be the
    /// route's (<see cref="IsRoutePath"/>).
    /// </summary>
    public bool SetRoutePath(EntityId id, IReadOnlyList<MapPos> path)
    {
        Require();
        if (Navy.RouteById(id) is not { } route || path.Count < 2 || path[0] != route.Path[0] || path[^1] != route.Path[^1]
            || !IsRoutePath(path, route)) return false;
        if (path.SequenceEqual(route.Path)) return false;
        foreach (var c in route.Path) CaptureCell(c);
        foreach (var c in path) CaptureCell(c);
        var change = new RoutePathChange(route, route.Path.ToArray(), path.ToArray());
        change.Redo(World);
        Note(change);
        return true;
    }

    /// <summary>
    /// The original editor's ShipRoutes tool, right button (S 00604dd0, mode 15: <c>ShipRouteList::EraseByUnique</c> S 005b77c0 on
    /// the route of the exit clicked): the route taken off the map, its buoys with it. False when there is no such route.
    /// </summary>
    public bool RemoveRoute(EntityId id)
    {
        var r = Require();
        if (Navy.RouteById(id) is not { } route) return false;
        foreach (var c in route.Path) CaptureCell(c);
        var kind = EditObjectKinds.ShipRoutes;
        var token = kind.Capture(World, id)!;
        kind.Detach(World, token);
        r.Steps.Add(new EditRecord.ObjectStep(kind, id, added: false, token));
        return true;
    }

    /// <summary>
    /// The route ending at an exit on the cell (a buoy), or null.
    /// </summary>
    public ShipRoute? RouteAtBuoy(MapPos cell)
    {
        foreach (var r in Navy.Routes)
            if (r.Path.Count > 0 && (r.Path[0] == cell || r.Path[^1] == cell)) return r;
        return null;
    }

    /// <summary>
    /// A route's path replaced (<see cref="SetRoutePath"/>), before and after.
    /// </summary>
    sealed class RoutePathChange(ShipRoute route, MapPos[] before, MapPos[] after) : IEditChange
    {
        public void Undo(World world) => world.System<NavySystem>().SetRoutePath(route, before);

        public void Redo(World world) => world.System<NavySystem>().SetRoutePath(route, after);

        public long Bytes => 64 + (before.Length + after.Length) * 8L;
    }

    /// <summary>
    /// <c>NNavy::ShipRouteAStar</c> (vftable S 007eb598): <c>CanTraverse</c> and the step cost of the ships' search
    /// (<see cref="ShipStepCost"/>), with −1 onto a cell with the route bit 0x8000 (<c>GetStepCost</c> S 005bb9d0); for the editor's
    /// reshaping a route's own cells do not stop it and the given cells do.
    /// </summary>
    sealed class RouteStepCost(ShipStepCost ships, MapSystem map, HashSet<MapPos>? own, IReadOnlySet<MapPos>? blocked) : IAStarStepCost
    {
        public bool CanSearch(AStarQuery query, int arg) => ships.CanSearch(query, arg);

        public void PrepareSearch(AStarQuery query) => ships.PrepareSearch(query);

        public int GetStepCost(AStarQuery query, GridCell a, GridCell b, int arg)
        {
            var to = MapGrid.Of(b);
            if (!map.InMap(to)) return -1;
            if (blocked?.Contains(to) == true) return -1;
            if (map.HasBits(to, GridBits.ShipRoute) && own?.Contains(to) != true) return -1;
            return ships.GetStepCost(query, a, b, arg);
        }
    }
}

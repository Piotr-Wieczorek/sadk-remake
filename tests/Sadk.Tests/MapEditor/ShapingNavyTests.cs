using Core.Game.Editing;
using Core.Game.Map;
using Core.Game.Navy;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The harbours and sea routes in set-up mode (<see cref="MapEditing"/>, docs/remake/map-editor.md §4.3, Harbours and Routes) on
/// a converted shipped map with harbours: placement by the original's rules with its two wrong-cell reads fixed, removal with the
/// routes, routes found by the navy's route search and shaped through waypoints; every edit undone gives the map part back byte
/// for byte.
/// </summary>
public sealed class ShapingNavyTests
{
    const string ShipAhoi = "MP_6P_ship_ahoi";

    static World Open(string name) => EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(name));

    /// <summary>
    /// A harbour of the map removed takes its routes and its bits with it; put back by the editor's rules on its cell it gets its
    /// exits and docks again; a route found between it and its old partner joins them with a buoy at each end. Each edit undone
    /// and redone gives the map part back exactly.
    /// </summary>
    [Fact]
    public void HarboursAndRoutesAreRemovedPlacedAndUndone()
    {
        if (!MatchKit.Available) return;
        var world = Open(ShipAhoi);
        var map = world.System<MapSystem>();
        var navy = world.System<NavySystem>();
        var edit = new MapEditing(world);
        var before = Export(world);
        var h = navy.Harbours.First(x => navy.RoutesOf(x.Id).Any());
        var type = h.Type!;
        var cell = h.Cell;
        int routes = navy.Routes.Count, harbours = navy.Harbours.Count;
        var lost = navy.RoutesOf(h.Id).ToList();
        var partner = navy.HarbourById(lost[0].Opposite(h.Id))!;

        edit.Begin("remove");
        Assert.True(edit.RemoveHarbour(h.Id));
        var removed = edit.End();
        Assert.Equal(harbours - 1, navy.Harbours.Count);
        Assert.Equal(routes - lost.Count, navy.Routes.Count);
        Assert.False(map.HasBits(cell, GridBits.Harbour));
        Assert.All(h.Exits, e => Assert.False(map.HasBits(e.Cell, GridBits.HarbourExit)));
        Assert.All(partner.Exits, e => Assert.NotEqual(lost[0].Id, e.Route));
        var afterRemove = Export(world);

        Assert.Equal(HarbourCheck.Ok, edit.CheckHarbour(type, cell));
        Assert.NotNull(edit.HarbourFacing(cell));
        edit.Begin("add");
        var id = edit.AddHarbour(type, cell);
        Assert.True(id.IsValid);
        Assert.Equal(EntityId.None, edit.AddHarbour(type, cell));
        var added = edit.End();
        var placed = navy.HarbourById(id)!;
        Assert.NotEmpty(placed.Exits);
        Assert.All(placed.Exits, e => Assert.Contains(h.Exits, old => old.Cell == e.Cell));
        Assert.True(map.HasBits(cell, GridBits.Harbour));
        Assert.All(placed.Exits, e => Assert.True(map.HasBits(e.Cell, GridBits.HarbourExit)));

        var path = edit.FindRouteBetween(placed, partner);
        Assert.NotNull(path);
        Assert.True(edit.IsRoutePath(path!));
        edit.Begin("route");
        var routeId = edit.AddRoute(path!);
        var routed = edit.End();
        Assert.True(routeId.IsValid);
        var route = navy.RouteById(routeId)!;
        Assert.True(route.Linked);
        Assert.Equal(placed.Id, route.HarbourA);
        Assert.Equal(partner.Id, route.HarbourB);
        Assert.Contains(placed.Exits, e => e.Route == routeId && e.Cell == path![0]);
        Assert.Contains(partner.Exits, e => e.Route == routeId && e.Cell == path![^1]);
        Assert.All(path!, c => Assert.True(map.HasBits(c, GridBits.ShipRoute)));
        Assert.False(edit.CheckHarbourExitPair(path![0], path[^1]));
        var afterRoute = Export(world);

        edit.Undo(routed);
        edit.Undo(added);
        Assert.Equal(afterRemove, Export(world));
        edit.Undo(removed);
        Assert.Equal(before, Export(world));
        edit.Redo(removed);
        edit.Redo(added);
        edit.Redo(routed);
        Assert.Equal(afterRoute, Export(world));
        edit.Undo(routed);
        edit.Undo(added);
        edit.Undo(removed);
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// A route reshaped through a waypoint passes it, between the same two exits; removed, it frees both exits. Undone, the map part
    /// is as before.
    /// </summary>
    [Fact]
    public void RoutesAreShapedThroughWaypointsAndRemoved()
    {
        if (!MatchKit.Available) return;
        var world = Open(ShipAhoi);
        var map = world.System<MapSystem>();
        var navy = world.System<NavySystem>();
        var edit = new MapEditing(world);
        var before = Export(world);
        var route = navy.Routes.OrderByDescending(r => r.Path.Count).First();
        var old = route.Path.ToList();

        // a free water cell two cells beside the middle of the route
        var mid = old[old.Count / 2];
        var waypoint = HexGrid.Spiral(mid, 4).First(c => map.InMap(c) && HexGrid.Distance(c, mid) >= 2
            && (map.GridStateAt(c) & (GridBits.Water | GridBits.LogicObject | GridBits.ShipRoute | GridBits.Dock)) == GridBits.Water);
        var path = edit.FindRoute(old[0], old[^1], [waypoint], route);
        Assert.NotNull(path);
        Assert.Contains(waypoint, path!);
        Assert.Equal(old[0], path![0]);
        Assert.Equal(old[^1], path[^1]);

        edit.Begin("shape");
        Assert.True(edit.SetRoutePath(route.Id, path));
        var shaped = edit.End();
        Assert.Equal(path, route.Path);
        Assert.True(map.HasBits(waypoint, GridBits.ShipRoute));
        var afterShape = Export(world);

        edit.Begin("remove");
        Assert.True(edit.RemoveRoute(route.Id));
        var removed = edit.End();
        Assert.Null(navy.RouteById(route.Id));
        Assert.True(edit.IsFreeHarbourExit(old[0]));
        Assert.True(edit.IsFreeHarbourExit(old[^1]));

        edit.Undo(removed);
        Assert.Equal(afterShape, Export(world));
        edit.Undo(shaped);
        Assert.Equal(before, Export(world));
        Assert.Equal(old, route.Path);
    }

    /// <summary>
    /// The original editor's neighbour test reads the centre cell six times (S 0052eda0); the remake's refuses a harbour next to
    /// another one (H4), and a water cell (H2).
    /// </summary>
    [Fact]
    public void NoHarbourNextToAnother()
    {
        if (!MatchKit.Available) return;
        var world = Open(ShipAhoi);
        var map = world.System<MapSystem>();
        var navy = world.System<NavySystem>();
        var edit = new MapEditing(world);
        var h = navy.Harbours[0];
        var next = HexGrid.Neighbours(h.Cell).First(c => map.InMap(c) && !map.HasBits(c, GridBits.Water));
        foreach (var type in edit.HarbourFacings)
        {
            var check = edit.CheckHarbour(type, next);
            Assert.True(check is HarbourCheck.HarbourNextToIt or HarbourCheck.Blocked, $"{type.Key} at {next}: {check}");
        }
        Assert.Equal(HarbourCheck.Blocked, edit.CheckHarbour(h.Type!, h.Exits[0].Cell));
        Assert.Equal(HarbourCheck.Blocked, edit.CheckHarbour(h.Type!, h.Cell));
    }

    /// <summary>
    /// The route search follows the DnG map converter's costs (<see cref="RouteSearch"/>): each route of the map taken away and
    /// found again between its two exits is a valid route that never enters an exit that has a route; the way the search found
    /// (without the straightening) costs, counted cell by cell (<see cref="RouteSearch.StepCost"/> plus a turn wherever the
    /// direction changes), what the search names, which is no more than the map's own route did by the same costs wherever that
    /// route is one the search may take; the straightened route's cells cost no more than that way's without the turns.
    /// </summary>
    [Fact]
    public void RoutesAreFoundAtTheLeastCostOfTheDnGCostSystem()
    {
        if (!MatchKit.Available) return;
        var world = Open(ShipAhoi);
        var navy = world.System<NavySystem>();
        var edit = new MapEditing(world);
        var costs = RouteCosts.Default;
        int compared = 0;
        foreach (var route in navy.Routes.ToList())
        {
            var old = route.Path.ToList();
            edit.Begin("lift");
            Assert.True(edit.RemoveRoute(route.Id));
            var lifted = edit.End();

            var found = edit.FindRouteLegs(old[0], old[^1], []);
            Assert.NotNull(found);
            var path = found!.Cells;
            Assert.True(edit.IsRoutePath(path));
            Assert.Equal(old[0], path[0]);
            Assert.Equal(old[^1], path[^1]);
            var routed = navy.Harbours.SelectMany(h => h.Exits).Where(e => e.Route.IsValid).Select(e => e.Cell).ToHashSet();
            Assert.All(path.Skip(1).SkipLast(1), c => Assert.DoesNotContain(c, routed));
            var search = new RouteSearch(world, costs, [old[0], old[^1]]);
            var way = new RouteSearch(world, costs, [old[0], old[^1]]) { Straighten = false }.Find(old[0], old[^1]);
            Assert.NotNull(way);
            Assert.Equal(found.Cost, way!.Cost);
            Assert.Equal(found.Cost, Cost(search, costs, way.Cells));
            Assert.True(CellCost(search, path) <= CellCost(search, way.Cells), $"route {old[0]} → {old[^1]}: straightened {CellCost(search, path)} > {CellCost(search, way.Cells)}");
            if (old.Skip(1).SkipLast(1).All(c => search.Enterable(c)))
            {
                Assert.True(found.Cost <= Cost(search, costs, old), $"route {old[0]} → {old[^1]}: {found.Cost} > {Cost(search, costs, old)}");
                compared++;
            }
            edit.Undo(lifted);
        }
        Assert.True(compared > 0);
    }

    /// <summary>
    /// An exit without a route does not wall off a channel (the maintainer, 2026-12-11): with every cell of the map blocked but
    /// a one-cell channel through such an exit, the way leads through it, at the cost of another harbour's exit; an exit that
    /// has a route stays shut.
    /// </summary>
    [Fact]
    public void AnEmptyExitDoesNotWallOffAChannel()
    {
        if (!MatchKit.Available) return;
        var world = Open(ShipAhoi);
        var map = world.System<MapSystem>();
        var navy = world.System<NavySystem>();
        var search = new RouteSearch(world, RouteCosts.Default, []);
        bool Clear(MapPos c) => map.InMap(c) && (map.GridStateAt(c) & (GridBits.Water | GridBits.LogicObject | GridBits.ShipRoute)) == GridBits.Water;
        var (exit, a, b) = navy.Harbours.SelectMany(h => h.Exits).Where(e => !e.Route.IsValid)
            .SelectMany(e => Enumerable.Range(0, 3).Select(d => (e.Cell, A: HexGrid.Step(e.Cell, d), B: HexGrid.Step(e.Cell, d + 3))))
            .First(x => Clear(x.Cell) && Clear(x.A) && Clear(x.B));
        Assert.True(search.Enterable(exit));
        Assert.True(search.StepCost(exit) >= RouteCosts.Default.Base + RouteCosts.Default.ForeignEnd);

        var blocked = new HashSet<MapPos>();
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                blocked.Add(new MapPos(x, y));
        blocked.Remove(exit);
        blocked.Remove(a);
        blocked.Remove(b);
        Assert.Equal(new[] { a, exit, b }, search.Find(a, b, -1, blocked)!.Cells);

        var taken = navy.Routes[0].Path[0];
        Assert.False(search.Enterable(taken));
    }

    /// <summary>
    /// Across open water a route is the straight line between its ends (<see cref="RouteSearch.Straighten"/>; the maintainer's
    /// tester, 2026-12-14), where the search alone bends it into two straight legs along the grid's axes, as many cells long:
    /// on Ship Ahoi, two cells of open water at an angle between two directions, whose line and every cell around it are open
    /// water (each costs the base alone). A cell of the line blocked, the route goes round it and stays a valid way.
    /// </summary>
    [Fact]
    public void ARouteAcrossOpenWaterIsAStraightLine()
    {
        if (!MatchKit.Available) return;
        var world = Open(ShipAhoi);
        var map = world.System<MapSystem>();
        var probe = new RouteSearch(world, RouteCosts.Default, []);
        bool OpenWater(MapPos c) => map.InMap(c) && probe.Enterable(c) && probe.StepCost(c) == RouteCosts.Default.Base;
        // 6 steps in direction 0 and 3 in direction 5: an angle between the two
        (MapPos A, MapPos B)? pair = null;
        for (int y = 0; y < map.Height && pair is null; y++)
            for (int x = 0; x < map.Width && pair is null; x++)
            {
                var a = new MapPos(x, y);
                var b = HexGrid.Step(HexGrid.Step(a, 0, 6), 5, 3);
                if (HexGrid.Line(a, b).All(c => OpenWater(c) && HexGrid.Neighbours(c).All(OpenWater))) pair = (a, b);
            }
        Assert.NotNull(pair);
        var (from, to) = pair!.Value;
        var line = HexGrid.Line(from, to);

        var search = new RouteSearch(world, RouteCosts.Default, [from, to]);
        var straight = search.Find(from, to)!;
        Assert.Equal(line, straight.Cells);
        var plain = new RouteSearch(world, RouteCosts.Default, [from, to]) { Straighten = false }.Find(from, to)!;
        Assert.NotEqual(line, plain.Cells);
        Assert.Equal(line.Count, plain.Cells.Count);
        Assert.Equal(plain.Cost, straight.Cost);
        Assert.Equal(Enumerable.Range(0, 6).First(d => HexGrid.Step(line[^2], d) == line[^1]), straight.Heading);

        var wall = new HashSet<MapPos> { line[line.Count / 2] };
        var round = search.Find(from, to, -1, wall)!.Cells;
        Assert.DoesNotContain(line[line.Count / 2], round);
        Assert.Equal((from, to), (round[0], round[^1]));
        Assert.Equal(round.Count, round.Distinct().Count());
        for (int i = 1; i < round.Count; i++) Assert.Equal(1, HexGrid.Distance(round[i - 1], round[i]));
        Assert.All(round.Skip(1).SkipLast(1), c => Assert.True(search.Enterable(c, wall)));
    }

    /// <summary>
    /// "Recompute all paths" (<see cref="MapEditing.RecomputeRoutes"/>, DnG's joint search; issue #4) on Ship Ahoi: every route
    /// keeps its two buoys and gets a valid path through free water, no two routes share a cell, no route passes another's buoy;
    /// the same map gives the same paths again; undone, the map part is as before byte for byte, redone as after.
    /// </summary>
    [Fact]
    public void AllRoutesAreRecomputedTogetherWithoutSharedCells()
    {
        if (!MatchKit.Available) return;
        List<List<MapPos>> Recompute(out World world, out byte[] before, out byte[] after, out EditRecord record)
        {
            world = Open(ShipAhoi);
            var edit = new MapEditing(world);
            before = Export(world);
            edit.Begin("recompute");
            Assert.Empty(edit.RecomputeRoutes());
            record = edit.End();
            after = Export(world);
            return world.System<NavySystem>().Routes.Select(r => r.Path.ToList()).ToList();
        }

        var ends = Open(ShipAhoi).System<NavySystem>().Routes.Select(r => (r.Path[0], r.Path[^1])).ToList();
        var paths = Recompute(out var w, out var before, out var after, out var record);
        var navy = w.System<NavySystem>();
        var edit = new MapEditing(w);
        Assert.Equal(ends, paths.Select(p => (p[0], p[^1])).ToList());
        var buoys = ends.SelectMany(e => new[] { e.Item1, e.Item2 }).ToHashSet();
        var used = new HashSet<MapPos>();
        foreach (var route in navy.Routes)
        {
            Assert.True(edit.IsRoutePath(route.Path, route));
            Assert.All(route.Path.Skip(1).SkipLast(1), c => Assert.DoesNotContain(c, buoys));
            Assert.All(route.Path, c => Assert.True(used.Add(c), $"cell {c} on two routes"));
            Assert.True(route.Linked);
        }

        Assert.Equal(paths, Recompute(out _, out _, out _, out _));

        edit.Undo(record);
        Assert.Equal(before, Export(w));
        edit.Redo(record);
        Assert.Equal(after, Export(w));
    }

    // a path's cells by the search's costs, without the turns: every cell after the first
    static int CellCost(RouteSearch search, IReadOnlyList<MapPos> path) => path.Skip(1).Sum(search.StepCost);

    // a path's cost by the search's costs: every cell after the first, and a turn wherever the direction changes
    static int Cost(RouteSearch search, RouteCosts costs, IReadOnlyList<MapPos> path)
    {
        int cost = 0, heading = -1;
        for (int i = 1; i < path.Count; i++)
        {
            int dir = Enumerable.Range(0, 6).First(d => HexGrid.Step(path[i - 1], d) == path[i]);
            cost += search.StepCost(path[i]) + (heading != -1 && heading != dir ? costs.Turn : 0);
            heading = dir;
        }
        return cost;
    }

    static byte[] Export(World world)
    {
        var m = world.ExportMapPart(world.StartClock);
        m.UidCounter = 0;
        return S2mWriter.Write(m);
    }
}

using Core.Game.Navy;
using Core.MapEditor.Shaping;
using Godot;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Modes;

/// <summary>
/// Routes (T; docs/remake/map-editor.md §4.3): the sea routes between harbours, made as the original editor's ShipRoutes tool makes
/// them (<c>nMenu::Debug::HandleToolClick</c> S 00604dd0, mode 15; <c>ai::editor::DebugShipRouteTool</c>, map-editor-devtools.md
/// §3.6) and shaped by hand.
/// <list type="bullet">
/// <item><b>A new route</b>: a click on a buoy spot (a harbour's free exit, drawn blue) and then on a buoy spot of another harbour
/// (the maintainer, 2026-12-11: the route uses the spots clicked). The two may be joined when <c>CheckHarborExitPair</c>
/// S 0052d920 allows it (two harbours, free exits, more than two cells apart); the way between them is found by the editor's route
/// search with the DnG map converter's costs (<see cref="Core.Game.Editing.RouteSearch"/>: free water, never across another route
/// or another harbour's exit, away from shallows, coasts, the edge and other harbours, and straight), with a buoy at each end.
/// The original's tool (<c>DebugShipRouteTool::AddPoint</c> S 0078d960) starts on an exit too and extends the path click by
/// click; the remake finds the whole way between the two spots at once.</item>
/// <item><b>Shaping it</b>: a click on a buoy chooses its route; dragging a point of the chosen route makes it a waypoint the
/// route passes (a waypoint dragged again moves), the way found again through the waypoints leg by leg. Where it cannot pass, the
/// dragged part is drawn red and the last good way stays; the release keeps the last good way.</item>
/// <item>Right click on a buoy removes its route and the buoys (S 00604dd0, mode 15, right button:
/// <c>ShipRouteList::EraseByUnique</c> S 005b77c0); right click elsewhere lets go of the chosen harbour and route.</item>
/// </list>
/// The waypoints are the editor's (<see cref="ShapingState.Waypoints"/>); the map keeps the route's cells, as the original stores
/// them.
/// </summary>
public sealed class RoutesMode : EditorMode
{
    /// <summary>
    /// The mode's id.
    /// </summary>
    public const string Id = "core.mapeditor.routes";

    static Color Chosen => new(1f, 0.9f, 0.25f);
    static Color Waypoint => new(1f, 1f, 1f);

    MapPos? first;                  // the buoy spot the new route starts at
    EntityId chosen = EntityId.None;
    List<MapPos>? dragPoints;       // the waypoints while one is dragged
    int dragIndex = -1;
    List<MapPos>? good;             // the last good way of the drag
    bool blocked;                   // the dragged point cannot be passed
    MapPos dragCell = MapPos.None;
    Node3D? marks;
    bool dirty = true;

    public RoutesMode(EditorContext context) : base(context)
    {
        Context.Session.History.Changed += Changed;
    }

    public override string Help => "!core.mapeditor.routes.help";

    /// <summary>
    /// The panel: "Connect all harbours" (<see cref="ConnectAll"/>) and "Recompute all paths" (<see cref="RecomputeAll"/>; the
    /// first route left without a way is chosen, to show it).
    /// </summary>
    public override Control? Options()
    {
        var box = new VBoxContainer();
        var all = new Button { Text = "!core.mapeditor.routes.connectall", TooltipText = "!core.mapeditor.routes.connectall.tip" };
        all.Pressed += () => ConnectAll(Context);
        box.AddChild(all);
        var recompute = new Button { Text = "!core.mapeditor.routes.recompute", TooltipText = "!core.mapeditor.routes.recompute.tip" };
        recompute.Pressed += () =>
        {
            if (RecomputeAll(Context) is [var first, ..])
            {
                chosen = first.Id;
                this.first = null;
                Dirty();
            }
        };
        box.AddChild(recompute);
        return box;
    }

    /// <summary>
    /// Routes, "Connect all harbours" (<c>core.mapeditor.routes.connectall</c>): a route between every two harbours that no route joins
    /// yet, as their buoy spots allow (<see cref="HarbourRoutes.ConnectAll"/>), one undo step; the status bar says how many were made
    /// and how many pairs were left.
    /// </summary>
    public static void ConnectAll(EditorContext c)
    {
        if (c.Edit.Open is not null) return;
        c.Shaping.EnsureContinents(c.Map);
        c.BeginEdit("!core.mapeditor.routes.connectall");
        var report = HarbourRoutes.ConnectAll(c.Edit);
        c.EndEdit();
        c.Say(string.Format(Sadk.Engine.Text.Locale.Fetch("!core.mapeditor.routes.connected"), report.Made, report.NoSpot, report.NoWay));
    }

    /// <summary>
    /// Routes, "Recompute all paths" (<c>core.mapeditor.routes.recompute</c>; issue #4): every route laid again between its buoys,
    /// all together as the DnG map converter lays them (<see cref="Core.Game.Editing.MapEditing.RecomputeRoutes"/>), one undo
    /// step; the waypoints of the routes are let go, as the paths no longer pass them. The status bar says how many routes
    /// changed, or how many have no way (and then nothing changed). Returns the routes without a way.
    /// </summary>
    public static IReadOnlyList<ShipRoute> RecomputeAll(EditorContext c)
    {
        if (c.Edit.Open is not null) return [];
        var before = c.Edit.Routes.Select(r => (r.Id, Path: r.Path.ToArray())).ToList();
        c.BeginEdit("!core.mapeditor.routes.recompute");
        var failed = c.Edit.RecomputeRoutes();
        c.EndEdit();
        var fetch = Sadk.Engine.Text.Locale.Fetch;
        if (failed.Count > 0)
        {
            c.Say(string.Format(fetch("!core.mapeditor.routes.recompute.noway"), failed.Count));
            return failed;
        }
        int changed = 0;
        foreach (var (id, path) in before)
            if (c.Edit.Routes.FirstOrDefault(r => r.Id == id) is { } r && !r.Path.SequenceEqual(path))
            {
                changed++;
                c.Shaping.Waypoints.Remove(id);
            }
        c.Say(string.Format(fetch("!core.mapeditor.routes.recomputed"), changed, before.Count));
        return failed;
    }

    protected override MeshInstance3D? MakeCursor(EditorPoint at)
    {
        var buoy = Context.Edit.RouteAtBuoy(at.Cell) is not null;
        var colour = buoy ? NavyMarks.Buoy : Context.Edit.IsFreeHarbourExit(at.Cell) ? NavyMarks.Exit : new Color(1, 1, 1);
        return GroundMarks.CellHexagons(Context, [(at.Cell, colour with { A = GroundMarks.InsideAlpha * 2 })], onTop: true);
    }

    ShipRoute? Route => chosen.IsValid ? Context.Edit.Routes.FirstOrDefault(r => r.Id == chosen) : null;

    List<MapPos> WaypointsOf(ShipRoute r)
    {
        if (!Context.Shaping.Waypoints.TryGetValue(r.Id, out var w)) return [];
        // a waypoint an undo took off the route is forgotten
        w.RemoveAll(p => !r.Path.Contains(p));
        return w;
    }

    public override bool Input(InputEvent e, EditorPoint? at)
    {
        if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } b) return false;
        if (b.ButtonIndex == MouseButton.Left && !b.Pressed)
        {
            if (dragPoints is not null) FinishDrag();
            return true;
        }
        if (!b.Pressed || at is not { } p) return at is not null;
        Context.Shaping.EnsureContinents(Context.Map);
        if (b.ButtonIndex == MouseButton.Right)
        {
            if (Context.Edit.RouteAtBuoy(p.Cell) is { } r)
            {
                if (!Stroke("!core.mapeditor.routes.remove", () => Context.Edit.RemoveRoute(r.Id))) return true;
                Context.Shaping.Waypoints.Remove(r.Id);
                if (chosen == r.Id) chosen = EntityId.None;
            }
            else
            {
                first = null;
                chosen = EntityId.None;
            }
            Dirty();
            return true;
        }
        if (Context.Edit.RouteAtBuoy(p.Cell) is { } buoy)
        {
            chosen = buoy.Id;
            first = null;
            Dirty();
            return true;
        }
        if (Route is { } route && StartDrag(route, p.Cell)) return true;
        if (Context.Edit.IsFreeHarbourExit(p.Cell))
        {
            var harbour = Context.Edit.HarbourAt(p.Cell);
            if (first is not { } from || Context.Edit.HarbourAt(from) == harbour)
            {
                first = p.Cell;
                chosen = EntityId.None;
                Context.Say("!core.mapeditor.routes.second");
            }
            else Join(from, p.Cell);
            Dirty();
            return true;
        }
        if (HarbourNear(p.Cell) is not null)
        {
            Context.Say("!core.mapeditor.routes.spot");
            return true;
        }
        first = null;
        chosen = EntityId.None;
        Dirty();
        return true;
    }

    // the harbour on the cell (its flag's cell, an exit, a dock) or on a cell next to it: the harbour's place is drawn wider than
    // its cell
    Harbour? HarbourNear(MapPos cell)
    {
        if (Context.Edit.HarbourAt(cell) is { } h) return h;
        foreach (var n in HexGrid.Neighbours(cell))
            foreach (var x in Context.Edit.Harbours)
                if (x.Cell == n) return x;
        return null;
    }

    // the route between two buoy spots, when they may be joined and water joins them
    void Join(MapPos a, MapPos b)
    {
        first = null;
        if (!Context.Edit.CheckHarbourExitPair(a, b))
        {
            Context.Say("!core.mapeditor.routes.near");
            return;
        }
        if (Context.Edit.FindRoute(a, b, []) is not { } path)
        {
            Context.Say("!core.mapeditor.routes.noway");
            return;
        }
        var added = EntityId.None;
        if (!Stroke("!core.mapeditor.routes.add", () => added = Context.Edit.AddRoute(path))) return;
        chosen = added;
        Context.Shaping.Waypoints[chosen] = [];
    }

    // a press on the chosen route (or next to it) takes the waypoint there, or makes the point a new one
    bool StartDrag(ShipRoute route, MapPos cell)
    {
        int at = -1, best = 2;
        for (int i = 1; i < route.Path.Count - 1; i++)
        {
            int d = HexGrid.Distance(route.Path[i], cell);
            if (d < best)
            {
                best = d;
                at = i;
            }
        }
        if (at < 0) return false;
        var points = WaypointsOf(route).ToList();
        dragIndex = points.FindIndex(w => HexGrid.Distance(w, cell) <= 1);
        if (dragIndex < 0)
        {
            dragIndex = points.Count(w => route.Path.IndexOf(w) < at);
            points.Insert(dragIndex, route.Path[at]);
        }
        dragPoints = points;
        good = route.Path.ToList();
        blocked = false;
        dragCell = points[dragIndex];
        return true;
    }

    public override void Process(double delta, EditorPoint? at)
    {
        base.Process(delta, at);
        if (dragPoints is not null && at is { } p && p.Cell != dragCell && Route is { } route)
        {
            dragCell = p.Cell;
            dragPoints[dragIndex] = p.Cell;
            var path = Context.Edit.FindRoute(route.Path[0], route.Path[^1], dragPoints, route);
            blocked = path is null;
            if (path is not null) good = path;
            Dirty();
        }
        if (chosen.IsValid && Route is null)
        {
            chosen = EntityId.None;
            Dirty();
        }
        if (!dirty) return;
        dirty = false;
        marks?.QueueFree();
        marks = Draw();
        if (marks is not null) Context.Marks.AddChild(marks);
    }

    void FinishDrag()
    {
        var route = Route;
        var points = dragPoints!;
        if (route is not null && good is not null && !good.SequenceEqual(route.Path))
        {
            bool done = false;
            Stroke("!core.mapeditor.routes.shape", () => done = Context.Edit.SetRoutePath(route.Id, good));
            if (done)
            {
                // the waypoints the kept way passes; a blocked one is dropped
                Context.Shaping.Waypoints[route.Id] = points.Where(good.Contains).ToList();
            }
        }
        if (blocked) Context.Say("!core.mapeditor.routes.blocked");
        dragPoints = null;
        dragIndex = -1;
        good = null;
        blocked = false;
        Dirty();
    }

    void Changed() => Dirty();

    void Dirty() => dirty = true;

    // the chosen harbour, the chosen route (or the way the drag found) with its waypoints, the blocked part in red
    Node3D? Draw()
    {
        var cells = new List<(MapPos, Color)>();
        // every free buoy spot, where a new route can start or end (also with the harbours overlay off)
        foreach (var h in Context.Edit.Harbours)
            foreach (var e in h.Exits)
                if (!e.Route.IsValid) cells.Add((e.Cell, NavyMarks.Exit with { A = 0.6f }));
        if (first is { } from)
        {
            if (Context.Edit.HarbourAt(from) is { } h) cells.AddRange(NavyMarks.Of(h, 0.9f));
            cells.Add((from, Chosen with { A = 0.9f }));
        }
        if (Route is { } route)
        {
            var path = good ?? route.Path;
            foreach (var c in path) cells.Add((c, Chosen with { A = 0.55f }));
            var points = dragPoints ?? WaypointsOf(route);
            foreach (var w in points) cells.Add((w, Waypoint with { A = 0.8f }));
            if (blocked && dragPoints is not null)
            {
                var before = dragIndex == 0 ? route.Path[0] : dragPoints[dragIndex - 1];
                var after = dragIndex == dragPoints.Count - 1 ? route.Path[^1] : dragPoints[dragIndex + 1];
                foreach (var c in Line(before, dragCell).Concat(Line(dragCell, after))) cells.Add((c, NavyMarks.Invalid with { A = 0.7f }));
            }
        }
        if (cells.Count == 0) return null;
        var node = new Node3D { Name = "RouteMarks" };
        node.AddChild(GroundMarks.CellHexagons(Context, cells.Where(x => Context.Map.InMap(x.Item1)), 0.8f, onTop: true));
        return node;
    }

    // the cells along the straight line between two cells' centres
    IEnumerable<MapPos> Line(MapPos a, MapPos b)
    {
        var pa = Context.Geometry.CellCenter(a);
        var pb = Context.Geometry.CellCenter(b);
        int n = Math.Max(1, HexGrid.Distance(a, b)) * 2;
        var seen = new HashSet<MapPos>();
        for (int i = 0; i <= n; i++)
            if (Context.PointAt(pa.Lerp(pb, i / (float)n)) is { } p && seen.Add(p.Cell)) yield return p.Cell;
    }

    public override void Dispose()
    {
        Context.Session.History.Changed -= Changed;
        marks?.QueueFree();
        marks = null;
        base.Dispose();
    }
}

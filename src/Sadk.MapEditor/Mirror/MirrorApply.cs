using Core.Game.Editing;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Navy;
using Core.MapEditor.Objects;
using Core.MapEditor.Shaping;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Mirror;

/// <summary>
/// A mirror's Apply (docs/remake/map-editor.md §3.4) in the open edit of the set-up mode, so it is one undo step: the copies
/// (<see cref="MirrorCopy"/>) replace what their parts hold, in the layers and types Copy's "What is copied" takes
/// (<see cref="PasteOptions"/>) and the rows of <see cref="MirrorRows"/>. The remake's own: the original editor has no mirror;
/// what is put down goes through the rules Copy ports (<see cref="MapCopy.PasteMapped"/>: <c>MapEditor_PasteCell</c> S 00601300
/// and the placement rules it names), the harbours and routes through the Harbours and Routes modes' (<see cref="MapEditing.AddHarbour"/>,
/// <see cref="MapEditing.AddRoute"/>). Godot-free.
/// <list type="number">
/// <item>Everything the copies take is read first (<see cref="MapCopy.CapturePairs"/>), with the start positions, harbours and
/// routes, so a copy never reads what another wrote.</item>
/// <item>The copies' places are cleared of what the copy brings: in every layer that is on, the objects of the types it takes
/// (a type switched off stays as it is), the ground resource of a taken type; the harbours on a copy's part with their routes.</item>
/// <item>The copies are put down (the heights by Copy's height option, the patterns, the objects, each where its rule allows).</item>
/// <item>The harbours of the source part go to their places in each copy, each turned to the facing whose exits land where the
/// mirrored exits do (a model is never drawn mirrored; the other objects' directions are mirrored with the ground, <see cref="DirectionTurn"/>:
/// the editor's mirror first gives a source object without a direction the one it is drawn with, <see cref="KeepStanding"/>; in a map
/// that keeps none, the Original format, a copy is turned by the renderer's random numbers, <c>MapObjLayer::AddInstance</c> S 0068dd40);
/// a harbour that may not stand there is left out and listed. A route between two harbours of the source part joins their copies
/// along its mirrored cells, or, where those may not be a route, through them as waypoints or as the cheapest route between the
/// two (<see cref="MapEditing.FindRouteBetween"/>); one that finds no way is listed. [TODO] A route from the source part into
/// another part (map-editor.md §3.4) is not copied and is listed.</item>
/// <item>The start positions: those on a copy's part give way, each copy puts one down where each start position of the source part
/// lands, and the list is sorted by the players' numbers (<see cref="MirrorCopy.Numbers"/>, <see cref="MirrorRows.Kept"/>).</item>
/// <item>The buildings, ships and chests of the source part go down with the copies' ground (their sections, <see cref="MapCopy.Parts"/>), each
/// for the player its copy's start position becomes (<see cref="MirrorOwners"/>); one that does not fit, or whose player's tribe has
/// no such building, is left out and listed.</item>
/// </list>
/// The environment zones follow in the same undo step (<see cref="MirrorZones"/>, called by the mode beside this). Where the heights
/// were put down, the seams are smoothed over <see cref="MirrorRows.Seam"/> cells (<see cref="MirrorSeam"/>), and with
/// <see cref="PasteOptions.Cliffs"/> the drawn cliffs of the copies' parts are replaced by the source part's, mirrored.
/// </summary>
[ModApi(Since = "0.3")]
public static class MirrorApply
{
    /// <summary>
    /// Puts the copies down in the open edit; returns what it did and what it left out. With <paramref name="cliffs"/> (and
    /// <see cref="PasteOptions.Cliffs"/>) the drawn cliffs between the copies' cells are replaced by the source part's, mirrored.
    /// </summary>
    public static MirrorReport Run(MapEditing edit, IReadOnlyList<MirrorCopy> copies, PasteOptions o, MirrorRows rows, CliffMarks? cliffs = null)
    {
        var world = edit.World;
        var navy = world.System<NavySystem>();
        var report = new MirrorReport();
        if (!o.Cliffs) cliffs = null;
        // 1. read first
        var pulled = copies.Select(c => MapCopy.CapturePairs(world, c.Vertices, c.Cells, cliffs)).ToList();
        var starts = edit.StartPositions.ToList();
        var harbours = rows.Harbours
            ? edit.Harbours.Where(h => copies.Any(c => c.InSource(h.Cell))).Select(h => (h.Id, h.Type!, h.Cell)).ToList()
            : [];
        var routes = new List<(EntityId A, EntityId B, MapPos[] Path)>();
        if (rows.Harbours)
            foreach (var r in edit.Routes)
            {
                if (navy.HarbourById(r.HarbourA) is not { } a || navy.HarbourById(r.HarbourB) is not { } b) continue;
                bool inA = copies.Any(c => c.InSource(a.Cell)), inB = copies.Any(c => c.InSource(b.Cell));
                if (inA && inB) routes.Add((a.Id, b.Id, r.Path.ToArray()));
                else if (inA || inB) report.LeftOut.Add(("!core.mapeditor.mirror.left.crossing", r.Path[0]));
            }

        // 2. clear the copies' places, 3. put them down
        if (rows.Harbours)
            foreach (var h in edit.Harbours.ToList())
                if (copies.Any(c => c.InTarget(h.Cell))) edit.RemoveHarbour(h.Id);
        var sections = ObjectParts.Sections.All().Where(s => s.CopyText is not null).ToList();
        foreach (var c in copies)
        {
            // what the part holds goes, as much as the sections' rules say a mirror's part loses (CopyClear.Whole); not counted
            MapCopy.Clear(sections, new CopyClear(edit, o, c.Cells.Select(p => p.Target).ToList(), c.Vertices.Select(p => p.Target).ToList(),
                c.InTarget, whole: true));
            if (cliffs is not null) report.Done += MapCopy.ClearCliffs(edit, cliffs, c.Cells.Select(p => p.Target).ToHashSet());
        }
        var list = rows.Starts && copies.Any(c => c.Numbers is not null) ? MirrorStarts.List(edit, starts, copies, rows, report) : null;
        var owners = new MirrorOwners(list, copies.Count);
        report.Done += owners.HandOver(edit, report);
        for (int i = 0; i < pulled.Count; i++)
        {
            int copy = i;
            var placed = new PlacedPaste { Owner = (slot, _) => owners.Of(copy, slot) };
            report.Done += pulled[i].PasteMapped(edit, default, o, null, placed, DirectionTurn.Of(copies[copy]), cliffs);
            report.LeftOut.AddRange(placed.LeftOut);
        }
        // the seams, on the heights the copies put down
        if (rows.Seam > 0 && o.Height != HeightPaste.Off) report.Done += MirrorSeam.Smooth(edit, copies, rows.Seam);

        // 4. harbours and routes
        if (rows.Harbours && harbours.Count > 0)
        {
            // the water bits and the cliffs of the new heights, then the continents the harbours' rules read
            edit.Show();
            edit.Map.RebuildContinents();
            foreach (var copy in copies)
            {
                var placed = new Dictionary<EntityId, EntityId>();
                foreach (var (id, type, cell) in harbours)
                {
                    if (!copy.InSource(cell)) continue;
                    var at = copy.Forward(cell);
                    if (edit.Map.InMap(at) && Facing(edit, type, cell, at, copy) is { } facing && edit.AddHarbour(facing, at) is { IsValid: true } made)
                    {
                        placed[id] = made;
                        report.Done++;
                    }
                    else report.LeftOut.Add(("!core.mapeditor.mirror.left.harbour", at));
                }
                foreach (var (a, b, path) in routes)
                {
                    if (!placed.TryGetValue(a, out var na) || !placed.TryGetValue(b, out var nb)) continue;
                    if (Route(edit, navy.HarbourById(na)!, navy.HarbourById(nb)!, path.Select(copy.Forward).ToList())) report.Done++;
                    else report.LeftOut.Add(("!core.mapeditor.mirror.left.route", copy.Forward(path[0])));
                }
            }
        }

        // 5. start positions
        if (list is not null && edit.SetStartPositions(list.Select(s => s.Cell).ToList())) report.Done++;
        return report;
    }

    /// <summary>
    /// Gives every object of the copies' source cells that has no direction of its own (<see cref="MapDirections.Kinds"/>) the one it
    /// is drawn with (<paramref name="standing"/>: the view's turn, null where the view draws none), so the copies are turned and
    /// mirrored from the way it stands (<see cref="DirectionTurn"/>) instead of drawing a turn of their own at random, and the part
    /// and its copies keep matching when the map is opened again (the renderer draws the turn of an object without one anew from the
    /// order of creation, <c>MapObjLayer::AddInstance</c> S 0068dd40). Nothing in a map that keeps no directions
    /// (<see cref="MapEditing.CanTurn"/>, the Original format). Inside the open edit, so it is undone with the mirror. The objects
    /// turned. The editor's Mirror calls it before <see cref="Run"/>, in the same edit.
    /// </summary>
    public static int KeepStanding(MapEditing edit, IReadOnlyList<MirrorCopy> copies, Func<EntityId, int?> standing)
    {
        if (!edit.CanTurn) return 0;
        var sources = new HashSet<MapPos>();
        foreach (var c in copies)
        {
            foreach (var (_, s) in c.Cells) sources.Add(s);
            foreach (var (_, v) in c.Vertices) sources.Add(HexGrid.CellOfVertex(v));
        }
        if (sources.Count == 0) return 0;
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
        foreach (var c in sources)
        {
            x0 = Math.Min(x0, c.X); y0 = Math.Min(y0, c.Y);
            x1 = Math.Max(x1, c.X); y1 = Math.Max(y1, c.Y);
        }
        int n = 0;
        foreach (var kind in MapDirections.Kinds)
            foreach (var e in edit.ObjectsIn(kind, new GridRect(x0, y0, x1, y1)))
                if (sources.Contains(e.Cell) && edit.DirectionOf(e.Id) is null && standing(e.Id) is { } d && edit.Turn(e.Id, d)) n++;
        return n;
    }

    /// <summary>
    /// The facing a harbour of the source part turns to at its place in a copy: among the facings that may stand there
    /// (<see cref="MapEditing.CanPlaceHarbour"/>), the one that points most nearly the way the harbour's own exits point once they
    /// went through the copy's map (<see cref="NavySystem.ExitOf"/>, <see cref="MirrorCopy.Forward"/>). A way is the sum of the
    /// exits' directions on the plane, as the Harbours mode turns a harbour (<see cref="MapEditing.HarbourFacing"/>): the exits
    /// are fixed cell offsets, the facings have two or three of them, and odd rows are shifted half a cell, so a mirrored exit
    /// seldom falls on another facing's exit cell (the maintainer's tester, 2026-12-12: mirrored harbours kept their facing). On a
    /// tie the harbour's own facing, then the definition order. Null when none may stand there.
    /// </summary>
    public static RegistryEntry? Facing(MapEditing edit, RegistryEntry type, MapPos cell, MapPos at, MirrorCopy copy)
    {
        var want = Way(type, cell, e => copy.Forward(e), at);
        double Score(RegistryEntry f)
        {
            var way = Way(f, at, e => e, at);
            double a = Math.Sqrt(want.X * want.X + want.Y * want.Y), b = Math.Sqrt(way.X * way.X + way.Y * way.Y);
            return a == 0 || b == 0 ? -2 : (want.X * way.X + want.Y * way.Y) / (a * b);
        }
        return edit.HarbourFacings.Where(f => edit.CanPlaceHarbour(f, at)).Select((f, i) => (f, i, Score: Score(f)))
            .OrderByDescending(x => Math.Round(x.Score, 9)).ThenBy(x => x.f == type ? 0 : 1).ThenBy(x => x.i)
            .Select(x => x.f).FirstOrDefault();
    }

    // the sum of the directions from a cell to a facing's exits there (each through a map), on the plane: odd rows half a cell to the
    // right, rows √3/2 apart
    static (double X, double Y) Way(RegistryEntry facing, MapPos cell, Func<MapPos, MapPos> to, MapPos from)
    {
        double x = 0, y = 0;
        for (int dir = 0; dir < 4; dir++)
        {
            if (NavySystem.ExitOf(facing.As<HarbourDef>(), cell, dir) is not { } e) continue;
            var (ex, ey) = Plane(to(e.Exit));
            var (fx, fy) = Plane(from);
            double dx = ex - fx, dy = ey - fy, len = Math.Sqrt(dx * dx + dy * dy);
            if (len == 0) continue;
            x += dx / len;
            y += dy / len;
        }
        return (x, y);
    }

    static (double X, double Y) Plane(MapPos c) => (c.X + ((c.Y & 1) != 0 ? 0.5 : 0), c.Y * 0.8660254037844386);

    // a route between two copied harbours: along the mirrored cells between their nearest free exits, else through those cells as
    // waypoints, else the cheapest route between the two harbours
    static bool Route(MapEditing edit, Harbour a, Harbour b, List<MapPos> cells)
    {
        HarbourExit? Nearest(Harbour h, MapPos to) => h.Exits.Where(e => e.Route == EntityId.None)
            .OrderBy(e => HexGrid.Distance(e.Cell, to)).FirstOrDefault();
        if (Nearest(a, cells[0]) is { } ea && Nearest(b, cells[^1]) is { } eb && edit.CheckHarbourExitPair(ea.Cell, eb.Cell))
        {
            var path = new List<MapPos> { ea.Cell };
            foreach (var c in cells.Skip(1).SkipLast(1))
                if (c != ea.Cell && c != eb.Cell && !path.Contains(c)) path.Add(c);
            path.Add(eb.Cell);
            if (edit.IsRoutePath(path) && edit.AddRoute(path).IsValid) return true;
            var map = edit.Map;
            bool Free(MapPos c) => map.InMap(c) && (map.GridStateAt(c) & (GridBits.Water | GridBits.LogicObject)) == GridBits.Water
                && !map.HasBits(c, GridBits.ShipRoute);
            var waypoints = cells.Skip(1).SkipLast(1).Where((_, i) => i % 8 == 7).Where(Free).ToList();
            if (edit.FindRoute(ea.Cell, eb.Cell, waypoints) is { } found && edit.AddRoute(found).IsValid) return true;
        }
        return edit.FindRouteBetween(a, b) is { } any && edit.AddRoute(any).IsValid;
    }
}

using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <remarks>
/// <para>
/// The map editor's harbours and sea routes (docs/remake/map-editor.md §4.3, Harbours and Routes): created as the original's
/// built-in editor creates them, taken off the map and put back as the same objects for the editor's undo. Remake additions for a
/// world in set-up mode (<see cref="Editing.MapEditing"/>); a match never calls them.
/// </para>
/// <para>
/// The navy's grid bits (harbour 0x2000, exit 0x4000, dock 0x800, route 0x8000) follow the objects: every change refreshes them
/// on the cells it touched from the harbours and routes on the map (<see cref="RefreshNavyBits"/>), and an exit's route is the
/// route on the map that ends there (<see cref="LinkHarbourRoutes"/>).
/// [original-bug] S 005bc450, S 005bc960, S 005b6b50: the original's destructors clear their cell's bit whatever else holds the
/// cell, so removing one of two routes over a dock or an exit shared by two harbours clears the other's bit too; the remake keeps
/// a bit while an object still holds the cell.
/// </para>
/// </remarks>
public sealed partial class NavySystem
{
    /// <summary>
    /// <c>HarborList::Create(cell, type)</c> S 005b67a0 with <c>Harbor::ctorAtPos</c> S 005b5c00 (read 2026-12-10): a new harbour of
    /// the facing <paramref name="type"/> (a <see cref="HarbourDef"/>) on <paramref name="cell"/>, owner −1, no flag, a new id; its
    /// exits (<c>Harbor::CreateExits</c> S 005b5850): for each of the facing's four directions whose exit offset is not (0, 0) and
    /// whose exit cell (<c>cell + offset</c>, no row-parity correction, the offsets truncated) lies in the map, an exit with its
    /// two docking positions (<c>cell + ship position[dir][k]</c>), kept when it is valid (<c>HarborExit::IsValid</c> S 005bbf40:
    /// the exit cell is water and both docks lie on the exit's continent); the harbour bit on its cell, the exit and dock bits
    /// (<c>HarborExit::ctorAt</c> S 005bc5f0, <c>DockingPosition::ctorAt</c> S 005bc8d0); appended to the list and announced
    /// (<c>NotifyNavy_Slot88</c>). Whether the harbour may stand there is the caller's rule
    /// (<see cref="Editing.MapEditing.CanPlaceHarbour"/>).
    /// <para>
    /// [original-bug] S 005b5850: a dock outside the map is written outside the grid (its constructor sets its bit unchecked); the
    /// remake drops such an exit.
    /// </para>
    /// </summary>
    [ModApi(Since = "0.3")]
    public Harbour CreateHarbour(RegistryEntry type, MapPos cell)
    {
        var h = new Harbour { Id = World.Ids.NewId(), Type = type, TypeId = type.Id, Owner = -1, Cell = cell, FinePos = cell.SampleVertex };
        foreach (var (exitCell, docks) in ExitsOf(type.As<HarbourDef>(), cell))
        {
            if (!Map.InMap(exitCell) || !Map.InMap(docks.A) || !Map.InMap(docks.B)) continue;
            var exit = new HarbourExit(h, exitCell, EntityId.None);
            exit.AddDock(docks.A, EntityId.None);
            exit.AddDock(docks.B, EntityId.None);
            if (IsValidExit(exit)) h.AddExit(exit);
        }
        harbours.Add(h);
        harbourById[h.Id] = h;
        RefreshNavyBits(CellsOf(h));
        World.Emit(h.Added(AddReason.Placed));
        return h;
    }

    /// <summary>
    /// A facing's exits at a cell (<see cref="HarbourDef.WaterStreetPositions"/>, <see cref="HarbourDef.ShipPositions"/>): per
    /// direction 0..3 whose exit offset is not (0, 0), the exit cell and its two docks, each <c>cell + offset</c> truncated
    /// (<c>__ftol2_sse</c>), in or outside the map.
    /// </summary>
    [ModApi(Since = "0.3")]
    public static IEnumerable<(MapPos Exit, (MapPos A, MapPos B) Docks)> ExitsOf(HarbourDef def, MapPos cell)
    {
        for (int dir = 0; dir < 4; dir++)
            if (ExitOf(def, cell, dir) is { } e) yield return e;
    }

    /// <summary>
    /// One direction of <see cref="ExitsOf"/>, or null when its exit offset is (0, 0).
    /// </summary>
    [ModApi(Since = "0.3")]
    public static (MapPos Exit, (MapPos A, MapPos B) Docks)? ExitOf(HarbourDef def, MapPos cell, int dir)
    {
        var o = def.WaterStreetPositions[dir];
        if (o.X == 0 && o.Y == 0) return null;
        MapPos At(Position p) => new(cell.X + (int)p.X, cell.Y + (int)p.Y);
        return (At(o), (At(def.ShipPositions[dir * 2]), At(def.ShipPositions[dir * 2 + 1])));
    }

    // HarborExit::IsValid S 005bbf40: the exit cell has the water bit and every dock lies on the exit cell's continent
    public bool IsValidExit(HarbourExit e)
    {
        if (!Map.HasBits(e.Cell, GridBits.Water)) return false;
        int continent = Map.ContinentAt(e.Cell);
        foreach (var d in e.Docks)
            if (Map.ContinentAt(d.Cell) != continent) return false;
        return true;
    }

    /// <summary>
    /// Takes a harbour off the map (<c>HarborList::EraseByUnique</c> S 005b6620 → <c>Harbor::dtor</c> S 005b5530 without its
    /// routes: the routes through its exits are the caller's, <see cref="DetachRoute"/> first): out of the list and the index, its
    /// bits refreshed, "harbour removed" (<c>NotifyNavy_Slot8C</c>). Returns its place in the list, which
    /// <see cref="ReattachHarbour"/> puts it back at.
    /// </summary>
    [ModApi(Since = "0.3")]
    public int DetachHarbour(Harbour h)
    {
        int index = harbours.IndexOf(h);
        if (index < 0) throw new ArgumentException($"{h} is not on the map", nameof(h));
        harbours.RemoveAt(index);
        harbourById.Remove(h.Id);
        foreach (var e in h.Exits) e.Route = EntityId.None;
        RefreshNavyBits(CellsOf(h));
        World.Emit(h.Removed(RemoveReason.Removed));
        return index;
    }

    /// <summary>
    /// Puts a harbour that <see cref="DetachHarbour"/> took off back at its place in the list: the same object and id, its exits
    /// linked to the routes on the map that end there, its bits set, announced again.
    /// </summary>
    [ModApi(Since = "0.3")]
    public void ReattachHarbour(Harbour h, int index)
    {
        if (harbourById.ContainsKey(h.Id)) throw new ArgumentException($"{h} is on the map already", nameof(h));
        harbours.Insert(Math.Clamp(index, 0, harbours.Count), h);
        harbourById[h.Id] = h;
        LinkHarbourRoutes(h);
        RefreshNavyBits(CellsOf(h));
        World.Emit(h.Added(AddReason.Placed));
    }

    /// <summary>
    /// The routes whose ends are a harbour's (<see cref="ShipRoute.HarbourA"/> or <see cref="ShipRoute.HarbourB"/>), in list order.
    /// </summary>
    [ModApi(Since = "0.3")]
    public IEnumerable<ShipRoute> RoutesOf(EntityId harbour) => routes.Where(r => r.HarbourA == harbour || r.HarbourB == harbour);

    /// <summary>
    /// <c>HarborList::FindByExitPos</c>: the first harbour in list order with an exit on the cell, or null.
    /// </summary>
    [ModApi(Since = "0.3")]
    public Harbour? HarbourByExit(MapPos cell)
    {
        foreach (var h in harbours)
            foreach (var e in h.Exits)
                if (e.Cell == cell) return h;
        return null;
    }

    /// <summary>
    /// A new route along a path from an exit of <paramref name="a"/> to an exit of <paramref name="b"/>, as the editor's route
    /// tool leaves it (map-editor-devtools.md §3.6): <c>ShipRouteList::Create</c> S 005b7990 with
    /// <c>NavyShipRoute::ctorWithPath</c> S 005b7450 (a new id), <c>NavyShipRoute::SetPath</c> S 005b74e0 (the route bit 0x8000 on
    /// its cells, <c>MarkPathCells</c> S 005b6b50), then <c>DebugShipRouteTool_Finish</c> S 0078d880 linking both harbours
    /// (<c>NavyLink_LinkHarborRoute</c> S 0053c190: <c>Harbor::AttachRouteToExit</c> S 005b54a0 on the harbour's free exit at an
    /// end of the path, <c>NavyShipRoute::AttachHarbor</c> S 005b6a50: A first, then B); appended to the list and announced once,
    /// linked (the original announces the route at each of these steps). Whether the path is a route is the caller's rule
    /// (<see cref="Editing.MapEditing.CheckHarbourExitPair"/>).
    /// </summary>
    [ModApi(Since = "0.3")]
    public ShipRoute CreateRoute(IReadOnlyList<MapPos> path, Harbour a, Harbour b)
    {
        if (path.Count == 0) throw new ArgumentException("a route needs a path", nameof(path));
        var r = new ShipRoute { Id = World.Ids.NewId(), HarbourA = a.Id, HarbourB = b.Id };
        r.Path.AddRange(path);
        r.Cell = path[0];
        r.FinePos = path[0].SampleVertex;
        routes.Add(r);
        routeById[r.Id] = r;
        LinkHarbourRoutes(a);
        LinkHarbourRoutes(b);
        RefreshNavyBits(path);
        World.Emit(r.Added(AddReason.Placed));
        return r;
    }

    /// <summary>
    /// <c>NavyShipRoute::SetPath</c> S 005b74e0: the route's path replaced (its cells' route bits cleared and set on the new ones),
    /// announced as removed and added again; its harbours' exits linked anew.
    /// </summary>
    [ModApi(Since = "0.3")]
    public void SetRoutePath(ShipRoute r, IReadOnlyList<MapPos> path)
    {
        if (path.Count == 0) throw new ArgumentException("a route needs a path", nameof(path));
        World.Emit(r.Removed(RemoveReason.Removed));
        var old = r.Path.ToList();
        r.Path.Clear();
        r.Path.AddRange(path);
        r.Cell = path[0];
        r.FinePos = path[0].SampleVertex;
        if (HarbourById(r.HarbourA) is { } a) LinkHarbourRoutes(a);
        if (HarbourById(r.HarbourB) is { } b) LinkHarbourRoutes(b);
        RefreshNavyBits(old.Concat(path));
        World.Emit(r.Added(AddReason.Placed));
    }

    /// <summary>
    /// Takes a route off the map (<c>ShipRouteList::EraseByUnique</c> S 005b77c0 → <c>NavyShipRoute::dtor</c> S 005b6f00: its
    /// harbours' exits unlinked, its cells' route bits cleared, "route removed"; the editor's world has no ships and no sea
    /// streets to unlink). Returns its place in the list, which <see cref="ReattachRoute"/> puts it back at.
    /// </summary>
    [ModApi(Since = "0.3")]
    public int DetachRoute(ShipRoute r)
    {
        int index = routes.IndexOf(r);
        if (index < 0) throw new ArgumentException($"{r} is not on the map", nameof(r));
        routes.RemoveAt(index);
        routeById.Remove(r.Id);
        if (HarbourById(r.HarbourA) is { } a) LinkHarbourRoutes(a);
        if (HarbourById(r.HarbourB) is { } b) LinkHarbourRoutes(b);
        RefreshNavyBits(r.Path);
        World.Emit(r.Removed(RemoveReason.Removed));
        return index;
    }

    /// <summary>
    /// Puts a route that <see cref="DetachRoute"/> took off back at its place in the list: the same object and id, its harbours'
    /// exits linked again, its cells' route bits set, announced again.
    /// </summary>
    [ModApi(Since = "0.3")]
    public void ReattachRoute(ShipRoute r, int index)
    {
        if (routeById.ContainsKey(r.Id)) throw new ArgumentException($"{r} is on the map already", nameof(r));
        routes.Insert(Math.Clamp(index, 0, routes.Count), r);
        routeById[r.Id] = r;
        if (HarbourById(r.HarbourA) is { } a) LinkHarbourRoutes(a);
        if (HarbourById(r.HarbourB) is { } b) LinkHarbourRoutes(b);
        RefreshNavyBits(r.Path);
        World.Emit(r.Added(AddReason.Placed));
    }

    /// <summary>
    /// A harbour's exits linked to the routes on the map (<c>Harbor::AttachRouteToExit</c> S 005b54a0, <c>Harbor::DetachRoute</c>):
    /// each exit's route is the first route in list order that has the harbour as its end A and starts on the exit, or as its end
    /// B and ends on it; none otherwise.
    /// </summary>
    [ModApi(Since = "0.3")]
    public void LinkHarbourRoutes(Harbour h)
    {
        foreach (var e in h.Exits)
        {
            e.Route = EntityId.None;
            foreach (var r in routes)
                if (r.Path.Count > 0 && ((r.HarbourA == h.Id && r.Path[0] == e.Cell) || (r.HarbourB == h.Id && r.Path[^1] == e.Cell)))
                {
                    e.Route = r.Id;
                    break;
                }
        }
    }

    /// <summary>
    /// The cells a harbour's bits lie on: its cell, its exits' cells and their docks' cells.
    /// </summary>
    [ModApi(Since = "0.3")]
    public static IEnumerable<MapPos> CellsOf(Harbour h)
    {
        yield return h.Cell;
        foreach (var e in h.Exits)
        {
            yield return e.Cell;
            foreach (var d in e.Docks) yield return d.Cell;
        }
    }

    /// <summary>
    /// The navy's grid bits of the cells set from the harbours and routes on the map (<c>MapModifier::SetHarborBit</c> S 00673ec0,
    /// <c>SetHarborExitBit</c> S 00673f20, <c>SetDockingBit</c>, <c>SetShipRouteBit</c> S 00673f80): 0x2000 on a harbour's cell,
    /// 0x4000 on an exit's, 0x800 on a dock's, 0x8000 on a route's path cells; each cleared where nothing holds it.
    /// </summary>
    [ModApi(Since = "0.3")]
    public void RefreshNavyBits(IEnumerable<MapPos> cells)
    {
        var wanted = new Dictionary<MapPos, uint>();
        foreach (var c in cells)
            if (Map.InMap(c)) wanted.TryAdd(c, 0);
        if (wanted.Count == 0) return;
        void Want(MapPos c, uint bit)
        {
            if (wanted.TryGetValue(c, out uint w)) wanted[c] = w | bit;
        }
        foreach (var h in harbours)
        {
            Want(h.Cell, GridBits.Harbour);
            foreach (var e in h.Exits)
            {
                Want(e.Cell, GridBits.HarbourExit);
                foreach (var d in e.Docks) Want(d.Cell, GridBits.Dock);
            }
        }
        foreach (var r in routes)
            foreach (var c in r.Path) Want(c, GridBits.ShipRoute);
        uint navy = GridBits.Harbour | GridBits.HarbourExit | GridBits.Dock | GridBits.ShipRoute;
        foreach (var (c, bits) in wanted)
        {
            Map.ClearBits(c, navy & ~bits);
            Map.SetBits(c, bits);
        }
    }
}

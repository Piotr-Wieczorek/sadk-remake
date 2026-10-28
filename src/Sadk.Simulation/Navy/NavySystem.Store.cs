using Core.Game.Entities;
using Core.Game.Transport;
using Core.Game.Village;
using Core.Game.Village.Orders;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Navy;

/// <summary>
/// The navy's part of a save (navy.md §7; save-format.md §3.2 item 6). The sea routes and the harbours go into the map part's
/// <c>Navy System</c> section in the map file's layout (<see cref="ExportMap"/>, read back by the map loader with the docks'
/// ships); the ships and the routes' ship lists go into an extension section of the remake's own (<see cref="Save"/>),
/// because the map record (<c>S2mMap</c>) has no ship records yet: the map part's ship count is 0 and its routes carry no ship
/// references, so the original's reader would load such a save without ships ([TODO] S 005bb060: the ship record of
/// navy.md §7 in the map part). The extension writes each ship in the original's <c>Ship::Store</c> order S 005bb060 (unique,
/// construction, movement, state, countdown, expedition, ship number, cargo, condition, military) and then what the original
/// does not save: the sinking timer (the original loads it as (−1, 0, 0), navy.md §7, so a ship saved while sinking reaches
/// state 7 on its first update; the remake keeps it so that a loaded game continues identically), the heading and the cached
/// "cargo empty".
/// </summary>
[SaveSection(SavePart.Extension)]
public sealed partial class NavySystem : IMapPartSource, ISaveSection
{
    /// <summary>
    /// The map part's sections this system writes.
    /// </summary>
    public IReadOnlyList<string> MapSections => new[] { MapPartSections.Navy };

    /// <summary>
    /// The routes in vector order (id, the two harbours, the street, the path) and the harbours (type id, id, owner, cell, the
    /// exits with their docking positions and the ship at each, the flag): <c>ShipRouteList</c> and <c>HarborList</c> of
    /// <c>NNavy::System::Store</c> S 005b35d0.
    /// </summary>
    public void ExportMap(S2mMap m)
    {
        m.Routes.Clear();
        foreach (var r in routes)
        {
            var s = new Sadk.Formats.Map.ShipRoute
            {
                Id = MapPartValues.Id(r.Id), HarborA = MapPartValues.Id(r.HarbourA), HarborB = MapPartValues.Id(r.HarbourB),
                Street = MapPartValues.Id(r.Street),
            };
            s.Path.AddRange(r.Path.Select(MapPartValues.Cell));
            m.Routes.Add(s);
        }
        m.Harbors.Clear();
        foreach (var h in harbours)
        {
            var s = new Harbor
            {
                PropertyId = unchecked((uint)h.TypeId), Id = MapPartValues.Id(h.Id), Player = h.Owner, Cell = MapPartValues.Cell(h.Cell),
                Flag = MapPartValues.Id(h.Flag),
            };
            foreach (var e in h.Exits)
            {
                var exit = new HarborExit { Cell = MapPartValues.Cell(e.Cell), Route = MapPartValues.Id(e.Route) };
                foreach (var d in e.Docks) exit.Docks.Add((MapPartValues.Cell(d.Cell), MapPartValues.Id(d.Ship)));
                s.Exits.Add(exit);
            }
            m.Harbors.Add(s);
        }
    }

    public void Save(SaveWriter w)
    {
        w.Section("Remake Navy Ships", 0);
        w.Count(ships.Count);
        foreach (var s in ships)
        {
            w.Int32(s.Owner);
            s.Save(w, Transport);
        }
        // the routes' ship lists (the original's "Logic ReferncesShip" record of each route), in route order
        w.Count(routes.Count);
        foreach (var r in routes)
        {
            w.Unique(r.Id);
            w.Count(r.Ships.Count);
            foreach (var id in r.Ships) w.Unique(id);
        }
    }

    internal static void Ids(SaveWriter w, List<EntityId> ids)
    {
        w.Count(ids.Count);
        foreach (var id in ids) w.Unique(id);
    }

    internal static void Ids(SaveReader r, List<EntityId> into)
    {
        into.Clear();
        for (int n = r.Count(20); n > 0; n--) into.Add(r.Unique());
    }

    /// <summary>
    /// The ships as <c>NNavy::System::Load</c> S 005b4650 makes them (<c>ctor_ForLoad</c> for the stored owner, then the record),
    /// over the routes and harbours the map loader read; they are announced by the navy's post-load (<c>Build</c>), in vector
    /// order before the routes and the harbours, as S 005b3a90 does.
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        r.Section("Remake Navy Ships", 0);
        ships.Clear();
        shipById.Clear();
        for (int n = r.Count(8); n > 0; n--)
        {
            int owner = r.Int32();
            var s = Ship.Load(r, owner, out var orders);
            if (orders.Count > 0) pendingOrders[s] = orders;
            s.Navy = this;
            ships.Add(s);
            if (!shipById.TryAdd(s.Id, s)) load.Warn($"the ship id {s.Id} is stored twice");
        }
        for (int n = r.Count(16); n > 0; n--)
        {
            var id = r.Unique();
            var list = new List<EntityId>();
            Ids(r, list);
            if (RouteById(id) is { } route)
            {
                route.Ships.Clear();
                route.Ships.AddRange(list);
            }
            else load.Warn($"the sea route {id} of a ship list is not in the map part");
        }
    }

    readonly Dictionary<Ship, List<EntityId>> pendingOrders = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The expeditions' orders: the ids of the expedition's order container resolved in the village's order vector
    /// (<c>Expedition</c> post-load, navy.md §7 step 2).
    /// </summary>
    public void Relink(SaveLoad load)
    {
        var village = Village;
        foreach (var (ship, ids) in pendingOrders)
        {
            ship.ExpeditionOrders.Clear();
            foreach (var id in ids)
                if (village?.OrderById(id) is { } o) ship.ExpeditionOrders.Add(o);
                else load.Warn($"ship {ship.Id}: its expedition order {id} is not in the village's orders");
        }
        pendingOrders.Clear();
    }

    // ── checksum and state ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NNavy::System::StoreUntagged</c> S 005b36a0 (navy.md §7), without the <c>initialized</c> byte: the ship count, per ship the
    /// owner's index and <c>Ship::StoreUntagged</c> S 005bb1a0 (unique, movement, state, counter, expedition, name number, cargo,
    /// condition, military; no construction record), then the routes and the harbours (the remake's form of
    /// <c>ShipRouteList::StoreUntagged</c> and <c>HarborList::StoreUntagged</c>: ids, ends, ships, street, path; type, owner, cell,
    /// exits with their docking positions, flag).
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w) => Write(w, false);

    void Write(ChecksumWriter w, bool full)
    {
        w.UInt32((uint)ships.Count);
        foreach (var s in ships)
        {
            w.Int32(s.Owner);
            s.WriteChecksum(w, full, Transport);
        }
        w.Int32(routes.Count);
        foreach (var r in routes)
        {
            w.Int64(r.Id.Value);
            w.Int64(r.HarbourA.Value);
            w.Int64(r.HarbourB.Value);
            w.Int32(r.Ships.Count);
            foreach (var id in r.Ships) w.Int64(id.Value);
            w.Int64(r.Street.Value);
            w.Int32(r.Path.Count);
            foreach (var c in r.Path) { w.Int32(c.X); w.Int32(c.Y); }
        }
        w.Int32(harbours.Count);
        foreach (var h in harbours)
        {
            w.Int64(h.Id.Value);
            w.Int32(h.TypeId);
            w.Int32(h.Owner);
            w.Int32(h.Cell.X); w.Int32(h.Cell.Y);
            w.Int32(h.Exits.Count);
            foreach (var e in h.Exits)
            {
                w.Int32(e.Cell.X); w.Int32(e.Cell.Y);
                w.Int64(e.Route.Value);
                w.Int32(e.Docks.Count);
                foreach (var d in e.Docks) { w.Int32(d.Cell.X); w.Int32(d.Cell.Y); w.Int64(d.Ship.Value); }
            }
            w.Int64(h.Flag.Value);
        }
    }

    /// <summary>
    /// The whole state in the order of <c>NNavy::System::Store</c> S 005b35d0 (navy.md §7): the <c>initialized</c> byte, then per ship
    /// the owner's index and <c>Ship::Store</c> S 005bb060 (the checksum's record with the construction record after the unique id),
    /// the routes, the harbours; then what the original does not save: the ships' sinking timers (navy.md §7, "Not saved"); then
    /// what the save keeps and the checksum's record leaves out: the movement's path flag and heading, the empty-cargo flag.
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        w.Bool(Initialized);
        Write(w, true);
        foreach (var s in ships) s.WriteState(w);
    }
}

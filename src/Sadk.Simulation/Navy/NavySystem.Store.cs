using Core.Game.Entities;
using Core.Game.Transport;
using Core.Game.Village;
using Core.Game.Village.Orders;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Navy;

/// <summary>
/// The navy's part of a save (navy.md §7; save-format.md §3.2 item 6): the ships, the sea routes with their ship lists and the
/// harbours go into the map part's <c>Navy System</c> section in the original's layout (<see cref="ExportMap"/>,
/// <c>NNavy::System::Store</c> S 005b35d0, written by the map writer and read back by the map loader as an original save's).
/// The extension section of the remake's own (<see cref="Save"/>) keeps per ship what the original's record leaves out: the
/// sinking timer (the original loads it as (−1, 0, 0), navy.md §7, so a ship saved while sinking reaches state 7 on its first
/// update; the remake keeps it so that a loaded game continues identically), the heading, the cached "cargo empty" and the
/// path of an inactive path (the original writes a path's cells only while it is active, S 00772cc0).
/// </summary>
[SaveSection(SavePart.Extension)]
public sealed partial class NavySystem : IMapPartSource, ISaveSection
{
    /// <summary>
    /// The map part's sections this system writes.
    /// </summary>
    public IReadOnlyList<string> MapSections => new[] { MapPartSections.Navy };

    /// <summary>
    /// <c>NNavy::System::Store</c> S 005b35d0: the ships in vector order, each with its owner's index (<see cref="Ship.ToMap"/>),
    /// the routes in vector order (id, the two harbours, the ships, the street, the path) and the harbours (type id, id, owner,
    /// cell, the exits with their docking positions and the ship at each, the flag): <c>ShipRouteList</c> and
    /// <c>HarborList</c>.
    /// </summary>
    public void ExportMap(S2mMap m)
    {
        m.Ships.Clear();
        foreach (var ship in ships) m.Ships.Add(ship.ToMap(Transport));
        m.Routes.Clear();
        foreach (var r in routes)
        {
            var s = new Sadk.Formats.Map.ShipRoute
            {
                Id = MapPartValues.Id(r.Id), HarborA = MapPartValues.Id(r.HarbourA), HarborB = MapPartValues.Id(r.HarbourB),
                Street = MapPartValues.Id(r.Street),
            };
            s.Ships.AddRange(r.Ships.Select(MapPartValues.Id));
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

    /// <summary>
    /// The remake's own fields of the ships (<see cref="Ship.SaveTail"/>) in vector order, each after its id; the ships themselves
    /// are in the map part (<see cref="ExportMap"/>). With a ship of a mod's type (<see cref="Ship.Type"/>) the section is
    /// version 2 and each ship's fields end with its type's key (empty for the base type); without one it stays version 1, so a
    /// base game's save does not change.
    /// </summary>
    public void Save(SaveWriter w)
    {
        bool typed = ships.Exists(s => s.ModType is not null);
        w.Section("Remake Navy Ships", typed ? 2 : 1);
        w.Count(ships.Count);
        foreach (var s in ships)
        {
            w.Unique(s.Id);
            s.SaveTail(w);
            if (typed) w.String(s.ModType?.Name ?? "");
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
    /// The remake's own fields of the ships the map loader made (<see cref="Load(WorldBuild)"/>), by id. Version 0 (remake saves
    /// before the map part held the ships) has the whole ships instead, as <c>NNavy::System::Load</c> S 005b4650 makes them
    /// (<c>ctor_ForLoad</c> for the stored owner, then the record), and the routes' ship lists.
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        int version = r.Section("Remake Navy Ships", 0, 1, 2);
        if (version == 0)
        {
            LoadVersion0(r, load);
            return;
        }
        for (int n = r.Count(8); n > 0; n--)
        {
            var id = r.Unique();
            if (ShipById(id) is not { } s) throw r.Fail($"the ship {id} of the navy's section is not in the map part");
            s.LoadTail(r);
            if (version >= 2 && r.String() is { Length: > 0 } name)
            {
                if (TypeNamed(name) is { } type) s.SetType(type);
                else load.Warn($"the ship {id} is of the type '{name}', which no mod of the match defines: it is of the base type");
            }
        }
    }

    void LoadVersion0(SaveReader r, SaveLoad load)
    {
        ships.Clear();
        shipById.Clear();
        pendingOrders.Clear();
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
    /// <c>NNavy::System::StoreUntagged</c> S 005b36a0 (navy.md §7), item 7 of <c>nGame::System::ComputeChecksum</c> S 00784080,
    /// as a record hashed untagged (<see cref="ChecksumWriter.Record{T}"/>, <see cref="WriteChecksumRecord"/>).
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w) =>
        w.Record((Navy: this, Next: World.Ids.Next), static (s, x) => x.Navy.WriteChecksumRecord(s, x.Next));

    /// <summary>
    /// <c>NNavy::System::StoreUntagged</c> S 005b36a0 (no <c>initialized</c> byte): the u32 ship count, per ship the owner's
    /// index and <c>Ship::StoreUntagged</c> S 005bb1a0 (<see cref="Ship.WriteChecksumRecord"/>); <c>ShipRouteList::StoreUntagged</c>
    /// S 005b7710 (no <c>bLoaded</c> byte): the count, per route <c>NavyShipRoute::StoreUntagged</c> S 005b6a00 (its id, the two
    /// harbours, the ships, the street; no path); <c>HarborList::StoreUntagged</c> S 005b6540 (no <c>bLoaded</c> byte): the count,
    /// per harbour its type id and <c>Harbor::StoreUntagged</c> S 005b52b0: the global next-id counter in place of its own id
    /// (<c>LogicId_StoreGlobal</c> S 00538760), the owner, the cell, the exits (<c>HarborExit::SerializeNoTag</c> S 005bc3b0: the
    /// docks, each its ship and cell; the route; the exit cell), the flag.
    /// [decision: closed — format]
    /// </summary>
    void WriteChecksumRecord(SaveWriter w, ulong next)
    {
        w.Count(ships.Count);
        foreach (var s in ships)
        {
            w.Int32(s.Owner);
            s.WriteChecksumRecord(w, Transport);
        }
        w.Count(routes.Count);
        foreach (var r in routes)
        {
            w.Unique(r.Id);
            w.Unique(r.HarbourA);
            w.Unique(r.HarbourB);
            Ids(w, r.Ships);
            w.Unique(r.Street);
        }
        w.Count(harbours.Count);
        foreach (var h in harbours)
        {
            w.Int32(h.TypeId);
            w.Int64(unchecked((long)next));
            w.Int32(h.Owner);
            w.Cell(h.Cell);
            var exits = h.Exits;                                // by index: an interface's enumerator is an allocation
            w.Count(exits.Count);
            for (int i = 0; i < exits.Count; i++)
            {
                var e = exits[i];
                var docks = e.Docks;
                w.Count(docks.Count);
                for (int j = 0; j < docks.Count; j++)
                {
                    w.Unique(docks[j].Ship);
                    w.Cell(docks[j].Cell);
                }
                w.Unique(e.Route);
                w.Cell(e.Cell);
            }
            w.Unique(h.Flag);
        }
    }

    /// <summary>
    /// The whole state: the <c>initialized</c> byte, the checksum, the ships' records (<see cref="Ship.Save"/>: with the
    /// construction, the path and the remake's own fields), the routes' paths, the harbours' own ids, then per ship what the
    /// original does not save (<see cref="Ship.WriteState"/>).
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        w.Bool(Initialized);
        WriteChecksum(w);
        foreach (var s in ships) w.Record((Ship: s, Transport), static (sw, x) => x.Ship.Save(sw, x.Transport));
        foreach (var r in routes)
        {
            w.Int32(r.Path.Count);
            foreach (var c in r.Path) { w.Int32(c.X); w.Int32(c.Y); }
        }
        foreach (var h in harbours) w.Int64(h.Id.Value);
        foreach (var s in ships) s.WriteState(w);
    }
}

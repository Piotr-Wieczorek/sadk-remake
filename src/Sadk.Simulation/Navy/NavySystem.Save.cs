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
            SaveShip(s, w);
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

    static void Ids(SaveWriter w, List<EntityId> ids)
    {
        w.Count(ids.Count);
        foreach (var id in ids) w.Unique(id);
    }

    static void Ids(SaveReader r, List<EntityId> into)
    {
        into.Clear();
        for (int n = r.Count(20); n > 0; n--) into.Add(r.Unique());
    }

    void SaveShip(Ship s, SaveWriter w)
    {
        w.Section("Navy Ship", 2);
        w.Unique(s.Id);
        w.Section("NavyConstruction", 2);
        w.Single(s.RemainingMain);
        w.Single(s.RemainingFrame);
        w.Unique(s.Constructor);
        w.Cell(s.BuildCell);
        w.Unique(s.Shipyard);
        var m = s.Movement;
        w.Section("Navy Movement", 1);
        w.Section("Navy Path", 0);
        w.Section("Movement Path Base", 1);
        w.Bool(m.PathActive);
        w.Cells(m.Path);
        w.Bool(m.PathValid);
        w.UInt32(m.PathIndex);
        w.Bool(m.PathNew);
        w.Bool(m.Interrupted);
        w.Cell(m.MarkedTile);
        w.Unique(m.TargetHarbour);
        w.Unique(m.Route);
        w.Int32(m.AnchorSearchCooldown);
        w.Int32(m.State);
        w.Section("Movement Base", 0);
        w.Cell(m.Cell);
        w.Cell(m.Target);
        w.Cell(m.Next);
        w.Section("Movement Interpolator", 0);
        w.Single(m.Interpolator.Progress);
        w.Single(m.Interpolator.CarryOver);
        w.Single(m.Interpolator.StepRate);
        w.Int32(s.State);
        w.Int32(s.StateCountdown);
        // Expedition::Store S 005b7d30: bActive, the orders (an order container), the goods requests (good, package), the units,
        // the state; the requests are the transport's needs filed under the ship, which the transport section restores
        w.Section("Navy Expedition", 0);
        w.Bool(s.ExpeditionActive);
        w.Section("Order Container", 0);
        w.Count(s.ExpeditionOrders.Count);
        foreach (var o in s.ExpeditionOrders) w.Unique(o.Id);
        var requests = Transport?.NeedsOf(s.Id) ?? Array.Empty<NeedGood>();
        w.Section("Transport Need Goods", 0);
        w.Count(requests.Count);
        foreach (var n in requests)
        {
            w.Entry(n.Good);
            w.Unique(n.Serving?.Id ?? EntityId.None);
        }
        Ids(w, s.ExpeditionUnits);
        w.Int32(s.ExpeditionState);
        w.UInt32(s.ShipNumber);
        w.Section("Navy Cargo", 1);
        Ids(w, s.Packages);
        Ids(w, s.Settlers);
        w.Section("Navy Condition", 0);
        w.Int32(s.Condition);
        w.Section("Navy Military", 0);
        w.Bool(s.MilitaryActive);
        Ids(w, s.MilitarySoldiers);
        w.Unique(s.MilitaryFight);
        w.Int32(s.MilitaryState);
        // the remake's own: the sinking timer, the heading, the cached "cargo empty"
        w.Int32(s.SinkTimerId);
        w.Int32(s.SinkTimerLeft);
        w.Int32(s.SinkTimerInitial);
        w.Int32(m.Heading);
        w.Bool(s.CargoEmptyCache);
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
            var s = LoadShip(r, owner);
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

    Ship LoadShip(SaveReader r, int owner)
    {
        r.Section("Navy Ship", 2);
        var s = new Ship { Id = r.Unique(), Owner = owner };
        r.Section("NavyConstruction", 2);
        s.RemainingMain = r.Single();
        s.RemainingFrame = r.Single();
        s.Constructor = r.Unique();
        s.BuildCell = r.Cell();
        s.Shipyard = r.Unique();
        var m = s.Movement;
        r.Section("Navy Movement", 1);
        r.Section("Navy Path", 0);
        r.Section("Movement Path Base", 1);
        m.PathActive = r.Bool();
        m.Path.Clear();
        m.Path.AddRange(r.Cells());
        m.PathValid = r.Bool();
        m.PathIndex = r.UInt32();
        m.PathNew = r.Bool();
        m.Interrupted = r.Bool();
        m.MarkedTile = r.Cell();
        m.TargetHarbour = r.Unique();
        m.Route = r.Unique();
        m.AnchorSearchCooldown = r.Int32();
        m.State = r.Int32();
        r.Section("Movement Base", 0);
        m.Cell = r.Cell();
        m.Target = r.Cell();
        m.Next = r.Cell();
        r.Section("Movement Interpolator", 0);
        float progress = r.Single(), carry = r.Single(), rate = r.Single();
        m.Interpolator.Restore(progress, carry, rate);
        s.State = r.Int32();
        s.StateCountdown = r.Int32();
        r.Section("Navy Expedition", 0);
        s.ExpeditionActive = r.Bool();
        r.Section("Order Container", 0);
        var orders = new List<EntityId>();
        Ids(r, orders);
        if (orders.Count > 0) pendingOrders[s] = orders;
        r.Section("Transport Need Goods", 0);
        for (int n = r.Count(24); n > 0; n--)
        {
            r.EntryId(out _);
            r.Unique();
        }
        Ids(r, s.ExpeditionUnits);
        s.ExpeditionState = r.Int32();
        s.ShipNumber = r.UInt32();
        r.Section("Navy Cargo", 1);
        Ids(r, s.Packages);
        Ids(r, s.Settlers);
        r.Section("Navy Condition", 0);
        s.Condition = r.Int32();
        r.Section("Navy Military", 0);
        s.MilitaryActive = r.Bool();
        Ids(r, s.MilitarySoldiers);
        s.MilitaryFight = r.Unique();
        s.MilitaryState = r.Int32();
        s.SinkTimerId = r.Int32();
        s.SinkTimerLeft = r.Int32();
        s.SinkTimerInitial = r.Int32();
        m.Heading = r.Int32();
        s.CargoEmptyCache = r.Bool();
        s.SyncCell();
        return s;
    }
}

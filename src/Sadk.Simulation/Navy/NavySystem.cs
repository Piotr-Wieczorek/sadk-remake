using Core.Game.AI;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Transport;
using Core.Game.Village;
using Core.Game.Village.Orders;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// Step 14 of the tick: the navy (<c>NNavy::System</c>, 0x68 bytes, vftable S 007eb3d0, navy.md): the ships in creation order, the
/// map's sea routes and harbours. One file per concern: harbours and their flags (NavySystem.Harbours.cs), routes and sea streets
/// (NavySystem.Routes.cs), movement (NavySystem.Movement.cs), the ship state machine (NavySystem.Ships.cs), cargo
/// (NavySystem.Cargo.cs), ship building (NavySystem.Construction.cs), the seams of the other systems (NavySeams.cs).
/// <para>
/// The world build loads the routes and harbours of the map (a map holds no ships) and announces them third in the post-load,
/// after the village and the street net (<c>NNavy::System::PostLoad</c> S 005b3a90: routes, then harbours). Each tick
/// (<c>NNavy::System::Update</c> S 005b39d0) every ship is updated in vector order and a ship that reached state 7 is destroyed
/// at once, its successor moving into its slot and running in the same pass; then every harbour places its flag
/// (<see cref="PlaceFlagAndRevealExitsForCellOwner"/>). The net tick checksum is <c>StoreUntagged</c> S 005b36a0.
/// </para>
/// </summary>
[SimSystem("core.game.navy", After = "core.game.military")]
[BuildOrder(WorldBuildPhase.PostLoad, Before = "core.game.settlers")]
public sealed partial class NavySystem : SimSystem, IEntityProvider, IMotionSource
{
    readonly List<ShipRoute> routes = new();
    readonly List<Harbour> harbours = new();
    readonly List<Ship> ships = new();
    readonly SortedDictionary<EntityId, ShipRoute> routeById = new();
    readonly SortedDictionary<EntityId, Harbour> harbourById = new();
    readonly SortedDictionary<EntityId, Ship> shipById = new();
    ShipConfigDef? config;
    MapSystem? map;
    AStar? search;
    ShipStepCost? stepCost;
    FloodFill? flood;

    /// <summary>
    /// +0x0c: set when the map's navy section was read; saved, not hashed.
    /// </summary>
    public bool Initialized { get; private set; }

    /// <summary>
    /// +0x28: the routes in map order.
    /// </summary>
    public IReadOnlyList<ShipRoute> Routes => routes;

    /// <summary>
    /// +0x44: the harbours in map order.
    /// </summary>
    public IReadOnlyList<Harbour> Harbours => harbours;

    /// <summary>
    /// +0x1c: the ships in creation order; every per-tick loop walks it front to back.
    /// </summary>
    public IReadOnlyList<Ship> Ships => ships;

    /// <summary>
    /// The registry's ship configuration (<c>ShipConfig</c>, <c>sh_*</c>); its constructor defaults (S 005556c0) without one.
    /// </summary>
    public ShipConfigDef Config => config ??= World.Registry is { } r && r.TryGet(BaseKinds.Config, BaseKinds.ShipConfigKey, out var e)
        && e.Definition is ShipConfigDef c ? c : new ShipConfigDef();

    internal MapSystem Map => map ??= World.System<MapSystem>();

    internal StreetNetSystem? Net => World.TryGetSystem<StreetNetSystem>(out var n) ? n : null;

    internal VillageSystem? Village => World.TryGetSystem<VillageSystem>(out var v) ? v : null;

    internal TransportSystem? Transport => World.TryGetSystem<TransportSystem>(out var t) ? t : null;

    internal SettlerSystem? Settlers => World.TryGetSystem<SettlerSystem>(out var s) ? s : null;

    internal PlayerTable Players => World.System<PlayerTable>();

    INavyAi? ai;
    bool aiResolved;

    /// <summary>
    /// The computer players' side (<see cref="INavyAi"/>); null = no computer players.
    /// </summary>
    INavyAi? Ai
    {
        get
        {
            if (!aiResolved)
            {
                aiResolved = true;
                ai = World.Systems.OfType<INavyAi>().FirstOrDefault();
            }
            return ai;
        }
    }

    // pPathfinderA (+0x10), the free ship movement's A*; made for the map on first use as NNavy::System::Init S 005b3360 does
    AStar Search => search ??= new AStar(Map.Grid);

    ShipStepCost StepCost => stepCost ??= new ShipStepCost(Map);

    FloodFill Flood => flood ??= new FloodFill(Map.Grid);

    public ShipRoute? RouteById(EntityId id) => id.IsValid ? routeById.GetValueOrDefault(id) : null;

    public Harbour? HarbourById(EntityId id) => id.IsValid ? harbourById.GetValueOrDefault(id) : null;

    /// <summary>
    /// <c>NNavy::System::FindShipByUnique</c> S 005b3810.
    /// </summary>
    public Ship? ShipById(EntityId id) => id.IsValid ? shipById.GetValueOrDefault(id) : null;

    /// <summary>
    /// <c>NNavy::System::FindShipAtPosition</c> S 005b3960: the first ship in vector order whose cell is <paramref name="cell"/>.
    /// </summary>
    public Ship? FindShipAtPosition(MapPos cell)
    {
        foreach (var s in ships)
            if (s.Movement.Cell == cell) return s;
        return null;
    }

    // the 64-bit phase test of the ship functions: (tick + unique id) % n, signed (__allrem)
    bool Phase(Ship s, int n) => unchecked((long)(uint)World.Tick + s.Id.Value) % n == 0;

    // ── World build ────────────────────────────────────────────────────────────────────────────────────────────────

    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        if (phase == WorldBuildPhase.LoadMap) Load(build);
        else if (phase == WorldBuildPhase.PostLoad)
        {
            foreach (var s in ships) World.Emit(s.Added(AddReason.Loaded));
            foreach (var r in routes) World.Emit(r.Added(AddReason.Loaded));
            foreach (var h in harbours) World.Emit(h.Added(AddReason.Loaded));
        }
    }

    void Load(WorldBuild build)
    {
        Initialized = true;
        foreach (var s in build.Map.Routes)
        {
            var r = new ShipRoute
            {
                Id = StoredIds.Of(s.Id), HarbourA = StoredIds.Of(s.HarborA), HarbourB = StoredIds.Of(s.HarborB), Street = StoredIds.Of(s.Street),
            };
            r.Path.AddRange(s.Path.Select(StoredIds.Of));
            r.Cell = r.Path.Count > 0 ? r.Path[0] : MapPos.None;
            r.FinePos = r.Path.Count > 0 ? r.Cell.SampleVertex : new FinePos(-1, -1);
            if (StoredIds.Put(build, routeById, r, "a sea route") is { } earlier) routes[routes.IndexOf(earlier)] = r;
            else routes.Add(r);
        }
        foreach (var s in build.Map.Harbors)
        {
            int typeId = unchecked((int)s.PropertyId);
            build.Registry.TryGetById(BaseKinds.Harbour, typeId, out var type);
            var h = new Harbour
            {
                Id = StoredIds.Of(s.Id), Type = type, TypeId = typeId, Owner = s.Player, Cell = StoredIds.Of(s.Cell), Flag = StoredIds.Of(s.Flag),
            };
            h.FinePos = h.Cell.SampleVertex;
            foreach (var e in s.Exits)
            {
                var exit = new HarbourExit(h, StoredIds.Of(e.Cell), StoredIds.Of(e.Route));
                foreach (var d in e.Docks) exit.AddDock(StoredIds.Of(d.Cell), StoredIds.Of(d.Ship));
                h.AddExit(exit);
            }
            if (StoredIds.Put(build, harbourById, h, "a harbour") is { } earlier) harbours[harbours.IndexOf(earlier)] = h;
            else harbours.Add(h);
        }
        StoredIds.CheckCounter(build, routeById.Keys.Concat(harbourById.Keys), "navy");
    }

    // ── The tick ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NNavy::System::Update</c> S 005b39d0 (navy.md §4): every ship in vector order (<see cref="UpdateShip"/>); a ship in state
    /// 7 afterwards is destroyed and erased, the next ship moving into its slot and updated in the same pass. Then
    /// <c>HarborList::PlaceFlagsAndRevealExitsForCellOwners</c> S 005b61e0 for every harbour in list order.
    /// </summary>
    public override void Update()
    {
        for (int i = 0; i < ships.Count;)
        {
            var s = ships[i];
            UpdateShip(s);
            s.CargoEmptyCache = IsCargoEmpty(s);
            if (s.State == ShipStates.Sunk && i < ships.Count && ReferenceEquals(ships[i], s))
            {
                ships.RemoveAt(i);
                shipById.Remove(s.Id);
                DestroyShip(s, RemoveReason.Destroyed);
                continue;
            }
            if (i < ships.Count && ReferenceEquals(ships[i], s)) i++;
        }
        foreach (var h in harbours) PlaceFlagAndRevealExitsForCellOwner(h);
    }

    // ── Entities, motion ───────────────────────────────────────────────────────────────────────────────────────────

    public bool TryGetEntity(EntityId id, out object entity)
    {
        if (shipById.TryGetValue(id, out var s)) { entity = s; return true; }
        if (routeById.TryGetValue(id, out var r)) { entity = r; return true; }
        if (harbourById.TryGetValue(id, out var h)) { entity = h; return true; }
        entity = null!;
        return false;
    }

    public void Query(EntityKind kind, GridRect cells, ICollection<EntityId> into)
    {
        if (kind == EntityKind.Ship)
            foreach (var s in shipById.Values)
                if (cells.Contains(s.Cell)) into.Add(s.Id);
        if (kind == EntityKind.ShipRoute)
            foreach (var r in routeById.Values)
                if (cells.Contains(r.Cell)) into.Add(r.Id);
        if (kind == EntityKind.Harbour)
            foreach (var h in harbourById.Values)
                if (cells.Contains(h.Cell)) into.Add(h.Id);
    }

    /// <summary>
    /// The ships' motion samples (sim-boundary.md §6.2): from the current cell to the next one while under way, with the
    /// interpolator's progress and the heading of the step; a ship that does not move gives a sample only when it changed.
    /// </summary>
    public void CollectMotion(List<MotionSample> into)
    {
        foreach (var s in ships)
        {
            var m = s.Movement;
            bool moving = m.UnderWay && !m.Next.IsNone;
            var sample = new MotionSample(s.Id, m.Cell.SampleVertex, moving ? m.Next.SampleVertex : m.Cell.SampleVertex,
                moving ? m.Interpolator.Progress : -1f, EntityId.None, (byte)m.Heading, MotionFlags.None);
            if (moving || s.LastSample != sample) into.Add(sample);
            s.LastSample = sample;
        }
    }

    // ── Checksum ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NNavy::System::StoreUntagged</c> S 005b36a0 (navy.md §7), without the <c>initialized</c> byte: the ship count, per ship the
    /// owner's index and <c>Ship::StoreUntagged</c> S 005bb1a0 (unique, movement, state, counter, expedition, name number, cargo,
    /// condition, military; no construction record), then the routes and the harbours (the remake's form of
    /// <c>ShipRouteList::StoreUntagged</c> and <c>HarborList::StoreUntagged</c>: ids, ends, ships, street, path; type, owner, cell,
    /// exits with their docking positions, flag).
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w) => Write(w, false);

    // the ships, routes and harbours; full = the Store form (each ship's construction record after its unique id)
    void Write(ChecksumWriter w, bool full)
    {
        w.UInt32((uint)ships.Count);
        foreach (var s in ships)
        {
            w.Int32(s.Owner);
            WriteShip(s, w, full, Transport);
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

    // Ship::StoreUntagged S 005bb1a0 with Movement::StoreUntagged (the Navy Movement record of §7: path, interrupted, anchorage,
    // harbour, route, cooldown, state, then NMovement::Base: cells and interpolator)
    static void WriteShip(Ship s, ChecksumWriter w, bool full, TransportSystem? transport)
    {
        w.Int64(s.Id.Value);
        if (full)
        {
            // Construction::Store (tag "NavyConstruction" version 2): remainingWork1, remainingWork2, constructor, buildCell, site
            w.Single(s.RemainingMain);
            w.Single(s.RemainingFrame);
            w.Int64(s.Constructor.Value);
            w.Int32(s.BuildCell.X); w.Int32(s.BuildCell.Y);
            w.Int64(s.Shipyard.Value);
        }
        var m = s.Movement;
        w.Int32(m.Path.Count);
        foreach (var c in m.Path) { w.Int32(c.X); w.Int32(c.Y); }
        w.UInt32(m.PathIndex);
        w.Bool(m.PathValid);
        w.Bool(m.PathNew);
        w.Bool(m.Interrupted);
        w.Int32(m.MarkedTile.X); w.Int32(m.MarkedTile.Y);
        w.Int64(m.TargetHarbour.Value);
        w.Int64(m.Route.Value);
        w.Int32(m.AnchorSearchCooldown);
        w.Int32(m.State);
        w.Int32(m.Cell.X); w.Int32(m.Cell.Y);
        w.Int32(m.Target.X); w.Int32(m.Target.Y);
        w.Int32(m.Next.X); w.Int32(m.Next.Y);
        w.Single(m.Interpolator.Progress);
        w.Single(m.Interpolator.CarryOver);
        w.Single(m.Interpolator.StepRate);
        w.Int32(s.State);
        w.Int32(s.StateCountdown);
        // Expedition::Store S 005b7d30: bActive, the orders, the goods requests (good and package), the units, the state
        w.Bool(s.ExpeditionActive);
        w.Int32(s.ExpeditionOrders.Count);
        foreach (var o in s.ExpeditionOrders) w.Int64(o.Id.Value);
        var requests = transport?.NeedsOf(s.Id) ?? Array.Empty<NeedGood>();
        w.Int32(requests.Count);
        foreach (var n in requests)
        {
            Logic.GoodOrder.WriteId(w, n.Good);
            w.Int64(n.Serving?.Id.Value ?? -1);
        }
        w.Int32(s.ExpeditionUnits.Count);
        foreach (var u in s.ExpeditionUnits) w.Int64(u.Value);
        w.Int32(s.ExpeditionState);
        w.UInt32(s.ShipNumber);
        w.Int32(s.Packages.Count);
        foreach (var p in s.Packages) w.Int64(p.Value);
        w.Int32(s.Settlers.Count);
        foreach (var p in s.Settlers) w.Int64(p.Value);
        w.Int32(s.Condition);
        w.Bool(s.MilitaryActive);
        w.Int32(s.MilitarySoldiers.Count);
        foreach (var u in s.MilitarySoldiers) w.Int64(u.Value);
        w.Int64(s.MilitaryFight.Value);
        w.Int32(s.MilitaryState);
    }

    /// <summary>
    /// The whole state in the order of <c>NNavy::System::Store</c> S 005b35d0 (navy.md §7): the <c>initialized</c> byte, then per ship
    /// the owner's index and <c>Ship::Store</c> S 005bb060 (the checksum's record with the construction record after the unique id),
    /// the routes, the harbours; then what the original does not save: the ships' sinking timers (navy.md §7, "Not saved").
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        w.Bool(Initialized);
        Write(w, true);
        foreach (var s in ships)
        {
            w.Int32(s.SinkTimerId);
            w.Int32(s.SinkTimerLeft);
            w.Int32(s.SinkTimerInitial);
        }
    }
}

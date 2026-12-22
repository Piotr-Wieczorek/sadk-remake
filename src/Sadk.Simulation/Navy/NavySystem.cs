using Sadk.Engine;
using Core.Game.AI;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Transport;
using Core.Game.Village;
using Core.Game.Village.Kernels;
using Core.Game.Village.Orders;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// Step 14 of the tick: the navy (<c>NNavy::System</c>, 0x68 bytes, vftable S 007eb3d0, navy.md): the ships in creation order, the
/// map's sea routes and harbours. The system keeps the three lists, the tick order, the ships' life and state machine
/// (NavySystem.Ships.cs), the save sections and the checksum (NavySystem.Store.cs, Ship.Store.cs) and the seams (NavySeams.cs,
/// NavySystem.Queries.cs); the rules are
/// its parts (<see cref="NavyPart"/>): the harbours' flags and docking positions (<see cref="HarbourLinks"/>), the water and coast
/// queries (<see cref="CoastQueries"/>), the sea-route network (<see cref="SeaRoutes"/>), the ships' movement
/// (<see cref="ShipNavigation"/>), their cargo (<see cref="ShipCargo"/>), the expeditions (<see cref="Expeditions"/>) and the
/// ship-building sites (<see cref="Shipyards"/>); the sea attacks' side is NavySystem.Military.cs. The system's public members are
/// the navy's entry points for the other systems; where a rule lives in a part they hand over to it.
/// <para>
/// The world build loads the routes and harbours of the map (a map holds no ships) and announces them third in the post-load,
/// after the village and the street net (<c>NNavy::System::PostLoad</c> S 005b3a90: routes, then harbours). Each tick
/// (<c>NNavy::System::Update</c> S 005b39d0) every ship is updated in vector order and a ship that reached state 7 is destroyed
/// at once, its successor moving into its slot and running in the same pass; then every harbour places its flag
/// (<see cref="HarbourLinks.PlaceFlagAndRevealExitsForCellOwner"/>). The net tick checksum is <c>StoreUntagged</c> S 005b36a0.
/// </para>
/// </summary>
[ModApi]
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

    public NavySystem()
    {
        HarbourLinks = new HarbourLinks(this);
        Coast = new CoastQueries(this);
        SeaRoutes = new SeaRoutes(this);
        Navigation = new ShipNavigation(this);
        Cargo = new ShipCargo(this);
        Expeditions = new Expeditions(this);
        Shipyards = new Shipyards(this);
    }

    /// <summary>
    /// The harbours' flags and docking positions.
    /// </summary>
    public HarbourLinks HarbourLinks { get; }

    /// <summary>
    /// The water and coast queries and the navy's map searches.
    /// </summary>
    public CoastQueries Coast { get; }

    /// <summary>
    /// The routes' ships, the sea streets and the landmasses they connect.
    /// </summary>
    public SeaRoutes SeaRoutes { get; }

    /// <summary>
    /// The ships' movement: steps, paths, route legs, docking and anchorage.
    /// </summary>
    public ShipNavigation Navigation { get; }

    /// <summary>
    /// The ships' cargo: loading, unloading, boarding and disembarking.
    /// </summary>
    public ShipCargo Cargo { get; }

    /// <summary>
    /// The expeditions and the route commands.
    /// </summary>
    public Expeditions Expeditions { get; }

    /// <summary>
    /// The ship-building sites.
    /// </summary>
    public Shipyards Shipyards { get; }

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
    public ShipConfigDef Config => config ??= World.Config<ShipConfigDef>(BaseKinds.ShipConfigKey) ?? new ShipConfigDef();

    ShipType[]? types;
    Dictionary<int, ShipType>? typeByShipyard;

    ShipType[] TypeTable
    {
        get
        {
            if (types is null) (types, typeByShipyard) = ShipType.Resolve(Config, World.Registry);
            return types;
        }
    }

    /// <summary>
    /// The match's ship types (docs/remake/mods.md §14.6): the base type, the configuration (<see cref="Config"/>), first, then
    /// the mods' <see cref="ShipTypeDef"/> entries by key. Resolved once per world.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IReadOnlyList<ShipType> Types => TypeTable;

    /// <summary>
    /// The base game's ship type (<see cref="Config"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public ShipType BaseType => TypeTable[0];

    /// <summary>
    /// The type with the key (<see cref="ShipType.Name"/>), null for none.
    /// </summary>
    [ModApi(Since = "0.4")]
    public ShipType? TypeNamed(string name) => Array.Find(TypeTable, t => t.Name == name);

    /// <summary>
    /// The type a shipyard of the building type builds (<see cref="ShipTypeDef.Shipyards"/>), the base type for one no type
    /// names.
    /// </summary>
    [ModApi(Since = "0.4")]
    public ShipType TypeBuiltBy(Sadk.Engine.Registry.RegistryEntry shipyard)
    {
        _ = TypeTable;
        return typeByShipyard!.GetValueOrDefault(shipyard.Id) ?? BaseType;
    }

    internal MapSystem Map => map ??= World.System<MapSystem>();

    internal StreetNetSystem? Net { get; private set; }

    internal VillageSystem? Village { get; private set; }

    internal TransportSystem? Transport { get; private set; }

    internal SettlerSystem? Settlers { get; private set; }

    internal PlayerTable Players => World.System<PlayerTable>();

    /// <summary>
    /// The computer players' side (<see cref="INavyAi"/>); null = no computer players.
    /// </summary>
    internal INavyAi? Ai { get; private set; }

    /// <summary>
    /// The game rule <c>navy.routeCapacity</c> (<see cref="IRouteCapacityRule"/>).
    /// </summary>
    public IRouteCapacityRule RouteCapacity => routeCapacity ??= World.Rules.Get<IRouteCapacityRule>();
    IRouteCapacityRule? routeCapacity;

    /// <summary>
    /// The game rule <c>navy.shipCapacity</c> (<see cref="IShipCapacityRule"/>; the original's without a rule set that holds it).
    /// </summary>
    [ModApi(Since = "0.4")]
    public IShipCapacityRule ShipCapacity => shipCapacity ??= World.Rules.TryGet<IShipCapacityRule>(out var r) ? r : CoreGameShipCapacity.Instance;
    IShipCapacityRule? shipCapacity;

    /// <summary>
    /// The packages (or, with <paramref name="soldiers"/>, the mission's soldiers) the ship takes: <c>navy.shipCapacity</c>'s
    /// answer, the original's (the type's stock limit; no limit for soldiers) without a mod's layer.
    /// </summary>
    [ModApi(Since = "0.4")]
    public int CapacityOf(Ship s, bool soldiers)
    {
        var rule = ShipCapacity;
        if (rule is CoreGameShipCapacity) return soldiers ? int.MaxValue : s.Type.Values.StockLimit;
        var tribe = PlayerTable.IsSlot(s.Owner) ? Players[s.Owner].TribeDef : null;
        return rule.Capacity(new ShipCapacityQuery(s, s.Owner, tribe, s.Type, s.Type.Values.StockLimit, soldiers));
    }

    /// <summary>
    /// The match's sea street, <see cref="NavyNames.SeaStreet"/> (the original's, <see cref="Navy.SeaStreet"/>, when no mod of the
    /// set registers one): who a sea route serves. Resolved once per world.
    /// </summary>
    [ModApi(Since = "0.4")]
    public ISeaStreet SeaStreet => seaStreet ??= World.Named.TryGet<ISeaStreet>(NavyNames.SeaStreetRegistry, NavyNames.SeaStreet, out var s)
        ? s : Navy.SeaStreet.Base;
    ISeaStreet? seaStreet;

    /// <summary>
    /// The ships' state machine, the named piece <c>navy.ferry</c> (<see cref="ShipFerry"/>, a mod's class under the name).
    /// </summary>
    public IShipFerry Ferry => ferry ??= World.Named.TryGet<IShipFerry>(NavyNames.FerryRegistry, NavyNames.Ferry, out var f)
        ? f : throw new InvalidOperationException($"no mod of the set registers the {NavyNames.Ferry}");
    IShipFerry? ferry;

    /// <summary>
    /// The ships' expeditions, the named piece <c>navy.expedition</c> (<see cref="ShipExpedition"/>, a mod's class under the
    /// name); their operations are <see cref="Expeditions"/>'s.
    /// </summary>
    public IShipExpedition Expedition => expedition ??= World.Named.TryGet<IShipExpedition>(NavyNames.ExpeditionRegistry, NavyNames.Expedition, out var e)
        ? e : throw new InvalidOperationException($"no mod of the set registers the {NavyNames.Expedition}");
    IShipExpedition? expedition;

    /// <summary>
    /// The systems beside the navy it asks, taken once at the set-up, when every system of the world exists: core.game's own
    /// systems (null: none) and the computer players' service <c>navy.ai</c> (<see cref="World.Service{T}"/>).
    /// </summary>
    public override void Start(MatchSetup setup)
    {
        var systems = World.Systems;
        Net = systems.OfType<StreetNetSystem>().FirstOrDefault();
        Village = systems.OfType<VillageSystem>().FirstOrDefault();
        Transport = systems.OfType<TransportSystem>().FirstOrDefault();
        Settlers = systems.OfType<SettlerSystem>().FirstOrDefault();
        Military = systems.OfType<MilitarySystem>().FirstOrDefault();
        Ai = World.Service<INavyAi>();
    }

    public ShipRoute? RouteById(EntityId id) => id.IsValid ? routeById.GetValueOrDefault(id) : null;

    public Harbour? HarbourById(EntityId id) => id.IsValid ? harbourById.GetValueOrDefault(id) : null;

    /// <summary>
    /// <c>HarborList::FindAtPos(pos)</c> S 005b5d20: the first harbour in list order whose cell is the position; null for none.
    /// </summary>
    public Harbour? HarbourAt(MapPos cell)
    {
        foreach (var h in harbours)
            if (h.Cell == cell) return h;
        return null;
    }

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

    /// <summary>
    /// <c>ShipRouteList::FindByPathCell</c>: the first route in list order whose path holds the cell, or null.
    /// </summary>
    public ShipRoute? FindRouteByPathCell(MapPos cell)
    {
        foreach (var r in routes)
            if (r.Path.Contains(cell)) return r;
        return null;
    }

    /// <summary>
    /// The flag of the ship's harbour (ship +0x24 → +0x60 → harbour +0x38): the target flag of the ship's orders and requests.
    /// </summary>
    public Flag? HarbourFlagOf(EntityId ship) =>
        ShipById(ship) is { } s && HarbourById(s.Movement.TargetHarbour) is { } h ? Net?.FlagById(h.Flag) : null;

    /// <summary>
    /// The message type of the navy's player messages: the expedition's (<c>Expedition::Update</c> S 005b8ac0,
    /// <c>Expedition::GatherCargo</c> S 005b8470), <c>!Ship constructed</c> (<c>ConstructShip::Update</c> S 0077d6c0) and
    /// <c>!No Place for Ship found!</c> (<c>Constructor::UpdateShipConstruction</c> S 0065e770).
    /// </summary>
    public static int ShipMessageType => 6;

    /// <summary>
    /// <c>Ship::GetNameKey</c> S 005bb8b0: <c>"!" + tribe name + "ShipName" + number</c>.
    /// </summary>
    public string ShipNameKey(Ship s) =>
        $"!{(PlayerTable.IsSlot(s.Owner) ? Players[s.Owner].TribeDef?.Name : null) ?? ""}ShipName{s.ShipNumber}";

    /// <summary>
    /// The 64-bit phase test of the ship functions: <c>(tick + unique id) % n == 0</c>, signed (<c>__allrem</c>).
    /// </summary>
    internal bool Phase(Ship s, int n) => unchecked((long)(uint)World.Tick + s.Id.Value) % n == 0;

    // ── Entry points of the other systems into the parts ───────────────────────────────────────────────────────────

    /// <inheritdoc cref="HarbourLinks.AttachFlag"/>
    public void AttachFlag(Harbour h, Flag flag) => HarbourLinks.AttachFlag(h, flag);

    /// <inheritdoc cref="CoastQueries.IsFreeWaterCell"/>
    internal bool IsFreeWaterCell(MapPos c) => Coast.IsFreeWaterCell(c);

    /// <inheritdoc cref="CoastQueries.FindShipPlacement"/>
    public (MapPos Water, MapPos Shore) FindShipPlacement(MapPos origin, int radius, int player) => Coast.FindShipPlacement(origin, radius, player);

    /// <inheritdoc cref="SeaRoutes.HasPlayerShip"/>
    public bool HasPlayerShip(ShipRoute r, int player) => SeaRoutes.HasPlayerShip(r, player);

    /// <inheritdoc cref="SeaRoutes.PlayerShipOn"/>
    public Ship? PlayerShipOn(ShipRoute r, int player) => SeaRoutes.PlayerShipOn(r, player);

    /// <inheritdoc cref="SeaRoutes.AreContinentsConnectedForPlayer"/>
    public bool AreContinentsConnectedForPlayer(int player, int a, int b) => SeaRoutes.AreContinentsConnectedForPlayer(player, a, b);

    /// <inheritdoc cref="ShipNavigation.MoveToTile"/>
    public void MoveToTile(Ship s, MapPos target) => Navigation.MoveToTile(s, target);

    /// <inheritdoc cref="Expeditions.LinkShipUnit"/>
    public void LinkShipUnit(Settler settler, EntityId ship) => Expeditions.LinkShipUnit(settler, ship);

    /// <inheritdoc cref="Expeditions.GetAssignShipBlockReason"/>
    public int GetAssignShipBlockReason(ShipRoute r, int player) => Expeditions.GetAssignShipBlockReason(r, player);

    /// <inheritdoc cref="Expeditions.AssignNearestIdleShip"/>
    public bool AssignNearestIdleShip(ShipRoute r, int player) => Expeditions.AssignNearestIdleShip(r, player);

    /// <inheritdoc cref="Expeditions.HasActivePlayerExpedition"/>
    public bool HasActivePlayerExpedition(ShipRoute r, int player) => Expeditions.HasActivePlayerExpedition(r, player);

    /// <inheritdoc cref="Expeditions.IsPlayerExpeditionWaitingForOrders"/>
    public bool IsPlayerExpeditionWaitingForOrders(ShipRoute r, int player) => Expeditions.IsPlayerExpeditionWaitingForOrders(r, player);

    /// <inheritdoc cref="Expeditions.OrderPlayerExpeditionFoundColony"/>
    public void OrderPlayerExpeditionFoundColony(ShipRoute r, int player) => Expeditions.OrderPlayerExpeditionFoundColony(r, player);

    /// <inheritdoc cref="Expeditions.GetFoundColonyBlockReason"/>
    public int GetFoundColonyBlockReason(ShipRoute r, int player) => Expeditions.GetFoundColonyBlockReason(r, player);

    /// <inheritdoc cref="Shipyards.UpdateShipConstruction"/>
    public void UpdateShipConstruction(Constructor builder, Building site, GoToConstructionPlace walk) =>
        Shipyards.UpdateShipConstruction(builder, site, walk);

    /// <inheritdoc cref="Shipyards.ExistingShipMovieOf"/>
    internal ConstructShip? ExistingShipMovieOf(Constructor builder) => Shipyards.ExistingShipMovieOf(builder);

    /// <inheritdoc cref="Shipyards.ShipMovieForLoad"/>
    internal ConstructShip ShipMovieForLoad(Constructor builder) => Shipyards.ShipMovieForLoad(builder);

    // ── The mission's calls into the parts (NavySystem.Mission.cs: the NavyLink_*Military* functions and S 005b9f30) ─────

    // [decision: closed — the mission's door to SeaRoutes.AddRouteShip, which is open]
    void AddRouteShip(ShipRoute r, Ship s) => SeaRoutes.AddRouteShip(r, s);

    void RemoveRouteShip(ShipRoute r, Ship s) => SeaRoutes.RemoveRouteShip(r, s);

    void SetRoute(Ship s, ShipRoute r) => Navigation.SetRoute(s, r);

    void ClearRoute(Ship s) => Navigation.ClearRoute(s);

    void EnterShip(Settler settler, bool unlinkFromFlag) => Cargo.EnterShip(settler, unlinkFromFlag);

    static bool IsAboard(SettlerMovement m) => ShipCargo.IsAboard(m);

    static void LinkCargoSettler(Ship s, Settler settler) => ShipCargo.LinkCargoSettler(s, settler);

    // ── World build ────────────────────────────────────────────────────────────────────────────────────────────────

    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        if (phase == WorldBuildPhase.LoadMap)
        {
            Load(build);
            LoadMapShips(build);
        }
        else if (phase == WorldBuildPhase.NewGame) PlaceMapShips(build);
        else if (phase == WorldBuildPhase.PostLoad)
        {
            foreach (var s in ships) World.Emit(s.Added(AddReason.Loaded));
            foreach (var r in routes) World.Emit(r.Added(AddReason.Loaded));
            foreach (var h in harbours) World.Emit(h.Added(AddReason.Loaded));
            // a harbour that has its flag is announced as linked again, as the running match announced it when the flag was
            // placed: the scene draws that flag as the harbour flag (S2CG: the flag's object is made after the link)
            foreach (var h in harbours)
                if (h.Flag.IsValid) World.Emit(new HarbourLinked(h.Id, h.Flag, h.Owner));
        }
    }

    void Load(WorldBuild build)
    {
        Initialized = true;
        // an original save's ships (navy.md §7): in the map part, before the routes; a remake save keeps them in its extension
        foreach (var src in build.Map.Ships)
        {
            var s = Ship.FromMap(src, out var orders);
            if (orders.Count > 0) pendingOrders[s] = orders;
            s.Navy = this;
            ships.Add(s);
            if (!shipById.TryAdd(s.Id, s)) build.Warn($"the ship id {s.Id} is stored twice");
        }
        foreach (var s in build.Map.Routes)
        {
            var r = new ShipRoute
            {
                Id = StoredIds.Of(s.Id), HarbourA = StoredIds.Of(s.HarborA), HarbourB = StoredIds.Of(s.HarborB), Street = StoredIds.Of(s.Street),
            };
            r.Ships.AddRange(s.Ships.Select(StoredIds.Of));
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
        StoredIds.CheckCounter(build, shipById.Keys.Concat(routeById.Keys).Concat(harbourById.Keys), "navy");
    }

    // ── The tick ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NNavy::System::Update</c> S 005b39d0 (navy.md §4): every ship in vector order (<see cref="UpdateShip"/>); a ship in state
    /// 7 afterwards is destroyed and erased, the next ship moving into its slot and updated in the same pass. Then
    /// <c>HarborList::PlaceFlagsAndRevealExitsForCellOwners</c> S 005b61e0 for every harbour in list order
    /// (<see cref="HarbourLinks.PlaceFlagAndRevealExitsForCellOwner"/>).
    /// </summary>
    public override void Update()
    {
        for (int i = 0; i < ships.Count;)
        {
            var s = ships[i];
            UpdateShip(s);
            s.CargoEmptyCache = Cargo.IsEmpty(s);
            if (s.State == ShipStates.Sunk && i < ships.Count && ReferenceEquals(ships[i], s))
            {
                ships.RemoveAt(i);
                shipById.Remove(s.Id);
                DestroyShip(s, RemoveReason.Destroyed);
                continue;
            }
            if (i < ships.Count && ReferenceEquals(ships[i], s)) i++;
        }
        foreach (var h in harbours) HarbourLinks.PlaceFlagAndRevealExitsForCellOwner(h);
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

    // the ships, routes and harbours; full = the Store form (each ship's construction record after its unique id)
}

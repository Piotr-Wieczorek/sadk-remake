using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// Step 18 of the tick: spawn points (<c>LogicSpawnSystem</c>, logic-core.md §2.8, §3.5): the map's animal and resource
/// respawn points in file order. The world build loads them (grid bit 0x400 is the map's) and announces them last of the
/// post-load (<c>LogicSpawnSystem::PostLoad</c> S 0052cd70, vector order); each tick (<c>LogicSpawnSystem::Update</c>
/// S 0052ccc0) a point fires when <c>(tick + id) % (rate · spawnPointUpdateTime) == 0</c>.
/// </summary>
[SimSystem("core.game.spawns", After = "core.game.sacrifices")]
public sealed partial class SpawnPointSystem : SimSystem, IEntityProvider
{
    readonly List<SpawnPoint> spawns = new();
    readonly SortedDictionary<EntityId, SpawnPoint> byId = new();

    public bool Initialized { get; private set; }

    /// <summary>
    /// The spawn points in file order.
    /// </summary>
    public IReadOnlyList<SpawnPoint> Spawns => spawns;

    public bool TryGetEntity(EntityId id, out object entity)
    {
        bool found = byId.TryGetValue(id, out var s);
        entity = s!;
        return found;
    }

    public void Query(EntityKind kind, GridRect cells, ICollection<EntityId> into)
    {
        if (kind != EntityKind.SpawnPoint) return;
        foreach (var s in byId.Values)
            if (cells.Contains(s.Cell)) into.Add(s.Id);
    }

    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        if (phase == WorldBuildPhase.LoadMap)
        {
            Initialized = true;
            foreach (var s in build.Map.Spawns)
            {
                var type = StoredIds.Type(build, BaseKinds.SpawnPointType, s.PropertyId, "a spawn point");
                if (type is null) continue;
                if (type.Definition is SpawnPointTypeDef { Type: SpawnType.None })
                    build.Warn($"the spawn point {StoredIds.Of(s.Id)} has the type {type.Key}, which spawns nothing (the original makes no object for it)");
                var p = new SpawnPoint { Id = StoredIds.Of(s.Id), Type = type, TypeId = s.PropertyId, Cell = StoredIds.Of(s.Cell) };
                p.FinePos = p.Cell.SampleVertex;
                if (StoredIds.Put(build, byId, p, "a spawn point") is { } earlier) spawns[spawns.IndexOf(earlier)] = p;
                else spawns.Add(p);
            }
            StoredIds.CheckCounter(build, byId.Keys, "spawn point");
        }
        else if (phase == WorldBuildPhase.PostLoad)
            foreach (var s in spawns) World.Emit(s.Added(AddReason.Loaded));
    }

    /// <summary>
    /// <c>ai::logic::LogicSpawnSystem::Update(tick)</c> S 0052ccc0 (read 2026-10-16): for every point in vector order the
    /// interval is the type's <c>rate</c> times the game config's <c>spawnPointUpdateTime</c>; the point fires when the 64-bit
    /// sum of the tick (unsigned) and the point's id leaves no remainder by the interval (signed 64-bit, <c>__allrem</c>). The
    /// original divides by a zero interval; the remake skips such a point.
    /// </summary>
    public override void Update()
    {
        if (spawns.Count == 0) return;
        int updateTime = World.Registry is { } r && r.TryGet(BaseKinds.Config, BaseKinds.GameConfigKey, out var e) && e.Definition is GameConfigDef c
            ? c.SpawnPointUpdateTime : new GameConfigDef().SpawnPointUpdateTime;
        long tick = (uint)World.Tick;
        foreach (var s in spawns.ToArray())
        {
            if (s.Definition is not { } def) continue;
            long interval = def.Rate * updateTime;
            if (interval == 0) continue;
            if (unchecked(tick + s.Id.Value) % interval != 0) continue;
            if (def.Type == SpawnType.Animal) SpawnAnimal(s, def);
            else if (def.Type == SpawnType.Resource) SpawnResource(s, def);
        }
    }

    /// <summary>
    /// <c>NLogic::SpawnAnimal::Spawn</c> S 00538f40: only when the 16 × 16 block of the point holds at most 4 animals by home
    /// (<c>AnimalAreas::IsCrowdedAt</c> S 00542440: crowded above 4; a crowded block draws nothing); <b>one draw</b> picks the type
    /// <c>rnd % count</c> of the point's list, the animal is made at the point's cell in state 6
    /// (<see cref="ResourceSystem.SpawnAnimalWalking"/>, one more draw), and the point is announced
    /// (<see cref="SpawnTriggered"/>).
    /// </summary>
    void SpawnAnimal(SpawnPoint s, SpawnPointTypeDef def)
    {
        var resources = World.System<ResourceSystem>();
        if (resources.AnimalsInBlock(s.Cell) > 4) return;
        uint rnd = World.Random.Next();
        // the original divides by the list's length with no test; the type's validation requires animals in the list
        if (def.UniqueIds.Count == 0) return;
        var pick = def.UniqueIds[(int)(rnd % (uint)def.UniqueIds.Count)];
        if (pick.Entry is not { } animal) return;
        resources.SpawnAnimalWalking(animal, s.Cell);
        World.Emit(new SpawnTriggered(s.Id));
    }

    /// <summary>
    /// <c>NLogic::SpawnResource::Spawn</c> S 005390e0: every in-map cell of the spiral of the type's <c>range</c> around the point
    /// gets one unit of the first id of the point's list (<see cref="GroundResources.AddResourceAt"/>: only where it may lie,
    /// on empty cells or cells of that type); no draw; then the point is announced. No shipped map has such a point
    /// (map-resources.md §10 #7).
    /// </summary>
    void SpawnResource(SpawnPoint s, SpawnPointTypeDef def)
    {
        if (def.UniqueIds.Count == 0) return;
        var first = def.UniqueIds[0];
        if ((first.Entry?.OriginalId ?? first.OriginalId) is not { } type) return;
        var map = World.System<MapSystem>();
        foreach (var c in HexGrid.Spiral(s.Cell, Math.Max(0, def.Range)))
            if (map.InMap(c)) map.AddResourceAt(c, type, 1);
        World.Emit(new SpawnTriggered(s.Id));
    }

    public override void WriteState(ChecksumWriter w)
    {
        w.Bool(Initialized);
        w.Int32(spawns.Count);
        foreach (var s in spawns) { w.Int64(s.Id.Value); w.Int32(s.TypeId); w.Int32(s.Cell.X); w.Int32(s.Cell.Y); }
    }
}

/// <summary>
/// Step 14 of the tick: ships (<c>NNavy::System</c>, navy.md): of the map, the sea routes and the harbours (a map holds no
/// ships). Announced third in the post-load, after the village and the street net (<c>NNavy::System::PostLoad</c>
/// S 005b3a90: the routes, then the harbours). Part of the net tick checksum (<c>NNavy::System::StoreUntagged</c>, logic-core.md
/// §3.6; the remake hashes its own form of the routes and harbours).
/// </summary>
[SimSystem("core.game.navy", After = "core.game.military")]
[BuildOrder(WorldBuildPhase.PostLoad, Before = "core.game.settlers")]
public sealed class NavySystem : SimSystem, IEntityProvider
{
    readonly List<ShipRoute> routes = new();
    readonly List<Harbour> harbours = new();
    readonly SortedDictionary<EntityId, ShipRoute> routeById = new();
    readonly SortedDictionary<EntityId, Harbour> harbourById = new();

    public bool Initialized { get; private set; }
    public IReadOnlyList<ShipRoute> Routes => routes;
    public IReadOnlyList<Harbour> Harbours => harbours;

    public bool TryGetEntity(EntityId id, out object entity)
    {
        if (routeById.TryGetValue(id, out var r)) { entity = r; return true; }
        if (harbourById.TryGetValue(id, out var h)) { entity = h; return true; }
        entity = null!;
        return false;
    }

    public void Query(EntityKind kind, GridRect cells, ICollection<EntityId> into)
    {
        if (kind == EntityKind.ShipRoute)
            foreach (var r in routeById.Values)
                if (cells.Contains(r.Cell)) into.Add(r.Id);
        if (kind == EntityKind.Harbour)
            foreach (var h in harbourById.Values)
                if (cells.Contains(h.Cell)) into.Add(h.Id);
    }

    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        if (phase == WorldBuildPhase.LoadMap) Load(build);
        else if (phase == WorldBuildPhase.PostLoad)
        {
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
            build.Registry.TryGetByOriginalId(BaseKinds.Harbour, typeId, out var type);
            var h = new Harbour
            {
                Id = StoredIds.Of(s.Id), Type = type, TypeId = typeId, Owner = s.Player, Cell = StoredIds.Of(s.Cell), Flag = StoredIds.Of(s.Flag),
            };
            h.FinePos = h.Cell.SampleVertex;
            foreach (var e in s.Exits)
                h.Exits.Add(new HarbourExit(StoredIds.Of(e.Cell), StoredIds.Of(e.Route), e.Docks.Select(d => (StoredIds.Of(d.Cell), StoredIds.Of(d.Ship))).ToArray()));
            if (StoredIds.Put(build, harbourById, h, "a harbour") is { } earlier) harbours[harbours.IndexOf(earlier)] = h;
            else harbours.Add(h);
        }
        StoredIds.CheckCounter(build, routeById.Keys.Concat(harbourById.Keys), "navy");
    }

    public override void WriteChecksum(ChecksumWriter w)
    {
        w.Bool(Initialized);
        w.Int32(routes.Count);
        foreach (var r in routes)
        {
            w.Int64(r.Id.Value);
            w.Int64(r.HarbourA.Value);
            w.Int64(r.HarbourB.Value);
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
                foreach (var (c, ship) in e.Docks) { w.Int32(c.X); w.Int32(c.Y); w.Int64(ship.Value); }
            }
            w.Int64(h.Flag.Value);
        }
    }
}

/// <summary>
/// An ambient sound emitter of the map (<c>Logic Ambients</c>, map-format.md §4.14): a sound id at a cell.
/// </summary>
public readonly record struct Ambient(int Sound, MapPos Cell);

/// <summary>
/// The map's ambients (<c>NLogic::Ambients</c>): loaded with the map and kept; no step of the tick. What the original does with
/// them after <c>Ambients::PostLoad</c> S 005366f0 is not known (map-format.md Q7), so the presentation reads them here.
/// </summary>
[SimSystem("core.game.ambients", After = "core.game.doodads", Before = "core.game.military")]
[BuildOrder(WorldBuildPhase.PostLoad, After = "core.game.map")]
public sealed partial class AmbientSystem : SimSystem
{
    readonly List<Ambient> ambients = new();

    public bool Initialized { get; private set; }
    public IReadOnlyList<Ambient> Ambients => ambients;

    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        if (phase != WorldBuildPhase.LoadMap) return;
        Initialized = true;
        foreach (var a in build.Map.Ambients) ambients.Add(new Ambient(a.Type, StoredIds.Of(a.Cell)));
    }

    public override void WriteState(ChecksumWriter w)
    {
        w.Int32(ambients.Count);
        foreach (var a in ambients) { w.Int32(a.Sound); w.Int32(a.Cell.X); w.Int32(a.Cell.Y); }
    }
}

using Core.Game.Map;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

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
    // the scratch list of Update; it grows with the spawn points
    readonly List<SpawnPoint> spawnsOfTick = new();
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

    /// <summary>
    /// The spawn points on the cells, in file order: the order of the original's vector (<c>LogicSpawnSystem +0x08</c>), the only
    /// one its code walks (<c>Update</c> S 0052ccc0, <c>PostLoad</c> S 0052cd70); the original has no area query of its own.
    /// </summary>
    public void Query(EntityKind kind, GridRect cells, ICollection<EntityId> into)
    {
        if (kind != EntityKind.SpawnPoint) return;
        foreach (var s in spawns)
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
        int updateTime = (World.Config<GameConfigDef>(BaseKinds.GameConfigKey) ?? new GameConfigDef()).SpawnPointUpdateTime;
        long tick = (uint)World.Tick;
        // the spawn points as the tick began, in a list of the system's own (a spawn may add or remove points)
        var updating = spawnsOfTick;
        updating.Clear();
        updating.AddRange(spawns);
        foreach (var s in updating)
        {
            if (s.Definition is not { } def) continue;
            long interval = def.Rate * updateTime;
            if (interval == 0) continue;
            if (unchecked(tick + s.Id.Value) % interval != 0) continue;
            if (def.Type == SpawnType.Animal) SpawnAnimal(s, def);
            else if (def.Type == SpawnType.Resource) SpawnResource(s, def);
        }
        updating.Clear();
    }

    /// <summary>
    /// <c>NLogic::SpawnAnimal::Spawn</c> S 00538f40: only when the 16 × 16 block of the point holds at most 4 animals by home
    /// (<c>AnimalAreas::IsCrowdedAt</c> S 00542440: crowded above 4, <see cref="AnimalScheduleSection.SpawnBlockLimit"/>; a
    /// crowded block draws nothing); <b>one draw</b> picks the type
    /// <c>rnd % count</c> of the point's list, the animal is made at the point's cell in state 6
    /// (<see cref="ResourceSystem.SpawnAnimalWalking"/>, one more draw), and the point is announced
    /// (<see cref="SpawnTriggered"/>).
    /// </summary>
    void SpawnAnimal(SpawnPoint s, SpawnPointTypeDef def)
    {
        var resources = World.System<ResourceSystem>();
        if (resources.AnimalsInBlock(s.Cell) > resources.Config.Animals.SpawnBlockLimit) return;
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
        if ((first.Entry?.Id ?? first.OriginalId) is not { } type) return;
        var map = World.System<MapSystem>();
        foreach (var c in HexGrid.SpiralWalk(s.Cell, Math.Max(0, def.Range)))
            if (map.InMap(c)) map.AddResourceAt(c, type, 1);
        World.Emit(new SpawnTriggered(s.Id));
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
}

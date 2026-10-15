using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// Step 11 of the tick: deposits and animals (<c>NResources::System</c>, map-resources.md §2.6, §3.9, §3.10). It holds the
/// deposits in creation order (with an id index and the active list), the animals by ascending id, the animals per cell,
/// the animal density per 16 × 16 block, the roam scheduling values and the map's tree set. Their per-tick behaviour comes
/// with the economy; the world build loads them from the map and announces them in the original's post-load order.
/// <para>
/// The net tick checksum leaves the resources out, as the original's does (logic-core.md §3.6); the state hash covers them.
/// </para>
/// </summary>
[SimSystem("core.game.resources", After = "core.game.transport")]
public sealed class ResourceSystem : SimSystem, IEntityProvider
{
    readonly List<Deposit> deposits = new();
    readonly SortedDictionary<EntityId, Deposit> depositById = new();
    readonly List<Deposit> active = new();
    readonly SortedDictionary<EntityId, Animal> animals = new();
    readonly SortedDictionary<int, List<Animal>> animalsByCell = new();
    int[] animalAreas = Array.Empty<int>();
    int areaWidth;

    /// <summary>
    /// The deposits in creation (file) order (+0x0c).
    /// </summary>
    public IReadOnlyList<Deposit> Deposits => deposits;

    /// <summary>
    /// The deposits that need a per-tick update, in insertion order (+0x28).
    /// </summary>
    public IReadOnlyList<Deposit> ActiveDeposits => active;

    /// <summary>
    /// The animals by ascending id (+0x38).
    /// </summary>
    public IReadOnlyCollection<Animal> Animals => animals.Values;

    public bool Initialized { get; private set; }

    /// <summary>
    /// +0x5c: the roam scheduling value.
    /// </summary>
    public int RoamTurn { get; set; }

    /// <summary>
    /// +0x60: roam searches run this tick.
    /// </summary>
    public int RoamSearchesThisTick { get; set; }

    /// <summary>
    /// +0x08: the map's tree set (100 Bavarian, 101 Egyptian, 102 Scottish); the constructor's 100 until a map says otherwise.
    /// </summary>
    public int MapTreeType { get; private set; } = 100;

    public Deposit? DepositById(EntityId id) => depositById.GetValueOrDefault(id);
    public Animal? AnimalById(EntityId id) => animals.GetValueOrDefault(id);

    /// <summary>
    /// The deposit in a cell's object layer 3, or null.
    /// </summary>
    public Deposit? DepositAt(MapPos cell)
    {
        var map = World.System<MapSystem>();
        return map.InMap(cell) ? DepositById(map.ObjectAt(cell, CellLayer.Deposit)) : null;
    }

    /// <summary>
    /// The animals registered on a cell, in registration order.
    /// </summary>
    public IReadOnlyList<Animal> AnimalsAt(MapPos cell)
    {
        var map = World.System<MapSystem>();
        return map.InMap(cell) && animalsByCell.TryGetValue(cell.Y * map.Width + cell.X, out var list) ? list : Array.Empty<Animal>();
    }

    /// <summary>
    /// The animals whose home lies in the 16 × 16 block of a cell (<c>AnimalAreas</c>).
    /// </summary>
    public int AnimalsInBlock(MapPos cell) => areaWidth == 0 ? 0 : animalAreas[(cell.Y / 16) * areaWidth + cell.X / 16];

    public bool TryGetEntity(EntityId id, out object entity)
    {
        if (depositById.TryGetValue(id, out var d)) { entity = d; return true; }
        if (animals.TryGetValue(id, out var a)) { entity = a; return true; }
        entity = null!;
        return false;
    }

    public void Query(EntityKind kind, GridRect cells, ICollection<EntityId> into)
    {
        if (kind == EntityKind.Deposit)
            foreach (var d in depositById.Values)
                if (cells.Contains(d.Cell)) into.Add(d.Id);
        if (kind == EntityKind.Animal)
            foreach (var a in animals.Values)
                if (cells.Contains(a.Cell)) into.Add(a.Id);
    }

    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        if (phase == WorldBuildPhase.LoadMap) Load(build);
        else if (phase == WorldBuildPhase.PostLoad) PostLoad();
    }

    /// <summary>
    /// <c>NResources::System::Load</c> S 00540fd0 (read 2026-10-16): the deposits in file order into the vector and the id
    /// index, each active iff depleting, growing or counting down; the animals into the id map; the density grid made
    /// empty; the roam values; the tree set.
    /// </summary>
    void Load(WorldBuild build)
    {
        var m = build.Map;
        Initialized = true;
        foreach (var s in m.Deposits)
        {
            var type = StoredIds.Type(build, BaseKinds.Deposit, s.PropertyId, "a deposit");
            if (type is null) continue;
            var d = new Deposit
            {
                Id = StoredIds.Of(s.Id), Type = type, TypeId = s.PropertyId, Cell = StoredIds.Of(s.Cell), FinePos = StoredIds.Fine(s.FinePos),
                Growth = s.Growth, DepletedTicks = s.DepletedTicks, TtlWithoutOwner = s.TtlWithoutOwner,
                ReservingBuilding = StoredIds.Of(s.ReservingBuilding),
            };
            if (StoredIds.Put(build, depositById, d, "a deposit") is { } earlier)
            {
                deposits[deposits.IndexOf(earlier)] = d;
                active.Remove(earlier);
            }
            else deposits.Add(d);
            if (d.NeedsUpdate) active.Add(d);
        }
        foreach (var s in m.Animals)
        {
            var type = StoredIds.Type(build, BaseKinds.Animal, s.PropertyId, "an animal");
            if (type is null) continue;
            var a = new Animal
            {
                Id = StoredIds.Of(s.Id), Type = type, TypeId = s.PropertyId, TimeStamp = s.TimeStamp, Home = StoredIds.Of(s.Home),
                Cell = StoredIds.Of(s.CurrentCell), Target = StoredIds.Of(s.TargetCell), Next = StoredIds.Of(s.NextCell),
                Registered = s.RegisteredCell is { } r ? StoredIds.Of(r) : StoredIds.Of(s.CurrentCell),
                PathActive = s.PathActive, PathValid = s.PathValid, PathIndex = s.PathIndex, PathNew = s.PathNew,
                Progress = s.InterpolatorProgress, InterpolatorA = s.InterpolatorA, InterpolatorB = s.InterpolatorB,
                State = s.State, Counter = s.Counter, Hunter = StoredIds.Of(s.Hunter), StackIndex = s.StackIndex,
            };
            a.FinePos = a.Cell.SampleVertex;
            a.Path.AddRange(s.Path.Select(StoredIds.Of));
            StoredIds.Put(build, animals, a, "an animal");
        }
        StoredIds.CheckCounter(build, depositById.Keys, "deposit");
        StoredIds.CheckCounter(build, animals.Keys, "animal");
        // AnimalAreas::Init: one counter per 16 x 16 block, (W + 15) / 16 across
        areaWidth = (m.Width + 15) / 16;
        animalAreas = new int[areaWidth * ((m.Height + 15) / 16)];
        RoamTurn = m.RoamTurn;
        RoamSearchesThisTick = m.RoamSearchesThisTick;
        MapTreeType = m.MapTreeType;
    }

    /// <summary>
    /// <c>NResources::System::PostLoad</c> S 0053ec60: every deposit in vector order (<c>Deposit::PostLoad</c> S 00542f00: its id
    /// into object layer 3 of its cell, the grid bits untouched, and the "deposit shown" event when its growth is at least 0),
    /// then every animal in ascending id order (<c>Animal::PostLoad</c> S 00541bf0: registered on its cell, its time stamp
    /// clamped to the tick counter read as unsigned over 10, so not at the map's tick −1, the "animal added" event; then
    /// counted in its home block).
    /// </summary>
    void PostLoad()
    {
        var map = World.System<MapSystem>();
        foreach (var d in deposits)
        {
            if (map.InMap(d.Cell)) map.SetObject(d.Cell, CellLayer.Deposit, d.Id);
            if (d.Shown) World.Emit(d.Added(AddReason.Loaded));
        }
        foreach (var a in animals.Values)
        {
            Register(a, a.Registered, map);
            float now = World.Tick;
            if (World.Tick < 0) now += 4.2949673e+09f;
            if (now / 10.0f < a.TimeStamp) a.TimeStamp = now / 10.0f;
            World.Emit(a.Added(AddReason.Loaded));
            if (map.InMap(a.Home)) animalAreas[(a.Home.Y / 16) * areaWidth + a.Home.X / 16]++;
        }
    }

    void Register(Animal a, MapPos cell, MapSystem map)
    {
        if (!map.InMap(cell)) return;
        int key = cell.Y * map.Width + cell.X;
        if (!animalsByCell.TryGetValue(key, out var list)) animalsByCell[key] = list = new();
        list.Add(a);
        a.Registered = cell;
    }

    public override void WriteState(ChecksumWriter w)
    {
        w.Bool(Initialized);
        w.Int32(deposits.Count);
        foreach (var d in deposits)
        {
            w.Int64(d.Id.Value);
            w.Int32(d.TypeId);
            w.Int32(d.Cell.X); w.Int32(d.Cell.Y);
            w.Int32(d.FinePos.X); w.Int32(d.FinePos.Y);
            w.Single(d.Growth);
            w.Int32(d.DepletedTicks);
            w.Int32(d.TtlWithoutOwner);
            w.Int64(d.ReservingBuilding.Value);
        }
        w.Int32(active.Count);
        foreach (var d in active) w.Int64(d.Id.Value);
        w.Int32(animals.Count);
        foreach (var a in animals.Values)
        {
            w.Int64(a.Id.Value);
            w.Int32(a.TypeId);
            w.Single(a.TimeStamp);
            foreach (var c in new[] { a.Home, a.Cell, a.Target, a.Next, a.Registered }) { w.Int32(c.X); w.Int32(c.Y); }
            w.Bool(a.PathActive);
            w.Int32(a.Path.Count);
            foreach (var c in a.Path) { w.Int32(c.X); w.Int32(c.Y); }
            w.Single(a.Progress);
            w.Int32(a.State);
            w.Int32(a.Counter);
            w.Int64(a.Hunter.Value);
            w.UInt32(a.StackIndex);
        }
        w.Int32(RoamTurn);
        w.Int32(RoamSearchesThisTick);
        w.Int32(MapTreeType);
    }
}

using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <summary>
/// A system that holds links to deposits or animals (a building's deposit or hunted animal): told when the resource side
/// breaks a link, in tick order, as the original's resource code calls the building back (<c>VillageLink_UnlinkDeposit</c> from
/// <c>Deposit::dtor</c> S 005430a0; <c>VillageLink_UnlinkHuntedAnimal</c> S 0053c580, which clears the building's animal reference
/// +0x70).
/// </summary>
public interface IResourceLinkHandler
{
    /// <summary>
    /// A deposit reserved by <c>building</c> goes away; the building forgets it.
    /// </summary>
    void DepositUnlinked(EntityId building, Deposit deposit) { }

    /// <summary>
    /// The hunt link between <c>building</c> and an animal is broken; the building forgets the animal.
    /// </summary>
    void HuntedAnimalUnlinked(EntityId building, Animal animal) { }
}

/// <summary>
/// Step 11 of the tick: deposits and animals (<c>NResources::System</c>, map-resources.md §2.6, §3.9, §3.10). It holds the
/// deposits in creation order (with an id index and the active list), the animals by ascending id, the animals per cell,
/// the animal density per 16 × 16 block, the roam scheduling values and the map's tree set. Each tick
/// (<c>NResources::System::Update</c> S 00540340) the active deposits grow, count down and disappear, then every animal runs
/// its state machine and movement. The operations the settlers' jobs call (harvest, sow, plant, search, hunt) are in
/// <c>ResourceSystem.Deposits.cs</c> and <c>ResourceSystem.Animals.cs</c>.
/// <para>
/// The net tick checksum leaves the resources out, as the original's does (logic-core.md §3.6); the state hash covers them,
/// in the order of <c>NResources::System::Store</c> S 0053e960.
/// </para>
/// </summary>
[SimSystem("core.game.resources", After = "core.game.transport")]
public sealed partial class ResourceSystem : SimSystem, IEntityProvider, IAnimalRemover
{
    readonly List<Deposit> deposits = new();
    readonly SortedDictionary<EntityId, Deposit> depositById = new();
    readonly List<Deposit> active = new();
    readonly SortedDictionary<EntityId, Animal> animals = new();
    // the animals by registered cell, key y·W + x as the original's map<uint, vector<Animal*>> (+0x4c); a key is kept when its
    // list empties, as there
    readonly Dictionary<int, List<Animal>> animalsByCell = new();
    // the function-static removal queue of S 00540340, cleared at the start of every update
    readonly List<Deposit> removal = new();
    int[] animalAreas = Array.Empty<int>();
    int areaWidth;
    FloodFill? flood;

    /// <summary>
    /// The update at which a depleted deposit is removed (S 00540340 compares <c>depletedTicks</c> with 20).
    /// </summary>
    public static int RemovalTicks => 20;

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

    MapSystem? map;
    MapSystem Map => map ??= World.System<MapSystem>();

    /// <summary>
    /// The resources' flood fill (the map's shared <c>VisitedGrid</c>, map-resources.md §2.9).
    /// </summary>
    internal FloodFill Flood => flood ??= new FloodFill(Map.Grid);

    public Deposit? DepositById(EntityId id) => depositById.GetValueOrDefault(id);
    public Animal? AnimalById(EntityId id) => animals.GetValueOrDefault(id);

    /// <summary>
    /// The deposit in a cell's object layer 3, or null.
    /// </summary>
    public Deposit? DepositAt(MapPos cell)
    {
        var map = Map;
        return map.InMap(cell) ? DepositById(map.ObjectAt(cell, CellLayer.Deposit)) : null;
    }

    int CellKey(MapPos cell) => cell.Y * Map.Width + cell.X;

    /// <summary>
    /// The animals registered on a cell, in registration order (<c>animalsByCell</c>, keyed <c>y·W + x</c> without a bounds
    /// test, as the original's).
    /// </summary>
    public IReadOnlyList<Animal> AnimalsAt(MapPos cell) =>
        animalsByCell.TryGetValue(CellKey(cell), out var list) ? list : Array.Empty<Animal>();

    /// <summary>
    /// <c>NResources::AnimalAreas::GetCountAt</c> S 00542480: the animals whose home lies in the 16 × 16 block of a cell
    /// (<c>LowResResourcePosition::ctor_FromFinePos</c> S 00582430: <c>x / 16</c>, <c>y / 16</c>).
    /// </summary>
    public int AnimalsInBlock(MapPos cell) => areaWidth == 0 ? 0 : animalAreas[(cell.Y / 16) * areaWidth + cell.X / 16];

    /// <summary>
    /// The breeding test of <c>NVillage::Production::CanStartProduction</c> S 00565bd0 (village-buildings.md §3.7): a building in
    /// the animal-breeding mode (10) may start a cycle only while at most 19 animals have their home in the 16 × 16 block of
    /// its anchor (the compare <c>count &gt; 0x13</c>).
    /// </summary>
    public bool BreedingAllowedAt(MapPos anchor) => AnimalsInBlock(anchor) <= 19;

    void AreaAdd(Animal a)
    {
        if (areaWidth != 0) animalAreas[(a.Home.Y / 16) * areaWidth + a.Home.X / 16]++;
    }

    void AreaRemove(Animal a)
    {
        if (areaWidth != 0) animalAreas[(a.Home.Y / 16) * areaWidth + a.Home.X / 16]--;
    }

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

    IEnumerable<IResourceLinkHandler> LinkHandlers
    {
        get
        {
            foreach (var s in World.Systems)
                if (s is IResourceLinkHandler h) yield return h;
        }
    }

    // ── The tick ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NResources::System::Update</c> S 00540340 (read 2026-10-16): every deposit of the active list in list order is
    /// updated (<see cref="UpdateDeposit"/>); one whose removal counter is now 20 is queued, and the loop does not advance
    /// past it, so it is updated a second time (its counter becomes 21) and kept; one that is not depleting, grown and
    /// without a countdown leaves the list (order-preserving); then the queued deposits are removed, the last queued
    /// first. Unless the map editor's batch editing is on (the remake has none): the roam searches of the tick are reset
    /// and every animal by ascending id runs <see cref="UpdateAnimal"/>; one that returns true is erased.
    /// </summary>
    public override void Update()
    {
        removal.Clear();
        for (int i = 0; i < active.Count;)
        {
            var d = active[i];
            UpdateDeposit(d);
            if (d.DepletedTicks == RemovalTicks) removal.Add(d);
            else if (d.NeedsUpdate) i++;
            else active.RemoveAt(i);
        }
        for (int i = removal.Count - 1; i >= 0; i--) RemoveDeposit(removal[i], RemoveReason.Removed);
        removal.Clear();
        RoamSearchesThisTick = 0;
        if (animals.Count == 0) return;
        foreach (var a in animals.Values.ToArray())
        {
            if (!animals.TryGetValue(a.Id, out var still) || still != a) continue;
            if (UpdateAnimal(a)) EraseAnimal(a, RemoveReason.Removed);
        }
    }

    // ── Build ───────────────────────────────────────────────────────────────────────────────────────────────────────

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
                State = s.State, Counter = s.Counter, Hunter = StoredIds.Of(s.Hunter), StackIndex = s.StackIndex,
            };
            a.Interpolator.Restore(s.InterpolatorProgress, s.InterpolatorA, s.InterpolatorB);
            a.FinePos = a.Cell.SampleVertex;
            if (!a.Next.IsNone && a.Next != a.Cell) a.Heading = HexGrid.DirectionTo(a.Cell, a.Next);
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
        var map = Map;
        foreach (var d in deposits)
        {
            if (map.InMap(d.Cell)) map.SetObject(d.Cell, CellLayer.Deposit, d.Id);
            if (d.Shown) World.Emit(d.Added(AddReason.Loaded));
        }
        foreach (var a in animals.Values)
        {
            if (map.InMap(a.Registered)) Register(a, a.Registered);
            float now = World.Tick;
            if (World.Tick < 0) now += 4.2949673e+09f;
            if (now / 10.0f < a.TimeStamp) a.TimeStamp = now / 10.0f;
            World.Emit(a.Added(AddReason.Loaded));
            AreaAdd(a);
        }
    }

    // ── State ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The whole state in the order of <c>NResources::System::Store</c> S 0053e960: the init byte; the deposits in vector order,
    /// each its property id and its record (<c>Deposit::Store</c>: id, cell, reserving building, fine position, growth,
    /// removal counter, time-to-live); the animals by ascending id, each its property id and its record (<c>Animal::Store</c>:
    /// id, time stamp, home; the movement: path with its active, valid, index and new flags, registered cell, current,
    /// target and next cell, the interpolator's three floats; state, counter, hunter, stack index); the roam values and the
    /// tree set. The active list and the density grid are derived (rebuilt at load) and follow at the end, so the hash also
    /// checks their consistency.
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        w.Bool(Initialized);
        w.Int32(deposits.Count);
        foreach (var d in deposits)
        {
            w.Int32(d.TypeId);
            w.Int64(d.Id.Value);
            w.Int32(d.Cell.X); w.Int32(d.Cell.Y);
            w.Int64(d.ReservingBuilding.Value);
            w.Int32(d.FinePos.X); w.Int32(d.FinePos.Y);
            w.Single(d.Growth);
            w.Int32(d.DepletedTicks);
            w.Int32(d.TtlWithoutOwner);
        }
        w.Int32(animals.Count);
        foreach (var a in animals.Values)
        {
            w.Int32(a.TypeId);
            w.Int64(a.Id.Value);
            w.Single(a.TimeStamp);
            w.Int32(a.Home.X); w.Int32(a.Home.Y);
            w.Bool(a.PathActive);
            if (a.PathActive)
            {
                w.Int32(a.Path.Count);
                foreach (var c in a.Path) { w.Int32(c.X); w.Int32(c.Y); }
                w.Bool(a.PathValid);
                w.UInt32(a.PathIndex);
                w.Bool(a.PathNew);
            }
            foreach (var c in new[] { a.Registered, a.Cell, a.Target, a.Next }) { w.Int32(c.X); w.Int32(c.Y); }
            w.Single(a.Interpolator.Progress);
            w.Single(a.Interpolator.CarryOver);
            w.Single(a.Interpolator.StepRate);
            w.Int32(a.State);
            w.Int32(a.Counter);
            w.Int64(a.Hunter.Value);
            w.UInt32(a.StackIndex);
        }
        w.Int32(RoamTurn);
        w.Int32(RoamSearchesThisTick);
        w.Int32(MapTreeType);
        w.Int32(active.Count);
        foreach (var d in active) w.Int64(d.Id.Value);
        w.Int32s(animalAreas);
    }
}

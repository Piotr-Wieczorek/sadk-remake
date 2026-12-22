using System.Runtime.CompilerServices;
using Sadk.Engine;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Engine.Registry;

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
    readonly EntityTable<Deposit> depositById = new();
    readonly List<Deposit> active = new();
    readonly EntityTable<Animal> animals = new();
    // the animals by registered cell, key y·W + x as the original's map<uint, vector<Animal*>> (+0x4c); a key is kept when its
    // list empties, as there
    readonly Dictionary<int, List<Animal>> animalsByCell = new();
    // the function-static removal queue of S 00540340, cleared at the start of every update
    readonly List<Deposit> removal = new();
    int[] animalAreas = Array.Empty<int>();
    int areaWidth;
    FloodFill? flood;

    /// <summary>
    /// The executable's update at which a depleted deposit is removed (S 00540340 compares <c>depletedTicks</c> with 20), the
    /// default of <see cref="GathererLimitsSection.DepletedRemovalTicks"/>; the world removes at its configuration's value.
    /// </summary>
    public static int RemovalTicks => 20;

    /// <summary>
    /// The deposits in creation (file) order (+0x0c).
    /// </summary>
    public IReadOnlyList<Deposit> Deposits => deposits;

    /// <summary>
    /// A deposit's index in <see cref="Deposits"/>, −1 when it is not there: looked for outwards from where it stood last time
    /// (a new one from the end), since what was put in or taken out before it moved it by as many places.
    /// </summary>
    internal int PlaceOf(Deposit d)
    {
        int from = Math.Clamp(d.PlaceHint, 0, Math.Max(deposits.Count - 1, 0));
        for (int step = 0; from - step >= 0 || from + step < deposits.Count; step++)
        {
            int low = from - step, high = from + step;
            if (low >= 0 && low < deposits.Count && deposits[low] == d) return d.PlaceHint = low;
            if (high < deposits.Count && deposits[high] == d) return d.PlaceHint = high;
        }
        return -1;
    }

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

    GameConfigDef? config;

    /// <summary>
    /// The registry's game configuration (<c>cfg_*</c> and the executable's constants: <see cref="GameConfigDef.Gatherers"/>,
    /// <see cref="GameConfigDef.Animals"/>); its constructor defaults without one.
    /// </summary>
    public GameConfigDef Config => config ?? ResolveConfig();

    // the first read, out of line: the getter stays small enough to inline into the per-animal and per-deposit paths
    [MethodImpl(MethodImplOptions.NoInlining)]
    GameConfigDef ResolveConfig() => config = World.Config<GameConfigDef>(BaseKinds.GameConfigKey) ?? new GameConfigDef();

    /// <summary>
    /// The resources' flood fill (the map's shared <c>VisitedGrid</c>, map-resources.md §2.9).
    /// </summary>
    internal FloodFill Flood => flood ??= new FloodFill(Map.Grid);

    [ModApi]
    public Deposit? DepositById(EntityId id) => depositById.GetValueOrDefault(id);
    [ModApi]
    public Animal? AnimalById(EntityId id) => animals.GetValueOrDefault(id);

    /// <summary>
    /// The deposit in a cell's object layer 3, or null.
    /// </summary>
    [ModApi]
    public Deposit? DepositAt(MapPos cell)
    {
        var map = Map;
        return map.InMap(cell) ? DepositById(map.ObjectAt(cell, EntityKind.Deposit)) : null;
    }

    int CellKey(MapPos cell) => cell.Y * Map.Width + cell.X;

    /// <summary>
    /// The animals registered on a cell, in registration order (<c>animalsByCell</c>, keyed <c>y·W + x</c> without a bounds
    /// test, as the original's).
    /// </summary>
    [ModApi]
    public IReadOnlyList<Animal> AnimalsAt(MapPos cell) =>
        animalsByCell.TryGetValue(CellKey(cell), out var list) ? list : Array.Empty<Animal>();

    /// <summary>
    /// <c>NResources::AnimalAreas::GetCountAt</c> S 00542480: the animals whose home lies in the 16 × 16 block of a cell
    /// (<c>LowResResourcePosition::ctor_FromFinePos</c> S 00582430: <c>x / 16</c>, <c>y / 16</c>); with <paramref name="type"/>
    /// only the animals of that type (the breeding test's fallback, <see cref="BreedingAllowedAt"/>), counted over the animals by ascending id.
    /// </summary>
    /// <param name="cell">a cell of the block</param>
    /// <param name="type">the animal type counted; null: every animal (the original's count)</param>
    public int AnimalsInBlock(MapPos cell, RegistryEntry? type = null)
    {
        if (areaWidth == 0) return 0;
        if (type is null) return animalAreas[(cell.Y / 16) * areaWidth + cell.X / 16];
        int bx = cell.X / 16, by = cell.Y / 16, n = 0;
        foreach (var a in animals.Values)
            if (a.TypeId == type.Id && a.Home.X / 16 == bx && a.Home.Y / 16 == by) n++;
        return n;
    }

    /// <summary>
    /// The breeding test of <c>NVillage::Production::CanStartProduction</c> S 00565bd0 (village-buildings.md §3.7): a building in
    /// the animal-breeding mode (10) may start a cycle only while at most 19 animals (<see cref="AnimalScheduleSection.BreedingBlockLimit"/>)
    /// have their home in the 16 × 16 block of its anchor (the compare <c>count &gt; 0x13</c>, every animal of the block,
    /// <c>AnimalAreas::GetCountAt</c> S 00542480). [original-bug] S 00565bd0: so a sheep farm among 20 deer, boars or rabbits
    /// breeds nothing at all; when that test refuses, core.game still lets it breed while fewer than 5 animals of the type it
    /// breeds (<paramref name="bred"/>) have their home in the block (<see cref="AnimalScheduleSection.BreedingFallbackLimit"/>).
    /// </summary>
    /// <param name="anchor">the building's anchor</param>
    /// <param name="bred">the animal type the building breeds (its <c>producedSettler</c>); null: the original's test alone</param>
    public bool BreedingAllowedAt(MapPos anchor, RegistryEntry? bred = null) =>
        AnimalsInBlock(anchor) <= Config.Animals.BreedingBlockLimit
        || bred is not null && AnimalsInBlock(anchor, bred) < Config.Animals.BreedingFallbackLimit;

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
        if (kind == EntityKind.Deposit) depositById.Query(cells, into);
        if (kind == EntityKind.Animal) animals.Query(cells, into);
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
    /// and every animal by ascending id runs <see cref="UpdateAnimal"/>; one that returns true is erased. While every animal
    /// runs the base game's <see cref="WildAnimal"/> alone (no mod's piece), its steps are called directly, decided once per
    /// tick.
    /// </summary>
    public override void Update()
    {
        removal.Clear();
        int removalTicks = Config.Gatherers.DepletedRemovalTicks;
        for (int i = 0; i < active.Count;)
        {
            var d = active[i];
            UpdateDeposit(d);
            if (d.DepletedTicks == removalTicks) removal.Add(d);
            else if (d.NeedsUpdate) i++;
            else active.RemoveAt(i);
        }
        for (int i = removal.Count - 1; i >= 0; i--) RemoveDeposit(removal[i], RemoveReason.Removed);
        removal.Clear();
        RoamSearchesThisTick = 0;
        if (animals.Count == 0) return;
        // the animals as the tick began, in a list of the system's own (an animal's update may add or erase animals)
        var updating = animalsOfTick;
        updating.Clear();
        foreach (var a in animals.Values) updating.Add(a);
        // the base game's animal alone runs its steps directly, decided once per tick (UpdateAnimal decides it per animal)
        if (wild is null) ResolveBehaviours();
        bool alone = allWildAlone;
        foreach (var a in updating)
        {
            if (!animals.TryGetValue(a.Id, out var still) || still != a) continue;
            if (alone ? WildAnimal.UpdateAlone(this, a, DefOf(a)) : UpdateAnimal(a)) EraseAnimal(a, RemoveReason.Removed);
        }
        updating.Clear();
    }

    // the scratch list of Update; it grows with the animals
    readonly List<Animal> animalsOfTick = new();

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
    /// <c>[decision: closed — the system's load from the map, which the world runs when it is built]</c>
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
                State = s.State, Counter = s.Counter, Hunter = StoredIds.Of(s.Hunter), StackIndex = s.StackIndex, Resources = this,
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
    /// <c>[decision: closed — the system's step after a load, which the world runs]</c>
    /// </summary>
    void PostLoad()
    {
        var map = Map;
        foreach (var d in deposits)
        {
            if (map.InMap(d.Cell)) map.SetObject(d.Cell, EntityKind.Deposit, d.Id);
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
}

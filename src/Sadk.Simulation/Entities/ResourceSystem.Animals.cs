using System.Runtime.CompilerServices;
using Sadk.Engine;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <remarks>
/// <para>
/// Animals (map-resources.md §3.10): the state machine, the roam scheduler and search, the movement (NResources::Movement on
/// NMovement::Base, not the settlers' ai::movement::Movement), creation, removal and the hunters' interface.
/// </para>
/// </remarks>
public sealed partial class ResourceSystem
{
    static readonly AnimalDef DefaultAnimal = new();
    AStar? animalSearch;
    AnimalStepCost? animalCost;

    // the animal's type, asked for every animal of every tick: an animal type's definition is of exactly this class, tested
    // first (Animal.Definition's `as` of an open class leaves the JIT to call the runtime's cast helper for it); any other
    // definition as before
    static AnimalDef DefOf(Animal a) =>
        a.Type?.Definition is { } d && d.GetType() == typeof(AnimalDef) ? Unsafe.As<AnimalDef>(d) : a.Definition ?? DefaultAnimal;

    // ── The state machine ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NResources::Animal::Update</c> S 005420c0, once per tick: the animal's behaviour (<see cref="BehaviourOf"/>; the
    /// original's, <see cref="WildAnimal"/>, unless its type names another) runs it; true when the animal is to be erased.
    /// While no mod layers or replaces <see cref="AnimalBehaviourNames.Wild"/> (the stack's top is <see cref="WildAnimal"/>
    /// itself), its steps are called directly, without the virtual chain (<c>WildAnimal.UpdateAlone</c>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool UpdateAnimal(Animal a)
    {
        var def = DefOf(a);
        var behaviour = BehaviourOf(def);
        if (ReferenceEquals(behaviour, wildAlone)) return WildAnimal.UpdateAlone(this, a, def);
        return behaviour.Update(new AnimalContext(this, a, def));
    }

    IAnimalBehaviour? wild;
    // the wild animal's stack when it is the base game's class alone (no mod's piece to ask), else null
    IAnimalBehaviour? wildAlone;
    Dictionary<AnimalDef, IAnimalBehaviour>? named;
    // every animal runs the base game's class alone (no type names a behaviour of its own): Update calls its steps directly
    bool allWildAlone;

    /// <summary>
    /// The behaviour an animal of the type runs (<see cref="AnimalDef.Behaviour"/>, the top of its stack): the match's
    /// <see cref="AnimalBehaviourNames.Wild"/> for a type that names none (every type of the original's data). Resolved once
    /// per world.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IAnimalBehaviour BehaviourOf(AnimalDef type)
    {
        if (wild is null) ResolveBehaviours();
        return named is not null && named.TryGetValue(type, out var behaviour) ? behaviour : wild!;
    }

    // the wild animal's stack, and the types that name a behaviour of their own (none in the original's data)
    void ResolveBehaviours()
    {
        wild = Behaviour(AnimalBehaviourNames.Wild);
        // a mod's layer derives from WildAnimal or replaces it: only the exact class is the base game's alone
        wildAlone = wild.GetType() == typeof(WildAnimal) ? wild : null;
        if (World.Registry is { } registry)
            foreach (var entry in registry.EntriesById(BaseKinds.Animal))
                if (entry.Definition is AnimalDef { Behaviour.Use.Length: > 0 } def)
                    (named ??= new())[def] = Behaviour(def.Behaviour.Use);
        allWildAlone = wildAlone is not null && named is null;
    }

    IAnimalBehaviour Behaviour(string name) =>
        World.Named.TryGet<IAnimalBehaviour>(AnimalBehaviourNames.Registry, name, out var piece) ? piece
            : throw new InvalidOperationException($"an animal runs the behaviour {name}, which no mod of the set registers in {AnimalBehaviourNames.Registry}");

    /// <summary>
    /// The tick counter as float32, read unsigned (FILD; FADD 2^32 when negative): the clock of the animals' time stamps
    /// (S 005420c0, S 00541b50).
    /// </summary>
    [ModApi(Since = "0.4")]
    public float AnimalTime
    {
        get
        {
            float t = World.Tick;
            if (World.Tick < 0) t += 4.2949673e+09f;
            return t;
        }
    }

    /// <summary>
    /// The roam search of state 1 (map-resources.md §3.10): from the current cell, or from home when the animal is farther
    /// than its range from it; the flood fill of <see cref="AnimalRoamSearch"/> (one draw); the last accepted cell, else the
    /// fallback, is walked to; with neither the counter is 100 and the animal stays in state 1.
    /// </summary>
    [ModApi(Since = "0.4")]
    public void Roam(Animal a, AnimalDef def)
    {
        var start = HexGrid.Distance(a.Home, a.Cell) > def.Range ? a.Home : a.Cell;
        var search = (roamSearch ??= new AnimalRoamSearch(Map, this)).Reset(def, a.Home, World.Random);
        Flood.Run(MapGrid.Of(start), search);
        var to = !search.Target.IsNone ? search.Target : search.Fallback;
        if (to.X != -1) StartWalk(a, to);
        else a.Counter = def.Limits.RoamRetryTicks;
    }

    // the one roam search, set up again per roam (the searches run one at a time)
    AnimalRoamSearch? roamSearch;

    /// <summary>
    /// <c>NResources::Animal::StartMoveTo</c> S 00541b50: <c>timeStamp = (float)tick / 10</c>, the movement's walk
    /// (<see cref="StartMoveTo"/>), state 2 (also when no path was found).
    /// </summary>
    [ModApi(Since = "0.4")]
    public void StartWalk(Animal a, MapPos target)
    {
        a.TimeStamp = AnimalTime / 10.0f;
        StartMoveTo(a, target);
        a.State = AnimalStates.Walking;
    }

    /// <summary>
    /// The animal's state set, with <see cref="EntityStateChanged"/> when it changes (<c>Animal::SetState4</c> S 00541ac0 and its
    /// kin); a mod's state (<see cref="ModState"/>) too.
    /// </summary>
    [ModApi(Since = "0.4")]
    public void SetAnimalState(Animal a, int state)
    {
        if (a.State == state) return;
        a.State = state;
        World.Emit(new EntityStateChanged(a.Id, state));
    }

    // ── Movement (NMovement::Base with the slots of NResources::Movement, vtable S 007e7f74) ─────────────────────────

    /// <summary>
    /// <c>NMovement::Base::Update</c> S 00772950: only while a step runs (progress ≥ 0): the interpolator advances
    /// (<c>Interpolator::Advance</c>, the settlers' kernel); past 1 the next cell becomes the current one, the cell is
    /// reached (slot 8, <see cref="OnCellReached"/>), and the next cell of the path begins a step, or, with none left, the
    /// interpolator is reset and the path cleared (slot 4).
    /// </summary>
    [ModApi(Since = "0.4")]
    public void UpdateMovement(Animal a)
    {
        if (!a.Interpolator.IsMoving) return;
        a.Interpolator.Advance();
        if (!(a.Interpolator.Progress > 1f)) return;
        animals.Move(a, a.Next);
        a.FinePos = a.Cell.SampleVertex;
        OnCellReached(a);
        if (HasNextCell(a))
        {
            BeginStep(a, PopNextCell(a));
            return;
        }
        a.Interpolator.Reset();
        ClearPath(a);
    }

    /// <summary>
    /// <c>NMovement::Base::BeginStep</c> S 007728d0: <c>progress = carry</c>; the step goes to <paramref name="next"/>; false for
    /// distance 0; else the step rate <c>1 / ((float)distance / movementSpeed)</c> (slot 10, <c>NResources::Movement::GetSpeed</c>
    /// S 00543700: the type's speed, no slope factor).
    /// [decision: closed — a step of UpdateMovement, which a behaviour calls whole]
    /// </summary>
    bool BeginStep(Animal a, MapPos next)
    {
        a.Interpolator.SyncValue();
        a.Next = next;
        int dist = HexGrid.Distance(next, a.Cell);
        if (dist == 0) return false;
        float steps = dist / DefOf(a).MovementSpeed;
        a.Interpolator.StepRate = 1.0f / steps;
        a.Heading = HexGrid.DirectionTo(a.Cell, next);
        return true;
    }

    /// <summary>
    /// <c>NMovement::Base::StartMoveTo</c> S 00772b00: nothing when already there; else the path is planned (slot 5,
    /// <c>PathBase::Build</c> S 00772c50 with <c>NResources::Path::FindPath</c> S 00543b20); with a cell to pop the interpolator
    /// is zeroed, the target stored and cells popped until a step begins; else the path is cleared (slot 4).
    /// [decision: closed — a step of StartWalk, which a behaviour calls]
    /// </summary>
    bool StartMoveTo(Animal a, MapPos target)
    {
        if (HexGrid.Distance(target, a.Cell) == 0) return false;
        BuildPath(a, a.Cell, target);
        if (!HasNextCell(a))
        {
            ClearPath(a);
            return false;
        }
        a.Interpolator.Zero();
        a.Target = target;
        while (!BeginStep(a, PopNextCell(a))) { }
        return true;
    }

    /// <summary>
    /// <c>NMovement::PathBase::Build</c> S 00772c50 with <c>NResources::Path::FindPath</c> S 00543b20: active; not valid; the
    /// shared animal search (its own A* instance, map-resources.md §3.12) with the animal's type and argument 0; when found, the
    /// cells built randomised in the order destination..start (<c>BuildPathReversed</c>, which for neighbouring ends appends to
    /// the cells already held), "new path", the index at the last cell, valid.
    /// [decision: closed — a step of StartWalk, which a behaviour calls]
    /// </summary>
    void BuildPath(Animal a, MapPos from, MapPos to)
    {
        a.PathActive = true;
        a.PathValid = false;
        var map = Map;
        animalSearch ??= new AStar(map.Grid, map.SearchNodes);
        animalCost ??= new AnimalStepCost(map, this);
        animalCost.Animal = DefOf(a);
        if (animalSearch.FindPath(MapGrid.Of(from), MapGrid.Of(to), animalCost, 0) != AStarState.Found) return;
        scratch.Clear();
        foreach (var c in a.Path) scratch.Add(MapGrid.Of(c));
        animalSearch.BuildPathReversed(scratch, true, World.Random);
        a.Path.Clear();
        foreach (var c in scratch) a.Path.Add(MapGrid.Of(c));
        a.PathNew = true;
        a.PathIndex = (uint)(a.Path.Count - 1);
        a.PathValid = true;
    }

    readonly List<GridCell> scratch = new();

    /// <summary>
    /// Slot 6, NResources::Movement::HasNextCell S 005436b0: valid and the index not 0.
    /// [decision: closed — a step of UpdateMovement, which a behaviour calls whole]
    /// </summary>
    static bool HasNextCell(Animal a) => a.PathValid && a.PathIndex != 0;

    /// <summary>
    /// Slot 7, NResources::Movement::PopNextCell S 005436d0 (PathBase::PopNextCell): the index goes down, that cell.
    /// [decision: closed — a step of UpdateMovement, which a behaviour calls whole]
    /// </summary>
    static MapPos PopNextCell(Animal a) => a.Path[(int)--a.PathIndex];

    /// <summary>
    /// Slot 4, NResources::Movement::ClearPath S 00543690 (PathBase::Reset S 00772d30): no cells, not valid, index 0, not
    /// new, not active. [decision: closed — a step of UpdateMovement, which a behaviour calls whole]
    /// </summary>
    static void ClearPath(Animal a)
    {
        a.Path.Clear();
        a.PathValid = false;
        a.PathIndex = 0;
        a.PathNew = false;
        a.PathActive = false;
    }

    /// <summary>
    /// Slot 8, <c>NResources::Movement::OnCellReached</c> S 00543890: the path's "new" flag cleared; the occupied cell (the next
    /// cell while the progress is ≥ 0, else the current one) becomes the registered cell when it differs.
    /// [decision: closed — a step of UpdateMovement, which a behaviour calls whole]
    /// </summary>
    void OnCellReached(Animal a)
    {
        a.PathNew = false;
        var occupied = a.Interpolator.Progress >= 0f ? a.Next : a.Cell;
        if (occupied == a.Registered) return;
        Unregister(a);
        Register(a, occupied);
    }

    void Register(Animal a, MapPos cell)
    {
        int key = CellKey(cell);
        if (!animalsByCell.TryGetValue(key, out var list)) animalsByCell[key] = list = new();
        list.Add(a);
        a.Registered = cell;
    }

    /// <summary>
    /// NResources::System::RemoveAnimalFromCell S 0053efc0: the first occurrence in the registered cell's list, if any.
    /// [decision: closed — a step of the animal's removal, Kill and EraseAnimal]
    /// </summary>
    void Unregister(Animal a)
    {
        if (animalsByCell.TryGetValue(CellKey(a.Registered), out var list)) list.Remove(a);
    }

    // ── Creation and removal ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NResources::System::SpawnAnimal(type, cell)</c> S 00540f40 with <c>Animal::ctor_Spawn</c> S 005418e0 (disassembly read
    /// 2026-10-16): home and movement on the cell (registered there when it lies in the map), state 0, <b>one draw</b>: the
    /// counter is <c>rnd % (int)((float)moveDistance / movementSpeed · idleTimeFactor)</c> (signed); stack index 0; a new id;
    /// "animal added"; into the id map and counted in its home block. A spawn point and a breeder then set state 6
    /// (<see cref="SpawnAnimalWalking"/>).
    /// </summary>
    [ModApi]
    public Animal SpawnAnimal(RegistryEntry type, MapPos cell, AddReason reason = AddReason.Spawned)
    {
        var a = new Animal { Type = type, TypeId = type.Id, Home = cell, Cell = cell, Target = cell, Next = MapPos.None, Registered = cell, Resources = this };
        a.FinePos = cell.SampleVertex;
        var def = DefOf(a);
        if (Map.InMap(cell)) Register(a, cell);
        a.State = AnimalStates.Idle;
        int rnd = (int)World.Random.Next();
        int n = (int)((float)def.MoveDistance / def.MovementSpeed * def.IdleTimeFactor);
        // the original divides by n with no test (IDIV); the remake takes 0 for a type whose quotient truncates to 0 or below
        // (a mod's idle factor or distance of 0; the data stage refuses negative ones, AnimalDef.Validate)
        a.Counter = n > 0 ? rnd % n : 0;
        a.StackIndex = 0;
        a.Id = World.Ids.NewId();
        World.Emit(a.Added(reason));
        animals.Put(a);
        AreaAdd(a);
        return a;
    }

    /// <summary>
    /// <see cref="SpawnAnimal"/> and state 6 (<c>Animal::SetState6</c>), as an animal spawn point (<c>NLogic::SpawnAnimal::Spawn</c>
    /// S 00538f40) and an animal breeder (<c>NSettlers::Worker::Update</c> S 0065d7f0, working mode 10, at its building's anchor)
    /// make it: on the next update it steps to its neighbour in direction 1.
    /// </summary>
    [ModApi]
    public Animal SpawnAnimalWalking(RegistryEntry type, MapPos cell)
    {
        var a = SpawnAnimal(type, cell);
        a.State = AnimalStates.JustSpawned;
        return a;
    }

    /// <summary>
    /// <c>NResources::System::EraseAnimal</c> S 0053f400 with <c>Animal::dtor</c> S 00541a00: uncounted from its home block;
    /// state 9; a hunter's link broken without erasing (<see cref="UnlinkHunter"/>, which sets a dead animal back to 2 or 0);
    /// "animal removed"; a running step stopped; unregistered from its cell; out of the id map.
    /// </summary>
    [ModApi]
    public void EraseAnimal(Animal a, RemoveReason reason)
    {
        if (!animals.TryGetValue(a.Id, out var held) || held != a) return;
        AreaRemove(a);
        a.State = AnimalStates.Destroyed;
        if (a.Hunter.IsValid) UnlinkHunter(a.Hunter, a, erase: false);
        World.Emit(a.Removed(reason));
        if (a.Interpolator.IsMoving)
        {
            a.Interpolator.Reset();
            ClearPath(a);
        }
        Unregister(a);
        animals.Remove(a.Id);
    }

    /// <summary>
    /// <c>NResources::System::RemoveAllAnimalsAt(cell)</c> S 0053f840 (read 2026-10-16), called by <c>NVillage::System::PlaceBuilding</c>
    /// S 0055a090 for every cell of a new building's footprint after its batch closed: a copy of the animals registered on the
    /// cell, each erased (<see cref="EraseAnimal"/>: deleted, not killed; "animal removed", here with
    /// <see cref="RemoveReason.Obstructed"/>; no goods, no corpse).
    /// </summary>
    public void RemoveAllAnimalsAt(MapPos cell)
    {
        if (!animalsByCell.TryGetValue(CellKey(cell), out var list) || list.Count == 0) return;
        foreach (var a in list.ToArray()) EraseAnimal(a, RemoveReason.Obstructed);
    }

    // ── The hunters' interface (map-resources.md §3.10, "Hunting interface", "Hunter sequence") ───────────────────────

    /// <summary>
    /// <c>NResources::System::FindHuntableAnimalAt(cell)</c> S 0053ee60: the first animal registered on the cell that is alive and
    /// unreserved.
    /// </summary>
    [ModApi]
    public Animal? FindHuntableAnimalAt(MapPos cell)
    {
        foreach (var a in AnimalsAt(cell))
            if (a.IsAliveAndUnreserved) return a;
        return null;
    }

    /// <summary>
    /// <c>Resources_FindNearestHuntableAnimal(owner, anchor, radius)</c> S 005407a0 (<see cref="HuntableAnimalSearch"/>): the nearest
    /// huntable animal with goods for the hunter's tribe whose walk target the hunter's player explored; null when none.
    /// </summary>
    [ModApi]
    public Animal? FindNearestHuntableAnimal(int player, RegistryEntry? tribe, MapPos start, int radius)
    {
        var search = new HuntableAnimalSearch(Map, this, player, tribe, start, radius);
        return Flood.Run(MapGrid.Of(start), search) ? search.Found : null;
    }

    /// <summary>
    /// The animal side of <c>VillageLink_LinkHuntedAnimal</c> S 0053c550: state 4 (<c>Animal::SetState4</c> S 00541ac0, the counter
    /// kept) and the hunter reference. An animal in state 4 never roams again (its update has no case for it).
    /// </summary>
    public void LinkHunter(Animal a, EntityId building)
    {
        SetAnimalState(a, AnimalStates.LinkedByHunter);
        a.Hunter = building;
    }

    /// <summary>
    /// <c>VillageLink_UnlinkHuntedAnimal(building, animal, erase)</c> S 0053c580: both references cleared (the building through
    /// <see cref="IResourceLinkHandler.HuntedAnimalUnlinked"/>); an animal that is dead or dying is, with <c>erase</c>, erased,
    /// else set back to 2 when its step progress is ≥ 0, else 0 (<c>Animal::ResetStateByAmount</c> S 00541ad0). An animal in
    /// state 4 keeps it.
    /// </summary>
    public void UnlinkHunter(EntityId building, Animal a, bool erase)
    {
        a.Hunter = EntityId.None;
        foreach (var h in LinkHandlers) h.HuntedAnimalUnlinked(building, a);
        if (!a.IsDead) return;
        if (erase) EraseAnimal(a, RemoveReason.Destroyed);
        else a.State = a.Interpolator.Progress >= 0f ? AnimalStates.Walking : AnimalStates.Idle;
    }

    /// <summary>
    /// The hunter's kill (<c>NMovie::GoHunting::Update</c> S 0077cba0 with <c>Animal::SetState5</c> S 00541b00): state 5 and the
    /// counter 0, unless the animal is already dead or dying.
    /// </summary>
    [ModApi]
    public void Kill(Animal a)
    {
        if (a.IsDead) return;
        a.Counter = 0;
        SetAnimalState(a, AnimalStates.Dying);
    }

    /// <summary>
    /// The pickup's end (<c>NMovie::PickupProduct::Start</c> S 00777f80 with <c>Animal::SetState8</c> S 00541b30): counter 0,
    /// state 8; the animal is erased <c>disappearingTime</c> updates later.
    /// </summary>
    public void StartDisappearing(Animal a)
    {
        a.Counter = 0;
        SetAnimalState(a, AnimalStates.Disappearing);
    }

    /// <summary>
    /// <c>AnimalProperty::GetStackGoodCount(type, tribe)</c>: the number of stack goods the type yields to a tribe.
    /// </summary>
    public static int StackGoodCount(Animal a, RegistryEntry? tribe) =>
        tribe?.Definition is TribeDef t && DefOf(a).StackGoods.TryGetValue(t, out var goods) ? goods.Count : 0;

    /// <summary>
    /// <c>Animal::IsStackExhausted</c> S 00541ba0: every stack good of the tribe was picked up.
    /// </summary>
    public static bool IsStackFull(Animal a, RegistryEntry? tribe) => a.StackIndex >= (uint)StackGoodCount(a, tribe);

    /// <summary>
    /// <c>Animal::PopStackGood</c> S 00541bc0: the tribe's stack good at the stack index, which goes up.
    /// </summary>
    public RegistryEntry? PopStackGood(Animal a, RegistryEntry? tribe)
    {
        RegistryEntry? good = null;
        if (tribe?.Definition is TribeDef t && DefOf(a).StackGoods.TryGetValue(t, out var goods) && a.StackIndex < (uint)goods.Count)
            good = goods[(int)a.StackIndex].Entry;
        a.StackIndex++;
        return good;
    }
}

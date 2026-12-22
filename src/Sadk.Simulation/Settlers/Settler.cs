using Sadk.Engine;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// <c>NSettlers::Settler</c> (0x118 bytes, vftable 007f83bc; settlers-jobs.md §2.3): the base of every walking figure. It
/// holds the identity (a new unique id, assigned before the movement object exists, S 00656c20), the owner, the profession
/// (a good of type settler, <c>Settler +0x58</c>), the state number (<see cref="SettlerStates"/>), the action timer and the
/// movement (<see cref="SettlerCore"/>), the carried package, the home and ship references, the look-at cell and the base
/// movies <c>LeaveMap</c> (state 3) and <c>LeaveBuilding</c> (state 0).
/// <para>
/// <see cref="Update"/> is <c>Settler::Update</c> S 00656ec0 followed by the class state machine: the timer ticks, the
/// movement advances, states 0, 3 and 5 are handled, then the class reads the state again, so a settler whose state went
/// from 0 to 1 starts its first job movie in the same tick (§3.2).
/// </para>
/// </summary>
[ModApi]
public abstract partial class Settler : SettlerCore, IListedSettler, ISettlerView
{
    int state = SettlerStates.Ready;

    /// <summary>
    /// The base constructor S 00656c20: the id is already assigned by the creator (<c>Unique::AssignNew</c> comes before the
    /// movement object), the movement is created on <paramref name="cell"/>, the state is 1. Leaving the building (state 0
    /// and <c>LeaveBuilding</c> started) is <see cref="BeginLeavingBuilding"/>, which the creator calls right after the
    /// settler is announced; nothing of the simulation runs between the two.
    /// </summary>
    protected Settler(SettlerSystem system, EntityId id, int player, RegistryEntry profession, MapPos cell)
        : base(id.Value, player, system.Walk, system.SpeedOf(profession, player), MapGrid.Of(cell))
    {
        System = system;
        Id = id;
        Profession = profession;
        ProfessionId = profession.Id;
        LeaveMap = new LeaveMap(this);
        // a worker standing at its idle position leaves through its own movie (LeaveBuilding::Start S 00776f40)
        LeaveBuilding = this is Worker worker && system.WorkerJobs is { } jobs
            ? new LeaveBuilding(this, system.Flags, jobs.CreateLeaveFromIdle(worker), () => jobs.IsAtIdlePosition(worker))
            : new LeaveBuilding(this, system.Flags);
        Timer.Started = t => system.Emit(new ActionTimerStarted(Id, t.Kind, t.Total));
        Movement.PathChanged = _ => system.Emit(SettlerSystem.PathChangedOf(this));
        Movement.Changed = DrawnStateChanged;
        Movement.Moved = MotionChanged;
        Movement.Streets = system.StreetsOf(player);
        Movement.StepSpeed = system.StepSpeedOf(this);
        Movement.FlagQueue = system.FlagQueue;
    }

    /// <summary>
    /// The system that holds the settler.
    /// </summary>
    public SettlerSystem System { get; }

    public EntityId Id { get; private set; }
    public EntityKind Kind => EntityKind.Settler;
    public RegistryEntry? Type => Profession;
    public int Owner => Player;
    public MapPos Cell => MapGrid.Of(Movement.Cell);
    public FinePos FinePos => MapGrid.Of(Movement.FinePos);

    /// <summary>
    /// <c>+0x58</c>: the profession, a good of type settler (<c>good_woodcutter</c>, <c>good_helper</c>).
    /// </summary>
    public RegistryEntry Profession { get; }

    /// <summary>
    /// The profession the settler is drawn as while it keeps its own (a remake addition the original has no field for; null:
    /// its <see cref="Profession"/>): a mod that sends a settler out for what it is to become shows it in that look while it
    /// still does its own job (builderprofession's builder, drawn as the building's worker on the way and on the site). The
    /// base game never reads it; the presentation draws it (<see cref="SettlerLookChanged"/>), and a mod may read it back
    /// (builderprofession's promise). Set through <see cref="SettlerSystem.SetLook"/>; saved with
    /// the settler (a tail of its own, written only when set) and in the state hash, not in the original's checksum. A change
    /// of profession (<see cref="SettlerSystem.ChangeProfession"/>) leaves it behind with the old object.
    /// </summary>
    public RegistryEntry? Look { get; internal set; }

    /// <summary>
    /// The profession's original id (<c>property +0x00</c>), written into the checksum and the save.
    /// </summary>
    public int ProfessionId { get; }

    /// <summary>
    /// The list the settler is in (<c>property +0x7c</c>).
    /// </summary>
    public abstract SettlerType SettlerType { get; }

    /// <summary>
    /// <c>+0x54</c>: the state number (<see cref="SettlerStates"/>); every change is announced
    /// (<see cref="EntityStateChanged"/>).
    /// </summary>
    public int State
    {
        get => state;
        set
        {
            if (state == value) return;
            state = value;
            System.Emit(new EntityStateChanged(Id, value));
            DrawnStateChanged();
        }
    }

    /// <summary>
    /// <c>+0x30</c>: the package in the settler's hands (its id), none when empty.
    /// </summary>
    public EntityId Package { get; private set; } = EntityId.None;

    /// <summary>
    /// The good of <see cref="Package"/>.
    /// </summary>
    public RegistryEntry? CarriedGood { get; private set; }

    /// <summary>
    /// <c>+0xd8</c>: the home reference (<c>Settler_LinkDestinationReference</c> S 0053bf50: a settler ordered into a
    /// storehouse or barracks), none otherwise.
    /// </summary>
    public EntityId Home { get; set; } = EntityId.None;

    /// <summary>
    /// <c>+0xf8</c>: the ship reference, none when the settler rides no ship.
    /// </summary>
    public EntityId Ship { get; set; } = EntityId.None;

    /// <summary>
    /// <c>+0x70</c>: the cell the settler looks at, <see cref="MapPos.None"/> for none; a presentation hint the original saves
    /// and hashes (settlers-jobs.md §8).
    /// </summary>
    public MapPos LookAt
    {
        get => lookAt;
        set
        {
            if (lookAt == value) return;
            lookAt = value;
            DrawnStateChanged();
        }
    }

    MapPos lookAt = MapPos.None;

    /// <summary>
    /// The building, street or flag the settler works for; none for the base.
    /// </summary>
    public virtual EntityId Workplace => EntityId.None;

    /// <summary>
    /// <c>+0x78</c>: going home (state 3).
    /// </summary>
    public LeaveMap LeaveMap { get; }

    /// <summary>
    /// <c>+0xb8</c>: leaving the building it was created in (state 0).
    /// </summary>
    public LeaveBuilding LeaveBuilding { get; }

    /// <summary>
    /// The step of the <c>MoveToShip</c> movie (<c>+0x5c</c>, its package step at <c>+0x64</c>); the navy runs it.
    /// </summary>
    public int MoveToShipStep { get; set; }

    public int ActionKind => Timer.Kind;
    public float ActionRemaining => Timer.Remaining;
    public float ActionTotal => Timer.Total;

    /// <summary>
    /// The last motion sample (sim-boundary.md §6.2).
    /// </summary>
    public MotionSample Motion => System.SampleOf(this);

    /// <summary>
    /// <c>SettlerMovement::IsAboardShip</c> S 005b9d00: aboard (a ship reference and the wait state 4) and not queued at a flag.
    /// </summary>
    public bool AboardShip => Movement.IsAboard && !Movement.IsQueued;

    /// <summary>
    /// The heading of the last step, kept while standing.
    /// </summary>
    internal byte Heading { get; set; }

    /// <summary>
    /// The sample published last, to publish only what changed.
    /// </summary>
    internal MotionSample? LastSample { get; set; }

    /// <summary>
    /// The render inputs the stream announced last (<see cref="SettlerSystem.AnnounceRenderInputs"/>, docs/remake/mod-api.md
    /// §5.3), to announce only what changed: presentation bookkeeping, neither saved nor hashed; a new settler's
    /// (<c>default</c>) holds the start, <see cref="SettlerRenderInputs.None"/>.
    /// </summary>
    internal Sadk.Engine.Simulation.ReadModel.StreamSlot<SettlerRenderInputs> InputsSlot;

    /// <summary>
    /// The settler waits in its system's marked list for the next collection (<see cref="SettlerSystem.MarkMotion"/>); its render
    /// inputs are compared there too (<see cref="SettlerSystem.MarkRenderInputs"/>); it is compared after every tick
    /// (<see cref="SettlerSystem.CollectMotion"/>: it moves), its inputs too (one of them follows something that moves on its
    /// own): bookkeeping as <see cref="InputsSlot"/>.
    /// </summary>
    internal bool RenderMarked { get; set; }

    /// <inheritdoc cref="RenderMarked"/>
    internal bool InputsMarked { get; set; }

    /// <inheritdoc cref="RenderMarked"/>
    internal bool RenderWatched { get; set; }

    /// <inheritdoc cref="RenderMarked"/>
    internal bool InputsWatched { get; set; }

    /// <inheritdoc cref="RenderMarked"/>
    internal bool WatchListed { get; set; }

    /// <summary>
    /// The numbers of the collections that compared the settler's sample and its render inputs last, so one collection compares
    /// each once: bookkeeping as <see cref="InputsSlot"/>.
    /// </summary>
    internal int CollectedIn { get; set; }

    /// <inheritdoc cref="CollectedIn"/>
    internal int InputsCollectedIn { get; set; }

    /// <summary>
    /// A source of what the presentation draws of the settler changed (docs/remake/sim-boundary.md §4.4): its state, its
    /// look-at cell, its movement (<see cref="Movement.Changed"/>), a reference its class holds. The settler marks itself for
    /// the collection after the tick (<see cref="SettlerSystem.MarkRenderInputs"/>); a class whose building draws something of
    /// it (a worker's arrival, a soldier's presence in its building) marks that building too. Only bookkeeping.
    /// </summary>
    internal virtual void DrawnStateChanged() => System.MarkRenderInputs(this);

    // only the motion sample's sources changed (Movement.Moved): the settler is compared, its inputs are not
    void MotionChanged() => System.MarkMotion(this);

    /// <summary>
    /// The cells the last <see cref="SettlerPathChanged"/> carried, and whether one was sent since the last collection
    /// (<see cref="SettlerSystem.CollectMotion"/> sends the change again when the tick changed the cells once more): the
    /// presentation's bookkeeping, neither saved nor hashed.
    /// </summary>
    internal IReadOnlyList<MapPos>? PathCells { get; set; }

    // A notice without cells carries only the id. It is immutable even when a listener keeps it.
    internal SettlerPathChanged? PathWithoutCells { get; set; }

    /// <inheritdoc cref="PathCells"/>
    internal bool PathChangedSinceCollect { get; set; }

    /// <summary>
    /// Sets the carried package and announces the change (<see cref="CarriedPackageChanged"/>); the transport's writes go
    /// through it.
    /// </summary>
    public void SetPackage(EntityId package, RegistryEntry? good)
    {
        if (Package == package && CarriedGood == good) return;
        Package = package;
        CarriedGood = good;
        System.Emit(new CarriedPackageChanged(Id, good, package));
    }

    /// <summary>
    /// The second half of the constructor with <c>leaveBuilding</c> set: <c>state = 0</c> and <c>LeaveBuilding::Start</c>.
    /// </summary>
    internal void BeginLeavingBuilding()
    {
        State = SettlerStates.LeavingBuilding;
        LeaveBuilding.Start();
    }

    // ── the tick ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The settler's virtual slot 7: <see cref="UpdateBase"/>, then the class state machine.
    /// </summary>
    public void Update()
    {
        UpdateBase();
        UpdateClass();
    }

    /// <summary>
    /// The class part of slot 7, after the base update. Every class but the soldier returns at once when the settler is not
    /// active (<see cref="SettlerStates.IsActive"/>).
    /// </summary>
    protected abstract void UpdateClass();

    /// <summary>
    /// <c>Settler::Update</c> S 00656ec0: the timer, the movement, then
    /// <list type="bullet">
    /// <item>state 0: <c>LeaveBuilding</c> finished → 1;</item>
    /// <item>state 3: <c>LeaveMap</c> finished → the owner's nearest building of the home list (casern for soldiers, else
    /// depot) by distance without limit; within hex distance 2 of its anchor → 2 (entered), else <see cref="StartDying"/>;</item>
    /// <item>state 5: the timer ran out → 6 (dead); else when exactly 14.0 ticks have passed (float32 <c>total − remaining</c>)
    /// and the configured skeleton doodad exists, the doodad is added at the settler's fine position (the fine mover's
    /// position in fine mode, else the cell's centre) unless a doodad is there.</item>
    /// </list>
    /// </summary>
    protected void UpdateBase()
    {
        Timer.Tick();
        Movement.Update();
        switch (State)
        {
            case SettlerStates.Dying:
                if (Timer.Remaining <= 0f)
                {
                    State = SettlerStates.Dead;
                    return;
                }
                if (Timer.Total - Timer.Remaining == 14.0f && System.SkeletonDoodad is { } skeleton)
                {
                    var at = Movement.Fine.Moving ? MapGrid.Of(Movement.Fine.CurrentPos) : MapGrid.Of(Movement.World.Grid.CenterOf(Movement.Cell));
                    var doodads = System.World.System<DoodadSystem>();
                    if (doodads.At(at) is null) doodads.Add(skeleton, at, AddReason.Spawned);
                }
                break;
            case SettlerStates.GoingHome:
                if (!LeaveMap.Update()) return;
                var home = System.FindHome(this, HomeSearchSite.Arrived, Cell, -2, HomeSearch.ByDistance);
                if (home.Found && HexGrid.Distance(home.Anchor, Cell) < 2) State = SettlerStates.Entered;
                else StartDying();
                break;
            case SettlerStates.LeavingBuilding:
                if (LeaveBuilding.Update()) State = SettlerStates.Ready;
                break;
        }
    }

    /// <summary>
    /// The home list of the settler's type: barracks for soldiers, depots for the others.
    /// </summary>
    public HomeList HomeListOf => SettlerType == SettlerType.Soldier ? HomeList.Casern : HomeList.Depot;

    /// <summary>
    /// <c>Settler::StartDying</c> S 00656760: state 5; a running timer is reset; a busy movement is aborted; the timer starts
    /// kind 6 for <c>cfg SettlerDyingTime</c> ticks.
    /// </summary>
    public void StartDying()
    {
        float remaining = Timer.Remaining;
        State = SettlerStates.Dying;
        if (0f < remaining) Timer.Reset();
        if (Movement.IsBusy) Movement.Abort();
        Timer.Start(ActionKinds.Dying, System.Config.SettlerDyingTime);
    }

    /// <summary>
    /// Kills the settler through the original's dying path (a remake addition for mods: the original kills only soldiers, by
    /// their life points, and stranded settlers): its links released as on that settler's own way to death
    /// (<see cref="ReleaseBeforeDying"/>), then <see cref="StartDying"/> S 00656760: the dying state, the skeleton doodad 14 ticks
    /// in (<c>Settler::UpdateBase</c> S 00656ec0), erased as <see cref="RemoveReason.Died"/> when the timer has run out, its
    /// destructors releasing the rest (a carried package is lost, S 0065afb0). False, and nothing done, for a settler that is
    /// dying or dead already.
    /// </summary>
    public bool Kill()
    {
        if (IsDying) return false;
        ReleaseBeforeDying();
        StartDying();
        return true;
    }

    /// <summary>
    /// The settler is dying (state 5, <see cref="StartDying"/>) or dead (state 6, erased in the next settler step).
    /// </summary>
    public bool IsDying => State is SettlerStates.Dying or SettlerStates.Dead;

    /// <summary>
    /// What <see cref="Kill"/> releases before the dying state: the links, as a stranded settler releases them
    /// (<c>StopAndSetState3</c> S 00656740, virtual slot 14).
    /// </summary>
    protected virtual void ReleaseBeforeDying() => ReleaseLinks();

    /// <summary>
    /// <c>Settler::StopAndSetState3</c> S 00656740, "lose the job": release the links (virtual slot 14), state 3, start
    /// <c>LeaveMap</c>.
    /// </summary>
    public void StopAndSetState3()
    {
        ReleaseLinks();
        State = SettlerStates.GoingHome;
        LeaveMap.Start();
    }

    /// <summary>
    /// <c>Settler::SetStateAndStartMovie</c> S 00656670: the state is written first, then the movie starts; the state stays
    /// written when the start fails.
    /// </summary>
    public bool SetStateAndStartMovie(Movie movie, int newState)
    {
        State = newState;
        return movie.Start();
    }

    /// <summary>
    /// <c>SetStateAndStartMovieArg10</c> / <c>Arg14</c>: the same with a movie that takes a target.
    /// </summary>
    public bool SetStateAndStartMovie<T>(IArgMovie<T> movie, T arg, int newState)
    {
        State = newState;
        return movie.Start(arg);
    }

    /// <summary>
    /// <c>Settler::ClearLookAtPos</c>.
    /// </summary>
    public void ClearLookAt() => LookAt = MapPos.None;

    // ── the virtual slots (settlers-jobs.md §2.3) ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Slot 1 (S 006567d0): may queue at the flag at the route target: the ship reference is valid. No class overrides it.
    /// </summary>
    public bool MayQueueAtRouteTarget => Ship.IsValid;

    /// <summary>
    /// Slot 8: called with the building when <c>EnterBuilding</c> completes; a no-op except for soldiers.
    /// </summary>
    public virtual void OnEnteredBuilding(EntityId building) { }

    /// <summary>
    /// Slot 9: "has not arrived yet" (<c>NVillage::Workers::HasArrivedWorker</c> S 0055b4d0).
    /// </summary>
    public abstract bool HasNotArrived { get; }

    float ISettlerView.WorkProgress => this is Worker worker ? worker.WorkProgress : 0f;

    /// <summary>
    /// Slot 10: in a work cycle.
    /// </summary>
    public virtual bool IsInWorkCycle => false;

    /// <summary>
    /// Slot 11: the target cell of "go to the working place" (a flag's cell); <see cref="MapPos.None"/> when the class has
    /// none (the NPC's static (−1, −1), S 0065dd40).
    /// </summary>
    public virtual MapPos WorkingPlaceCell => MapPos.None;

    /// <summary>
    /// The class's own destructor, the first step of the settler's destruction (S 006568b0 runs the class dtor before the
    /// base's): the carrier's jobs (<c>Carrier::dtor</c> S 0065afb0), the soldier's (<c>Soldier::dtor</c> S 0065a4e0), the
    /// builder's ship link (<c>Constructor::dtor</c> S 0065e600); nothing for the others. The base's part follows (the carried
    /// package discarded, the home, workplace and flag-queue links released).
    /// </summary>
    internal virtual void DestroyClass() { }

    /// <summary>
    /// Slot 14: release the links before going home (empty for the base, Constructor and NPC, S 005657b0).
    /// </summary>
    protected virtual void ReleaseLinks() { }

    /// <summary>
    /// The kernel's view of slot 11, for the street walk movies.
    /// </summary>
    public GridCell WorkingPlaceGridCell() => MapGrid.Of(WorkingPlaceCell);

    public override string ToString() => $"{SettlerType} {Id} ({Profession.Key}) at {Cell}, state {State}";
}

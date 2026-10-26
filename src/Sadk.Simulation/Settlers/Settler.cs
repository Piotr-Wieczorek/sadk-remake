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
        Movement.PathChanged = _ => system.Emit(new SettlerPathChanged(Id));
        Movement.Streets = system.StreetsOf(player);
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
    public MapPos LookAt { get; set; } = MapPos.None;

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
                var home = System.Homes?.FindNearest(Player, Cell, HomeListOf, -2, HomeSearch.ByDistance) ?? HomeBuilding.None;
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
    /// Slot 14: release the links before going home (empty for the base, Constructor and NPC, S 005657b0).
    /// </summary>
    protected virtual void ReleaseLinks() { }

    /// <summary>
    /// The kernel's view of slot 11, for the street walk movies.
    /// </summary>
    internal GridCell WorkingPlaceGridCell() => MapGrid.Of(WorkingPlaceCell);

    // ── checksum and state ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The settler's virtual slot 6 (<c>StoreUntagged</c>), the data the checksum compares: the class part (the class's
    /// <c>Store</c> fields without the section tag), then <see cref="WriteBaseUntagged"/>.
    /// </summary>
    public virtual void WriteUntagged(ChecksumWriter w) => WriteBaseUntagged(w);

    /// <summary>
    /// <c>Settler::StoreUntagged</c> S 00656b90: unique id; package reference; the movement tail
    /// (<c>SettlerMovement::StoreUntagged</c> S 006579e0: wait flag and ship references, <c>WaitForShip</c> (its step; its
    /// sub-movies store nothing), <c>ReturnToLogicGrid</c> (nothing), parking cell, parking spot, flag wait state and ticks,
    /// street stop distance); profession id; state; home reference; ship reference; look-at cell. The action timer and the
    /// base movement are not in it.
    /// </summary>
    protected void WriteBaseUntagged(ChecksumWriter w)
    {
        var m = Movement;
        w.Int64(Id.Value);
        w.Int64(Package.Value);
        w.Int64(m.WaitFlag);
        w.Int64(m.Ship);
        w.Int32(m.WaitForShipStep);
        w.Int32(m.ParkingCell.X); w.Int32(m.ParkingCell.Y);
        w.Int32(m.ParkingSpot.X); w.Int32(m.ParkingSpot.Y);
        w.Int32(m.FlagWaitState);
        w.Int32(m.FlagWaitTicks);
        w.UInt32((uint)m.StreetStopDistance);
        w.Int32(ProfessionId);
        w.Int32(State);
        w.Int64(Home.Value);
        w.Int64(Ship.Value);
        w.Int32(LookAt.X); w.Int32(LookAt.Y);
    }

    /// <summary>
    /// The whole state for the state hash: the checksum data, then what the checksum leaves out (the action timer, the
    /// movement with its interpolator, movers and paths, the base movies' steps).
    /// </summary>
    public virtual void WriteState(ChecksumWriter w)
    {
        WriteUntagged(w);
        w.Int32(Timer.Kind); w.Single(Timer.Remaining); w.Single(Timer.Total);
        var m = Movement;
        w.Single(m.Interpolator.Progress); w.Single(m.Interpolator.CarryOver); w.Single(m.Interpolator.StepRate);
        w.Int32(m.Cell.X); w.Int32(m.Cell.Y); w.Int32(m.FinePos.X); w.Int32(m.FinePos.Y);
        w.Int32(m.StopDistance); w.Bool(m.HoldStep); w.Bool(m.Fine.Moving);
        w.Int32(m.Rough.CurrentCell.X); w.Int32(m.Rough.CurrentCell.Y);
        w.Int32(m.Rough.RequestedCell.X); w.Int32(m.Rough.RequestedCell.Y);
        w.Int32((int)m.Rough.Path.Mode); w.Bool(m.Rough.Path.Free.AstarMode);
        w.Int32(m.Rough.Path.Free.Index);
        foreach (var c in m.Rough.Path.Free.Cells) { w.Int32(c.X); w.Int32(c.Y); }
        w.Int32(m.Fine.CurrentPos.X); w.Int32(m.Fine.CurrentPos.Y);
        w.Int32(m.Fine.RequestedPos.X); w.Int32(m.Fine.RequestedPos.Y);
        w.Int32(m.Fine.Path.Index);
        w.Int32(m.RouteTarget.X); w.Int32(m.RouteTarget.Y); w.Int32(m.StreetMode); w.Bool(m.RouteEndRequested);
        w.Int32(LeaveMap.CurrentStep); w.Int32(LeaveMap.StrayRetries); w.Int32(LeaveBuilding.CurrentStep); w.Int32(MoveToShipStep);
    }

    public override string ToString() => $"{SettlerType} {Id} ({Profession.Key}) at {Cell}, state {State}";
}

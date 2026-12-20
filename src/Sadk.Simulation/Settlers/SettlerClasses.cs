using Sadk.Engine;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// <c>NSettlers::Worker</c> (0x480, ctor S 0065d080, vftable 007f84dc; settlers-jobs.md §2.6, §3.5). <c>Worker::Update</c>
/// S 0065d7f0: base update; nothing more unless active; an invalid workplace → home; state 1 starts
/// <c>GoToWorkingPlace</c> (state 4; failure → home); state 4 finished on the workplace's work cell → <c>lastWorkTick</c>
/// and <c>ChooseNextWork</c>, finished elsewhere → home; every other state is the job's (<see cref="IWorkerJobs"/>).
/// </summary>
[ModApi(Since = "0.4")]
public partial class Worker : Settler
{
    /// <summary>
    /// A settler of a class derived from this one, made by its settler class (<see cref="ISettlerClass.Create"/>) with what the
    /// system passes.
    /// </summary>
    protected Worker(SettlerInit init) : this(init.System, init.Id, init.Player, init.Profession, init.Cell)
    {
    }

    internal Worker(SettlerSystem system, EntityId id, int player, RegistryEntry profession, MapPos cell)
        : base(system, id, player, profession, cell)
    {
        var walk = new MoveToStreetPosition(this, WorkingPlaceGridCell);
        GoToWorkingPlace = new GoToWorkingPlace(this, walk, new EnterBuilding(this, system.Buildings));
    }

    public override SettlerType SettlerType => SettlerType.Worker;

    /// <summary>
    /// <c>+0x120</c>: the workplace (<c>ReferenceBuilding</c>), set by the order system's link; none = no job. A change marks
    /// the worker and both workplaces for the presentation (<see cref="Settler.DrawnStateChanged"/>).
    /// </summary>
    public EntityId WorkplaceBuilding
    {
        get => workplaceBuilding;
        set
        {
            if (workplaceBuilding == value) return;
            System.MarkBuildingRenderInputs(workplaceBuilding);
            workplaceBuilding = value;
            DrawnStateChanged();
        }
    }

    EntityId workplaceBuilding = EntityId.None;

    /// <summary>
    /// The worker's workplace draws its arrival (its occupation, <see cref="Core.Game.Village.VillageSystem.IsOccupied"/>, reads
    /// <see cref="HasNotArrived"/>): a change of the worker marks it too.
    /// </summary>
    internal override void DrawnStateChanged()
    {
        base.DrawnStateChanged();
        System.MarkBuildingRenderInputs(workplaceBuilding);
    }

    public override EntityId Workplace => WorkplaceBuilding;

    /// <summary>
    /// <c>+0x450</c>: the logic tick of the last finished work step (unsigned).
    /// </summary>
    public uint LastWorkTick { get; set; }

    /// <summary>
    /// <c>+0x140</c>.
    /// </summary>
    public GoToWorkingPlace GoToWorkingPlace { get; }

    /// <summary>
    /// The job movies after <c>GoToWorkingPlace</c> (S 0065d080), made by the worker jobs (<see cref="IWorkerJobs"/>) at the
    /// first update that needs them.
    /// </summary>
    public WorkerMovies? Movies { get; internal set; }

    public override MapPos WorkingPlaceCell => System.WorkerJobs?.WorkplaceFlagCell(this) ?? MapPos.None;

    /// <summary>
    /// Slot 9, S 0065c7b0: state 0, 1, 3 or 4.
    /// </summary>
    public override bool HasNotArrived => State is SettlerStates.LeavingBuilding or SettlerStates.Ready or SettlerStates.GoingHome
        or SettlerStates.GoToWorkingPlace;

    /// <summary>
    /// <c>Worker::IsInWorkCycle</c> S 0065c7d0: state 0x1d, 0x1e, 0x20, 0x21, 0x24 or 0x35.
    /// </summary>
    public override bool IsInWorkCycle => State is SettlerStates.Work or SettlerStates.SecondWork or SettlerStates.BringGoodHome
        or SettlerStates.ReturnHome or SettlerStates.ReleaseProduct or SettlerStates.BringGoodOut;

    /// <summary>
    /// <c>Worker::IsAwayFromWorkplace</c> S 0065cd70: in a work cycle (<see cref="IsInWorkCycle"/>, vtable slot 10) and
    /// walking (<c>SettlerMovement::IsBusy</c>), or standing on another cell than the workplace's work cell
    /// (<c>building +0xf8/+0xfc</c>). Read only by the presentation: the building's work animation plays while it is false
    /// (<c>CharacterWorker::UpdateWorkplaceWork</c> S 006c88c0). The original reads the workplace without a test; without one
    /// the work cell is none here, so the worker counts as away.
    /// </summary>
    public bool IsAwayFromWorkplace =>
        (IsInWorkCycle && Movement.IsBusy) || System.WorkerJobs is not { } jobs || Cell != jobs.WorkCell(this);

    protected override void ReleaseLinks() => System.WorkerJobs?.ReleaseLinks(this);

    protected override void UpdateClass()
    {
        if (!SettlerStates.IsActive(State)) return;
        if (!WorkplaceBuilding.IsValid)
        {
            StepJob = null;
            StopAndSetState3();
            return;
        }
        switch (State)
        {
            case SettlerStates.Ready:
                if (!SetStateAndStartMovie(GoToWorkingPlace, SettlerStates.GoToWorkingPlace)) StopAndSetState3();
                return;
            case SettlerStates.GoToWorkingPlace:
                if (!GoToWorkingPlace.Update()) return;
                if (System.WorkerJobs is { } jobs && Cell == jobs.WorkCell(this))
                {
                    LastWorkTick = unchecked((uint)System.World.Tick);
                    jobs.ChooseNextWork(this);
                }
                else StopAndSetState3();
                return;
            default:
                System.WorkerJobs?.Update(this);
                return;
        }
    }
}

/// <summary>
/// <c>NSettlers::Carrier</c> (0x200, ctor S 0065ab20, vftable 007f847c; settlers-jobs.md §2.7, §3.6). <c>Carrier::Update</c>
/// S 0065b710: base update; nothing more unless active; not yet on a street → the drop-off after its spawn (S 0065ad70);
/// on a valid street → the street transport (S 0065b200); else home. Without a deliverable package the drop-off is: state 1
/// → its <c>LeaveBuilding</c> (0x11); 0x11 finished → home.
/// </summary>
[ModApi(Since = "0.4")]
public partial class Carrier : Settler
{
    /// <summary>
    /// A settler of a class derived from this one, made by its settler class (<see cref="ISettlerClass.Create"/>) with what the
    /// system passes.
    /// </summary>
    protected Carrier(SettlerInit init) : this(init.System, init.Id, init.Player, init.Profession, init.Cell)
    {
    }

    internal Carrier(SettlerSystem system, EntityId id, int player, RegistryEntry profession, MapPos cell)
        : base(system, id, player, profession, cell)
    {
        OwnLeaveBuilding = new LeaveBuilding(this, system.Flags);
    }

    public override SettlerType SettlerType => SettlerType.Carrier;

    /// <summary>
    /// <c>+0x1b8</c>: 1 from the constructor, 0 once assigned to a street (<c>Carrier::AssignToStreet</c> S 0065b150).
    /// </summary>
    public bool NotYetOnStreet { get; set; } = true;

    /// <summary>
    /// The street the carrier serves (<c>SettlerMovement +0xa0</c>).
    /// </summary>
    public EntityId Street
    {
        get => new(Movement.Rough.Path.Street.CurrentStreet);
        set
        {
            if (Movement.Rough.Path.Street.CurrentStreet == value.Value) return;
            Movement.Rough.Path.Street.CurrentStreet = value.Value;
            DrawnStateChanged();
        }
    }

    public override EntityId Workplace => Street;

    /// <summary>
    /// <c>+0x1e0</c>: the package reserved for an exchange at a full flag.
    /// </summary>
    public EntityId ReservedPackage { get; set; } = EntityId.None;

    /// <summary>
    /// <c>+0x1c0</c>: the building that sent the carrier out with a package (<c>SpawnCarrierWithPackage</c>).
    /// </summary>
    public EntityId SendingBuilding { get; set; } = EntityId.None;

    /// <summary>
    /// <c>+0x11c</c>: the carrier's own <c>LeaveBuilding</c> (states 0x11 and 0x15).
    /// </summary>
    public LeaveBuilding OwnLeaveBuilding { get; }

    public override MapPos WorkingPlaceCell => System.CarrierJobs?.WaitingCell(this) ?? MapPos.None;

    /// <summary>
    /// Slot 9, S 0065a7e0: state 0, 1, 3 or 0x11.
    /// </summary>
    public override bool HasNotArrived => State is SettlerStates.LeavingBuilding or SettlerStates.Ready or SettlerStates.GoingHome
        or SettlerStates.CarrierLeaveBuilding;

    /// <summary>
    /// <c>Carrier::IsInWorkCycle</c> S 0065a800: state 0x12..0x15 or 0x17..0x1a.
    /// </summary>
    public override bool IsInWorkCycle => State is SettlerStates.ToPackageTargetOrNpcWalk
        or SettlerStates.CarrierEnterOrReturnFromIdle or SettlerStates.CarrierDeliver or SettlerStates.CarrierLeaveAfterDelivery
        or SettlerStates.CarrierToPackageFlag or SettlerStates.CarrierPickup or SettlerStates.CarrierPutDown
        or SettlerStates.CarrierStepBackOrNpcFineWalk;

    protected override void ReleaseLinks() => System.CarrierJobs?.ReleaseLinks(this);

    // Carrier::dtor S 0065afb0: the carrier jobs
    internal override void DestroyClass() => System.CarrierJobs?.Destroyed(this);

    bool HoldsDeliverablePackage => System.CarrierJobs?.HoldsDeliverablePackage(this) ?? false;

    protected override void UpdateClass()
    {
        if (!SettlerStates.IsActive(State)) return;
        if (NotYetOnStreet) UpdateDropOffAfterSpawn();
        else if (Street.IsValid && System.CarrierJobs is { } jobs) jobs.UpdateStreetTransport(this);
        else StopAndSetState3();
    }

    // Carrier::UpdateDropOffAfterSpawn S 0065ad70 (settlers-jobs.md §3.6.1), the parts without a package
    void UpdateDropOffAfterSpawn()
    {
        switch (State)
        {
            case SettlerStates.Ready when !HoldsDeliverablePackage:
                SetStateAndStartMovie(OwnLeaveBuilding, SettlerStates.CarrierLeaveBuilding);
                return;
            case SettlerStates.CarrierLeaveBuilding when !HoldsDeliverablePackage:
                if (OwnLeaveBuilding.Update()) StopAndSetState3();
                return;
            default:
                System.CarrierJobs?.UpdateDropOff(this);
                return;
        }
    }
}

/// <summary>
/// <c>NSettlers::Constructor</c> (0x208, S 0065e470, vftable 007f8594; settlers-jobs.md §2.8, §3.9).
/// <c>Constructor::Update</c> S 0065ea20: base update; nothing more unless active; a valid site → the building or ship
/// routine (<see cref="IConstructorJobs"/>); no site → leave a linked ship, home.
/// </summary>
[ModApi(Since = "0.4")]
public partial class Constructor : Settler
{
    /// <summary>
    /// A settler of a class derived from this one, made by its settler class (<see cref="ISettlerClass.Create"/>) with what the
    /// system passes.
    /// </summary>
    protected Constructor(SettlerInit init) : this(init.System, init.Id, init.Player, init.Profession, init.Cell)
    {
    }

    internal Constructor(SettlerSystem system, EntityId id, int player, RegistryEntry profession, MapPos cell)
        : base(system, id, player, profession, cell) { }

    public override SettlerType SettlerType => SettlerType.Constructor;

    /// <summary>
    /// <c>+0x188</c>: the construction site. A change marks the builder for the presentation (<see cref="Settler.DrawnStateChanged"/>).
    /// </summary>
    public EntityId Site
    {
        get => site;
        set
        {
            if (site == value) return;
            site = value;
            DrawnStateChanged();
        }
    }

    EntityId site = EntityId.None;

    /// <summary>
    /// <c>+0x120</c>: the ship being built. A change marks the builder as <see cref="Site"/> does.
    /// </summary>
    public EntityId ConstructionShip
    {
        get => constructionShip;
        set
        {
            if (constructionShip == value) return;
            constructionShip = value;
            DrawnStateChanged();
        }
    }

    EntityId constructionShip = EntityId.None;

    /// <summary>
    /// <c>+0x140</c> <c>GoToConstructionPlace</c> and <c>+0x15c</c> <c>ConstructBuilding</c> (S 0065e470), made by the
    /// constructor jobs (<see cref="IConstructorJobs"/>) at the first update that needs them.
    /// </summary>
    public BuilderMovies? Movies { get; internal set; }

    public override EntityId Workplace => Site;

    // Constructor::dtor S 0065e600: the ship link (the site link is the village's, released with the base's part)
    internal override void DestroyClass()
    {
        if (ConstructionShip.IsValid) System.UnlinkShipConstructor(this);
    }

    public override MapPos WorkingPlaceCell => System.ConstructorJobs?.SiteFlagCell(this) ?? MapPos.None;

    /// <summary>
    /// Slot 9, S 0065c7b0: state 0, 1, 3 or 4.
    /// </summary>
    public override bool HasNotArrived => State is SettlerStates.LeavingBuilding or SettlerStates.Ready or SettlerStates.GoingHome
        or SettlerStates.GoToWorkingPlace;

    protected override void UpdateClass()
    {
        if (!SettlerStates.IsActive(State)) return;
        if (Site.IsValid && System.ConstructorJobs is { } jobs)
        {
            jobs.Update(this);
            return;
        }
        // Constructor::Update S 0065ea20 without a site: a valid ship reference unlinked (NavyLink_UnlinkShipConstructor
        // S 0053c360, the ship's side too), then home
        if (ConstructionShip.IsValid) System.UnlinkShipConstructor(this);
        StopAndSetState3();
    }
}

/// <summary>
/// <c>NSettlers::Specialist</c> (0x1b0, vftable 007f8604; settlers-jobs.md §2.8, §3.10). <c>Specialist::Update</c>
/// S 0065eec0: base update; nothing more unless active; an invalid target flag → home; state 1 street-walks to the flag
/// (8; failure → home); state 8 finished on the flag's cell → <c>GoDigging</c> (10; failure → home), elsewhere → home;
/// states 10 and 11 are the job's.
/// </summary>
[ModApi(Since = "0.4")]
public partial class Specialist : Settler
{
    readonly MoveToStreetPosition moveToWorkingPlace;

    /// <summary>
    /// A settler of a class derived from this one, made by its settler class (<see cref="ISettlerClass.Create"/>) with what the
    /// system passes.
    /// </summary>
    protected Specialist(SettlerInit init) : this(init.System, init.Id, init.Player, init.Profession, init.Cell)
    {
    }

    internal Specialist(SettlerSystem system, EntityId id, int player, RegistryEntry profession, MapPos cell)
        : base(system, id, player, profession, cell)
    {
        moveToWorkingPlace = new MoveToStreetPosition(this, WorkingPlaceGridCell);
    }

    public override SettlerType SettlerType => SettlerType.Specialist;

    /// <summary>
    /// <c>ReturnToWorkingPosition</c> and <c>GoDigging</c> (DiggingJobs.cs), made by the specialist jobs at the first update
    /// that needs them.
    /// </summary>
    public SpecialistMovies? Movies { get; internal set; }

    /// <summary>
    /// <c>+0x138</c>: the flag it was sent to.
    /// </summary>
    public EntityId TargetFlag { get; set; } = EntityId.None;

    public override EntityId Workplace => TargetFlag;

    public override MapPos WorkingPlaceCell => System.SpecialistJobs?.TargetFlagCell(this) ?? MapPos.None;

    /// <summary>
    /// Slot 9, S 0065eae0: state 0, 1, 3 or 8.
    /// </summary>
    public override bool HasNotArrived => State is SettlerStates.LeavingBuilding or SettlerStates.Ready or SettlerStates.GoingHome
        or SettlerStates.SpecialistToFlag;

    /// <summary>
    /// Slot 10, S 0065eb00: state 10 or 11.
    /// </summary>
    public override bool IsInWorkCycle => State is SettlerStates.SpecialistDigging or SettlerStates.SpecialistReturn;

    protected override void ReleaseLinks() => System.SpecialistJobs?.ReleaseLinks(this);

    protected override void UpdateClass()
    {
        if (!SettlerStates.IsActive(State)) return;
        if (!TargetFlag.IsValid)
        {
            StopAndSetState3();
            return;
        }
        switch (State)
        {
            case SettlerStates.Ready:
                if (!SetStateAndStartMovie(moveToWorkingPlace, SettlerStates.SpecialistToFlag)) StopAndSetState3();
                return;
            case SettlerStates.SpecialistToFlag:
                if (!moveToWorkingPlace.Update()) return;
                if (Cell != WorkingPlaceCell || System.SpecialistJobs?.StartDigging(this) != true) StopAndSetState3();
                return;
            default:
                System.SpecialistJobs?.Update(this);
                return;
        }
    }
}

/// <summary>
/// <c>NSettlers::NPC</c> (0x148, vftable 007f8544; settlers-jobs.md §2.8, §3.10): a figure of the map scripts, moved by
/// <c>se_moveNPCTo</c> (<see cref="SetMoveTargetCell"/>) and <c>se_moveNPCToFine</c> (<see cref="SetMoveTargetFinePos"/>).
/// <c>NPC::Update</c> S 0065ddf0 (read 2026-10-16): base update; nothing more unless active;
/// <list type="table">
/// <item><term>1</term><description>→ 0x29</description></item>
/// <item><term>0x29</term><description>a cell target: when the movement stops centred on a cell, <c>MoveToPosition</c> (0x12),
/// else <c>ReturnToLogicGrid</c> (0x2f); a failed start clears the target and stays in 0x29. No cell target: a fine target
/// inside the vertex grid (<c>MapPos_IsInBounds</c> S 00542f50) → <c>MoveToFinePosition</c> (0x1a); a failed start clears
/// it</description></item>
/// <item><term>0x1a</term><description>finished → the fine target cleared, 0x29</description></item>
/// <item><term>0x2f</term><description>finished → 0x29, and the 0x12 rule runs in the same call (the case falls
/// through)</description></item>
/// <item><term>0x12</term><description><c>MoveToPosition</c> finished → the cell target cleared, 0x29</description></item>
/// </list>
/// So an NPC that was not centred when its target was set re-centres and stays (§3.10).
/// </summary>
[ModApi]
public partial class Npc : Settler
{
    readonly MoveToPosition moveToPosition;
    readonly ReturnToLogicGrid returnToLogicGrid;
    readonly MoveToFinePosition moveToFinePosition;

    /// <summary>
    /// A settler of a class derived from this one, made by its settler class (<see cref="ISettlerClass.Create"/>) with what the
    /// system passes.
    /// </summary>
    protected Npc(SettlerInit init) : this(init.System, init.Id, init.Player, init.Profession, init.Cell)
    {
    }

    internal Npc(SettlerSystem system, EntityId id, int player, RegistryEntry profession, MapPos cell)
        : base(system, id, player, profession, cell)
    {
        moveToPosition = new MoveToPosition(this);
        returnToLogicGrid = new ReturnToLogicGrid(this);
        moveToFinePosition = new MoveToFinePosition(this);
    }

    public override SettlerType SettlerType => SettlerType.Npc;

    /// <summary>
    /// <c>+0x11c</c>: the cell target, (−1, −1) none.
    /// </summary>
    public MapPos TargetCell { get; private set; } = MapPos.None;

    /// <summary>
    /// <c>+0x124</c>: the fine target, (−1, −1) none.
    /// </summary>
    public FinePos TargetFine { get; private set; } = new(-1, -1);

    /// <summary>
    /// <c>+0x144</c>: 0 in the constructor; not read by the update.
    /// </summary>
    public bool ActiveFlag { get; set; }

    /// <summary>
    /// Slot 9, S 0065dc40: state 0, 1 or 3.
    /// </summary>
    public override bool HasNotArrived => State is SettlerStates.LeavingBuilding or SettlerStates.Ready or SettlerStates.GoingHome;

    /// <summary>
    /// <c>NPC::SetMoveTargetCell</c> S 0065df90 (<c>se_moveNPCTo</c>): a look-at cell is cleared, a busy movement finishes its
    /// step and stops (<c>holdStep</c>), the target is stored.
    /// </summary>
    public void SetMoveTargetCell(MapPos cell)
    {
        if (LookAt.X != -1) ClearLookAt();
        if (Movement.IsBusy) Movement.HoldStep = true;
        TargetCell = cell;
    }

    /// <summary>
    /// <c>NPC::SetMoveTargetFinePos</c> S 0065dfd0 (<c>se_moveNPCToFine</c>): as <see cref="SetMoveTargetCell"/> for a fine
    /// position.
    /// </summary>
    public void SetMoveTargetFinePos(FinePos pos)
    {
        if (LookAt.X != -1) ClearLookAt();
        if (Movement.IsBusy) Movement.HoldStep = true;
        TargetFine = pos;
    }

    protected override void UpdateClass()
    {
        if (!SettlerStates.IsActive(State)) return;
        var map = System.World.System<MapSystem>();
        switch (State)
        {
            case SettlerStates.Ready:
                State = SettlerStates.NpcIdle;
                return;
            case SettlerStates.CarrierStepBackOrNpcFineWalk:
                if (moveToFinePosition.Update())
                {
                    TargetFine = new FinePos(-1, -1);
                    State = SettlerStates.NpcIdle;
                }
                return;
            case SettlerStates.NpcIdle:
                if (TargetCell.X == -1)
                {
                    if (map.InVertexGrid(TargetFine)
                        && !SetStateAndStartMovie(moveToFinePosition, MapGrid.Of(TargetFine), SettlerStates.CarrierStepBackOrNpcFineWalk))
                    {
                        TargetFine = new FinePos(-1, -1);
                        State = SettlerStates.NpcIdle;
                    }
                    return;
                }
                bool started = Movement.StopAndIsCellCentered()
                    ? SetStateAndStartMovie(moveToPosition, MapGrid.Of(TargetCell), SettlerStates.ToPackageTargetOrNpcWalk)
                    : SetStateAndStartMovie(returnToLogicGrid, SettlerStates.NpcReturnToGrid);
                if (!started)
                {
                    TargetCell = MapPos.None;
                    State = SettlerStates.NpcIdle;
                }
                return;
            case SettlerStates.NpcReturnToGrid:
                if (returnToLogicGrid.Update()) State = SettlerStates.NpcIdle;
                goto case SettlerStates.ToPackageTargetOrNpcWalk;
            case SettlerStates.ToPackageTargetOrNpcWalk:
                if (moveToPosition.Update())
                {
                    TargetCell = MapPos.None;
                    State = SettlerStates.NpcIdle;
                }
                return;
        }
    }
}

/// <summary>
/// <c>NSettlers::Soldier</c> as a settler (0x398, vftable 007f842c; settlers-jobs.md §2.3, §3.4; military.md §3.5.1).
/// <c>Soldier::Update</c> S 006594a0: after the base update a soldier that is not active goes from state 3 to 0x26 when it is
/// aboard its ship; otherwise, in this order: the exploration of radius 2 around the cell it left (while moving), death
/// without life points, the regeneration, the "no job" rule (a state other than 1, 0x11 and 7 with no ship, building, order
/// building or fight goes home), then the state switch, which the military runs (<see cref="ISoldierJobs"/>). On a stray walk
/// home it loses one life point per walk (<c>LeaveMap</c>). The military fields are in <c>Military/Soldier.Military.cs</c>.
/// </summary>
public partial class Soldier : Settler
{
    /// <summary>
    /// A settler of a class derived from this one, made by its settler class (<see cref="ISettlerClass.Create"/>) with what the
    /// system passes.
    /// </summary>
    protected Soldier(SettlerInit init) : this(init.System, init.Id, init.Player, init.Profession, init.Cell)
    {
    }

    internal Soldier(SettlerSystem system, EntityId id, int player, RegistryEntry profession, MapPos cell)
        : base(system, id, player, profession, cell)
    {
        OwnLeaveBuilding = new LeaveBuilding(this, system.Flags);
        HitPoints = (profession.Definition as GoodDef)?.Soldier.Health ?? 0;
        FightState.Changed = DrawnStateChanged;
    }

    public override SettlerType SettlerType => SettlerType.Soldier;

    /// <summary>
    /// <c>+0x1ec</c> (<c>Livepoints +0x0c</c>): the life points, the profession's <c>gp_setHealth</c> at the start.
    /// </summary>
    [ModApi]
    public int HitPoints { get; set; }

    /// <summary>
    /// <c>+0x1c0</c>: the military building it belongs to. A change marks the soldier and both buildings for the presentation
    /// (<see cref="Settler.DrawnStateChanged"/>).
    /// </summary>
    public EntityId Building
    {
        get => building;
        set
        {
            if (building == value) return;
            System.MarkBuildingRenderInputs(building);
            building = value;
            DrawnStateChanged();
        }
    }

    EntityId building = EntityId.None;

    /// <summary>
    /// The soldier's building draws its presence (its occupation, <see cref="Core.Game.Village.VillageSystem.IsOccupied"/>, and the
    /// military flag's count read whether it stands at the entrance, idle and outside a fight): a change of the soldier, its
    /// movement or its fight state marks the building too.
    /// </summary>
    internal override void DrawnStateChanged()
    {
        base.DrawnStateChanged();
        System.MarkBuildingRenderInputs(building);
    }

    public override EntityId Workplace => Building;

    /// <summary>
    /// <c>+0x144</c>: the soldier's own <c>LeaveBuilding</c>.
    /// </summary>
    public LeaveBuilding OwnLeaveBuilding { get; }

    /// <summary>
    /// Slot 9, S 00658830: state 0, 1, 3, 4, 0x11 or 0x26.
    /// </summary>
    public override bool HasNotArrived => State is SettlerStates.LeavingBuilding or SettlerStates.Ready or SettlerStates.GoingHome
        or SettlerStates.GoToWorkingPlace or SettlerStates.CarrierLeaveBuilding or MilitarySystem.States.ShipArrived;

    /// <summary>
    /// <c>Livepoints::Damage</c> S 0065dc20: the points subtracted (a negative amount restores), unless the cinematic flag
    /// (<c>GameSystem+0xec</c>) is set.
    /// </summary>
    public void Damage(int points)
    {
        if (System.SoldierJobs?.CinematicActive == true) return;
        HitPoints -= points;
    }

    /// <summary>
    /// <c>Soldier::TryCompleteOrderAtCurrentPos</c>: false without the military.
    /// </summary>
    public bool TryCompleteOrderAtCurrentPos() => System.SoldierJobs?.TryCompleteOrderAtCurrentPos(this) ?? false;

    protected override void ReleaseLinks() => System.SoldierJobs?.ReleaseLinks(this);

    // Soldier::dtor S 0065a4e0: the soldier jobs
    internal override void DestroyClass() => System.SoldierJobs?.Destroyed(this);

    // the soldier's own way to death (Soldier::Update S 0065a130 below 1 life point): its home and projectiles go first
    protected override void ReleaseBeforeDying() => System.SoldierJobs?.ReleaseHomeAndProjectiles(this);

    protected override void UpdateClass()
    {
        var previous = TakePreviousCell();
        if (!SettlerStates.IsActive(State))
        {
            if (State == SettlerStates.GoingHome && Ship.IsValid && Movement.IsAboard) State = MilitarySystem.States.ShipArrived;
            return;
        }
        var jobs = System.SoldierJobs;
        jobs?.Explore(this, previous);
        if (HitPoints < 1)
        {
            jobs?.ReleaseHomeAndProjectiles(this);
            StartDying();
            return;
        }
        jobs?.UpdateRegeneration(this);
        bool linked = Ship.IsValid || (jobs?.HasLinks(this) ?? false);
        if (State is not (SettlerStates.Ready or SettlerStates.CarrierLeaveBuilding or SettlerStates.SoldierLeaveToFight) && !linked)
        {
            StopAndSetState3();
            return;
        }
        if (jobs is not null)
        {
            jobs.Update(this);
            return;
        }
        switch (State)
        {
            case SettlerStates.Ready when !Building.IsValid:
                SetStateAndStartMovie(OwnLeaveBuilding, SettlerStates.CarrierLeaveBuilding);
                return;
            case SettlerStates.CarrierLeaveBuilding:
                if (OwnLeaveBuilding.Update()) StopAndSetState3();
                return;
        }
    }
}

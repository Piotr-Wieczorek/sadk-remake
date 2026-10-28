using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Settlers.Kernels;
using Core.Game.Transport;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// The job movies of a carrier (<c>NSettlers::Carrier</c> ctor S 0065ab20, settlers-jobs.md §2.7) besides its own
/// <c>LeaveBuilding</c> (<see cref="Carrier.OwnLeaveBuilding"/>), in the order of <c>Carrier::Store</c>: <c>EnterBuilding</c>
/// (+0x13c), <c>Drop</c> (+0x148), <c>WaitForPackage</c> (+0x154), <c>MoveToStreetPosition</c> (+0x174),
/// <c>PutDownPackage</c> (+0x17c), <c>GoToPackageTarget</c> (+0x194), <c>Pickup</c> (+0x1a8). The transport makes them for each
/// carrier it runs; they draw no ids.
/// </summary>
public sealed partial class CarrierMovies
{
    internal CarrierMovies(Carrier c, TransportSystem t, IBuildingWorld buildings, HandlingTimes times)
    {
        EnterBuilding = new EnterBuilding(c, buildings);
        Drop = new Drop(c, t.Carry, times);
        WaitForPackage = new WaitForPackage(c, t);
        MoveToStreetPosition = new MoveToStreetPosition(c, c.WorkingPlaceGridCell);
        PutDownPackage = new PutDownPackage(c, t.Carry, times);
        GoToPackageTarget = new GoToPackageTarget(c, t);
        Pickup = new Pickup(c, t.Carry, times);
    }

    /// <summary>
    /// +0x13c: into the target building (state 0x13).
    /// </summary>
    public EnterBuilding EnterBuilding { get; }

    /// <summary>
    /// +0x148: a carrier sent out with a ware puts it on the flag (state 0x19 of the drop-off).
    /// </summary>
    public Drop Drop { get; }

    /// <summary>
    /// +0x154: waiting on the street for a package (state 0x16).
    /// </summary>
    public WaitForPackage WaitForPackage { get; }

    /// <summary>
    /// +0x174: the walk to the flag of the chosen package (state 0x17).
    /// </summary>
    public MoveToStreetPosition MoveToStreetPosition { get; }

    /// <summary>
    /// +0x17c: putting the package down on a flag (state 0x19).
    /// </summary>
    public PutDownPackage PutDownPackage { get; }

    /// <summary>
    /// +0x194: carrying the package to its next waypoint (state 0x12).
    /// </summary>
    public GoToPackageTarget GoToPackageTarget { get; }

    /// <summary>
    /// +0x1a8: picking up the chosen package (state 0x18).
    /// </summary>
    public Pickup Pickup { get; }

    /// <summary>
    /// The movies' steps in the order of <c>Carrier::Store</c>, the remake's canonical form (the original's movie records are
    /// not mapped field by field).
    /// </summary>
    public void Write(ChecksumWriter w)
    {
        w.Int32(EnterBuilding.State);
        w.Int32(Drop.Phase);
        w.Int32(WaitForPackage.CurrentStep);
        w.Int32(PutDownPackage.CurrentStep);
        w.Int32(PutDownPackage.Drop.Phase);
        w.Int32(GoToPackageTarget.CurrentStep);
        w.Int32(Pickup.Phase);
        w.Int32(Pickup.GoodId);
    }

    /// <summary>
    /// The carrier's movies in the order of <c>Carrier::Store</c> S 0065a840 after its own <c>LeaveBuilding</c>:
    /// <c>EnterBuilding</c>, <c>Drop</c>, <c>WaitForPackage</c>, <c>MoveToStreetPosition</c> (nothing),
    /// <c>PutDownPackage</c>, <c>GoToPackageTarget</c>, <c>Pickup</c>.
    /// </summary>
    internal void Save(SaveWriter w)
    {
        EnterBuilding.Save(w);
        Drop.Save(w);
        WaitForPackage.Save(w);
        PutDownPackage.Save(w);
        GoToPackageTarget.Save(w);
        Pickup.Save(w);
    }

    internal void Load(SaveReader r)
    {
        EnterBuilding.Load(r);
        Drop.Load(r);
        WaitForPackage.Load(r);
        PutDownPackage.Load(r);
        GoToPackageTarget.Load(r);
        Pickup.Load(r);
    }
}

/// <summary>
/// <c>NMovie::WaitForPackage</c> (<c>Update</c> S 0077ac50; streets-transport.md §3.8, settlers-jobs.md §3.6.2). Step 0x14: on
/// his working position (the street's middle cell) the carrier looks for work only when <c>(tick + idLo) % 20 == 0</c>,
/// displaced every tick; on his street's path, a package chosen by <c>CarrierChoosePackageOnStreet</c> is claimed and the
/// movie ends. Displaced and without a package: stopped and centred on his cell, he walks back (step 0x15,
/// <c>MoveToWorkingPlace</c>; back to 0x14 on arrival); otherwise, or when that walk cannot start, the movie ends without a
/// package and the carrier goes home.
/// </summary>
public sealed partial class WaitForPackage : MoviePackage
{
    /// <summary>
    /// The phase period of the look for work at the working position (S 0077ac50).
    /// </summary>
    public static uint LookPeriod => 20;

    readonly Carrier carrier;
    readonly TransportSystem transport;
    readonly MoveToStreetPosition moveToWorkingPlace;

    internal WaitForPackage(Carrier carrier, TransportSystem transport) : base(carrier)
    {
        this.carrier = carrier;
        this.transport = transport;
        moveToWorkingPlace = new MoveToStreetPosition(carrier, carrier.WorkingPlaceGridCell);
    }

    /// <summary>
    /// Starts waiting (step 0x14).
    /// </summary>
    public override bool Start()
    {
        CurrentStep = MovieSteps.WaitingAtTarget;
        return true;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        if (CurrentStep == MovieSteps.WaitingAtTarget)
        {
            bool displaced = carrier.WorkingPlaceCell != carrier.Cell;
            if (!displaced && !PhaseSchedule.IsDue(unchecked((uint)transport.World.Tick), carrier.IdLo, LookPeriod)) return false;
            if (transport.Net.FindStreet(carrier.Street) is { } street && street.Path.Contains(carrier.Cell)
                && transport.ChoosePackageOnStreet(carrier) is { } p)
            {
                transport.Claim(p, carrier);
                return true;
            }
            if (displaced)
                return !(carrier.Movement.StopAndIsCellCentered() && StartStep(moveToWorkingPlace, MovieSteps.WalkBackToWaitingSpot));
        }
        else if (CurrentStep == MovieSteps.WalkBackToWaitingSpot && moveToWorkingPlace.Update())
            CurrentStep = MovieSteps.WaitingAtTarget;
        return false;
    }

    /// <summary>
    /// <c>WaitForPackage::Store</c> S 0077ab60: the tag <c>Movie WaitForPackage</c> v0, <c>MoveToWorkingPlace</c> (nothing),
    /// the step.
    /// </summary>
    public override void Save(SaveWriter w) => SaveStepOnly(w, "Movie WaitForPackage");

    public override void Load(SaveReader r) => LoadStepOnly(r, "Movie WaitForPackage");
}

/// <summary>
/// <c>NMovie::GoToPackageTarget</c> (<c>Start</c> S 0077a260, <c>Update</c> S 0077a2f0; streets-transport.md §3.8, §3.10).
/// <see cref="Start"/>: the carried package's next waypoint must be on the carrier's street; a street walk there (step 0x16),
/// and a street route already running on his street is cut at the next flag (<c>CancelRoute</c>). Step 0x16: while walking on
/// his street toward the owner's flag at the walk's final cell, unless he should keep walking, the flag test is made every
/// tick: refused, he is held one cell before the flag (stop distance 1); admitted, the hold is cleared. The walk ended with a
/// hold → step 0x14, else finished. Step 0x14: every 10th tick of his phase the flag test again (finished when he stands on
/// the target, else walking on), and on a failed test every 200th tick the street swap.
/// </summary>
public sealed partial class GoToPackageTarget : MoviePackage
{
    /// <summary>
    /// The retry period at a full flag (S 0077a2f0).
    /// </summary>
    public static uint RetryPeriod => 10;

    /// <summary>
    /// The street swap period (S 0077a2f0).
    /// </summary>
    public static uint SwapPeriod => 200;

    readonly Carrier carrier;
    readonly TransportSystem transport;
    readonly MoveToStreetPosition walk;

    internal GoToPackageTarget(Carrier carrier, TransportSystem transport) : base(carrier)
    {
        this.carrier = carrier;
        this.transport = transport;
        walk = new MoveToStreetPosition(carrier, carrier.WorkingPlaceGridCell);
    }

    /// <inheritdoc/>
    public override bool Start()
    {
        if (transport.PackageById(carrier.Package) is not { } p) return false;
        CurrentStep = MovieSteps.MoveToPosition;
        var pos = transport.GetNextWaypoint(p);
        if (transport.Net.FindStreet(carrier.Street) is not { } street || !street.Path.Contains(pos)) return false;
        bool started = walk.Start(MapGrid.Of(pos));
        var m = carrier.Movement;
        if (m.Rough.Path.Street.Active && street.Path.Contains(carrier.Cell)) m.CancelRoute();
        return started;
    }

    /// <summary>
    /// <c>GoToPackageTarget::IsFlagFullWaitExceeded</c> S 0077a0c0: waiting at the flag (step 0x14) with a blocked count above
    /// 360.
    /// </summary>
    public bool IsFlagFullWaitExceeded =>
        CurrentStep == MovieSteps.WaitingAtTarget && transport.PackageById(carrier.Package) is { } p && p.BlockedCount > TransportSystem.GiveUpLimit;

    /// <inheritdoc/>
    public override bool Update()
    {
        var m = carrier.Movement;
        if (CurrentStep == MovieSteps.WaitingAtTarget)
        {
            uint tick = unchecked((uint)transport.World.Tick);
            // the retry period and what a refusal leads to are the carrier behaviour's (StreetCarrier.IsRetryDue, OnRefusedAtFlag)
            var behaviour = transport.StreetCarrierBehaviour;
            var street = transport.Net.FindStreet(carrier.Street);
            var waiting = new CarrierContext(transport, carrier, transport.MoviesOf(carrier), street);
            if (!behaviour.IsRetryDue(waiting, tick) || transport.PackageById(carrier.Package) is not { } p) return false;
            var target = transport.GetNextWaypoint(p);
            if (street is null) return false;
            if (!street.Path.Contains(target)) target = carrier.Cell;
            var flag = transport.Net.FindFlagAt(carrier.Player, target);
            if (transport.TryPlacePackageOnFlag(carrier, flag))
            {
                if (target == carrier.Cell) return true;
                Start();
                return false;
            }
            behaviour.OnRefusedAtFlag(new RefusedAtFlagContext(waiting, p, flag, target, tick));
            return false;
        }
        if (CurrentStep != MovieSteps.MoveToPosition) return false;
        if (walk.Update())
        {
            if (!m.HasStopDistance) return true;
            m.ClearStopDistance();
            CurrentStep = MovieSteps.WaitingAtTarget;
            return false;
        }
        if (transport.Net.FindStreet(carrier.Street) is not { } own || !own.Path.Contains(carrier.Cell)) return false;
        var at = transport.Net.FindFlagAt(carrier.Player, MapGrid.Of(m.Rough.FinalTarget));
        if (at is not null)
        {
            if (transport.ShouldKeepWalkingToFlag(carrier, at)) return false;
            if (!transport.TryPlacePackageOnFlag(carrier, at))
            {
                if (!m.HasStopDistance) m.SetStopDistance(1);
                return false;
            }
        }
        if (m.HasStopDistance) m.ClearStopDistance();
        return false;
    }

    /// <summary>
    /// <c>GoToPackageTarget::Store</c> S 0077a040: the tag <c>Movie GoToPackageTarget</c> v0, <c>MoveToStreetPosition</c>
    /// (nothing), the step.
    /// </summary>
    public override void Save(SaveWriter w) => SaveStepOnly(w, "Movie GoToPackageTarget");

    public override void Load(SaveReader r) => LoadStepOnly(r, "Movie GoToPackageTarget");
}

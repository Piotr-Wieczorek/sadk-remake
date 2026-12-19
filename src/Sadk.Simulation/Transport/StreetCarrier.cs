using Core.Game.Map;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Transport;

/// <summary>
/// The base game's street carrier, <see cref="TransportNames.StreetCarrier"/>: <c>Carrier::UpdateStreetTransport</c>
/// S 0065b200 (streets-transport.md §3.8, settlers-jobs.md §3.6.2), one virtual handler per state of the original's switch
/// (<see cref="UpdateState"/>).
/// <para>
/// A mod extends it by deriving from it and registering its class under the same name; a class that wraps the carrier
/// before it (a constructor taking <see cref="ICarrierBehaviour"/>, <see cref="StackedPiece{TSelf, TContract}"/>) keeps every
/// step of the mods below it that it does not override (<c>base.Step</c> goes one mod down). Its own states are numbered from
/// <see cref="FirstModState"/>: it enters one from an overridden handler (the base handler run, then the state set) and
/// handles it in an override of <see cref="UpdateState"/>, passing every other state to the base. A state the base does not
/// know does nothing, as in the original's switch. The presentation sees a mod's state as a state change
/// (<see cref="EntityStateChanged"/>) it has no animation for. What a state needs to remember (a timer) lives in the mod's
/// own system (<see cref="TransportNames"/>).
/// </para>
/// <para>
/// Completeness: S 0065b200 complete; the give-up of state 0x12 (S 0077a0c0, <c>BuildingList_FindNearestReachable</c>
/// S 00557fe0 mode 0) complete; <c>IsCarrierAtPackageDestinationFlag</c> S 0064d280 complete; the waiting of step 0x14 of
/// <c>GoToPackageTarget::Update</c> S 0077a2f0 (<see cref="IsRetryDue"/>, <see cref="OnRefusedAtFlag"/>) complete.
/// </para>
/// </summary>
[ModApi]
[SlotImplementation(TransportNames.StreetCarrier)]
public class StreetCarrier : StackedPiece<StreetCarrier, ICarrierBehaviour>, ICarrierBehaviour
{
    /// <summary>
    /// The base game's street carrier (or a mod's that replaces it).
    /// </summary>
    public StreetCarrier() { }

    /// <summary>
    /// A street carrier over the one registered before it.
    /// </summary>
    protected StreetCarrier(ICarrierBehaviour below) : base(below) { }

    /// <summary>
    /// The first state number a mod's carrier behaviour may use; the original's settler states are below 0x40
    /// (<see cref="SettlerStates"/>).
    /// </summary>
    public const int FirstModState = 0x100;

    /// <inheritdoc/>
    public virtual void Update(in CarrierContext c)
    {
        if (Below is { } below) below.Update(c);
        else Top.UpdateState(c, c.Carrier.State);
    }

    /// <summary>
    /// The switch of S 0065b200 over the carrier's state.
    /// </summary>
    protected virtual void UpdateState(in CarrierContext c, int state)
    {
        if (Lower is { } lower)
        {
            lower.UpdateState(c, state);
            return;
        }
        var top = Top;
        switch (state)
        {
            case SettlerStates.Ready: top.OnReady(c); return;
            case SettlerStates.CarrierLeaveBuilding: top.OnLeaveBuilding(c); return;
            case SettlerStates.ToPackageTargetOrNpcWalk: top.OnCarry(c); return;
            case SettlerStates.CarrierEnterOrReturnFromIdle: top.OnEnterBuilding(c); return;
            case SettlerStates.CarrierDeliver: top.OnDeliver(c); return;
            case SettlerStates.CarrierLeaveAfterDelivery: top.OnLeaveAfterDelivery(c); return;
            case SettlerStates.CarrierWaitForPackage: top.OnWaitForPackage(c); return;
            case SettlerStates.CarrierToPackageFlag: top.OnToPackageFlag(c); return;
            case SettlerStates.CarrierPickup: top.OnPickup(c); return;
            case SettlerStates.CarrierPutDown: top.OnPutDown(c); return;
            case SettlerStates.CarrierStepBackOrNpcFineWalk: top.OnStepBack(c); return;
        }
    }

    /// <summary>
    /// State 1: out of the building (0x11).
    /// </summary>
    protected virtual void OnReady(in CarrierContext c)
    {
        if (Lower is { } lower) lower.OnReady(c);
        else c.Carrier.SetStateAndStartMovie(c.Carrier.OwnLeaveBuilding, SettlerStates.CarrierLeaveBuilding);
    }

    /// <summary>
    /// State 0x11: out of the building, then waiting for a package (0x16).
    /// </summary>
    protected virtual void OnLeaveBuilding(in CarrierContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnLeaveBuilding(c);
            return;
        }
        if (c.Carrier.OwnLeaveBuilding.Update()) c.Carrier.SetStateAndStartMovie(c.Movies.WaitForPackage, SettlerStates.CarrierWaitForPackage);
    }

    /// <summary>
    /// State 0x12, <c>GoToPackageTarget</c>: arrived, into the target building (0x13) when he stands on the package's
    /// destination flag, else putting the package down (0x19); waiting at a full flag beyond the limit, the give-up
    /// (<see cref="GiveUp"/>).
    /// </summary>
    protected virtual void OnCarry(in CarrierContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnCarry(c);
            return;
        }
        var m = c.Movies;
        if (m.GoToPackageTarget.Update())
        {
            if (c.Transport.PackageOf(c.Carrier) is { HasTargetReference: true } p && IsAtDestinationFlag(c, p))
                c.Carrier.SetStateAndStartMovie(m.EnterBuilding, SettlerStates.CarrierEnterOrReturnFromIdle);
            else c.Carrier.SetStateAndStartMovie(m.PutDownPackage, SettlerStates.CarrierPutDown);
            return;
        }
        if (m.GoToPackageTarget.IsFlagFullWaitExceeded) Top.GiveUp(c);
    }

    /// <summary>
    /// State 0x13: into the building, then the delivery (0x14).
    /// </summary>
    protected virtual void OnEnterBuilding(in CarrierContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnEnterBuilding(c);
            return;
        }
        if (c.Movies.EnterBuilding.Update()) c.Carrier.State = SettlerStates.CarrierDeliver;
    }

    /// <summary>
    /// State 0x14: a package with a target delivered (the street's traffic count +1), then out of the building (0x15).
    /// </summary>
    protected virtual void OnDeliver(in CarrierContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnDeliver(c);
            return;
        }
        if (c.Transport.PackageOf(c.Carrier) is { HasTargetReference: true } delivered)
        {
            if (c.Street is not null) c.Street.Traffic.TrafficCount++;
            c.Transport.DeliverPackage(delivered);
        }
        c.Carrier.SetStateAndStartMovie(c.Carrier.OwnLeaveBuilding, SettlerStates.CarrierLeaveAfterDelivery);
    }

    /// <summary>
    /// State 0x15: out of the building; still holding a package, putting it down (0x19), else waiting (0x16).
    /// </summary>
    protected virtual void OnLeaveAfterDelivery(in CarrierContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnLeaveAfterDelivery(c);
            return;
        }
        if (!c.Carrier.OwnLeaveBuilding.Update()) return;
        if (c.Transport.HoldsInHand(c.Carrier)) c.Carrier.SetStateAndStartMovie(c.Movies.PutDownPackage, SettlerStates.CarrierPutDown);
        else c.Carrier.SetStateAndStartMovie(c.Movies.WaitForPackage, SettlerStates.CarrierWaitForPackage);
    }

    /// <summary>
    /// State 0x16, <c>WaitForPackage</c>: finished without a package, home; a claimed package whose next hop is not on his
    /// street released; on its flag's cell the pickup (0x18), on his street the walk to its flag (0x17).
    /// </summary>
    protected virtual void OnWaitForPackage(in CarrierContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnWaitForPackage(c);
            return;
        }
        var carrier = c.Carrier;
        var m = c.Movies;
        if (!m.WaitForPackage.Update()) return;
        if (c.Transport.PackageOf(carrier) is not { } p)
        {
            carrier.StopAndSetState3();
            return;
        }
        if (!IsNextHopOnStreet(c, p))
        {
            c.Transport.UnlinkCarried(p, carrier);
            return;
        }
        var flagCell = p.FlagRef?.Cell ?? MapPos.None;
        if (flagCell == carrier.Cell) carrier.SetStateAndStartMovie(m.Pickup, SettlerStates.CarrierPickup);
        else if (c.Street is not null && c.Street.Path.Contains(carrier.Cell))
        {
            carrier.SetStateAndStartMovie(m.MoveToStreetPosition, MapGrid.Of(flagCell), SettlerStates.CarrierToPackageFlag);
            carrier.Movement.CancelRoute();
        }
    }

    /// <summary>
    /// State 0x17, <c>MoveToStreetPosition</c>: arrived on the flag of the claimed package lying there, the pickup (0x18);
    /// else the claim released and waiting again (0x16).
    /// </summary>
    protected virtual void OnToPackageFlag(in CarrierContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnToPackageFlag(c);
            return;
        }
        var carrier = c.Carrier;
        var m = c.Movies;
        if (!m.MoveToStreetPosition.Update()) return;
        if (c.Transport.PackageOf(carrier) is { PlacedOnFlag: true } p)
        {
            if (p.FlagRef?.Cell == carrier.Cell)
            {
                carrier.SetStateAndStartMovie(m.Pickup, SettlerStates.CarrierPickup);
                return;
            }
            c.Transport.UnlinkCarried(p, carrier);
        }
        carrier.SetStateAndStartMovie(m.WaitForPackage, SettlerStates.CarrierWaitForPackage);
    }

    /// <summary>
    /// State 0x18, <c>Pickup</c>: without a package waiting again (0x16); a next hop off his street, putting it down (0x19);
    /// else carrying it (0x12), or waiting again when that walk cannot start.
    /// </summary>
    protected virtual void OnPickup(in CarrierContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnPickup(c);
            return;
        }
        var carrier = c.Carrier;
        var m = c.Movies;
        if (!m.Pickup.Update()) return;
        if (c.Transport.PackageOf(carrier) is not { } p) carrier.SetStateAndStartMovie(m.WaitForPackage, SettlerStates.CarrierWaitForPackage);
        else if (!IsNextHopOnStreet(c, p)) carrier.SetStateAndStartMovie(m.PutDownPackage, SettlerStates.CarrierPutDown);
        else if (!carrier.SetStateAndStartMovie(m.GoToPackageTarget, SettlerStates.ToPackageTargetOrNpcWalk))
            carrier.SetStateAndStartMovie(m.WaitForPackage, SettlerStates.CarrierWaitForPackage);
    }

    /// <summary>
    /// State 0x19, <c>PutDownPackage</c>: the street's traffic count +1; with nothing in his hands waiting again (0x16);
    /// a package whose next waypoint is not his cell carried on (0x12); else one step back onto the street (0x1a: path
    /// index 1, or size − 2 on the last cell).
    /// </summary>
    protected virtual void OnPutDown(in CarrierContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnPutDown(c);
            return;
        }
        var carrier = c.Carrier;
        var m = c.Movies;
        var street = c.Street;
        if (!m.PutDownPackage.Update()) return;
        if (street is not null) street.Traffic.TrafficCount++;
        if (!c.Transport.HoldsInHand(carrier) || c.Transport.PackageOf(carrier) is not { } p)
        {
            carrier.SetStateAndStartMovie(m.WaitForPackage, SettlerStates.CarrierWaitForPackage);
            return;
        }
        if (c.Transport.GetNextWaypoint(p) != carrier.Cell || street is null)
        {
            carrier.SetStateAndStartMovie(m.GoToPackageTarget, SettlerStates.ToPackageTargetOrNpcWalk);
            return;
        }
        // back onto the street: path index 1, or size − 2 on the last cell
        int index = carrier.Cell == street.LastCell ? street.Path.Count - 2 : 1;
        carrier.Movement.StartStreetMoveTo(MapGrid.Of(street.Path[index]));
        carrier.State = SettlerStates.CarrierStepBackOrNpcFineWalk;
    }

    /// <summary>
    /// State 0x1a: the step back done, carrying on (0x12).
    /// </summary>
    protected virtual void OnStepBack(in CarrierContext c)
    {
        if (Lower is { } lower)
        {
            lower.OnStepBack(c);
            return;
        }
        if (!c.Carrier.Movement.IsBusy) c.Carrier.SetStateAndStartMovie(c.Movies.GoToPackageTarget, SettlerStates.ToPackageTargetOrNpcWalk);
    }

    /// <summary>
    /// The give-up of state 0x12 (S 0065b200, S 0077a0c0): the depot nearest by walking-net path cost from the owner's flag on
    /// the carrier's cell (<c>BuildingList_FindNearestReachable(list +0x20, player, cell, 100, mode 0, kind 1)</c> S 00557fe0,
    /// whose mode 0 ignores the 100; asked through the match's return-depot choice <see cref="TransportNames.ReturnDepot"/>, net kind
    /// 1) gets one unit of the good; the package is discarded either way; the carrier waits again.
    /// </summary>
    protected virtual void GiveUp(in CarrierContext c)
    {
        if (Lower is { } lower)
        {
            lower.GiveUp(c);
            return;
        }
        var t = c.Transport;
        var carrier = c.Carrier;
        if (t.PackageOf(carrier) is { } p)
        {
            if (t.Net.FindFlagAt(carrier.Player, carrier.Cell) is { } flag && t.ReturnDepotOf(p, flag, 1) is { } b) t.Village.AddToStock(b, p.Good);
            t.DiscardPackage(p);
        }
        carrier.SetStateAndStartMovie(c.Movies.WaitForPackage, SettlerStates.CarrierWaitForPackage);
    }

    /// <summary>
    /// The retry period of step 0x14 (<c>GoToPackageTarget::Update</c> S 0077a2f0): every 10th tick of the carrier's phase
    /// (<see cref="PhaseSchedule"/>, <see cref="GoToPackageTarget.RetryPeriod"/>).
    /// </summary>
    public virtual bool IsRetryDue(in CarrierContext c, uint tick) =>
        Below?.IsRetryDue(c, tick) ?? PhaseSchedule.IsDue(tick, c.Carrier.IdLo, GoToPackageTarget.RetryPeriod);

    /// <summary>
    /// After a failed flag test in step 0x14 (S 0077a2f0): at the 200-tick phase (<see cref="GoToPackageTarget.SwapPeriod"/>),
    /// with a flag there, the street swap (<see cref="TransportSystem.TryStreetSwap"/>, streets-transport.md §3.10), which may
    /// restart his walk. A mod that resolves a jam sooner (a hand-to-hand exchange) overrides it.
    /// </summary>
    public virtual void OnRefusedAtFlag(in RefusedAtFlagContext r)
    {
        if (Below is { } below)
        {
            below.OnRefusedAtFlag(r);
            return;
        }
        var c = r.Carrier;
        if (PhaseSchedule.IsDue(r.Tick, c.Carrier.IdLo, GoToPackageTarget.SwapPeriod) && r.Flag is not null && c.Street is not null)
            c.Transport.TryStreetSwap(c.Carrier, r.Package, c.Street, r.Flag, r.Target);
    }

    /// <summary>
    /// <c>NTransport::System::IsCarrierAtPackageDestinationFlag</c> S 0064d280: a building target (its reference, id hi at
    /// package +0xd4; a ship's package is put down at the harbour flag), the next waypoint is the target flag and the carrier
    /// stands on it.
    /// </summary>
    protected static bool IsAtDestinationFlag(in CarrierContext c, Package p) =>
        p.TargetBuilding is not null && c.Transport.IsNextWaypointTargetFlag(p) && c.Transport.GetNextWaypoint(p) == c.Carrier.Cell;

    /// <summary>
    /// The package's next waypoint lies on the carrier's street (the street reference looked up again, as the original does).
    /// </summary>
    protected static bool IsNextHopOnStreet(in CarrierContext c, Package p) =>
        c.Transport.Net.FindStreet(c.Carrier.Street) is { } s && s.Path.Contains(c.Transport.GetNextWaypoint(p));
}

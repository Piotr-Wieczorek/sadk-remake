using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Transport;

/// <summary>
/// The street carriers (streets-transport.md §3.8-§3.10, settlers-jobs.md §3.6): their state machines
/// (<see cref="ICarrierJobs"/>), the settler base's package (<see cref="ISettlerTransport"/>), and the street net's side of
/// carriers and packages (<see cref="IStreetNetHooks"/>).
/// </summary>
public sealed partial class TransportSystem : ICarrierJobs, ISettlerTransport, IStreetNetHooks
{
    /// <summary>
    /// A carrier waiting at a full flag gives his package up when its blocked count is above this (S 0077a0c0).
    /// </summary>
    public static int GiveUpLimit => 360;

    readonly Dictionary<EntityId, CarrierMovies> movies = new();

    /// <summary>
    /// The job movies of a carrier, made at first use.
    /// </summary>
    public CarrierMovies MoviesOf(Carrier c)
    {
        if (!movies.TryGetValue(c.Id, out var m))
            movies[c.Id] = m = new CarrierMovies(c, this, Settlers.Buildings, HandlingTimes.From(Settlers.Config));
        return m;
    }

    /// <summary>
    /// The claim of <c>WaitForPackage</c> (<c>TransportLink_LinkCarriedPackage</c>): the package lying on its flag is the
    /// carrier's from now on.
    /// </summary>
    internal void Claim(Package p, Carrier c) => LinkCarried(p, c);

    // "carrying" (S 0065a770): the package reference is valid and the package is not lying on a flag
    bool HoldsInHand(Settler s) => PackageOf(s) is { PlacedOnFlag: false };

    bool IsNextHopOnStreet(Carrier c, Package p) => Net.FindStreet(c.Street) is { } s && s.Path.Contains(GetNextWaypoint(p));

    // ── ICarrierJobs ────────────────────────────────────────────────────────────────────────────────────────────────

    MapPos ICarrierJobs.WaitingCell(Carrier carrier) => Net.FindStreet(carrier.Street)?.Mid ?? MapPos.None;

    bool ICarrierJobs.HoldsDeliverablePackage(Carrier carrier) => HoldsInHand(carrier);

    /// <summary>
    /// <c>Carrier::UpdateDropOffAfterSpawn</c> S 0065ad70 with a package in his hands (settlers-jobs.md §3.6.1): state 1, the
    /// owner's flag near his position (<c>FindFlagNearPos</c>), none → home; the flag test passed → <c>LeaveBuilding</c>
    /// (0x11), else again next tick. 0x11 done: a flag of any owner on his cell (<c>NNet::System::GetFlagAtPos</c> S 006650a0,
    /// <see cref="StreetNetSystem.FlagAt"/>) → <c>Drop</c> (0x19), else home. 0x19: no flag of any owner on his cell → home;
    /// the drop done, still holding a package → <c>Drop</c> again, else home.
    /// </summary>
    void ICarrierJobs.UpdateDropOff(Carrier c)
    {
        var m = MoviesOf(c);
        switch (c.State)
        {
            case SettlerStates.Ready:
                if (FindFlagNearPos(c) is not { } flag) c.StopAndSetState3();
                else if (TryPlacePackageOnFlag(c, flag)) c.SetStateAndStartMovie(c.OwnLeaveBuilding, SettlerStates.CarrierLeaveBuilding);
                return;
            case SettlerStates.CarrierLeaveBuilding:
                if (!c.OwnLeaveBuilding.Update()) return;
                if (Net.FlagAt(c.Cell) is not null) c.SetStateAndStartMovie(m.Drop, SettlerStates.CarrierPutDown);
                else c.StopAndSetState3();
                return;
            case SettlerStates.CarrierPutDown:
                if (Net.FlagAt(c.Cell) is null)
                {
                    c.StopAndSetState3();
                    return;
                }
                if (!m.Drop.Update()) return;
                if (HoldsInHand(c)) c.SetStateAndStartMovie(m.Drop, SettlerStates.CarrierPutDown);
                else c.StopAndSetState3();
                return;
        }
    }

    /// <summary>
    /// <c>Carrier::UpdateStreetTransport</c> S 0065b200 (streets-transport.md §3.8, settlers-jobs.md §3.6.2).
    /// </summary>
    void ICarrierJobs.UpdateStreetTransport(Carrier c)
    {
        var m = MoviesOf(c);
        var street = Net.FindStreet(c.Street);
        switch (c.State)
        {
            case SettlerStates.Ready:
                c.SetStateAndStartMovie(c.OwnLeaveBuilding, SettlerStates.CarrierLeaveBuilding);
                return;
            case SettlerStates.CarrierLeaveBuilding:
                if (c.OwnLeaveBuilding.Update()) c.SetStateAndStartMovie(m.WaitForPackage, SettlerStates.CarrierWaitForPackage);
                return;
            case SettlerStates.ToPackageTargetOrNpcWalk:
                if (m.GoToPackageTarget.Update())
                {
                    if (PackageOf(c) is { HasTargetReference: true } p && IsAtDestinationFlag(c, p))
                        c.SetStateAndStartMovie(m.EnterBuilding, SettlerStates.CarrierEnterOrReturnFromIdle);
                    else c.SetStateAndStartMovie(m.PutDownPackage, SettlerStates.CarrierPutDown);
                    return;
                }
                if (m.GoToPackageTarget.IsFlagFullWaitExceeded) GiveUp(c, m);
                return;
            case SettlerStates.CarrierEnterOrReturnFromIdle:
                if (m.EnterBuilding.Update()) c.State = SettlerStates.CarrierDeliver;
                return;
            case SettlerStates.CarrierDeliver:
                if (PackageOf(c) is { HasTargetReference: true } delivered)
                {
                    if (street is not null) street.Traffic.TrafficCount++;
                    DeliverPackage(delivered);
                }
                c.SetStateAndStartMovie(c.OwnLeaveBuilding, SettlerStates.CarrierLeaveAfterDelivery);
                return;
            case SettlerStates.CarrierLeaveAfterDelivery:
                if (!c.OwnLeaveBuilding.Update()) return;
                if (HoldsInHand(c)) c.SetStateAndStartMovie(m.PutDownPackage, SettlerStates.CarrierPutDown);
                else c.SetStateAndStartMovie(m.WaitForPackage, SettlerStates.CarrierWaitForPackage);
                return;
            case SettlerStates.CarrierWaitForPackage:
            {
                if (!m.WaitForPackage.Update()) return;
                if (PackageOf(c) is not { } p)
                {
                    c.StopAndSetState3();
                    return;
                }
                if (!IsNextHopOnStreet(c, p))
                {
                    UnlinkCarried(p, c);
                    return;
                }
                var flagCell = p.FlagRef?.Cell ?? MapPos.None;
                if (flagCell == c.Cell) c.SetStateAndStartMovie(m.Pickup, SettlerStates.CarrierPickup);
                else if (street is not null && street.Path.Contains(c.Cell))
                {
                    c.SetStateAndStartMovie(m.MoveToStreetPosition, MapGrid.Of(flagCell), SettlerStates.CarrierToPackageFlag);
                    c.Movement.CancelRoute();
                }
                return;
            }
            case SettlerStates.CarrierToPackageFlag:
            {
                if (!m.MoveToStreetPosition.Update()) return;
                if (PackageOf(c) is { PlacedOnFlag: true } p)
                {
                    if (p.FlagRef?.Cell == c.Cell)
                    {
                        c.SetStateAndStartMovie(m.Pickup, SettlerStates.CarrierPickup);
                        return;
                    }
                    UnlinkCarried(p, c);
                }
                c.SetStateAndStartMovie(m.WaitForPackage, SettlerStates.CarrierWaitForPackage);
                return;
            }
            case SettlerStates.CarrierPickup:
            {
                if (!m.Pickup.Update()) return;
                if (PackageOf(c) is not { } p) c.SetStateAndStartMovie(m.WaitForPackage, SettlerStates.CarrierWaitForPackage);
                else if (!IsNextHopOnStreet(c, p)) c.SetStateAndStartMovie(m.PutDownPackage, SettlerStates.CarrierPutDown);
                else if (!c.SetStateAndStartMovie(m.GoToPackageTarget, SettlerStates.ToPackageTargetOrNpcWalk))
                    c.SetStateAndStartMovie(m.WaitForPackage, SettlerStates.CarrierWaitForPackage);
                return;
            }
            case SettlerStates.CarrierPutDown:
            {
                if (!m.PutDownPackage.Update()) return;
                if (street is not null) street.Traffic.TrafficCount++;
                if (!HoldsInHand(c) || PackageOf(c) is not { } p)
                {
                    c.SetStateAndStartMovie(m.WaitForPackage, SettlerStates.CarrierWaitForPackage);
                    return;
                }
                if (GetNextWaypoint(p) != c.Cell || street is null)
                {
                    c.SetStateAndStartMovie(m.GoToPackageTarget, SettlerStates.ToPackageTargetOrNpcWalk);
                    return;
                }
                // back onto the street: path index 1, or size − 2 on the last cell
                int index = c.Cell == street.LastCell ? street.Path.Count - 2 : 1;
                c.Movement.StartStreetMoveTo(MapGrid.Of(street.Path[index]));
                c.State = SettlerStates.CarrierStepBackOrNpcFineWalk;
                return;
            }
            case SettlerStates.CarrierStepBackOrNpcFineWalk:
                if (!c.Movement.IsBusy) c.SetStateAndStartMovie(m.GoToPackageTarget, SettlerStates.ToPackageTargetOrNpcWalk);
                return;
        }
    }

    // NTransport::System::IsCarrierAtPackageDestinationFlag S 0064d280: a building target (its reference, id hi at package +0xd4;
    // a ship's package is put down at the harbour flag), the next waypoint is the target flag and the carrier stands on it
    bool IsAtDestinationFlag(Carrier c, Package p) =>
        p.TargetBuilding is not null && IsNextWaypointTargetFlag(p) && GetNextWaypoint(p) == c.Cell;

    /// <summary>
    /// The give-up of state 0x12 (S 0065b200, S 0077a0c0): the depot nearest by walking-net path cost from the owner's flag on
    /// the carrier's cell (<c>BuildingList_FindNearestReachable(list +0x20, player, cell, 100, mode 0, kind 1)</c> S 00557fe0,
    /// whose mode 0 ignores the 100) gets one unit of the good; the package is discarded either way; the carrier waits again.
    /// </summary>
    void GiveUp(Carrier c, CarrierMovies m)
    {
        if (PackageOf(c) is { } p)
        {
            if (OwnFlagAt(c, c.Cell) is { } flag && NearestConnectedDepot(flag, 1) is { } b) Village.AddToStock(b, p.Good);
            DiscardPackage(p);
        }
        c.SetStateAndStartMovie(m.WaitForPackage, SettlerStates.CarrierWaitForPackage);
    }

    /// <summary>
    /// The street swap of <c>GoToPackageTarget::Update</c> S 0077a2f0 (streets-transport.md §3.10), tried at the % 200 phase
    /// after a failed flag test: the package's hop beyond the full flag, the street that leads there (not his own, both water
    /// streets or neither), the carrier in the same slot of it, free (S 0077a0f0) or loaded and stuck toward this street
    /// (S 0077a150). Then the package's waypoint is advanced to the hop, both carriers trade streets in their slot, both
    /// reservations are dropped, ticket and blocked count reset, a loaded partner's package advanced and his movie restarted,
    /// and this movie restarted.
    /// </summary>
    internal void TryStreetSwap(Carrier c, Package p, Street street, Flag flag, MapPos target)
    {
        if (!p.HasTargetReference) return;
        var hop = ComputeNextHop(p, target, false);
        if (hop.X == -1 || hop == target) return;
        if (Net.FindFlagAt(c.Player, hop) is not { } next || flag.FindLinkToFlag(next) is not { } other) return;
        if (ReferenceEquals(other, street) || (other.StreetType == StreetType.Water) != (street.StreetType == StreetType.Water)) return;
        bool second = street.SecondCarrier == c.Id;
        if (SettlerOf(second ? other.SecondCarrier : other.Carrier) is not Carrier partner) return;
        bool loaded = false;
        if (!IsFreeForStreetSwap(partner) && !(loaded = CanSwapWithLoadedPartner(partner, street))) return;
        SetNextWaypoint(p, hop);
        var partnerHop = MapPos.None;
        var partnerPackage = loaded ? PackageOf(partner) : null;
        if (partnerPackage is not null) partnerHop = ComputeNextHop(partnerPackage, GetNextWaypoint(partnerPackage), false);
        int slot = second ? 2 : 1;
        Net.UnlinkCarrier(street, slot, false);
        Net.UnlinkCarrier(other, slot, false);
        Net.LinkCarrier(other, c.Id, slot);
        Net.LinkCarrier(street, partner.Id, slot);
        if (c.ReservedPackage.IsValid) UnlinkReserved(c);
        if (partner.ReservedPackage.IsValid) UnlinkReserved(partner);
        p.Ticket = 0;
        p.BlockedCount = 0;
        if (partnerPackage is not null)
        {
            SetNextWaypoint(partnerPackage, partnerHop);
            partnerPackage.Ticket = 0;
            partnerPackage.BlockedCount = 0;
            MoviesOf(partner).GoToPackageTarget.Start();
        }
        MoviesOf(c).GoToPackageTarget.Start();
    }

    // Transport_IsCarrierFreeForStreetSwap S 0077a0f0
    bool IsFreeForStreetSwap(Carrier partner) =>
        !partner.Package.IsValid && partner.State == SettlerStates.CarrierWaitForPackage && !partner.Movement.IsBusy && OwnFlagAt(partner, partner.Cell) is null;

    // CanSwapWithLoadedPartner S 0077a150
    bool CanSwapWithLoadedPartner(Carrier partner, Street mine)
    {
        if (PackageOf(partner) is not { } pp || partner.State != SettlerStates.ToPackageTargetOrNpcWalk) return false;
        if (MoviesOf(partner).GoToPackageTarget.CurrentStep != MovieSteps.WaitingAtTarget || !pp.HasTargetReference) return false;
        var waypoint = GetNextWaypoint(pp);
        var after = ComputeNextHop(pp, waypoint, false);
        if (Net.FindFlagAt(partner.Player, after) is not { } end || mine.Start is not { } a || mine.End is not { } b) return false;
        if (ReferenceEquals(end, a)) return waypoint == b.Cell;
        if (ReferenceEquals(end, b)) return waypoint == a.Cell;
        return false;
    }

    void ICarrierJobs.ReleaseLinks(Carrier carrier) { }

    void ICarrierJobs.WriteMovies(Carrier carrier, ChecksumWriter w) => MoviesOf(carrier).Write(w);

    /// <summary>
    /// <c>Carrier::dtor</c> S 0065afb0: <c>ReleasePackages</c> S 0065aec0 (a package in his hands discarded, a claimed one
    /// released, the reservation dropped), the street slot unlinked, the depot that sent him out unlinked.
    /// </summary>
    void ICarrierJobs.Destroyed(Carrier c)
    {
        if (PackageOf(c) is { } p)
        {
            if (!p.PlacedOnFlag) DiscardPackage(p);
            else UnlinkCarried(p, c);
        }
        if (c.ReservedPackage.IsValid) UnlinkReserved(c);
        if (Net.FindStreet(c.Street) is { } s)
        {
            if (s.Carrier == c.Id) Net.UnlinkCarrier(s, 1, false);
            else if (s.SecondCarrier == c.Id) Net.UnlinkCarrier(s, 2, false);
        }
        if (Village.BuildingById(c.SendingBuilding) is { } b) Village.UnlinkSettlerFromDepot(b, c.Id);
        movies.Remove(c.Id);
    }

    // ── ISettlerTransport ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Transport_DiscardHeldPackage</c> S 0064ced0 (<c>LeaveMap::Start</c>, the slot unlinks S 0053ca80 / S 0053cb40): with
    /// a valid package reference (<c>settler +0x30</c>), a package not lying on a flag (<c>package +0x70</c> clear) is discarded
    /// (<c>NTransport::System::DiscardPackage</c>); one lying on a flag, which he only claimed, is unlinked from him
    /// (<c>TransportLink_UnlinkCarriedPackage</c>).
    /// </summary>
    void ISettlerTransport.DiscardPackage(Settler settler)
    {
        if (PackageOf(settler) is not { } p) return;
        if (p.PlacedOnFlag) UnlinkCarried(p, settler);
        else DiscardPackage(p);
    }

    // ── IStreetNetHooks ─────────────────────────────────────────────────────────────────────────────────────────────

    bool IStreetNetHooks.IsCarryingPackage(EntityId carrier) => SettlerOf(carrier) is { } s && HoldsInHand(s);

    /// <summary>
    /// <c>Carrier::AssignToStreet</c> S 0065b150: <c>notYetOnStreet = 0</c>, the street reference of the rough path
    /// (<c>Rough::AssignStreetRef</c> S 00773b00); a carrier on a busy street walk has his route cancelled
    /// (<c>SettlerMovement::CancelRoute</c> S 006583d0), and when his logic cell (<c>movement +0x128</c>) lies on the new street's
    /// path, the route is cut at the next flag ahead (<see cref="StreetPath.TruncateAtNextFlag"/>), trimmed behind the previous
    /// flag (<see cref="StreetPath.TrimBehindPreviousFlag"/>) and the scene told of the new path (callback slot <c>+0x5c</c>,
    /// <see cref="SettlerPathChanged"/>), only there.
    /// </summary>
    void IStreetNetHooks.CarrierLinked(Street street, EntityId carrier, int slot)
    {
        if (SettlerOf(carrier) is not Carrier c) return;
        c.NotYetOnStreet = false;
        c.Street = street.Id;
        var m = c.Movement;
        if (m.Rough.Path.Mode != PathMode.Street || !m.IsBusy) return;
        m.CancelRoute();
        if (!street.Path.Contains(MapGrid.Of(m.Cell)) || m.Streets is not { } net) return;
        m.Rough.Path.Street.TruncateAtNextFlag(net);
        m.Rough.Path.Street.TrimBehindPreviousFlag(net);
        World.Emit(new SettlerPathChanged(c.Id));
    }

    /// <summary>
    /// The settler's side of a slot unlink (S 0053ca80 / S 0053cb40): the street reference cleared, the stacks' announced
    /// ticket of both end flags reset with the street's, and with <paramref name="discardPackage"/> the package in his hands
    /// discarded (a claimed one released).
    /// </summary>
    void IStreetNetHooks.CarrierUnlinked(Street street, EntityId carrier, int slot, bool discardPackage)
    {
        if (SettlerOf(carrier) is not Carrier c) return;
        if (c.Street == street.Id) c.Street = EntityId.None;
        if (discardPackage) ((ISettlerTransport)this).DiscardPackage(c);
    }

    /// <summary>
    /// The cell <c>StreetNet_AssignCarrierToSplitStreet</c> S 00664fb0 tests: while a step is under way (the interpolator's
    /// progress <c>movement +0x04</c> above 0) on a street walk (path mode <c>movement +0x44</c> = 2), the cell he steps to
    /// (<see cref="RoughMover.RequestedCell"/>, <c>movement +0x28</c>); otherwise the logic cell (<c>movement +0x128</c>).
    /// </summary>
    MapPos? IStreetNetHooks.CarrierCell(EntityId carrier)
    {
        if (SettlerOf(carrier) is not { } s) return null;
        var m = s.Movement;
        return m.Interpolator.Progress > 0f && m.Rough.Path.Mode == PathMode.Street ? MapGrid.Of(m.Rough.RequestedCell) : s.Cell;
    }

    /// <summary>
    /// The packages of a destroyed flag (<c>NNet::Flag::dtor</c> S 0066a8d0): while its stacks are not empty, the first package
    /// is discarded when it lies on the flag, else (a drop in progress) only detached.
    /// </summary>
    void IStreetNetHooks.FlagDestroyed(Flag flag)
    {
        while (!flag.Stacks.IsEmpty)
        {
            var p = flag.Stacks.Packages.First();
            if (p.PlacedOnFlag) DiscardPackage(p);
            else DetachFromFlag(p, flag);
        }
    }
}

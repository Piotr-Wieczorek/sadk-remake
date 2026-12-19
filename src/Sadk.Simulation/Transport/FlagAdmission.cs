using Core.Game.Settlers;
using Core.Game.Transport.Kernels;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Transport;

/// <summary>
/// The base game's flag admission, <see cref="TransportNames.FlagAdmission"/>: <c>Transport_CarrierTryPlacePackageOnFlag(settler,
/// flag)</c> S 0064dae0 (streets-transport.md §3.9). In order:
/// <list type="number">
/// <item>A carrier with an exchange reservation: true when the swap is still allowed (<see cref="TransportSystem.CanSwap"/>);
/// else the reservation is dropped.</item>
/// <item>With a next waypoint: true when the package has a building target, its next waypoint is its target flag and that
/// is this flag (it will be carried into the building); for a carrier, true when an exchange partner is found at this end
/// of his street (<c>FindSwapPackageAtStreetEnd</c> S 0064d750, <see cref="TransportSystem.FindSwapPackageAtStreetEnd"/>),
/// which is reserved.</item>
/// <item>The flag cannot take it (<see cref="CannotTake"/>): refused (<see cref="Refuse"/>); false.</item>
/// <item>Not registered on a flag: the two-phase admission by ticket (<see cref="AdmitByTicket"/>).</item>
/// <item>True.</item>
/// </list>
/// A mod extends it by deriving from it and registering its class under the same name; its steps are virtual.
/// <para>
/// Completeness: S 0064dae0 complete; the drop test of S 0064d590 (<see cref="CanDrop"/>) complete; <c>AddFlagFullWaitTick</c> S 006513b0 complete;
/// <c>PlayerMessages_SendOrRefreshToPlayer</c> S 005c0270 as the event <see cref="MessagePosted"/> with <c>Refresh</c>.
/// </para>
/// </summary>
[ModApi]
[SlotImplementation(TransportNames.FlagAdmission)]
public class FlagAdmission : StackedPiece<FlagAdmission, IFlagAdmission>, IFlagAdmission
{
    // the blocked message's one empty argument, shared by every post (a read-only list: no post can change it)
    static readonly IReadOnlyList<string> EmptyArgument = [""];

    /// <summary>
    /// The base game's admission (or a mod's that replaces it).
    /// </summary>
    public FlagAdmission() { }

    /// <summary>
    /// An admission over the one registered before it.
    /// </summary>
    protected FlagAdmission(IFlagAdmission below) : base(below) { }

    /// <inheritdoc/>
    public virtual bool TryPlace(in FlagAdmissionContext a)
    {
        if (Below is { } below) return below.TryPlace(a);
        var t = a.Transport;
        var p = a.Package;
        var flag = a.Flag;
        if (a.Settler is Carrier c && t.PackageById(c.ReservedPackage) is { } partner)
        {
            if (TransportSystem.CanSwap(p, partner, flag)) return true;
            t.UnlinkReserved(c);
        }
        if (p.HasNextWaypoint)
        {
            if (p.TargetBuilding is not null && t.IsNextWaypointTargetFlag(p) && p.NextWaypoint == flag.Cell) return true;
            if (a.Settler is Carrier carrier && t.FindSwapPackageAtStreetEnd(carrier, flag) is { } swap)
            {
                t.LinkReserved(swap, carrier);
                return true;
            }
        }
        var top = Top;
        if (top.CannotTake(a))
        {
            top.Refuse(a);
            return false;
        }
        if (p.FlagRef is null) return top.AdmitByTicket(a);
        return true;
    }

    /// <summary>
    /// The drop's own test of <c>PutDownCarriedPackage</c> S 0064d590: the carrier lets go when his exchange partner has just
    /// left the flag, or when a stack of the flag accepts the package (<see cref="FlagStacks{TPackage}.CannotAcceptPackage"/>).
    /// On a flag whose overflow place has room (<see cref="IFlagOverflowRule"/>, a remake addition) he lets go too.
    /// </summary>
    public virtual bool CanDrop(in FlagAdmissionContext a, bool swapped) =>
        Below?.CanDrop(a, swapped) ??
        swapped || !a.Flag.Stacks.CannotAcceptPackage(a.Package) || a.Flag.Stacks.HasOverflowRoom;

    /// <summary>
    /// The flag cannot take the package (<see cref="FlagStacks{TPackage}.CannotTakePackage"/>) and its overflow place, if it
    /// has one (<see cref="IFlagOverflowRule"/>, a remake addition; the original's flag has none), is full.
    /// </summary>
    protected virtual bool CannotTake(in FlagAdmissionContext a) => Lower?.CannotTake(a) ?? a.Flag.Stacks.CannotTakePackage(a.Package) && !a.Flag.Stacks.HasOverflowRoom;

    /// <summary>
    /// A refusal: <c>AddFlagFullWaitTick</c> S 006513b0 (blocked count +1, ticket <c>+= 19 − rank</c>), and every 180th time
    /// (the package's own count, so per package) the message <c>"!flag blocked"</c> (type 3, an empty argument) to the owner
    /// at the flag's cell, posted or refreshed (<c>PlayerMessages_SendOrRefreshToPlayer</c> S 005c0270: a pending one on the
    /// flag's cell only gets its 600 again, so a jammed flag keeps one row).
    /// </summary>
    protected virtual void Refuse(in FlagAdmissionContext a)
    {
        if (Lower is { } lower)
        {
            lower.Refuse(a);
            return;
        }
        var p = a.Package;
        // AddFlagFullWaitTick S 006513b0
        p.BlockedCount++;
        p.Ticket += FlagStacks<Package>.TicketBase - a.Transport.RankOf(p.Owner, p.Good);
        // PlayerMessages_SendOrRefreshToPlayer S 005c0270 (empty argument): a listed "!flag blocked" on the flag's cell is
        // refreshed, not listed again
        if (p.BlockedCount % FlagStacks<Package>.BlockedMessagePeriod == 0)
            a.Transport.World.Emit(new MessagePosted(p.Owner, TransportSystem.FlagBlockedMessage, TransportSystem.FlagBlockedMessageType,
                a.Flag.Cell) { Args = EmptyArgument, Refresh = true });
    }

    /// <summary>
    /// A package not registered on a flag: a higher ticket than the flag's announces itself (false), another one waits
    /// (false), the announced one is attached now (true).
    /// </summary>
    protected virtual bool AdmitByTicket(in FlagAdmissionContext a)
    {
        if (Lower is { } lower) return lower.AdmitByTicket(a);
        var stacks = a.Flag.Stacks;
        var p = a.Package;
        if (stacks.LastServedTicket < p.Ticket)
        {
            stacks.LastServedTicket = p.Ticket;
            return false;
        }
        if (p.Ticket != stacks.LastServedTicket) return false;
        a.Transport.AttachToFlag(p, a.Flag);
        return true;
    }
}

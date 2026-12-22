using Core.Game.Logic;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Transport.Kernels;

/// <summary>
/// What the flag rules read and write of a package (<c>NTransport::Package</c>, 0x108 bytes; streets-transport.md §2.5).
/// The transport system's package implements it; the stacks hold packages by reference (the original by id).
/// </summary>
public interface IFlagPackage
{
    /// <summary>
    /// The good (+0x18); a package is one unit.
    /// </summary>
    RegistryEntry Good { get; }

    /// <summary>
    /// The waiting priority at a full flag (+0x100).
    /// </summary>
    int Ticket { get; set; }

    /// <summary>
    /// Failed put-down attempts (+0x104).
    /// </summary>
    int BlockedCount { get; set; }
}

/// <summary>
/// The routing a stack's reserve rule asks of packages (<c>PackageStack::CannotAcceptReserveLast</c> S 00671590).
/// <typeparamref name="TWaypoint"/> is whatever names a next waypoint (the flag's cell).
/// </summary>
public interface IPackageRouting<in TPackage, TWaypoint> where TWaypoint : IEquatable<TWaypoint>
{
    /// <summary>
    /// The package has a building or a ship target and a next waypoint (<c>hasNextWaypoint</c>, +0x25).
    /// </summary>
    bool IsRouted(TPackage package);

    /// <summary>
    /// <c>hasNextWaypoint</c> (+0x25).
    /// </summary>
    bool HasNextWaypoint(TPackage package);

    /// <summary>
    /// <c>TransportMovement::GetNextWaypoint</c> S 0064ef90.
    /// </summary>
    TWaypoint NextWaypoint(TPackage package);

    /// <summary>
    /// The hop after the package's next waypoint: <c>ComputeNextHop(GetNextWaypoint(), force = false)</c> S 0064f3a0, which
    /// may fill the package's one-entry next-hop cache. Asked at most once per stack test.
    /// </summary>
    TWaypoint FollowingHop(TPackage package);
}

/// <summary>
/// <c>ai::logistics::PackageStack</c> (0x20 bytes; streets-transport.md §2.4): a capacity, a good filter (none = any good)
/// and the packages in push order. A stack holds one good at a time: a push sets the filter, removing the last package
/// clears it.
/// </summary>
public sealed partial class PackageStack<TPackage> where TPackage : class, IFlagPackage
{
    readonly List<TPackage> packages = new();

    internal PackageStack(int capacity) => Capacity = capacity;

    /// <summary>
    /// The capacity (+0x00): <c>cfg_setFlagPackageLimit</c> (<c>GameConfig+0x20</c>) at construction.
    /// </summary>
    public int Capacity { get; set; }

    /// <summary>
    /// The good filter (+0x04); null = empty stack, accepts any good.
    /// </summary>
    public RegistryEntry? GoodFilter { get; private set; }

    /// <summary>
    /// The packages in push order.
    /// </summary>
    public IReadOnlyList<TPackage> Packages => packages;

    /// <summary>
    /// The number of packages.
    /// </summary>
    public int Count => packages.Count;

    bool Rejects(RegistryEntry good) => GoodFilter is not null && !ReferenceEquals(GoodFilter, good);

    /// <summary>
    /// <c>PackageStack::Contains</c>.
    /// </summary>
    public bool Contains(TPackage package) => packages.Contains(package);

    /// <summary>
    /// <c>IsFullOrRejectsType</c> S 006713c0: filter set and another good, or <c>count &gt;= capacity</c>.
    /// </summary>
    public bool IsFullOrRejectsType(RegistryEntry good) => Rejects(good) || packages.Count >= Capacity;

    /// <summary>
    /// <c>CannotAccept</c> S 00671530: a package already on the stack is accepted; otherwise refused when the filter is
    /// another good or the stack is full.
    /// </summary>
    public bool CannotAccept(TPackage package)
    {
        if (Rejects(package.Good)) return true;
        if (Contains(package)) return false;
        return Capacity <= packages.Count;
    }

    /// <summary>
    /// <c>CannotAcceptReserveLast</c> S 00671590: like <see cref="CannotAccept"/>, except when exactly one place is left
    /// and the package is routed: then the place is refused when no routed package on the stack has a next waypoint
    /// other than the package's following hop, and granted as soon as one has.
    /// </summary>
    public bool CannotAcceptReserveLast<TWaypoint>(TPackage package, IPackageRouting<TPackage, TWaypoint> routing)
        where TWaypoint : IEquatable<TWaypoint>
    {
        if (Rejects(package.Good)) return true;
        if (Contains(package)) return false;
        if (packages.Count + 1 == Capacity && routing.IsRouted(package))
        {
            var hop = routing.FollowingHop(package);
            foreach (var p in packages)
                if (routing.HasNextWaypoint(p) && !routing.NextWaypoint(p).Equals(hop)) return false;
            return true;
        }
        return IsFullOrRejectsType(package.Good);
    }

    internal void Push(TPackage package)
    {
        packages.Add(package);
        GoodFilter = package.Good;
    }

    internal bool Remove(TPackage package)
    {
        bool removed = packages.Remove(package);
        if (packages.Count == 0) GoodFilter = null;
        return removed;
    }
}

/// <summary>
/// The package side of a flag: <c>ai::nnet::FlagPackageStacks</c> (<c>Flag+0x74</c>, 0xc4 bytes: a byte <c>active</c> and
/// six stacks; ctor S 0066b640) with the flag's <c>lastServedTicket</c> (<c>Flag+0x164</c>), which the admission protocol
/// keeps beside them (streets-transport.md §2.4, §3.9). Packages are iterated stack 0..5, in push order inside a stack
/// (<c>NNet_FlagPackageStacks_IterNext</c> S 0066cdd0); the six stacks are plain slots, not directions.
/// </summary>
public sealed partial class FlagStacks<TPackage> where TPackage : class, IFlagPackage
{
    /// <summary>
    /// The stacks of a flag (S 0066b640).
    /// </summary>
    public static int StackCount => 6;

    /// <summary>
    /// The ticket increment base: a failed attempt adds <c>19 - rank</c> (<c>AddFlagFullWaitTick</c> S 006513b0).
    /// </summary>
    public static int TicketBase => 19;

    /// <summary>
    /// The "!flag blocked" message goes out when the blocked count is a multiple of 180 (S 0064dae0).
    /// </summary>
    public static int BlockedMessagePeriod => 180;

    readonly PackageStack<TPackage>[] stacks;

    /// <summary>
    /// Six empty stacks of <c>capacity</c> each (<c>cfg_setFlagPackageLimit</c>, from the registry's game config), active.
    /// </summary>
    public FlagStacks(int capacity)
    {
        stacks = new PackageStack<TPackage>[StackCount];
        for (int i = 0; i < stacks.Length; i++) stacks[i] = new PackageStack<TPackage>(capacity);
    }

    /// <summary>
    /// The byte <c>active</c> (+0x00): 1 from the constructor; saved.
    /// </summary>
    public bool Active { get; set; } = true;

    /// <summary>
    /// <c>Flag+0x164</c>: the ticket announced for the next free place; -1 = none. Every attach and detach resets it.
    /// </summary>
    public int LastServedTicket { get; set; } = -1;

    /// <summary>
    /// The stack of an index 0..5.
    /// </summary>
    public PackageStack<TPackage> this[int index] => stacks[index];

    /// <summary>
    /// The packages, stack 0..5, in push order inside a stack, then the overflow place's (<see cref="Overflow"/>): a value that
    /// <c>foreach</c> walks without allocating (the carriers choose among them every tick), and a sequence for LINQ.
    /// </summary>
    public FlagPackages<TPackage> Packages => new(stacks, overflow);

    /// <summary>
    /// All six stacks and the overflow place are empty (the flag removal test of <c>RemoveBuilding</c>,
    /// village-buildings.md §3.5).
    /// </summary>
    public bool IsEmpty => overflow.Count == 0 && stacks.All(s => s.Count == 0);

    readonly List<TPackage> overflow = new();

    /// <summary>
    /// How many packages the overflow place holds at most (a remake addition, <see cref="IFlagOverflowRule"/>, set when the
    /// flag is made): 0 on the original's flag, which then behaves as the original's.
    /// </summary>
    [ModApi]
    public int OverflowCapacity { get; set; }

    /// <summary>
    /// The packages in the overflow place, in the order they came. Not part of the original's save: a load puts the packages
    /// on the flag that lie on no stack back into it, in package order (<see cref="RestoreOverflow"/>).
    /// </summary>
    [ModApi]
    public IReadOnlyList<TPackage> Overflow => overflow;

    /// <summary>
    /// The overflow place has room for one more package.
    /// </summary>
    [ModApi]
    public bool HasOverflowRoom => overflow.Count < OverflowCapacity;

    /// <summary>
    /// A loaded package that lies on the flag but on no stack back into the overflow place, while it has room; false when it has
    /// none.
    /// </summary>
    public bool RestoreOverflow(TPackage package)
    {
        if (!HasOverflowRoom || overflow.Contains(package)) return false;
        overflow.Add(package);
        return true;
    }

    /// <summary>
    /// <c>IsFullForGood</c> S 0066b6f0: all six stacks <see cref="PackageStack{TPackage}.IsFullOrRejectsType"/>, so the flag
    /// takes no further package of the good. What suppliers and the spill code ask.
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool IsFullForGood(RegistryEntry good)
    {
        foreach (var s in stacks)
            if (!s.IsFullOrRejectsType(good)) return false;
        return true;
    }

    /// <summary>
    /// <c>CannotAcceptPackage</c> S 0066b6b0: all six stacks <see cref="PackageStack{TPackage}.CannotAccept"/>. A package
    /// lying in the overflow place is accepted, as one already on a stack is (<see cref="PackageStack{TPackage}.CannotAccept"/>;
    /// the overflow place is a remake addition, empty on the original's flag).
    /// </summary>
    public bool CannotAcceptPackage(TPackage package)
    {
        if (overflow.Contains(package)) return false;
        foreach (var s in stacks)
            if (!s.CannotAccept(package)) return false;
        return true;
    }

    /// <summary>
    /// <c>CannotTakePackage</c> S 0066b970, the carrier's admission test: scanning the stacks 0..5, false at the first
    /// empty stack, at a stack holding the package, or as soon as two stacks accept it; true otherwise. Once all six
    /// stacks are in use the last free place of the flag is held back. A package lying in the overflow place is taken, as one
    /// on a stack is (the overflow place is a remake addition, empty on the original's flag): a carrier whose package was
    /// registered there on his way is neither refused by the flag nor kept from putting it down.
    /// </summary>
    public bool CannotTakePackage(TPackage package)
    {
        if (overflow.Contains(package)) return false;
        int accepting = 0;
        foreach (var s in stacks)
        {
            if (s.Count == 0 || s.Contains(package)) return false;
            if (!s.CannotAccept(package) && ++accepting > 1) return false;
        }
        return true;
    }

    /// <summary>
    /// The stack that holds a package (<c>FindStackOfPackage</c> S 0066b830), or null.
    /// </summary>
    public PackageStack<TPackage>? FindStackOf(TPackage package)
    {
        foreach (var s in stacks)
            if (s.Contains(package)) return s;
        return null;
    }

    /// <summary>
    /// <c>FlagPackageStacks::AddPackage</c> S 0066b730: scanning 0..5, the first stack that passes the reserve rule takes
    /// the package, unless two earlier stacks passed the plain test (and failed only the reserve rule): then the first of
    /// those. When no stack passes the reserve rule, the first stack passing the plain test takes it; when none does,
    /// the package is stored on <b>no</b> stack (answer false), although the caller registers it on the flag; a flag with an
    /// overflow place that has room (<see cref="OverflowCapacity"/>, a remake addition) takes it there instead.
    /// </summary>
    public bool AddPackage<TWaypoint>(TPackage package, IPackageRouting<TPackage, TWaypoint> routing) where TWaypoint : IEquatable<TWaypoint>
    {
        int plainAccepting = 0, firstPlain = -1;
        for (int i = 0; i < stacks.Length; i++)
        {
            if (!stacks[i].CannotAcceptReserveLast(package, routing))
            {
                stacks[plainAccepting > 1 ? firstPlain : i].Push(package);
                return true;
            }
            if (plainAccepting < 2 && !stacks[i].CannotAccept(package))
            {
                if (plainAccepting == 0) firstPlain = i;
                plainAccepting++;
            }
        }
        if (firstPlain < 0)
        {
            // the overflow place (remake addition, capacity 0 unless a mod gives one): the original stores the package on no stack
            if (!HasOverflowRoom) return false;
            overflow.Add(package);
            return true;
        }
        stacks[firstPlain].Push(package);
        return true;
    }

    /// <summary>
    /// <c>FlagPackageStacks::RemovePackage</c> S 0066b7e0: takes the package off its stack (stable); false when it is on
    /// none.
    /// </summary>
    public bool RemovePackage(TPackage package) => FindStackOf(package)?.Remove(package) ?? overflow.Remove(package);

    /// <summary>
    /// The flag side of <c>TransportLink_AttachPackageToFlag</c> S 0053c980 (the caller sets the package's flag reference
    /// first and raises "attached" after): <see cref="AddPackage"/>, the package's ticket and blocked count to 0, the
    /// flag's <see cref="LastServedTicket"/> to -1. Answers whether a stack took it.
    /// </summary>
    public bool Attach<TWaypoint>(TPackage package, IPackageRouting<TPackage, TWaypoint> routing) where TWaypoint : IEquatable<TWaypoint>
    {
        bool stored = AddPackage(package, routing);
        package.Ticket = 0;
        package.BlockedCount = 0;
        LastServedTicket = -1;
        return stored;
    }

    /// <summary>
    /// The flag side of <c>TransportLink_DetachPackageFromFlag</c> S 0053c9d0 (the caller raises "detached" first and
    /// clears the package's flag reference): off its stack, <see cref="LastServedTicket"/> to -1, ticket and blocked count
    /// to 0.
    /// </summary>
    public void Detach(TPackage package)
    {
        RemovePackage(package);
        LastServedTicket = -1;
        package.Ticket = 0;
        package.BlockedCount = 0;
    }

    /// <summary>
    /// Steps 3 to 5 of <c>Transport_CarrierTryPlacePackageOnFlag</c> S 0064dae0 (steps 1 and 2, the exchange reservation,
    /// the final destination and the swap partner, are the caller's, which needs the carrier):
    /// <list type="number">
    /// <item><see cref="CannotTakePackage"/>: <c>BlockedCount += 1</c>, <c>Ticket += 19 - rank</c> (<c>rank</c> = the
    /// owner's transport priority of the good, S 006513b0); the "!flag blocked" message is due when the blocked count is
    /// a multiple of 180; refused.</item>
    /// <item>A package not yet registered on a flag: <c>LastServedTicket &lt; Ticket</c> → announce (<c>LastServedTicket =
    /// Ticket</c>), refused; <c>Ticket != LastServedTicket</c> → refused; equal → attached (<see cref="Attach"/>).</item>
    /// <item>Allowed.</item>
    /// </list>
    /// The first try after a place became free announces the ticket, the next try with the same ticket is admitted; a
    /// package with a higher ticket that announces in between takes precedence.
    /// </summary>
    public Admission TryAdmit<TWaypoint>(TPackage package, int rank, bool registeredOnFlag, IPackageRouting<TPackage, TWaypoint> routing)
        where TWaypoint : IEquatable<TWaypoint>
    {
        if (CannotTakePackage(package))
        {
            package.BlockedCount++;
            package.Ticket += TicketBase - rank;
            return new Admission(AdmissionKind.Blocked, package.BlockedCount % BlockedMessagePeriod == 0);
        }
        if (!registeredOnFlag)
        {
            if (LastServedTicket < package.Ticket)
            {
                LastServedTicket = package.Ticket;
                return new Admission(AdmissionKind.Announced, false);
            }
            if (package.Ticket != LastServedTicket) return new Admission(AdmissionKind.NotItsTurn, false);
            Attach(package, routing);
            return new Admission(AdmissionKind.Attached, false);
        }
        return new Admission(AdmissionKind.AlreadyRegistered, false);
    }

    /// <summary>
    /// <c>CanSwapPackagesAtFlag</c> S 0064d120: the carried package may be put down in exchange for <c>partner</c> when both
    /// are the same good, when this flag is not full for the carried good, or when the partner is the only package on
    /// its stack (taking it frees the stack). A partner on no stack of this flag gives false (the original reads a null
    /// stack there).
    /// </summary>
    public bool CanSwap(TPackage carried, TPackage partner)
    {
        if (ReferenceEquals(carried.Good, partner.Good)) return true;
        if (!IsFullForGood(carried.Good)) return true;
        return FindStackOf(partner) is { Count: 1 };
    }
}

/// <summary>
/// The outcome of <see cref="FlagStacks{TPackage}.TryAdmit"/>.
/// </summary>
public enum AdmissionKind
{
    /// <summary>
    /// The flag cannot take the package (all stacks in use and fewer than two accept it); ticket and blocked count grew.
    /// </summary>
    Blocked,

    /// <summary>
    /// A place is free and the package announced its ticket; it may come at the next try.
    /// </summary>
    Announced,

    /// <summary>
    /// A place is free but another package announced a higher ticket.
    /// </summary>
    NotItsTurn,

    /// <summary>
    /// The package was attached to the flag now.
    /// </summary>
    Attached,

    /// <summary>
    /// The package was already registered on a flag; nothing to admit.
    /// </summary>
    AlreadyRegistered,
}

/// <summary>
/// The outcome of an admission test.
/// </summary>
/// <param name="Kind">What happened.</param>
/// <param name="PostBlockedMessage">Send the player message type 3 <c>"!flag blocked"</c> at the flag's cell to the
/// package's owner.</param>
public readonly record struct Admission(AdmissionKind Kind, bool PostBlockedMessage)
{
    /// <summary>
    /// The answer of <c>Transport_CarrierTryPlacePackageOnFlag</c>: the settler may walk on and drop.
    /// </summary>
    public bool Allowed => Kind is AdmissionKind.Attached or AdmissionKind.AlreadyRegistered;
}

/// <summary>
/// The packages of a flag's stacks (<see cref="FlagStacks{TPackage}.Packages"/>): stack 0..5, in push order inside a stack, then
/// the overflow place's.
/// </summary>
public readonly struct FlagPackages<TPackage> : IEnumerable<TPackage> where TPackage : class, IFlagPackage
{
    readonly PackageStack<TPackage>[] stacks;
    readonly List<TPackage> overflow;

    internal FlagPackages(PackageStack<TPackage>[] stacks, List<TPackage> overflow)
    {
        this.stacks = stacks;
        this.overflow = overflow;
    }

    public Enumerator GetEnumerator() => new(stacks, overflow);

    IEnumerator<TPackage> IEnumerable<TPackage>.GetEnumerator() => GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// The walk's place: the stack (the overflow place after the last) and the index in it.
    /// </summary>
    public struct Enumerator : IEnumerator<TPackage>
    {
        readonly PackageStack<TPackage>[] stacks;
        readonly List<TPackage> overflow;
        int stack, index;

        internal Enumerator(PackageStack<TPackage>[] stacks, List<TPackage> overflow)
        {
            this.stacks = stacks;
            this.overflow = overflow;
            index = -1;
        }

        public readonly TPackage Current => stack < stacks.Length ? stacks[stack].Packages[index] : overflow[index];

        readonly object System.Collections.IEnumerator.Current => Current;

        public bool MoveNext()
        {
            index++;
            while (stack < stacks.Length)
            {
                if (index < stacks[stack].Count) return true;
                stack++;
                index = 0;
            }
            return index < overflow.Count;
        }

        public void Reset()
        {
            stack = 0;
            index = -1;
        }

        public readonly void Dispose() { }
    }
}

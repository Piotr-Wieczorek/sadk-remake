using Core.Game.Transport.Kernels;
using Sadk.Engine.Registry;

namespace Sadk.Tests.Simulation.Kernels;

/// <summary>
/// Transport (streets-transport.md §2.4, §3.8, §3.9, §3.11): flag stacks with the reserve rules, ticket admission, the
/// exchange and choice rules, the need index.
/// </summary>
public class TransportKernelTests
{
    readonly KernelContent c = new();

    static int Capacity => 2;   // cfg_setFlagPackageLimit(2), config.lua

    sealed class Pkg : IFlagPackage
    {
        public Pkg(RegistryEntry good, string? waypoint = null, string? following = null)
        {
            Good = good;
            Waypoint = waypoint;
            Following = following;
        }

        public RegistryEntry Good { get; }
        public int Ticket { get; set; }
        public int BlockedCount { get; set; }
        public string? Waypoint { get; }
        public string? Following { get; }
        public override string ToString() => $"{Good.Key}→{Waypoint}";
    }

    /// <summary>
    /// A package is routed when it has a waypoint; its following hop is given.
    /// </summary>
    sealed class Routing : IPackageRouting<Pkg, string>
    {
        public int HopQueries { get; private set; }
        public bool IsRouted(Pkg p) => p.Waypoint is not null;
        public bool HasNextWaypoint(Pkg p) => p.Waypoint is not null;
        public string NextWaypoint(Pkg p) => p.Waypoint ?? "";
        public string FollowingHop(Pkg p)
        {
            HopQueries++;
            return p.Following ?? "";
        }
    }

    readonly Routing routing = new();

    /// <summary>
    /// A flag whose stack <c>i</c> holds <c>layout[i].Count</c> packages of <c>layout[i].Good</c>: each stack is filled to the
    /// capacity in turn (the first accepting stack takes a package), then the extra packages are taken off again.
    /// </summary>
    FlagStacks<Pkg> Layout(params (RegistryEntry Good, int Count)[] layout)
    {
        var f = new FlagStacks<Pkg>(Capacity);
        var extra = new List<Pkg>();
        foreach (var (good, count) in layout)
            for (int i = 0; i < Capacity; i++)
            {
                var p = new Pkg(good);
                Assert.True(f.AddPackage(p, routing));
                if (i >= count) extra.Add(p);
            }
        foreach (var p in extra) f.RemovePackage(p);
        for (int i = 0; i < layout.Length; i++) Assert.Equal(layout[i].Count, f[i].Count);
        return f;
    }

    [Fact]
    public void AFlagHoldsSixStacksOfTwo()
    {
        var f = new FlagStacks<Pkg>(Capacity);
        for (int i = 0; i < 12; i++) Assert.True(f.AddPackage(new Pkg(c.Corn), routing));
        Assert.All(Enumerable.Range(0, 6), i => Assert.Equal(2, f[i].Count));
        Assert.True(f.IsFullForGood(c.Corn));
        var extra = new Pkg(c.Corn);
        Assert.False(f.Attach(extra, routing));           // stored on no stack, although the caller registers it
        Assert.Equal(12, f.Packages.Count());
    }

    /// <summary>
    /// A package in the overflow place (a remake addition) is taken and accepted by its flag, as one on a stack is; another
    /// package is not while the place is taken.
    /// </summary>
    [Fact]
    public void APackageInTheOverflowPlaceIsTakenAsOneOnAStack()
    {
        var f = new FlagStacks<Pkg>(Capacity) { OverflowCapacity = 1 };
        for (int i = 0; i < 12; i++) Assert.True(f.AddPackage(new Pkg(c.Corn), routing));
        var extra = new Pkg(c.Corn);
        Assert.False(f.CannotTakePackage(extra) && !f.HasOverflowRoom);
        Assert.True(f.Attach(extra, routing));
        Assert.Equal(new[] { extra }, f.Overflow);
        Assert.False(f.CannotTakePackage(extra));
        Assert.False(f.CannotAcceptPackage(extra));
        var stranger = new Pkg(c.Corn);
        Assert.True(f.CannotTakePackage(stranger));
        Assert.True(f.CannotAcceptPackage(stranger));
        Assert.False(f.HasOverflowRoom);
    }

    [Fact]
    public void AStackHoldsOneGoodAtATime()
    {
        var bread = new Pkg(c.Bread);
        var f = new FlagStacks<Pkg>(Capacity);
        f.AddPackage(bread, routing);
        Assert.Same(c.Bread, f[0].GoodFilter);
        Assert.True(f[0].IsFullOrRejectsType(c.Corn));
        Assert.True(f.AddPackage(new Pkg(c.Corn), routing));
        Assert.Equal(1, f[1].Count);
        f.RemovePackage(bread);
        Assert.Null(f[0].GoodFilter);
        Assert.False(f.IsEmpty);
    }

    [Fact]
    public void TheCarrierTestHoldsTheLastPlaceBack()
    {
        var corn = new Pkg(c.Corn);
        Assert.False(new FlagStacks<Pkg>(Capacity).CannotTakePackage(corn));
        // stacks 0..4 full, one corn on stack 5: one place left for corn, held back from carriers
        var f = Layout((c.Corn, 2), (c.Bread, 2), (c.Flour, 2), (c.Plank, 2), (c.Stone, 2), (c.Corn, 1));
        Assert.True(f.CannotTakePackage(corn));
        Assert.False(f.CannotAcceptPackage(corn));       // the plain test still sees the place
        Assert.False(f.IsFullForGood(c.Corn));            // and so do suppliers and the spill
        // two stacks with room for corn: admitted
        var g = Layout((c.Corn, 1), (c.Bread, 2), (c.Flour, 2), (c.Plank, 2), (c.Stone, 2), (c.Corn, 1));
        Assert.False(g.CannotTakePackage(corn));
        // an empty stack: admitted
        var h = Layout((c.Corn, 2), (c.Bread, 2), (c.Flour, 2), (c.Plank, 2), (c.Stone, 2), (c.Corn, 0));
        Assert.False(h.CannotTakePackage(corn));
        // a package already on the flag
        Assert.False(f.CannotTakePackage(f[5].Packages[0]));
    }

    [Fact]
    public void TheLastPlaceOfAStackIsKeptForAnotherDirection()
    {
        // stack 0 holds one package bound for B; a newcomer whose following hop is also B is not given the last place
        var toB = new Pkg(c.Corn, "B");
        var f = new FlagStacks<Pkg>(Capacity);
        f.AddPackage(toB, routing);
        var alsoB = new Pkg(c.Corn, "X", following: "B");
        f.AddPackage(alsoB, routing);
        Assert.True(f[1].Contains(alsoB));
        Assert.Equal(1, routing.HopQueries);              // asked once, for the stack with one place left
        // a newcomer heading elsewhere afterwards may take it
        var toC = new Pkg(c.Corn, "X", following: "C");
        f.AddPackage(toC, routing);
        Assert.True(f[0].Contains(toC));
        // an unrouted package is not held to the rule
        var g = new FlagStacks<Pkg>(Capacity);
        g.AddPackage(new Pkg(c.Corn, "B"), routing);
        var free = new Pkg(c.Corn);
        g.AddPackage(free, routing);
        Assert.True(g[0].Contains(free));
    }

    [Fact]
    public void TwoEarlierPlainPlacesWinOverALaterReservePlace()
    {
        var f = new FlagStacks<Pkg>(Capacity);
        var a = new Pkg(c.Corn, "B", following: "Q");
        var b = new Pkg(c.Corn, "B", following: "B");
        f.AddPackage(a, routing);                          // stack 0
        f.AddPackage(b, routing);                          // stack 0 keeps its last place from another package for B
        Assert.True(f[1].Contains(b));
        // stacks 0 and 1 each refuse their last place by the reserve rule but pass the plain test; stack 2 passes the
        // reserve rule, yet the package goes to the first of the two earlier stacks
        var n = new Pkg(c.Corn, "X", following: "B");
        f.AddPackage(n, routing);
        Assert.True(f[0].Contains(n));
        Assert.Equal(0, f[2].Count);
    }

    [Fact]
    public void ATicketAnnouncedFirstStillLosesToAHigherOne()
    {
        // the whole flag is in use and full for bread and flour
        var f = Layout((c.Corn, 2), (c.Corn, 2), (c.Plank, 2), (c.Plank, 2), (c.Stone, 2), (c.Stone, 2));
        var p1 = new Pkg(c.Bread);   // rank 3
        var p2 = new Pkg(c.Flour);   // rank 10
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(AdmissionKind.Blocked, f.TryAdmit(p1, 3, false, routing).Kind);
            Assert.Equal(AdmissionKind.Blocked, f.TryAdmit(p2, 10, false, routing).Kind);
        }
        Assert.Equal((48, 3), (p1.Ticket, p1.BlockedCount));   // 3 × (19 - 3)
        Assert.Equal((27, 3), (p2.Ticket, p2.BlockedCount));   // 3 × (19 - 10)

        // a carrier takes both corn packages of stack 0 away: a stack is empty again
        foreach (var p in f[0].Packages.ToArray()) f.Detach(p);
        Assert.Equal(-1, f.LastServedTicket);
        Assert.Equal(AdmissionKind.Announced, f.TryAdmit(p2, 10, false, routing).Kind);
        Assert.Equal(27, f.LastServedTicket);
        Assert.Equal(AdmissionKind.Announced, f.TryAdmit(p1, 3, false, routing).Kind);
        Assert.Equal(48, f.LastServedTicket);
        Assert.Equal(AdmissionKind.NotItsTurn, f.TryAdmit(p2, 10, false, routing).Kind);
        var admitted = f.TryAdmit(p1, 3, false, routing);
        Assert.Equal(AdmissionKind.Attached, admitted.Kind);
        Assert.True(admitted.Allowed);
        Assert.True(f[0].Contains(p1));
        Assert.Equal((0, 0, -1), (p1.Ticket, p1.BlockedCount, f.LastServedTicket));
        // a package already registered on a flag is simply allowed when there is room
        Assert.Equal(AdmissionKind.AlreadyRegistered, Layout((c.Corn, 1)).TryAdmit(new Pkg(c.Corn), 0, true, routing).Kind);
    }

    [Fact]
    public void TheBlockedMessageComesEveryHundredEightyFailures()
    {
        var f = Layout((c.Corn, 2), (c.Corn, 2), (c.Corn, 2), (c.Corn, 2), (c.Corn, 2), (c.Corn, 2));
        var p = new Pkg(c.Bread);
        var messages = Enumerable.Range(1, 400).Where(_ => f.TryAdmit(p, 5, false, routing).PostBlockedMessage).ToArray();
        Assert.Equal(new[] { 180, 360 }, messages);
        Assert.Equal(400 * 14, p.Ticket);
    }

    [Fact]
    public void AnExchangeIsAllowedForTheSameGoodARoomyFlagOrALonePartner()
    {
        var full = Layout((c.Corn, 2), (c.Corn, 2), (c.Plank, 2), (c.Plank, 2), (c.Stone, 2), (c.Bread, 1));
        var carried = new Pkg(c.Corn);
        Assert.True(full.CanSwap(carried, full[0].Packages[0]));          // same good
        Assert.True(full.CanSwap(new Pkg(c.Bread), full[2].Packages[0]));  // room for bread on stack 5
        Assert.True(full.CanSwap(new Pkg(c.Flour), full[5].Packages[0]));  // the bread is alone on its stack
        Assert.False(full.CanSwap(new Pkg(c.Flour), full[2].Packages[0])); // the plank has a sibling
        Assert.False(full.CanSwap(new Pkg(c.Flour), new Pkg(c.Plank)));     // a partner on no stack of this flag
    }

    sealed class Node
    {
        public Node(string name, FlagStacks<Pkg>? stacks = null)
        {
            Name = name;
            Stacks = stacks ?? new FlagStacks<Pkg>(Capacity);
        }

        public string Name { get; }
        public FlagStacks<Pkg> Stacks { get; }
        public override string ToString() => Name;
    }

    PackageChoice<Node, Pkg> Choice(Dictionary<RegistryEntry, int> ranks) =>
        new(n => n.Stacks, (p, n) => p.Waypoint == n.Name, (_, g) => ranks.TryGetValue(g, out int r) ? r : 0);

    [Fact]
    public void TheLowestRankIsCarriedFirstUnlessTheFarFlagIsFull()
    {
        var ranks = new Dictionary<RegistryEntry, int> { [c.Bread] = 5, [c.Corn] = 6, [c.Plank] = 3, [c.Stone] = 4, [c.Flour] = 8 };
        var s = new Node("S");
        var e = new Node("E");
        var bread = new Pkg(c.Bread, "E");
        var corn = new Pkg(c.Corn, "E");
        s.Stacks.AddPackage(corn, routing);
        s.Stacks.AddPackage(bread, routing);
        var choice = Choice(ranks);
        Assert.Same(bread, choice.FindBestPackageToCarry(s, e));

        // the far flag full for bread (one corn place left) and no exchange partner there: bread scores 55, corn 6
        var full = new Node("E", Layout((c.Corn, 1), (c.Plank, 2), (c.Stone, 2), (c.Flour, 2), (c.Plank, 2), (c.Stone, 2)));
        Assert.True(full.Stacks.IsFullForGood(c.Bread));
        Assert.Same(corn, choice.FindBestPackageToCarry(s, full));

        // a package on the far flag waiting to go the other way, alone on its stack, is an exchange partner for bread:
        // no penalty, bread is carried first again
        var e2 = new Node("E2", Layout((c.Corn, 1), (c.Plank, 2), (c.Stone, 2), (c.Flour, 2), (c.Plank, 2)));
        var toS = new Pkg(c.Stone, "S");
        e2.Stacks.AddPackage(toS, routing);
        Assert.True(e2.Stacks[5].Contains(toS));
        Assert.True(e2.Stacks.IsFullForGood(c.Bread));
        var s2 = new Node("S");
        var corn2 = new Pkg(c.Corn, "E2");
        var bread2 = new Pkg(c.Bread, "E2");
        s2.Stacks.AddPackage(corn2, routing);
        s2.Stacks.AddPackage(bread2, routing);
        Assert.Same(toS, choice.FindBestSwapPackageOnFlag(e2, s2, bread2));
        Assert.Same(bread2, choice.FindBestPackageToCarry(s2, e2));
    }

    [Fact]
    public void OnATieTheCarrierTakesThePackageFromTheEndFlag()
    {
        var ranks = new Dictionary<RegistryEntry, int> { [c.Bread] = 5, [c.Corn] = 5 };
        var s = new Node("S");
        var e = new Node("E");
        var fromS = new Pkg(c.Bread, "E");
        var fromE = new Pkg(c.Corn, "S");
        s.Stacks.AddPackage(fromS, routing);
        e.Stacks.AddPackage(fromE, routing);
        var choice = Choice(ranks);
        Assert.Same(fromE, choice.ChooseOnStreet(s, e, standingOn: null));
        Assert.Same(fromS, choice.ChooseOnStreet(s, e, standingOn: s));   // standing on S: S first
        Assert.Null(choice.ChooseOnStreet(new Node("A"), new Node("B"), null));
    }

    [Fact]
    public void NeedEntriesAreVisitedByRankThenByFirstUse()
    {
        var ranks = new Dictionary<RegistryEntry, int> { [c.Corn] = 6, [c.Bread] = 5, [c.Flour] = 8, [c.Plank] = 5, [c.Stone] = 5 };
        var index = new NeedIndex<string>();
        index.Add(0, 0, c.Corn, "corn1");
        index.Add(0, 0, c.Bread, "bread1");
        index.Add(0, 0, c.Flour, "flour1");
        index.Add(0, 0, c.Plank, "plank1");
        index.RebuildVisitOrder(0, true, g => ranks[g]);
        Assert.Equal(new[] { c.Bread, c.Plank, c.Corn, c.Flour }, index.VisitOrder(0, 0).Select(b => b.Good));

        // entries are never removed: bread keeps its place before plank after its needs are gone and come back
        index.Remove(0, 0, c.Bread, "bread1");
        index.Add(0, 0, c.Stone, "stone1");
        index.Add(0, 0, c.Bread, "bread2");
        Assert.Equal(new[] { c.Corn, c.Bread, c.Flour, c.Plank, c.Stone }, index.Entries(0, 0).Select(b => b.Good));
        index.RebuildVisitOrder(0, true, g => ranks[g]);
        Assert.Equal(new[] { c.Bread, c.Plank, c.Stone, c.Corn, c.Flour }, index.VisitOrder(0, 0).Select(b => b.Good));

        // an inactive slot keeps its old order: the new entry is not visited
        index.Add(0, 0, c.Mutton, "mutton1");
        index.RebuildVisitOrder(0, false, _ => 0);
        Assert.DoesNotContain(c.Mutton, index.VisitOrder(0, 0).Select(b => b.Good));
        Assert.Throws<InvalidOperationException>(() => index.Remove(0, 2, c.Corn, "corn1"));   // §10 Q8: the entry must exist
    }

    [Fact]
    public void TheDispatcherVisitsOneNodePerNetworkInPlayerAndCategoryOrder()
    {
        var index = new NeedIndex<string>();
        // needs named "<id>@<network>"
        index.Add(1, 0, c.Bread, "b1@n1");
        index.Add(1, 0, c.Bread, "b2@n2");
        index.Add(1, 0, c.Bread, "b3@n1");
        index.Add(0, 2, c.Corn, "c1@n1");
        index.Add(0, 1, c.Corn, "c2@n1");
        index.Add(0, 0, c.Plank, "p1@n3");
        var visits = index.Visit(_ => true, (_, _) => 0, n => n.Split('@')[1]).Select(v => (v.Player, v.Bucket.Category, v.Node)).ToList();
        Assert.Equal(new[] { (0, 0, "p1@n3"), (0, 1, "c2@n1"), (0, 2, "c1@n1"), (1, 0, "b1@n1"), (1, 0, "b2@n2") }, visits);
    }
}

using Sadk.Engine.Simulation;
using Core.Game.Net;
using Core.Game.Net.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Sadk.Tests.Simulation.Kernels;

/// <summary>
/// The street net (streets-transport.md §3.4, §3.6, §3.7): the float32 length, the traffic period and upgrade, the flag
/// graph search with its tie rules, the busy penalty and the path-cost cache.
/// </summary>
public class NetKernelTests
{
    sealed class Street : INetStreet
    {
        public Street(ulong id, int length)
        {
            Id = id;
            Length = length;
        }

        public ulong Id { get; }
        public int Length { get; set; }
        public bool HasCarrier { get; set; } = true;
        public bool Loaded { get; set; }
        public bool IsUsable(int netKind) => netKind == 1 || HasCarrier;
        public bool HasCarrierWithFreeHands => HasCarrier && !Loaded;
    }

    sealed class Flag : INetFlag<Flag, Street>
    {
        public Flag(ulong id, string name)
        {
            Id = id;
            Name = name;
        }

        public ulong Id { get; }
        public string Name { get; }
        public int Owner => 0;
        public ulong[] Continent { get; } = { 1, 1 };
        public ulong NetContinent(int netKind) => Continent[netKind];
        public int SearchMark { get; set; } = -1;
        public List<FlagLink<Flag, Street>> LinkList { get; } = new();
        public IReadOnlyList<FlagLink<Flag, Street>> Links => LinkList;
        public override string ToString() => Name;
    }

    sealed class Graph
    {
        readonly List<Flag> flags = new();
        ulong nextId = 100;

        public Flag this[string name] => flags.Single(f => f.Name == name);

        public Flag Add(string name)
        {
            var f = new Flag(nextId++, name);
            flags.Add(f);
            return f;
        }

        /// <summary>
        /// Links two flags with a street, appended to both link lists (the attach order).
        /// </summary>
        public Street Link(string a, string b, int length)
        {
            var s = new Street(nextId++, length);
            this[a].LinkList.Add(new(this[b], s));
            this[b].LinkList.Add(new(this[a], s));
            return s;
        }

        public FlagPathFinder<Flag, Street> Finder() => new(_ => flags);

        public FlagPathFinder<Flag, Street, OneWay> Finder(OneWay costs) => new(_ => flags, costs);
    }

    // link answers of a mod (net.routing's shape): the original's, but `street` may be taken only leaving `from`
    readonly struct OneWay(Street street, Flag from) : ILinkCosts<Flag, Street>
    {
        public bool Usable(Flag a, Flag b, Street s, int netKind) => s.IsUsable(netKind) && (!ReferenceEquals(s, street) || ReferenceEquals(a, from));

        public int Cost(Flag a, Flag b, Street s, int netKind, bool penalty, ulong? preferred) =>
            FlagPathFinder<Flag, Street>.LinkCost(s, netKind, penalty, preferred);
    }

    /// <summary>
    /// The finder asks its link answers in the step's direction, in the search and in the walk back alike: a street one way
    /// only gives another route there than back, and the cost, the route and the next hop agree.
    /// </summary>
    [Fact]
    public void TheLinkAnswersAreAskedInTheStepsDirection()
    {
        var g = new Graph();
        g.Add("A");
        g.Add("B");
        g.Add("C");
        g.Link("A", "B", 1);
        var bc = g.Link("B", "C", 1);
        g.Link("A", "C", 5);
        var finder = g.Finder(new OneWay(bc, g["C"]));                      // B–C only from C to B
        Assert.True(finder.Search(g["A"], g["C"], 1, false));
        Assert.Equal(5, finder.PathCost());
        Assert.Equal(new[] { "C", "A" }, finder.CollectPath().Select(f => f.Name));
        Assert.Same(g["C"], finder.GetNextHopFlag(g["A"], g["C"], 1, false));
        Assert.True(finder.Search(g["C"], g["A"], 1, false));
        Assert.Equal(2, finder.PathCost());
        Assert.Equal(new[] { "A", "B", "C" }, finder.CollectPath().Select(f => f.Name));
        Assert.Same(g["B"], finder.GetNextHopFlag(g["C"], g["A"], 1, false));
        // the original's answers take B both ways
        var both = g.Finder();
        Assert.True(both.Search(g["A"], g["C"], 1, false));
        Assert.Equal(2, both.PathCost());
    }

    [Theory]
    [InlineData(3, 7)]     // 7.9999995 in float32, not 8
    [InlineData(6, 15)]
    [InlineData(30, 79)]
    public void ClassTwoStepsSumBelowTheirExactValue(int steps, int length) =>
        Assert.Equal(length, StreetLength.Measure(Enumerable.Repeat(new StreetStep(2, -2, false), steps)));

    [Fact]
    public void StepTermsFollowTheSlopeClassBothWays()
    {
        Assert.Equal(0x402AAAAAu, BitConverter.SingleToUInt32Bits(StreetLength.StepTerm(new StreetStep(2, -2, false))));
        Assert.Equal(2.0f, StreetLength.StepTerm(new StreetStep(0, 0, false)));
        Assert.Equal(2.25f, StreetLength.StepTerm(new StreetStep(1, -1, false)));
        Assert.Equal(2.25f, StreetLength.StepTerm(new StreetStep(-1, 1, false)));   // downhill one way, uphill back
        Assert.Equal(3.5f, StreetLength.StepTerm(new StreetStep(3, -3, false)));
        Assert.Equal(3.5f, StreetLength.StepTerm(new StreetStep(4, -4, false)));
        Assert.Equal(2.0f, StreetLength.StepTerm(new StreetStep(5, -5, false)));    // classes above 4 count as level
        Assert.Equal(2.0f, StreetLength.StepTerm(new StreetStep(3, -3, true)));     // water: 1.0 both ways
        Assert.Equal(8, StreetLength.Measure(Enumerable.Repeat(new StreetStep(0, 0, false), 4)));
        Assert.Equal(0, StreetLength.Measure(Array.Empty<StreetStep>()));
    }

    // the kernel with core.game's net.streetUpgrade (the original's switch of S 00668e10); "second" stands for a tribe with a
    // second-carrier good
    static readonly RegistryEntry Oxen = NewGood();

    static RegistryEntry NewGood()
    {
        var r = new Sadk.Engine.Registry.Registry();
        BaseKinds.Register(r, "engine");
        r.Define(BaseKinds.Good, "oxen", new GoodDef { Name = "Oxen" }, "core.game", 0x301);
        return r.Get(BaseKinds.Good, "oxen");
    }

    static StreetOrder Up(StreetTraffic t, bool second, bool first, bool secondValid, bool open, out bool upgraded) =>
        t.Update(10, new CoreGameStreetUpgrade(), new StreetUpgradeQuery(0, null, t.Type, t.AvgTraffic, second ? Oxen : null, first, secondValid, open),
            out upgraded);

    [Fact]
    public void TrafficIsMeasuredEvery6001UpdatesAndUpgradesAbove130()
    {
        var t = new StreetTraffic();
        bool upgraded = false;
        for (int i = 0; i < 6000; i++)
        {
            if (i < 27) t.TrafficCount++;
            Up(t, true, true, false, false, out upgraded);
            Assert.False(upgraded);
        }
        Assert.Equal(27, t.TrafficCount);
        // the 6001st update measures, upgrades, and the same update already orders the second carrier
        Assert.Equal(StreetOrder.SecondCarrier, Up(t, true, true, false, false, out upgraded));
        Assert.True(upgraded);
        Assert.Equal(135f, t.AvgTraffic);                    // (0 + 10 · 27) · 0.5
        Assert.Equal(StreetType.Upgraded, t.Type);
        Assert.Equal((0, 0), (t.TickCounter, t.TrafficCount));
        // an upgraded street orders its first carrier when that slot is empty ([original-bug] S 00668e10: the original orders
        // only the second), else its second
        Assert.Equal(StreetOrder.FirstCarrier, Up(t, true, false, false, false, out _));
        Assert.Equal(StreetOrder.SecondCarrier, Up(t, true, true, false, false, out _));
        Assert.Equal(StreetOrder.None, Up(t, true, false, false, true, out _));
    }

    [Fact]
    public void ExactlyOneHundredThirtyDoesNotUpgradeNorDoesATribeWithoutSecondCarrier()
    {
        var even = new StreetTraffic { TrafficCount = 26, TickCounter = 6000 };
        Up(even, true, true, false, false, out bool upgraded);
        Assert.False(upgraded);
        Assert.Equal(130f, even.AvgTraffic);
        // the next period halves the average when nothing was carried
        even.TickCounter = 6000;
        Up(even, true, true, false, false, out _);
        Assert.Equal(65f, even.AvgTraffic);

        var scots = new StreetTraffic { TrafficCount = 100, TickCounter = 6000 };
        Up(scots, false, true, false, false, out upgraded);
        Assert.False(upgraded);
        Assert.Equal(StreetType.Land, scots.Type);
        Assert.Equal(StreetOrder.FirstCarrier, Up(scots, false, false, false, false, out _));
        Assert.Equal(StreetOrder.None, Up(new StreetTraffic { Type = StreetType.Sea }, true, false, false, false, out _));
        Assert.Equal(StreetOrder.FirstCarrier, Up(new StreetTraffic { Type = StreetType.Water }, true, false, false, false, out _));
    }

    [Fact]
    public void EqualMarksAreServedFirstInFirstOut()
    {
        // S links A then T, both 5; A links X with 1. FIFO pops A before T, so X gets its mark 6 before the target is
        // popped; with T linked first the search ends before A is expanded
        var g = new Graph();
        foreach (var n in new[] { "S", "A", "T", "X" }) g.Add(n);
        g.Link("S", "A", 5);
        g.Link("S", "T", 5);
        g.Link("A", "X", 1);
        var finder = g.Finder();
        Assert.True(finder.Search(g["S"], g["T"], 0, true));
        Assert.Equal(6, g["X"].SearchMark);
        Assert.Equal(5, finder.PathCost());

        var h = new Graph();
        foreach (var n in new[] { "S", "A", "T", "X" }) h.Add(n);
        h.Link("S", "T", 5);
        h.Link("S", "A", 5);
        h.Link("A", "X", 1);
        Assert.True(h.Finder().Search(h["S"], h["T"], 0, true));
        Assert.Equal(-1, h["X"].SearchMark);
        Assert.Equal(5, h["A"].SearchMark);
    }

    [Fact]
    public void ThePredecessorIsTheFirstQualifyingLinkInLinkOrder()
    {
        // two routes of cost 10 from S to T, through B and through C; T's links are C first, then B
        var g = new Graph();
        foreach (var n in new[] { "S", "B", "C", "T" }) g.Add(n);
        g.Link("S", "B", 5);
        g.Link("S", "C", 5);
        g.Link("C", "T", 5);
        g.Link("B", "T", 5);
        var finder = g.Finder();
        Assert.True(finder.Search(g["S"], g["T"], 0, true));
        Assert.Equal(new[] { "T", "C", "S" }, finder.CollectPath().Select(f => f.Name));
        Assert.Same(g["C"], finder.GetNextHopFlag(g["S"], g["T"], 0, true));
        Assert.Same(g["S"], finder.GetNextHopFlag(g["S"], g["S"], 0, true));
    }

    [Fact]
    public void AStreetWhoseCarriersAllHoldAPackageCostsThreeTimes()
    {
        var g = new Graph();
        foreach (var n in new[] { "S", "A", "B", "T" }) g.Add(n);
        var sa = g.Link("S", "A", 4);
        g.Link("A", "T", 4);
        g.Link("S", "B", 5);
        g.Link("B", "T", 5);
        var finder = g.Finder();
        Assert.Same(g["A"], finder.GetNextHopFlag(g["S"], g["T"], 0, true));
        sa.Loaded = true;                                    // 4 · 3 = 12: the route over B (10) is shorter
        Assert.Same(g["B"], finder.GetNextHopFlag(g["S"], g["T"], 0, true));
        Assert.Same(g["A"], finder.GetNextHopFlag(g["S"], g["T"], 0, false));   // no penalty asked
        Assert.True(finder.Search(g["S"], g["T"], 1, true));                     // the walking net has none
        Assert.Equal(8, finder.PathCost());
        sa.HasCarrier = false;                               // no carrier: not usable for goods at all
        Assert.Same(g["B"], finder.GetNextHopFlag(g["S"], g["T"], 0, false));
        Assert.Equal(3, FlagPathFinder<Flag, Street>.BusyFactor);
        Assert.Equal(1, FlagPathFinder<Flag, Street>.LinkCost(sa, 0, true, sa.Id));   // the preferred street costs 1
    }

    [Fact]
    public void ACachedCostKeepsThePenaltyOfTheTickItWasAskedFor()
    {
        var g = new Graph();
        foreach (var n in new[] { "S", "A", "B", "T" }) g.Add(n);
        var sa = g.Link("S", "A", 4);
        g.Link("A", "T", 4);
        g.Link("S", "B", 5);
        g.Link("B", "T", 5);
        var finder = g.Finder();
        var cache = new PathCostCache();
        sa.Loaded = true;
        Assert.Equal(10, finder.GetFlagPathCost(cache, g["S"], g["T"], 0));
        sa.Loaded = false;
        Assert.Equal(10, finder.GetFlagPathCost(cache, g["S"], g["T"], 0));   // stale: still 10
        Assert.Equal(10, finder.GetFlagPathCost(cache, g["T"], g["S"], 0));   // found as [S][T]
        Assert.True(cache.TryGet(0, 0, g["S"].Id, g["T"].Id, out _));
        Assert.False(cache.TryGet(0, 0, g["T"].Id, g["S"].Id, out _));         // stored only under [from][to]
        Assert.Equal(1, cache.Count(0, 0));
        Assert.Equal(8, finder.GetFlagPathCost(cache, g["S"], g["T"], 1));     // the other kind has its own cache
        cache.Clear(0, 0);                                                     // RecomputeFlagContinent
        Assert.Equal(8, finder.GetFlagPathCost(cache, g["S"], g["T"], 0));
        // GetNextHopFlagCell neither reads nor fills the cache
        sa.Loaded = true;
        Assert.Same(g["B"], finder.GetNextHopFlag(g["S"], g["T"], 0, true));
        Assert.Equal(1, cache.Count(0, 0));
    }

    [Fact]
    public void FlagsOfDifferentNetworksAreNotConnected()
    {
        var g = new Graph();
        g.Add("S");
        g.Add("T");
        g["T"].Continent[0] = 2;
        var finder = g.Finder();
        var cache = new PathCostCache();
        Assert.Equal(PathCostCache.NotConnected, finder.GetFlagPathCost(cache, g["S"], g["T"], 0));
        Assert.True(cache.TryGet(0, 0, g["S"].Id, g["T"].Id, out int stored) && stored == -2);
        Assert.Null(finder.GetNextHopFlag(g["S"], g["T"], 0, true));
        Assert.False(finder.Found);
    }

    [Fact]
    public void ADecreasedMarkMovesTheFlagInTheOpenList()
    {
        // S–A 1, S–B 10, A–B 2, B–T 1, A–T 20: B is first reached with 10, then with 3 over A, so T is reached over B
        var g = new Graph();
        foreach (var n in new[] { "S", "A", "B", "T" }) g.Add(n);
        g.Link("S", "A", 1);
        g.Link("S", "B", 10);
        g.Link("A", "B", 2);
        g.Link("A", "T", 20);
        g.Link("B", "T", 1);
        var finder = g.Finder();
        Assert.True(finder.Search(g["S"], g["T"], 0, true));
        Assert.Equal(4, finder.PathCost());
        Assert.Equal(new[] { "T", "B", "A", "S" }, finder.CollectPath().Select(f => f.Name));
    }
}

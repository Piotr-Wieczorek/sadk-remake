using Core.Game.Net;
using Core.Game.Net.Kernels;

namespace Sadk.Tests.Simulation.Kernels;

/// <summary>
/// The flag graph search with its bucket queue and stamped marks against the search it replaced
/// (<see cref="ReferenceFlagPathFinder{TFlag, TStreet}"/>, a sorted open list and marks reset flag by flag): on random nets of
/// three owners with parallel streets, ties, long streets (marks beyond the queue's window), busy carriers, sea streets,
/// cross-owner links and split continents, every ordered pair of flags is searched with a random kind, penalty and preferred
/// street, the carriers change between searches, continent flood fills reset an owner's marks, and after every step Found,
/// PathCost, the collected route, the next hop, the path-cost cache and every flag's mark are equal.
/// </summary>
public class FlagSearchEquivalenceTests
{
    sealed class Street(ulong id, int length) : INetStreet
    {
        public ulong Id { get; } = id;
        public int Length { get; } = length;
        public bool HasCarrier { get; set; }
        public bool Loaded { get; set; }
        public bool Sea { get; init; }
        public bool IsUsable(int netKind) => netKind == 1 || HasCarrier || Sea;
        public bool HasCarrierWithFreeHands => HasCarrier && !Loaded;
    }

    // a flag with the street net's mark rule: plain without stamps (the reference), stamped with them (Flag.SearchMark)
    sealed class Flag : INetFlag<Flag, Street>
    {
        readonly FlagSearchStamps? stamps;
        int mark;
        long stamp;

        public Flag(ulong id, int owner, FlagSearchStamps? stamps)
        {
            Id = id;
            Owner = owner;
            this.stamps = stamps;
            if (stamps is not null) stamp = stamps.Of(owner);
        }

        public ulong Id { get; }
        public int Owner { get; }
        public ulong[] Continent { get; } = { 1, 1 };
        public ulong NetContinent(int netKind) => Continent[netKind];

        public int SearchMark
        {
            get => stamps is null || stamp == stamps.Of(Owner) ? mark : -1;
            set
            {
                mark = value;
                if (stamps is null) return;
                stamp = stamps.Of(Owner);
                stamps.Changed();
            }
        }

        public List<FlagLink<Flag, Street>> LinkList { get; } = new();
        public IReadOnlyList<FlagLink<Flag, Street>> Links => LinkList;
    }

    sealed class Net
    {
        public readonly List<Flag> Flags = new();
        public readonly List<Street> Streets = new();
        public readonly FlagSearchStamps? Stamps;

        // the same net from the same seed, with or without stamps
        public Net(int seed, bool stamped)
        {
            Stamps = stamped ? new FlagSearchStamps() : null;
            var rng = new Random(seed);
            int n = rng.Next(2, 18);
            for (int i = 0; i < n; i++)
            {
                var f = new Flag((ulong)(100 + i), rng.Next(10) < 7 ? 0 : rng.Next(1, 3), Stamps);
                if (rng.Next(12) == 0) f.Continent[rng.Next(2)] = 2;
                if (rng.Next(3) == 0) f.SearchMark = rng.Next(-1, 40);      // a mark from a save
                Flags.Add(f);
            }
            int m = rng.Next(0, n * 3);
            for (int i = 0; i < m; i++)
            {
                var a = Flags[rng.Next(n)];
                var b = Flags[rng.Next(n)];
                if (ReferenceEquals(a, b)) continue;
                if (a.Owner != b.Owner && rng.Next(8) != 0)
                {
                    var same = Flags.Where(f => f.Owner == a.Owner && !ReferenceEquals(f, a)).ToList();
                    if (same.Count == 0) continue;
                    b = same[rng.Next(same.Count)];
                }
                int length = rng.Next(10) < 7 ? rng.Next(1, 4) : rng.Next(10) < 8 ? rng.Next(1, 60) : rng.Next(400, 3000);
                var s = new Street((ulong)(1000 + i), length) { HasCarrier = rng.Next(4) != 0, Loaded = rng.Next(3) == 0, Sea = rng.Next(25) == 0 };
                Streets.Add(s);
                a.LinkList.Add(new(b, s));
                b.LinkList.Add(new(a, s));
                if (rng.Next(6) == 0)
                {
                    // a parallel street of the same length (a tie between two links to one flag)
                    var p = new Street((ulong)(5000 + i), length) { HasCarrier = rng.Next(2) == 0 };
                    Streets.Add(p);
                    a.LinkList.Add(new(b, p));
                    b.LinkList.Add(new(a, p));
                }
            }
        }

        public IEnumerable<Flag> OfOwner(int owner) => Flags.Where(f => f.Owner == owner);

        // RecomputeFlagContinent's marks: the owner's reset, then 1 on each collected flag
        public void Flood(int owner, IEnumerable<int> collected)
        {
            if (Stamps is null)
                foreach (var f in OfOwner(owner)) f.SearchMark = -1;
            else Stamps.Reset(owner);
            foreach (int i in collected) Flags[i].SearchMark = 1;
        }
    }

    // a result, or the exception the original's walk back throws where a stale mark of another owner's flag leads it nowhere
    static string Outcome<T>(Func<T> f)
    {
        try { return $"{f()}"; }
        catch (InvalidOperationException x) { return "throws " + x.Message; }
    }

    static string Ids(IEnumerable<Flag> route) => string.Join(",", route.Select(f => f.Id));

    static void SameMarks(Net a, Net b, string where)
    {
        for (int i = 0; i < a.Flags.Count; i++)
            Assert.True(a.Flags[i].SearchMark == b.Flags[i].SearchMark,
                $"{where}: flag {a.Flags[i].Id} mark {a.Flags[i].SearchMark} (reference) / {b.Flags[i].SearchMark}");
    }

    [Fact]
    public void BucketQueueAndStampedMarksMatchTheSortedSearch()
    {
        int searches = 0, found = 0, overflowing = 0;
        for (int seed = 0; seed < 400; seed++)
        {
            var refNet = new Net(seed, stamped: false);
            var newNet = new Net(seed, stamped: true);
            var reference = new ReferenceFlagPathFinder<Flag, Street>(p => refNet.OfOwner(p).ToList());
            var finder = new FlagPathFinder<Flag, Street>(newNet.Stamps!.Reset);
            var refCache = new PathCostCache();
            var newCache = new PathCostCache();
            var rng = new Random(seed * 7919 + 1);
            int n = refNet.Flags.Count;
            SameMarks(refNet, newNet, $"seed {seed} start");
            for (int s = 0; s < n; s++)
                for (int t = 0; t < n; t++)
                {
                    string where = $"seed {seed} {s}->{t}";
                    // the carriers change between searches
                    if (refNet.Streets.Count > 0 && rng.Next(3) == 0)
                    {
                        int k = rng.Next(refNet.Streets.Count);
                        bool loaded = rng.Next(2) == 0, carrier = rng.Next(5) != 0;
                        (refNet.Streets[k].Loaded, refNet.Streets[k].HasCarrier) = (loaded, carrier);
                        (newNet.Streets[k].Loaded, newNet.Streets[k].HasCarrier) = (loaded, carrier);
                    }
                    if (rng.Next(15) == 0)
                    {
                        int owner = rng.Next(3);
                        var collected = Enumerable.Range(0, n).Where(_ => rng.Next(3) == 0).ToList();
                        refNet.Flood(owner, collected);
                        newNet.Flood(owner, collected);
                        SameMarks(refNet, newNet, where + " flood");
                    }
                    int kind = rng.Next(2);
                    bool penalty = rng.Next(3) != 0;
                    ulong? preferred = refNet.Streets.Count > 0 && rng.Next(3) == 0 ? refNet.Streets[rng.Next(refNet.Streets.Count)].Id : null;
                    var (a, b) = (refNet.Flags[s], refNet.Flags[t]);
                    var (x, y) = (newNet.Flags[s], newNet.Flags[t]);
                    switch (rng.Next(4))
                    {
                        case 0:
                            Assert.Equal(Outcome(() => reference.GetNextHopFlag(a, b, kind, penalty)?.Id),
                                Outcome(() => finder.GetNextHopFlag(x, y, kind, penalty)?.Id));
                            break;
                        case 1:
                            Assert.Equal(Outcome(() => reference.GetFlagPathCost(refCache, a, b, kind)),
                                Outcome(() => finder.GetFlagPathCost(newCache, x, y, kind)));
                            break;
                        default:
                            bool ok = reference.Search(a, b, kind, penalty, preferred);
                            Assert.Equal(ok, finder.Search(x, y, kind, penalty, preferred));
                            searches++;
                            if (ok)
                            {
                                found++;
                                Assert.Equal(Outcome(() => reference.PathCost()), Outcome(() => finder.PathCost()));
                                string route = Outcome(() => Ids(reference.CollectPath()));
                                Assert.Equal(route, Outcome(() => Ids(finder.CollectPathShared())));
                                Assert.Equal(route, Outcome(() => Ids(finder.CollectPath())));
                                if (refNet.Flags.Max(f => f.SearchMark) >= 1024) overflowing++;
                            }
                            break;
                    }
                    SameMarks(refNet, newNet, where);
                }
            for (int owner = 0; owner < 3; owner++)
                for (int kind = 0; kind < 2; kind++)
                    Assert.Equal(refCache.Count(owner, kind), newCache.Count(owner, kind));
        }
        Assert.True(searches > 10_000, $"{searches} searches");
        Assert.True(found > searches / 4, $"{found} of {searches} found");
        Assert.True(overflowing > 50, $"{overflowing} searches with marks beyond the queue's window");
    }

    [Fact]
    public void AnOwnersResetLeavesTheOtherOwnersMarks()
    {
        var stamps = new FlagSearchStamps();
        var a = new Flag(1, 0, stamps);
        var b = new Flag(2, 1, stamps);
        Assert.Equal(0, a.SearchMark);                      // the constructor's 0 under the owner's current stamp
        a.SearchMark = 5;
        b.SearchMark = 7;
        stamps.Reset(0);
        Assert.Equal(-1, a.SearchMark);
        Assert.Equal(7, b.SearchMark);
        var c = new Flag(3, 0, stamps);                     // made after the reset: its 0 counts
        Assert.Equal(0, c.SearchMark);
        a.SearchMark = 2;
        Assert.Equal(2, a.SearchMark);
        stamps.Reset(9);                                    // an owner beyond the first slots: the stamps grow
        Assert.Equal(2, a.SearchMark);
    }
}

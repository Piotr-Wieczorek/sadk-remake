namespace Core.Game.Net.Kernels;

/// <summary>
/// What the flag graph search reads of a street (<c>NNet::Street</c>; streets-transport.md §2.3).
/// </summary>
public interface INetStreet
{
    /// <summary>
    /// The street's unique id (+0x08).
    /// </summary>
    ulong Id { get; }

    /// <summary>
    /// The edge weight (+0xd4, <see cref="StreetLength"/>).
    /// </summary>
    int Length { get; }

    /// <summary>
    /// <c>usable[netKind]</c> (+0x30): kind 0 (goods) when a carrier slot is valid or the street is a sea street; kind 1
    /// (walking) always.
    /// </summary>
    bool IsUsable(int netKind);

    /// <summary>
    /// A carrier slot holds a carrier who has no package in hand (<c>Carrier::IsCarryingPackage</c> S 0065a770 false:
    /// his package reference is invalid or the package lies on a flag); tested first slot, then second.
    /// </summary>
    bool HasCarrierWithFreeHands { get; }
}

/// <summary>
/// What the flag graph search reads and writes of a flag (<c>NNet::Flag</c>; streets-transport.md §2.2).
/// </summary>
public interface INetFlag<TFlag, TStreet> where TFlag : class, INetFlag<TFlag, TStreet> where TStreet : class, INetStreet
{
    /// <summary>
    /// The flag's unique id (+0x30).
    /// </summary>
    ulong Id { get; }

    /// <summary>
    /// The owner's player index.
    /// </summary>
    int Owner { get; }

    /// <summary>
    /// <c>netContinent[netKind]</c> (+0x40): the id of the flag's connected component in that net.
    /// </summary>
    ulong NetContinent(int netKind);

    /// <summary>
    /// The search scratch (+0x60): -1 = not visited, else the tentative distance. A reset of the owner's marks (the finder's,
    /// <see cref="FlagPathFinder{TFlag, TStreet}(Action{int})"/>) makes every flag of the owner read −1.
    /// </summary>
    int SearchMark { get; set; }

    /// <summary>
    /// The links in attach order (+0x64), one per attached street.
    /// </summary>
    IReadOnlyList<FlagLink<TFlag, TStreet>> Links { get; }
}

/// <summary>
/// <c>NNet::FlagLink</c> (0x48 bytes): the flag at the other end and the street.
/// </summary>
/// <param name="Other">The flag at the other end.</param>
/// <param name="Street">The street.</param>
[Sadk.Engine.ModApi(Since = "0.4")]
public readonly record struct FlagLink<TFlag, TStreet>(TFlag Other, TStreet Street) where TFlag : class where TStreet : class;

/// <summary>
/// What the flag graph search asks of a link it would step over: whether the street may be used and what the step costs
/// (<c>GetLinkCost</c> S 0066b9e0 and the usable test of <c>Step</c> S 0066cc30). A finder takes it as a struct type, so a
/// search over the original's answers (<see cref="OriginalLinkCosts{TFlag, TStreet}"/>) makes no interface call per link;
/// the street net's (<c>Core.Game.Net.NetLinkCosts</c>) asks the match's <c>net.routing</c> when a mod layers it.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public interface ILinkCosts<TFlag, TStreet> where TFlag : class where TStreet : class
{
    /// <summary>
    /// The search may step from <paramref name="from"/> over <paramref name="street"/> to <paramref name="to"/> in the net
    /// of <paramref name="netKind"/>.
    /// </summary>
    bool Usable(TFlag from, TFlag to, TStreet street, int netKind);

    /// <summary>
    /// The cost of that step: never negative.
    /// </summary>
    int Cost(TFlag from, TFlag to, TStreet street, int netKind, bool carrierPenalty, ulong? preferredStreet);
}

/// <summary>
/// The original's link answers: <c>usable[netKind]</c> (+0x30) and <c>GetLinkCost</c> S 0066b9e0 (<see cref="LinkCost"/>).
/// </summary>
public readonly struct OriginalLinkCosts<TFlag, TStreet> : ILinkCosts<TFlag, TStreet> where TFlag : class where TStreet : class, INetStreet
{
    /// <summary>
    /// The factor of a goods street whose every carrier has a package in hand (S 0066b9e0).
    /// </summary>
    public static int BusyFactor => 3;

    /// <summary>
    /// <c>GetLinkCost</c> S 0066b9e0: 1 for the preferred street; else the street's length, times 3 for the goods net
    /// with the carrier penalty when no carrier slot holds a carrier with free hands (a sea street, which has no
    /// carriers, too).
    /// </summary>
    public static int LinkCost(TStreet street, int netKind, bool carrierPenalty, ulong? preferredStreet)
    {
        if (preferredStreet is { } preferred && street.Id == preferred) return 1;
        int cost = street.Length;
        if (netKind == 0 && carrierPenalty && !street.HasCarrierWithFreeHands) cost *= BusyFactor;
        return cost;
    }

    /// <summary>
    /// <c>usable[netKind]</c> (+0x30).
    /// </summary>
    public bool Usable(TFlag from, TFlag to, TStreet street, int netKind) => street.IsUsable(netKind);

    /// <summary>
    /// <see cref="LinkCost"/>.
    /// </summary>
    public int Cost(TFlag from, TFlag to, TStreet street, int netKind, bool carrierPenalty, ulong? preferredStreet) =>
        LinkCost(street, netKind, carrierPenalty, preferredStreet);
}

/// <summary>
/// The flag graph search over the original's link answers (<see cref="OriginalLinkCosts{TFlag, TStreet}"/>): the
/// computer players' own estimates and the tests.
/// </summary>
public sealed class FlagPathFinder<TFlag, TStreet> : FlagPathFinder<TFlag, TStreet, OriginalLinkCosts<TFlag, TStreet>>
    where TFlag : class, INetFlag<TFlag, TStreet> where TStreet : class, INetStreet
{
    /// <summary>
    /// A finder over the flags <c>flagsOfPlayer(player)</c> returns (every flag of the player; their search marks are
    /// set to −1 one by one before each search).
    /// </summary>
    public FlagPathFinder(Func<int, IEnumerable<TFlag>> flagsOfPlayer) : base(flagsOfPlayer, default) { }

    /// <summary>
    /// A finder whose search resets the marks of the start flag's owner with <paramref name="resetMarks"/>.
    /// </summary>
    public FlagPathFinder(Action<int> resetMarks) : base(resetMarks, default) { }

    /// <summary>
    /// <see cref="OriginalLinkCosts{TFlag, TStreet}.LinkCost"/>.
    /// </summary>
    public static int LinkCost(TStreet street, int netKind, bool carrierPenalty, ulong? preferredStreet) =>
        OriginalLinkCosts<TFlag, TStreet>.LinkCost(street, netKind, carrierPenalty, preferredStreet);
}

/// <summary>
/// <c>ai::nnet::StreetPathFinder</c> (0x40 bytes, S 0066cd20; streets-transport.md §2.7, §3.6): Dijkstra over the flag
/// graph of one player with an exit at the target, the open list served ascending by search mark with equal marks served
/// first in, first out, and the route read back through the predecessor rule. One finder serves every search; searches
/// never nest. It keeps the parameters and the start and target of the last search for <see cref="PathCost"/> and
/// <see cref="CollectPath"/>.
/// <para>
/// The original's open list is a sorted vector (<c>OpenListInsert</c> S 0066c9a0, <c>OpenListReprioritize</c> S 0066ca70);
/// the remake's is a bucket queue over the marks, which are small whole numbers: a ring of buckets for a window of marks,
/// a first-in first-out list per mark, and an overflow for the marks beyond the window (a link costs up to its length times
/// <see cref="BusyFactor"/>, so marks have no bound), taken into the ring in their order when the window gets there. A flag
/// whose mark falls is not moved: its older entry is passed over when it comes up (its mark is no longer the bucket's), so
/// every flag comes up once, at its final mark, in the original's order. The marks of the start flag's owner are reset by
/// the reset the net gives the finder (<see cref="FlagPathFinder{TFlag, TStreet}(Action{int})"/>, a new stamp for the
/// owner), not flag by flag.
/// </para>
/// <para>
/// What a link costs and whether it may be used the finder asks its <typeparamref name="TCosts"/>, a struct, so the call is
/// direct and the JIT makes a search of its own for each kind of answers.
/// </para>
/// </summary>
public class FlagPathFinder<TFlag, TStreet, TCosts> where TFlag : class, INetFlag<TFlag, TStreet> where TStreet : class, INetStreet
    where TCosts : struct, ILinkCosts<TFlag, TStreet>
{
    /// <summary>
    /// The factor of a goods street whose every carrier has a package in hand (S 0066b9e0).
    /// </summary>
    public static int BusyFactor => OriginalLinkCosts<TFlag, TStreet>.BusyFactor;

    /// <summary>
    /// The goods net (streets with a carrier, and sea streets).
    /// </summary>
    public static int GoodsNet => 0;

    /// <summary>
    /// The walking net (every street).
    /// </summary>
    public static int WalkingNet => 1;

    readonly Func<int, IEnumerable<TFlag>>? flagsOfPlayer;
    readonly Action<int>? resetMarks;
    readonly TCosts costs;
    readonly OpenList open = new();
    readonly List<TFlag> route = new();
    int netKind;
    bool carrierPenalty;
    ulong? preferredStreet;

    /// <summary>
    /// A finder over the flags <c>flagsOfPlayer(player)</c> returns (every flag of the player; their search marks are
    /// set to −1 one by one before each search), asking <paramref name="costs"/> about the links.
    /// </summary>
    public FlagPathFinder(Func<int, IEnumerable<TFlag>> flagsOfPlayer, TCosts costs)
    {
        this.flagsOfPlayer = flagsOfPlayer;
        this.costs = costs;
    }

    /// <summary>
    /// A finder whose search resets the marks of the start flag's owner with <paramref name="resetMarks"/>: afterwards every
    /// flag of that player reads −1 (the street net's stamps, <see cref="FlagSearchStamps"/>).
    /// </summary>
    public FlagPathFinder(Action<int> resetMarks, TCosts costs)
    {
        this.resetMarks = resetMarks;
        this.costs = costs;
    }

    /// <summary>
    /// The start flag of the last search.
    /// </summary>
    public TFlag? Start { get; private set; }

    /// <summary>
    /// The target flag of the last search.
    /// </summary>
    public TFlag? Target { get; private set; }

    /// <summary>
    /// The last search reached its target (<c>bFound</c>, +0x05).
    /// </summary>
    public bool Found { get; private set; }

    /// <summary>
    /// The searches this finder has begun (the remake's: a plan that repeats the last search can tell that none ran since).
    /// </summary>
    public long SearchCount { get; private set; }

    /// <summary>
    /// The cost of the link's step from <paramref name="from"/> to the link's other flag (<c>GetLinkCost</c> S 0066b9e0, the
    /// finder's answers). [decision: closed — a step of the search; the answers are the finder's <typeparamref name="TCosts"/>]
    /// </summary>
    int Cost(TFlag from, FlagLink<TFlag, TStreet> link) => costs.Cost(from, link.Other, link.Street, netKind, carrierPenalty, preferredStreet);

    /// <summary>
    /// <c>StreetPathFinder::Search</c> S 0066cd20: when the two flags' net continents of <c>netKind</c> differ, not found
    /// (the search marks are left as they are). Otherwise every flag of the start flag's owner gets the mark -1, the
    /// start 0, and <c>Step</c> S 0066cc30 runs until the open list is empty or the target is popped. A step pops the
    /// front flag; for each link in link order whose street is usable for the kind, <c>d = mark + LinkCost</c>: an
    /// unvisited neighbour gets <c>d</c> and is inserted, one with a larger mark gets <c>d</c> and is moved
    /// (<c>OpenListReprioritize</c> S 0066ca70). An insertion goes behind every element with an equal mark
    /// (<c>OpenListInsert</c> S 0066c9a0).
    /// </summary>
    public bool Search(TFlag start, TFlag target, int netKind, bool carrierPenalty, ulong? preferredStreet = null)
    {
        SearchCount++;
        this.carrierPenalty = carrierPenalty;
        Found = false;
        Start = start;
        Target = target;
        open.Clear();
        if (start.NetContinent(netKind) != target.NetContinent(netKind)) return false;
        this.netKind = netKind;
        this.preferredStreet = preferredStreet;
        ResetMarks(start.Owner);
        start.SearchMark = 0;
        open.Push(start, 0);
        while (open.TryPop(out var current, out int mark))
        {
            if (ReferenceEquals(current, target))
            {
                Found = true;
                break;
            }
            Relax(current, mark);
        }
        open.Clear();
        return Found;
    }

    /// <summary>
    /// A step of <c>Step</c> S 0066cc30 after the pop: each link in link order whose street is usable for the kind,
    /// <c>d = mark + LinkCost</c>; an unvisited neighbour gets <c>d</c> and is inserted, one with a larger mark gets <c>d</c>
    /// and comes up at it. It is a part of <see cref="Search"/> and of <see cref="GetFlagPathCosts"/>, which must relax alike.
    /// [decision: closed — a step of the search, which a mod replaces whole]
    /// </summary>
    void Relax(TFlag current, int mark)
    {
        var links = current.Links;                          // by index: an interface's enumerator is an allocation
        for (int i = 0; i < links.Count; i++)
        {
            var link = links[i];
            var next = link.Other;
            if (!costs.Usable(current, next, link.Street, netKind)) continue;
            int before = next.SearchMark;
            // a neighbour marked at no more than this flag's mark keeps its mark whatever the link costs (no cost is
            // negative): its cost, which asks the street's carriers, is not asked
            if (before != -1 && before <= mark) continue;
            int d = mark + Cost(current, link);
            if (before != -1 && d >= before) continue;
            next.SearchMark = d;
            open.Push(next, d);
        }
    }

    void ResetMarks(int owner)
    {
        if (resetMarks is not null)
        {
            resetMarks(owner);
            return;
        }
        var flags = flagsOfPlayer!(owner);
        if (flags is IReadOnlyList<TFlag> list)
            for (int i = 0; i < list.Count; i++) list[i].SearchMark = -1;
        else
            foreach (var f in flags) f.SearchMark = -1;
    }

    TFlag? Predecessor(TFlag current, out int best)
    {
        best = current.SearchMark;
        TFlag? previous = null;
        var links = current.Links;
        for (int i = 0; i < links.Count; i++)
        {
            var link = links[i];
            // the step that reached `current` went from the neighbour over this link: asked in that direction
            if (!costs.Usable(link.Other, current, link.Street, netKind)) continue;
            int mark = link.Other.SearchMark;
            if (mark > -1 && mark < best && costs.Cost(link.Other, current, link.Street, netKind, carrierPenalty, preferredStreet) == best - mark)
            {
                previous = link.Other;
                best = mark;
            }
        }
        return previous;
    }

    /// <summary>
    /// <c>GetPathCost</c> S 0066be20 after a successful search: from the target back to the start, each step's
    /// <c>current.mark - predecessor.mark</c> summed. The predecessor of a flag: scanning its links in link order
    /// (usable for the kind), a neighbour with <c>0 &lt;= mark &lt; best</c> and <c>LinkCost == best - mark</c> becomes it and
    /// <c>best = mark</c> (the running <c>best</c>, so a later link could replace an earlier one; on a shortest-path tree it
    /// never does). The link costs are evaluated again, with the carrier state of now.
    /// <para>
    /// The rule is kept as a walk back rather than a predecessor recorded while relaxing: among several neighbours with
    /// equal distance it takes the first in the flag's link order, the relaxation the first popped.
    /// </para>
    /// </summary>
    public int PathCost()
    {
        if (!Found || Start is null || Target is null) throw new InvalidOperationException("no route was found");
        int total = 0;
        var current = Target;
        while (!ReferenceEquals(current, Start))
        {
            var previous = Predecessor(current, out int best);
            total += current.SearchMark - best;
            current = previous ?? throw new InvalidOperationException("the route has no predecessor");
        }
        return total;
    }

    /// <summary>
    /// <c>CollectPathCells</c> S 0066cb40 after a successful search: the flags of the route, <b>target first</b> and the
    /// start last, by the predecessor rule of <see cref="PathCost"/>, in a new list.
    /// </summary>
    public List<TFlag> CollectPath() => new(CollectPathShared());

    /// <summary>
    /// <see cref="CollectPath"/> into a list the finder keeps: valid until its next search or collection, not to be kept or
    /// changed by the caller (the street walk's plan, the next hop: no list per route).
    /// </summary>
    public IReadOnlyList<TFlag> CollectPathShared()
    {
        if (!Found || Start is null || Target is null) throw new InvalidOperationException("no route was found");
        route.Clear();
        var current = Target;
        while (!ReferenceEquals(current, Start))
        {
            route.Add(current);
            current = Predecessor(current, out _) ?? throw new InvalidOperationException("the route has no predecessor");
        }
        route.Add(Start);
        return route;
    }

    /// <summary>
    /// <c>NNet::System::GetFlagPathCost</c> S 00667f30: the cache of the <b>from</b> flag's owner and the kind is asked for
    /// <c>[from][to]</c>, then for <c>[to][from]</c> (that lookup in the <b>to</b> flag's owner's cache); on a miss a search
    /// with the carrier penalty always on and no preferred street, and the result is stored under <c>[from][to]</c>: the
    /// route's cost, or -2 when not connected. So a cached cost keeps the ×3 of the tick it was first asked for until
    /// <c>RecomputeFlagContinent</c> empties the cache of that player and kind.
    /// </summary>
    public int GetFlagPathCost(PathCostCache cache, TFlag from, TFlag to, int netKind)
    {
        if (cache.TryGet(from.Owner, netKind, from.Id, to.Id, out int cost)) return cost;
        if (cache.TryGet(to.Owner, netKind, to.Id, from.Id, out cost)) return cost;
        cost = Search(from, to, netKind, carrierPenalty: true) ? PathCost() : PathCostCache.NotConnected;
        cache.Store(from.Owner, netKind, from.Id, to.Id, cost);
        return cost;
    }

    /// <summary>
    /// <see cref="GetFlagPathCost"/> for each of <paramref name="targets"/> in order, with what those calls one after the other
    /// leave: the same costs (into <paramref name="costs"/>, one per target) and the same cache entries. The marks and
    /// <see cref="Start"/>, <see cref="Target"/> and <see cref="Found"/> are another search's scratch afterwards (no caller reads
    /// them but right after its own <see cref="Search"/>, <c>Core.Game.Net.Flag.SearchMark</c>). A building list's nearest
    /// building (<c>BuildingList_FindNearestConnected</c> S 00557ef0 and its kin) asks the cost of every candidate from one flag.
    /// <para>
    /// The calls' searches all start at <paramref name="from"/>, and nothing between them changes a link's cost; a search
    /// stops when its target comes up, so up to that point it is any longer search from the same start. One search on from
    /// the start, kept up until every target missing from the cache has come up (or the open list is empty), therefore finds
    /// each one's cost as the mark it comes up at (the walk back of <see cref="PathCost"/> sums to it), and a target that
    /// never comes up is not connected. A target the cache answers, or one asked a second time (the first call stored it),
    /// runs no search; one in another net continent runs none either, as <see cref="Search"/> stops at once for it.
    /// </para>
    /// </summary>
    public void GetFlagPathCosts(PathCostCache cache, TFlag from, IReadOnlyList<TFlag> targets, int netKind, Span<int> costs)
    {
        if (costs.Length < targets.Count) throw new ArgumentException("one cost per target", nameof(costs));
        missing.Clear();
        missingIndex.Clear();
        if (missingOf.Length < targets.Count) missingOf = new int[Math.Max(targets.Count, missingOf.Length * 2)];
        for (int i = 0; i < targets.Count; i++)
        {
            var to = targets[i];
            missingOf[i] = -1;
            if (cache.TryGet(from.Owner, netKind, from.Id, to.Id, out int cost) || cache.TryGet(to.Owner, netKind, to.Id, from.Id, out cost))
            {
                costs[i] = cost;
                continue;
            }
            if (!missingIndex.TryGetValue(to.Id, out int k))
            {
                k = missing.Count;
                missing.Add(new Missing(to, PathCostCache.NotConnected, false));
                missingIndex.Add(to.Id, k);
            }
            missingOf[i] = k;
        }
        if (missing.Count == 1) missing[0] = missing[0] with { Cost = GetFlagPathCost(cache, from, missing[0].Flag, netKind) };
        else if (missing.Count > 1) SearchMissing(cache, from, netKind);
        for (int i = 0; i < targets.Count; i++)
            if (missingOf[i] >= 0) costs[i] = missing[missingOf[i]].Cost;
        missing.Clear();
        missingIndex.Clear();
    }

    // a target missing from the cache: its cost once found, and whether it came up in the shared search
    record struct Missing(TFlag Flag, int Cost, bool CameUp);

    // the scratch of GetFlagPathCosts: the missing targets in the order first asked, by flag id, and each target's missing index
    // (−1: the cache answered); they grow with the longest list asked
    readonly List<Missing> missing = new();
    readonly Dictionary<ulong, int> missingIndex = new();
    int[] missingOf = new int[16];

    // two or more missing targets: one search for those in the start's net continent, the costs stored
    void SearchMissing(PathCostCache cache, TFlag from, int netKind)
    {
        var continent = from.NetContinent(netKind);
        int wanted = 0;
        for (int k = 0; k < missing.Count; k++)
            if (missing[k].Flag.NetContinent(netKind) == continent) wanted++;
        if (wanted > 0)
        {
            SearchCount++;
            carrierPenalty = true;
            Found = false;
            Start = from;
            open.Clear();
            this.netKind = netKind;
            preferredStreet = null;
            ResetMarks(from.Owner);
            from.SearchMark = 0;
            open.Push(from, 0);
            while (open.TryPop(out var current, out int mark))
            {
                if (missingIndex.TryGetValue(current.Id, out int k) && !missing[k].CameUp && ReferenceEquals(missing[k].Flag, current)
                    && current.NetContinent(netKind) == continent)
                {
                    missing[k] = missing[k] with { Cost = mark, CameUp = true };
                    if (--wanted == 0) break;
                }
                Relax(current, mark);
            }
            open.Clear();
            Target = null;                                  // a shared search has no one target: no route to walk back
        }
        for (int k = 0; k < missing.Count; k++) cache.Store(from.Owner, netKind, from.Id, missing[k].Flag.Id, missing[k].Cost);
    }

    /// <summary>
    /// <c>NNet::System::GetNextHopFlagCell</c> S 006666d0, as a flag: a search without preferred street and without the
    /// cache; when found, the flag after <c>start</c> on the route (the start itself when it is the target); null when
    /// not connected. The route is walked back from the target by the predecessor rule, as the original collects it, but
    /// without a list: the flag walked from last before the start is the next hop.
    /// </summary>
    public TFlag? GetNextHopFlag(TFlag start, TFlag target, int netKind, bool carrierPenalty)
    {
        if (!Search(start, target, netKind, carrierPenalty)) return null;
        var current = Target!;
        TFlag? after = null;
        while (!ReferenceEquals(current, Start))
        {
            after = current;
            current = Predecessor(current, out _) ?? throw new InvalidOperationException("the route has no predecessor");
        }
        return after ?? Start;
    }

    // The open list: buckets per mark for the window [low, low + RingSize), the overflow beyond it. Entries are pooled per
    // search (flag, mark, next in the bucket); a bucket is a first-in first-out chain. Link costs are never negative
    // (StreetLength, the preferred street's 1), so a pushed mark is never below the bucket being served.
    sealed class OpenList
    {
        // the window's width: any power of two works, the overflow takes the marks beyond it
        const int RingSize = 1024;
        readonly int[] head = NewEmpty(RingSize), tail = NewEmpty(RingSize);
        readonly List<int> overflow = new();
        TFlag?[] items = new TFlag?[64];
        int[] marks = new int[64], next = new int[64];
        int count, low, cursor, inRing;
        bool fresh = true;

        static int[] NewEmpty(int n)
        {
            var a = new int[n];
            Array.Fill(a, -1);
            return a;
        }

        public void Push(TFlag flag, int mark)
        {
            if (count == items.Length)
            {
                Array.Resize(ref items, count * 2);
                Array.Resize(ref marks, count * 2);
                Array.Resize(ref next, count * 2);
            }
            int e = count++;
            items[e] = flag;
            marks[e] = mark;
            next[e] = -1;
            if (fresh)
            {
                low = cursor = mark;
                fresh = false;
            }
            if (mark - low < RingSize) Append(e);
            else overflow.Add(e);
        }

        void Append(int e)
        {
            int b = marks[e] & (RingSize - 1);
            if (head[b] < 0) head[b] = e;
            else next[tail[b]] = e;
            tail[b] = e;
            inRing++;
        }

        public bool TryPop(out TFlag flag, out int mark)
        {
            while (true)
            {
                if (inRing == 0)
                {
                    if (!Rewindow())
                    {
                        flag = null!;
                        mark = 0;
                        return false;
                    }
                    continue;
                }
                int b = cursor & (RingSize - 1);
                int e = head[b];
                if (e < 0)
                {
                    cursor++;
                    continue;
                }
                head[b] = next[e];
                if (head[b] < 0) tail[b] = -1;
                inRing--;
                var f = items[e]!;
                if (f.SearchMark != cursor) continue;       // its mark fell after this entry: it came up at the smaller one
                flag = f;
                mark = cursor;
                return true;
            }
        }

        // the ring is empty: the window moves to the smallest live mark of the overflow, whose entries in it go to their
        // buckets in their order; false when nothing live is left
        bool Rewindow()
        {
            int min = int.MaxValue;
            foreach (int e in overflow)
                if (items[e]!.SearchMark == marks[e] && marks[e] < min) min = marks[e];
            if (min == int.MaxValue)
            {
                overflow.Clear();
                return false;
            }
            low = cursor = min;
            int kept = 0;
            for (int i = 0; i < overflow.Count; i++)
            {
                int e = overflow[i];
                if (items[e]!.SearchMark != marks[e]) continue;
                if (marks[e] - low < RingSize) Append(e);
                else overflow[kept++] = e;
            }
            overflow.RemoveRange(kept, overflow.Count - kept);
            return true;
        }

        public void Clear()
        {
            for (int e = 0; e < count; e++)
            {
                int b = marks[e] & (RingSize - 1);
                head[b] = -1;
                tail[b] = -1;
            }
            Array.Clear(items, 0, count);
            count = 0;
            overflow.Clear();
            inRing = 0;
            fresh = true;
        }
    }
}

/// <summary>
/// The stamps of the flags' search marks (<c>NNet::Flag+0x60</c>), one per owner: a flag's mark counts while the stamp it was
/// written with is its owner's current one, and reads −1 after the owner's next reset. So a search or flood fill resets the
/// marks of one player at once instead of flag by flag, and every other player's flags keep theirs, as in the original. A
/// flag's mark is written with its owner's stamp when it is set, made or attached, so a new flag keeps its constructor's 0
/// until its owner's next reset.
/// <para>
/// <see cref="Version"/> counts every reset, mark written and net continent set: a plan that repeats the last search can tell
/// that no mark changed since.
/// </para>
/// </summary>
public sealed class FlagSearchStamps
{
    long[] stamps = new long[8];

    /// <summary>
    /// The current stamp of an owner (0 before its first reset).
    /// </summary>
    public long Of(int owner) => (uint)owner < (uint)stamps.Length ? stamps[owner] : 0;

    /// <summary>
    /// Every flag of <paramref name="owner"/> reads −1 from now on, until its mark is written again.
    /// </summary>
    public void Reset(int owner)
    {
        if (owner < 0) throw new ArgumentOutOfRangeException(nameof(owner));
        if (owner >= stamps.Length) Array.Resize(ref stamps, Math.Max(owner + 1, stamps.Length * 2));
        stamps[owner]++;
        Version++;
    }

    /// <summary>
    /// Counts resets, written marks and net continents set.
    /// </summary>
    public long Version { get; private set; }

    /// <summary>
    /// A mark or a net continent was written.
    /// </summary>
    public void Changed() => Version++;
}

/// <summary>
/// The path-cost cache of the street net (<c>NNet::System+0x1d0</c>, 16 maps indexed <c>player × 2 + netKind</c>;
/// streets-transport.md §2.1, §3.6): from-flag id → to-flag id → cost, both ascending. It is saved and hashed, and only
/// <c>RecomputeFlagContinent</c> (for one player and kind) and <c>Clear</c> empty it.
/// <para>
/// The maps are sorted lists instead of the original's trees: the same entries in the same order, and the checksum, which
/// writes the whole cache at every net tick, walks them by index without allocating. They grow with the flags as the trees
/// did.
/// </para>
/// </summary>
public sealed partial class PathCostCache
{
    /// <summary>
    /// The cost stored for two flags that are not connected (S 00667f30).
    /// </summary>
    public static int NotConnected => -2;

    /// <summary>
    /// The player slots of the net.
    /// </summary>
    public static int PlayerCount => 8;

    /// <summary>
    /// The net kinds (0 goods, 1 walking).
    /// </summary>
    public static int NetKindCount => 2;

    readonly SortedList<ulong, SortedList<ulong, int>>[] caches =
        Enumerable.Range(0, PlayerCount * NetKindCount).Select(_ => new SortedList<ulong, SortedList<ulong, int>>()).ToArray();

    static int Index(int player, int netKind) => player * NetKindCount + netKind;

    /// <summary>
    /// <c>GetFlagNetworkValue</c> S 00664e70: the stored cost of <c>[from][to]</c> in one direction only.
    /// </summary>
    public bool TryGet(int player, int netKind, ulong from, ulong to, out int cost)
    {
        cost = 0;
        return caches[Index(player, netKind)].TryGetValue(from, out var inner) && inner.TryGetValue(to, out cost);
    }

    /// <summary>
    /// Stores <c>[from][to]</c> (the outer entry is created when missing).
    /// </summary>
    public void Store(int player, int netKind, ulong from, ulong to, int cost)
    {
        var cache = caches[Index(player, netKind)];
        if (!cache.TryGetValue(from, out var inner)) cache[from] = inner = NewInner();
        inner[to] = cost;
    }

    /// <summary>
    /// Empties the cache of one player and kind (<c>RecomputeFlagContinent</c> S 00667a30, step 1).
    /// </summary>
    public void Clear(int player, int netKind) => Empty(caches[Index(player, netKind)]);

    /// <summary>
    /// Empties every cache (<c>NNet::System::Clear</c>).
    /// </summary>
    public void ClearAll()
    {
        foreach (var c in caches) Empty(c);
    }

    // The inner maps of emptied caches, kept for the next stores: a player's cache is emptied at every continent recompute
    // and filled again, and a new map grew through every capacity again (4 MB a minute of a late 1024 x 1024 match). The
    // spare maps are empty; neither saved nor hashed. They are at most the inner maps the caches held at their fullest.
    readonly Stack<SortedList<ulong, int>> spare = new();

    SortedList<ulong, int> NewInner() => spare.TryPop(out var inner) ? inner : new SortedList<ulong, int>();

    void Empty(SortedList<ulong, SortedList<ulong, int>> cache)
    {
        for (int i = 0; i < cache.Count; i++)
        {
            var inner = cache.GetValueAtIndex(i);
            inner.Clear();
            spare.Push(inner);
        }
        cache.Clear();
    }

    /// <summary>
    /// The number of stored pairs of one player and kind.
    /// </summary>
    public int Count(int player, int netKind) => caches[Index(player, netKind)].Values.Sum(i => i.Count);
}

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
    /// The search scratch (+0x60): -1 = not visited, else the tentative distance.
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
public readonly record struct FlagLink<TFlag, TStreet>(TFlag Other, TStreet Street) where TFlag : class where TStreet : class;

/// <summary>
/// <c>ai::nnet::StreetPathFinder</c> (0x40 bytes, S 0066cd20; streets-transport.md §2.7, §3.6): Dijkstra over the flag
/// graph of one player with an exit at the target, the open list sorted ascending by search mark with equal marks served
/// first in, first out, and the route read back through the predecessor rule. One finder serves every search; searches
/// never nest. It keeps the parameters and the start and target of the last search for <see cref="PathCost"/> and
/// <see cref="CollectPath"/>.
/// </summary>
public sealed class FlagPathFinder<TFlag, TStreet> where TFlag : class, INetFlag<TFlag, TStreet> where TStreet : class, INetStreet
{
    /// <summary>
    /// The factor of a goods street whose every carrier has a package in hand (S 0066b9e0).
    /// </summary>
    public static int BusyFactor => 3;

    /// <summary>
    /// The goods net (streets with a carrier, and sea streets).
    /// </summary>
    public static int GoodsNet => 0;

    /// <summary>
    /// The walking net (every street).
    /// </summary>
    public static int WalkingNet => 1;

    readonly Func<int, IEnumerable<TFlag>> flagsOfPlayer;
    // the open list, ascending by search mark from `head` on; the popped flags stay before it until the search ends
    readonly List<TFlag> open = new();
    int head;
    int netKind;
    bool carrierPenalty;
    ulong? preferredStreet;

    /// <summary>
    /// A finder over the flags <c>flagsOfPlayer(player)</c> returns (every flag of the player; their search marks are
    /// reset before each search).
    /// </summary>
    public FlagPathFinder(Func<int, IEnumerable<TFlag>> flagsOfPlayer) => this.flagsOfPlayer = flagsOfPlayer;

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
    /// <c>GetLinkCost</c> S 0066b9e0: 1 for the preferred street; else the street's length, times 3 for the goods net
    /// with the carrier penalty when no carrier slot holds a carrier with free hands (a sea street, which has no
    /// carriers, too).
    /// </summary>
    public static int LinkCost(TStreet street, int netKind, bool carrierPenalty, ulong? preferredStreet)
    {
        if (preferredStreet is { } preferred && street.Id == preferred) return 1;
        int cost = street.Length;
        if (netKind == GoodsNet && carrierPenalty && !street.HasCarrierWithFreeHands) cost *= BusyFactor;
        return cost;
    }

    int Cost(FlagLink<TFlag, TStreet> link) => LinkCost(link.Street, netKind, carrierPenalty, preferredStreet);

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
        this.carrierPenalty = carrierPenalty;
        Found = false;
        Start = start;
        Target = target;
        open.Clear();
        head = 0;
        if (start.NetContinent(netKind) != target.NetContinent(netKind)) return false;
        this.netKind = netKind;
        this.preferredStreet = preferredStreet;
        var flags = flagsOfPlayer(start.Owner);
        if (flags is IReadOnlyList<TFlag> list)
            for (int i = 0; i < list.Count; i++) list[i].SearchMark = -1;
        else
            foreach (var f in flags) f.SearchMark = -1;
        start.SearchMark = 0;
        Insert(start);
        while (head < open.Count)
        {
            var current = open[head++];
            if (ReferenceEquals(current, target))
            {
                Found = true;
                break;
            }
            int mark = current.SearchMark;
            var links = current.Links;                      // by index: an interface's enumerator is an allocation
            for (int i = 0; i < links.Count; i++)
            {
                var link = links[i];
                if (!link.Street.IsUsable(netKind)) continue;
                var next = link.Other;
                int d = mark + Cost(link), before = next.SearchMark;
                if (before != -1 && d >= before) continue;
                if (before != -1) Remove(next, before);
                next.SearchMark = d;
                Insert(next);
            }
        }
        open.Clear();
        return Found;
    }

    void Insert(TFlag flag) => open.Insert(Behind(flag.SearchMark), flag);

    // a flag that is open out of the list, found among those of its mark
    void Remove(TFlag flag, int mark)
    {
        for (int i = Behind(mark) - 1; i >= head && open[i].SearchMark == mark; i--)
            if (ReferenceEquals(open[i], flag))
            {
                open.RemoveAt(i);
                return;
            }
    }

    // the place behind every open flag with at most this mark
    int Behind(int mark)
    {
        int low = head, high = open.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (open[middle].SearchMark <= mark) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    TFlag? Predecessor(TFlag current, out int best)
    {
        best = current.SearchMark;
        TFlag? previous = null;
        var links = current.Links;
        for (int i = 0; i < links.Count; i++)
        {
            var link = links[i];
            if (!link.Street.IsUsable(netKind)) continue;
            int mark = link.Other.SearchMark;
            if (mark > -1 && mark < best && Cost(link) == best - mark)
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
    /// start last, by the predecessor rule of <see cref="PathCost"/>.
    /// </summary>
    public List<TFlag> CollectPath()
    {
        if (!Found || Start is null || Target is null) throw new InvalidOperationException("no route was found");
        var path = new List<TFlag>();
        var current = Target;
        while (!ReferenceEquals(current, Start))
        {
            path.Add(current);
            current = Predecessor(current, out _) ?? throw new InvalidOperationException("the route has no predecessor");
        }
        path.Add(Start);
        return path;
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
    /// <c>NNet::System::GetNextHopFlagCell</c> S 006666d0, as a flag: a search without preferred street and without the
    /// cache; when found, the flag after <c>start</c> on the route (the start itself when it is the target); null when
    /// not connected.
    /// </summary>
    public TFlag? GetNextHopFlag(TFlag start, TFlag target, int netKind, bool carrierPenalty)
    {
        if (!Search(start, target, netKind, carrierPenalty)) return null;
        var path = CollectPath();
        return path.Count < 2 ? path[0] : path[^2];
    }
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
        if (!cache.TryGetValue(from, out var inner)) cache[from] = inner = new SortedList<ulong, int>();
        inner[to] = cost;
    }

    /// <summary>
    /// Empties the cache of one player and kind (<c>RecomputeFlagContinent</c> S 00667a30, step 1).
    /// </summary>
    public void Clear(int player, int netKind) => caches[Index(player, netKind)].Clear();

    /// <summary>
    /// Empties every cache (<c>NNet::System::Clear</c>).
    /// </summary>
    public void ClearAll()
    {
        foreach (var c in caches) c.Clear();
    }

    /// <summary>
    /// The number of stored pairs of one player and kind.
    /// </summary>
    public int Count(int player, int netKind) => caches[Index(player, netKind)].Values.Sum(i => i.Count);
}

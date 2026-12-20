using Sadk.Engine.Registry;

namespace Core.Game.Transport.Kernels;

/// <summary>
/// One bucket entry of the open-need index (0x18 bytes: the needs at +4/+8, the good at +0x10, the category at +0x14):
/// the open needs of one good in one category of one player, in insertion order. A view for mods
/// (<see cref="IGoodsOrders.SelectNeed"/>): the index changes it.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class NeedBucket<TNeed> where TNeed : class
{
    internal readonly List<TNeed> needs = new();

    internal NeedBucket(RegistryEntry good, int category)
    {
        Good = good;
        Category = category;
    }

    /// <summary>
    /// The good of the entry.
    /// </summary>
    public RegistryEntry Good { get; }

    /// <summary>
    /// The need category 0..2.
    /// </summary>
    public int Category { get; }

    /// <summary>
    /// The open needs, in insertion order (removals keep the order).
    /// </summary>
    public IReadOnlyList<TNeed> Needs => needs;
}

/// <summary>
/// One visit of the dispatcher's iteration: a bucket entry and one node (one goods network) of it, represented by the
/// first need of the entry whose target flag lies in that network.
/// </summary>
/// <param name="Player">The player 0..7.</param>
/// <param name="Bucket">The bucket entry (good and category).</param>
/// <param name="Node">The representative need of the node.</param>
public readonly record struct NeedVisit<TNeed>(int Player, NeedBucket<TNeed> Bucket, TNeed Node) where TNeed : class;

/// <summary>
/// The open-need index of transport, <c>ai::logistics::GoodOrderStore</c> (<c>NeedSystem+0x0c</c>, 0x348 bytes;
/// streets-transport.md §2.6, §3.11): 8 players × 3 categories, each a vector of bucket entries in order of first use,
/// and per category a visiting order (<c>sortedIdx</c>).
/// <list type="bullet">
/// <item>Entries are never removed while the world runs (<c>AddNeed</c> S 00652740 creates the entry of (category, good)
/// on first use; <c>RemoveNeed</c> S 006527a0 only erases the need, keeping the order, <c>OrderBucketEntry::RemoveFirstValue</c>
/// S 00568770). So the order among goods of equal rank is "first needed since the world was built"; a load rebuilds the
/// index from the open needs in need-vector order and can change it.</item>
/// <item>The visiting order (<c>RebuildSortedEntries</c> S 006538f0) is rebuilt when the dispatcher enters a player: the
/// entries ascending by the player's rank of the good, equal ranks in entry order (a <c>std::multimap</c>). For an
/// inactive player-table slot it is not rebuilt and keeps its old content, so entries made since are not visited.</item>
/// </list>
/// The need's category is computed by the caller (<c>GoodOrder_GetCategory</c> S 006541e0: 1 ship target, 2 finished
/// depot building, 0 otherwise); <see cref="Remove"/> must get the category the need was added with.
/// </summary>
public sealed partial class NeedIndex<TNeed> where TNeed : class
{
    /// <summary>
    /// The player blocks.
    /// </summary>
    public static int PlayerCount => 8;

    /// <summary>
    /// The need categories (0 production and construction, 1 ship, 2 finished storage building).
    /// </summary>
    public static int CategoryCount => 3;

    readonly List<NeedBucket<TNeed>>[,] entries = new List<NeedBucket<TNeed>>[PlayerCount, CategoryCount];
    readonly List<NeedBucket<TNeed>>[,] sorted = new List<NeedBucket<TNeed>>[PlayerCount, CategoryCount];

    /// <summary>
    /// An empty index.
    /// </summary>
    public NeedIndex()
    {
        for (int p = 0; p < PlayerCount; p++)
            for (int c = 0; c < CategoryCount; c++)
            {
                entries[p, c] = new List<NeedBucket<TNeed>>();
                sorted[p, c] = new List<NeedBucket<TNeed>>();
            }
    }

    /// <summary>
    /// The bucket entries of a player and category in order of first use.
    /// </summary>
    public IReadOnlyList<NeedBucket<TNeed>> Entries(int player, int category) => entries[player, category];

    /// <summary>
    /// The visiting order of a player and category as last rebuilt (<c>sortedIdx</c>).
    /// </summary>
    public IReadOnlyList<NeedBucket<TNeed>> VisitOrder(int player, int category) => sorted[player, category];

    /// <summary>
    /// <c>FindBucketForGood</c> S 006533c0: the entry of a good in a category, or null.
    /// </summary>
    public NeedBucket<TNeed>? Find(int player, int category, RegistryEntry good)
    {
        foreach (var e in entries[player, category])
            if (ReferenceEquals(e.Good, good)) return e;
        return null;
    }

    /// <summary>
    /// <c>GoodOrderStore::AddNeed</c> S 00652740: the entry of (category, good) is created on first use (appended), then
    /// the need is appended to it.
    /// </summary>
    public void Add(int player, int category, RegistryEntry good, TNeed need)
    {
        var e = Find(player, category, good);
        if (e is null) entries[player, category].Add(e = new NeedBucket<TNeed>(good, category));
        e.needs.Add(need);
    }

    /// <summary>
    /// <c>GoodOrderStore::RemoveNeed</c> S 006527a0: the first occurrence of the need is erased from its entry, keeping the
    /// order; the entry stays. The original uses the category computed at the time of the call and does not check the
    /// entry it finds (streets-transport.md §10 Q8, open): here a missing entry or need throws, so a category change
    /// between add and remove shows up instead of being guessed at.
    /// </summary>
    public void Remove(int player, int category, RegistryEntry good, TNeed need)
    {
        var e = Find(player, category, good)
            ?? throw new InvalidOperationException($"no need entry for {good} in category {category} of player {player} (streets-transport.md §10 Q8)");
        if (!e.needs.Remove(need))
            throw new InvalidOperationException($"the need is not in the entry for {good}, category {category}, player {player}");
    }

    /// <summary>
    /// <c>RebuildSortedEntries</c> S 006538f0 for a player: when the slot is active, each category's visiting order
    /// becomes its entries sorted ascending by <c>rank(good)</c>, equal ranks in entry order; when inactive, nothing
    /// changes.
    /// </summary>
    public void RebuildVisitOrder(int player, bool active, Func<RegistryEntry, int> rank) =>
        RebuildVisitOrder(player, active, static (rank, _, good) => rank(good), rank);

    // the rebuild with the rank as a state and a static function of it, so the dispatcher's visit passes its player without a
    // closure per player
    void RebuildVisitOrder<TState>(int player, bool active, Func<TState, int, RegistryEntry, int> rank, TState state)
    {
        if (!active) return;
        for (int c = 0; c < CategoryCount; c++)
        {
            var list = entries[player, c];
            if (rankKeys.Length < list.Count) rankKeys = new (int, int)[Math.Max(list.Count, 2 * rankKeys.Length)];
            for (int i = 0; i < list.Count; i++) rankKeys[i] = (rank(state, player, list[i].Good), i);
            // (rank, entry index) is a total order: the sort gives the stable order by rank
            Array.Sort(rankKeys, 0, list.Count);
            var order = sorted[player, c];
            order.Clear();
            for (int i = 0; i < list.Count; i++) order.Add(list[rankKeys[i].Item2]);
        }
    }

    // the scratch keys of RebuildVisitOrder: per entry its rank and its index; grown to the largest category seen
    (int, int)[] rankKeys = new (int, int)[16];

    /// <summary>
    /// The distinct nodes of an entry in order of first occurrence (<c>AddUniqueNode</c> S 00652fd0): of the needs whose
    /// target flags share a goods network (the flag's kind-0 net continent, <c>network</c>), only the first is kept.
    /// </summary>
    public static List<TNeed> Nodes<TKey>(NeedBucket<TNeed> bucket, Func<TNeed, TKey> network)
    {
        var seen = new HashSet<TKey>();
        var nodes = new List<TNeed>();
        foreach (var need in bucket.Needs)
            if (seen.Add(network(need))) nodes.Add(need);
        return nodes;
    }

    /// <summary>
    /// The dispatcher's visiting order (<c>GoodOrderIterator</c>; streets-transport.md §3.11 step 2): players 0..7, the
    /// visiting order rebuilt on entering each (<see cref="RebuildVisitOrder"/> with <c>isActive</c>); categories 0, 1, 2;
    /// the entries in visiting order; per entry its <see cref="Nodes"/>, collected when the entry is entered. The caller
    /// may remove needs while it iterates; an entry's node list is not affected by that.
    /// </summary>
    public IEnumerable<NeedVisit<TNeed>> Visit<TKey>(Func<int, bool> isActive, Func<int, RegistryEntry, int> rank, Func<TNeed, TKey> network)
    {
        // the category's entries and the entry's nodes as they were entered, in lists of the index's own (one visit runs at a
        // time; the dispatcher asks every tick)
        var buckets = visitBuckets;
        var nodes = visitNodes;
        for (int p = 0; p < PlayerCount; p++)
        {
            int player = p;
            RebuildVisitOrder(player, isActive(player), static (rank, player, good) => rank(player, good), rank);
            for (int c = 0; c < CategoryCount; c++)
            {
                buckets.Clear();
                buckets.AddRange(sorted[player, c]);
                for (int b = 0; b < buckets.Count; b++)
                {
                    var bucket = buckets[b];
                    nodes.Clear();
                    foreach (var need in bucket.needs)
                        if (!HasNodeIn(nodes, network(need), network)) nodes.Add(need);
                    for (int n = 0; n < nodes.Count; n++)
                        yield return new NeedVisit<TNeed>(player, bucket, nodes[n]);
                }
            }
        }
        buckets.Clear();
        nodes.Clear();
    }

    // whether a node of the list is in the network (an entry has a node per network, a handful)
    static bool HasNodeIn<TKey>(List<TNeed> nodes, TKey key, Func<TNeed, TKey> network)
    {
        foreach (var node in nodes)
            if (EqualityComparer<TKey>.Default.Equals(network(node), key)) return true;
        return false;
    }

    // the scratch lists of Visit; they grow with the entries and the networks
    readonly List<NeedBucket<TNeed>> visitBuckets = new();
    readonly List<TNeed> visitNodes = new();

    /// <summary>
    /// Empties the index (a world rebuilt or loaded).
    /// </summary>
    public void Clear()
    {
        foreach (var l in entries) l.Clear();
        foreach (var l in sorted) l.Clear();
    }
}

using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Logic;

/// <summary>
/// <c>NLogic::Stock</c> (0x1c bytes, ctor S 00539d40; logic-core.md §2.5, §3.4): a multiset of goods, a map from good to
/// count in the signed good-id order (<see cref="GoodOrder"/>), plus a separate running total of units.
/// <para>
/// Every amount moves one unit at a time. An entry whose count reaches 0 through <see cref="RemoveOne"/> is erased, so a
/// count of 0 never stays in the map by the unit operations; that matters because the entry count is hashed.
/// </para>
/// <para>
/// <see cref="TotalUnits"/> is the sum of the counts. [original-bug] S 0055b090, S 005b0d90: the original's is not in every case:
/// its <c>Depot::ClampStockToLimit</c> and <c>logic.pl_halfResources</c> write the counts in the tree and leave the total alone
/// (village-buildings.md §3.7, §3.19: an upgraded tower keeps a total of 8 over entries of 7), and its load rebuilds the total
/// from the entries (<c>Stock::Load</c> S 00539fa0), so a game continued from a save differs from the uninterrupted one in
/// the mine food test and the sacrifice progress, which read the total. core.game fixes it (docs/known-bugs.md, "Bugs of the
/// original that core.game fixes"): <see cref="ClampEntriesTo"/> and <see cref="HalveEntries"/> take what they cut off the
/// total too, and an entry they leave at 0 goes, as the original's load leaves it. The total is not saved; a load rebuilds it
/// (<see cref="Load"/>) to the same value.
/// </para>
/// <para>
/// The original's <c>changeStamp</c> (+0x18) has no reader (logic-core.md §10 Q8) and is left out.
/// </para>
/// <para>
/// The map is a sorted list instead of the original's tree: the same entries in the same order, and the checksum, which
/// writes every stock at every net tick, walks it by index without allocating (a tree's enumerator allocates its stack).
/// It grows with the goods it holds, as the tree did.
/// </para>
/// </summary>
public sealed partial class Stock
{
    readonly SortedList<RegistryEntry, int> counts = new(GoodOrder.Instance);

    /// <summary>
    /// The running total of units (+0x14): +1 per unit added, -1 per unit removed (see the class remarks for when it
    /// differs from the sum of the counts).
    /// </summary>
    public int TotalUnits { get; private set; }

    /// <summary>
    /// The byte +0x04 (<c>flag04</c>): written first by <c>Store</c>; when set, <see cref="Load"/> empties the stock before
    /// reading, when clear it adds the loaded units to what the stock holds. 0 unless a file carries 1 (logic-core.md
    /// §2.5).
    /// </summary>
    public bool LoadFlag { get; set; }

    /// <summary>
    /// The number of entries of the map (the node count the original hashes and the builder's "site stock not empty"
    /// test reads, village-buildings.md §3.4).
    /// </summary>
    public int EntryCount => counts.Count;

    /// <summary>
    /// The entries in ascending signed good-id order.
    /// </summary>
    public IEnumerable<KeyValuePair<RegistryEntry, int>> Entries => counts;

    /// <summary>
    /// The entry at an index of the map's order (0 .. <see cref="EntryCount"/> − 1), for a walk without an enumerator object.
    /// </summary>
    public KeyValuePair<RegistryEntry, int> EntryAt(int index) => new(counts.GetKeyAtIndex(index), counts.GetValueAtIndex(index));

    /// <summary>
    /// The sum of the counts of the goods <paramref name="which"/> takes, walked by index (no enumerator object: the views read
    /// it per frame).
    /// </summary>
    public int SumOf(Func<RegistryEntry, bool> which)
    {
        int sum = 0;
        for (int i = 0; i < counts.Count; i++)
            if (which(counts.GetKeyAtIndex(i))) sum += counts.GetValueAtIndex(i);
        return sum;
    }

    /// <summary>
    /// <c>GetCount</c> S 005399b0: the count of a good, 0 when absent; does not insert.
    /// </summary>
    public int GetCount(RegistryEntry good) => counts.TryGetValue(good, out int n) ? n : 0;

    /// <summary>
    /// <c>HasGood</c> S 00539b70: <c>GetCount &gt; 0</c>.
    /// </summary>
    public bool HasGood(RegistryEntry good) => GetCount(good) > 0;

    /// <summary>
    /// <c>HasAll</c> S 00539a90: every entry's amount is available; false at the first shortfall. An entry without a good
    /// counts as a good the stock never holds.
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4")]
    public bool HasAll(IReadOnlyList<GoodAmount> list)
    {
        foreach (var e in list)
            if ((GoodLists.GoodOf(e) is { } g ? GetCount(g) : 0) < e.Amount) return false;
        return true;
    }

    /// <summary>
    /// <c>HasAny</c> S 00539be0: at least one unit of any listed good is present; the listed amounts are ignored.
    /// </summary>
    public bool HasAny(IReadOnlyList<GoodAmount> list)
    {
        foreach (var e in list)
            if (GoodLists.GoodOf(e) is { } g && HasGood(g)) return true;
        return false;
    }

    /// <summary>
    /// <c>CanAffordGoodCost</c> S 00539b90 with the good's cost list (<c>GoodDef.Costs</c>): true when it is empty or
    /// <see cref="HasAll"/> holds.
    /// </summary>
    public bool CanAffordCost(IReadOnlyList<GoodAmount> cost) => cost.Count == 0 || HasAll(cost);

    /// <summary>
    /// <c>AddOne</c> S 00539de0: <c>map[good]++</c>, <c>totalUnits++</c>; returns true.
    /// </summary>
    public bool AddOne(RegistryEntry good)
    {
        counts[good] = GetCount(good) + 1;
        TotalUnits++;
        return true;
    }

    /// <summary>
    /// <c>AddEntry</c> S 00539e10: <c>n</c> times <see cref="AddOne"/>; nothing for <c>n &lt;= 0</c>.
    /// </summary>
    public void AddEntry(RegistryEntry good, int n)
    {
        for (int i = 0; i < n; i++) AddOne(good);
    }

    /// <summary>
    /// <c>AddList</c> S 00539e60: <see cref="AddEntry"/> per entry, in list order; entries without a good add nothing.
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4")]
    public void AddList(IReadOnlyList<GoodAmount> list)
    {
        foreach (var e in list)
            if (GoodLists.GoodOf(e) is { } g) AddEntry(g, e.Amount);
    }

    /// <summary>
    /// <c>RemoveOne</c> S 00539f00: when the count is below 1, erase the entry (which the original's lookup may just
    /// have created) and return false; otherwise count - 1, <c>totalUnits - 1</c>, erase the entry at 0, return true.
    /// </summary>
    public bool RemoveOne(RegistryEntry good)
    {
        if (!counts.TryGetValue(good, out int n) || n < 1)
        {
            counts.Remove(good);
            return false;
        }
        if (n == 1) counts.Remove(good);
        else counts[good] = n - 1;
        TotalUnits--;
        return true;
    }

    /// <summary>
    /// <c>RemoveEntry</c> S 0053a2f0: false when the good is absent or a unit removal fails; a partial removal is not
    /// rolled back.
    /// </summary>
    public bool RemoveEntry(RegistryEntry good, int n)
    {
        if (!counts.ContainsKey(good)) return false;
        for (int i = 0; i < n; i++)
            if (!RemoveOne(good)) return false;
        return true;
    }

    /// <summary>
    /// <c>RemoveList</c> S 0053a380: only when the list is not empty and <see cref="HasAll"/> holds, every entry is
    /// removed and the answer is true; otherwise nothing is removed.
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4")]
    public bool RemoveList(IReadOnlyList<GoodAmount> list)
    {
        if (list.Count == 0 || !HasAll(list)) return false;
        foreach (var e in list)
            if (GoodLists.GoodOf(e) is { } g) RemoveEntry(g, e.Amount);
        return true;
    }

    /// <summary>
    /// <c>TransferEntry</c> S 0053a280: up to <c>n</c> times <see cref="RemoveOne"/> here and, only on success,
    /// <see cref="AddOne"/> in <c>destination</c>. Returns the units moved.
    /// </summary>
    public int TransferEntry(Stock destination, RegistryEntry good, int n)
    {
        int moved = 0;
        for (int i = 0; i < n; i++)
            if (RemoveOne(good))
            {
                destination.AddOne(good);
                moved++;
            }
        return moved;
    }

    /// <summary>
    /// <c>TransferList</c> S 0053a140: per entry, up to its amount, one unit moves when present. Moves what is
    /// available and never fails.
    /// </summary>
    public void TransferList(Stock destination, IReadOnlyList<GoodAmount> list)
    {
        foreach (var e in list)
            if (GoodLists.GoodOf(e) is { } g) TransferEntry(destination, g, e.Amount);
    }

    /// <summary>
    /// <c>MoveAllTo</c> S 0053a0b0: every unit of every good, in ascending good order, until the map is empty.
    /// </summary>
    public void MoveAllTo(Stock destination)
    {
        foreach (var (good, n) in counts.ToArray())
            TransferEntry(destination, good, n);
        counts.Clear();
    }

    /// <summary>
    /// <c>ExchangeCostForGood</c> S 0053a400: <see cref="RemoveList"/> of the good's cost with the result <b>ignored</b>,
    /// then <see cref="AddOne"/> of the good (a settler made on the spot from its cost, village-buildings.md §3.11).
    /// </summary>
    public void ExchangeCostForGood(RegistryEntry good, IReadOnlyList<GoodAmount> cost)
    {
        RemoveList(cost);
        AddOne(good);
    }

    /// <summary>
    /// <c>Clear</c> S 00539a10: empties the map, <c>totalUnits = 0</c>.
    /// </summary>
    public void Clear()
    {
        counts.Clear();
        TotalUnits = 0;
    }

    /// <summary>
    /// <c>Reset</c> S 00539a50: <see cref="Clear"/> and the load flag cleared.
    /// </summary>
    public void Reset()
    {
        Clear();
        LoadFlag = false;
    }

    /// <summary>
    /// <c>Depot::ClampStockToLimit</c> S 0055b090: every count above <c>limit</c> becomes <c>limit</c> (an entry at 0 goes), and
    /// <see cref="TotalUnits"/> loses what was cut off. The original writes the counts in the tree only and keeps its total
    /// (village-buildings.md §3.7, §3.19: the upgraded tower keeps <c>totalUnits</c> 8 with entries summing to 7) until a load
    /// rebuilds it; core.game keeps the total equal to the entries (the class remarks).
    /// </summary>
    public void ClampEntriesTo(int limit)
    {
        foreach (var (good, n) in counts.ToArray())
            if (n > limit) Cut(good, n, limit);
    }

    /// <summary>
    /// <c>logic.pl_halfResources</c> S 005b0d90: every count becomes <c>count / 2</c> (integer division; an entry at 0 goes), and
    /// <see cref="TotalUnits"/> loses what was cut off. The original's binding writes the tree's nodes only: its entries at 0 stay
    /// and its total is kept until a load (the class remarks).
    /// </summary>
    public void HalveEntries()
    {
        foreach (var (good, n) in counts.ToArray()) Cut(good, n, n / 2);
    }

    // a count lowered from n to to, the total with it; an entry at 0 erased, as a unit removal and the original's load leave it
    void Cut(RegistryEntry good, int n, int to)
    {
        if (to > 0) counts[good] = to;
        else counts.Remove(good);
        TotalUnits -= n - Math.Max(to, 0);
    }

    /// <summary>
    /// A copy of the map with a total of 0, as the original's temporary stocks are made (a tree copy into a fresh stock:
    /// <c>RequestMaterials</c> S 0055eb50, <c>AbortAndReturnGoods</c> S 0055ed30).
    /// </summary>
    public Stock CopyEntries()
    {
        var s = new Stock();
        for (int i = 0; i < counts.Count; i++) s.counts.Add(counts.GetKeyAtIndex(i), counts.GetValueAtIndex(i));
        return s;
    }

    /// <summary>
    /// <c>Stock::Load</c> S 00539fa0: when the load flag is set, the stock is emptied first (and the flag cleared); the
    /// stored flag is taken over; then every stored entry is added unit by unit, which rebuilds <see cref="TotalUnits"/>.
    /// </summary>
    public void Load(bool storedLoadFlag, IEnumerable<KeyValuePair<RegistryEntry, int>> entries)
    {
        if (LoadFlag)
        {
            Clear();
            LoadFlag = false;
        }
        LoadFlag = storedLoadFlag;
        foreach (var (good, n) in entries) AddEntry(good, n);
    }
}

/// <summary>
/// Helpers for the <c>{good, amount}</c> lists of the definitions (cost lists, recipes).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public static class GoodLists
{
    /// <summary>
    /// The registry entry of a list entry's good; null for an entry without a good (the original's -1).
    /// </summary>
    public static RegistryEntry? GoodOf(GoodAmount entry) => entry.Good?.Entry;

    /// <summary>
    /// <c>GoodAmountList_GetTotalCount</c> S 00552460: the sum of the amounts.
    /// </summary>
    public static int TotalUnits(IReadOnlyList<GoodAmount> list)
    {
        int n = 0;
        foreach (var e in list) n += e.Amount;
        return n;
    }

    /// <summary>
    /// An empty list, for a building without a product or a product without a recipe.
    /// </summary>
    public static IReadOnlyList<GoodAmount> Empty { get; } = Array.Empty<GoodAmount>();
}

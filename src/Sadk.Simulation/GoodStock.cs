using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// A multiset of goods (<c>NLogic::Stock</c>, logic-core.md §2.5): a count per good id in ascending id order, the sum of all
/// counts, and a stamp raised by every unit added or removed.
/// </summary>
public sealed partial class GoodStock
{
    // a sorted list: the order of the original's tree, walked by index without allocating (the checksum writes the stocks at
    // every net tick); it grows with the goods as the tree did
    readonly SortedList<int, int> goods = new();

    public IReadOnlyDictionary<int, int> Goods => goods;

    /// <summary>
    /// <c>flag04</c> (+0x04), which the original names nowhere: a player's two stocks have it set by <c>Player::Init</c> S 005bea90
    /// and cleared by <c>Player::Reset</c> S 005bea50 (<c>Stock::Reset</c> S 00539a50); <c>Stock::Load</c> S 00539fa0 takes the
    /// stored value (after <c>Player::Load</c> S 005be500 set it for an active player). No reader of the simulation; saved and
    /// in the checksum (<c>Stock::Store</c> S 00539850 through <c>Player::StoreChecksum</c> S 005be6e0).
    /// </summary>
    public bool LoadFlag { get; internal set; }

    /// <summary>
    /// <c>totalUnits</c> (+0x14).
    /// </summary>
    public int TotalUnits { get; private set; }

    /// <summary>
    /// <c>changeStamp</c> (+0x18): never read by the original.
    /// </summary>
    public int ChangeStamp { get; private set; }

    public int CountOf(int good) => goods.GetValueOrDefault(good);

    /// <summary>
    /// Adds <c>n</c> units of a good, one by one as the original's <c>AddOne</c> does.
    /// </summary>
    public void Add(int good, int n = 1)
    {
        for (int i = 0; i < n; i++)
        {
            goods[good] = goods.GetValueOrDefault(good) + 1;
            TotalUnits++;
            ChangeStamp++;
        }
    }

    /// <summary>
    /// Removes one unit; false when there is none.
    /// </summary>
    public bool RemoveOne(int good)
    {
        if (!goods.TryGetValue(good, out int n) || n <= 0) return false;
        if (n == 1) goods.Remove(good);
        else goods[good] = n - 1;
        TotalUnits--;
        ChangeStamp++;
        return true;
    }

    /// <summary>
    /// <c>Stock::Clear</c> S 00539a10: every good and the total gone; <see cref="LoadFlag"/> stays.
    /// </summary>
    public void Clear()
    {
        goods.Clear();
        TotalUnits = 0;
    }

    /// <summary>
    /// <c>Stock::Reset</c> S 00539a50: <see cref="Clear"/> and <see cref="LoadFlag"/> cleared.
    /// </summary>
    public void Reset()
    {
        Clear();
        LoadFlag = false;
    }
}

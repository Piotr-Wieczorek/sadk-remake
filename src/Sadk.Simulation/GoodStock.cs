using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// A multiset of goods (<c>NLogic::Stock</c>, logic-core.md §2.5): a count per good id in ascending id order, the sum of all
/// counts, and a stamp raised by every unit added or removed.
/// </summary>
public sealed partial class GoodStock
{
    readonly SortedDictionary<int, int> goods = new();

    public IReadOnlyDictionary<int, int> Goods => goods;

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

    public void Clear()
    {
        goods.Clear();
        TotalUnits = 0;
    }
}

using Core.Game.Logic;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Core.Game.Village.Kernels;

/// <summary>
/// The goods a removed building leaves on its entrance flag (village-buildings.md §3.5, "Spilled goods"):
/// the refund of built-in materials (<c>Construction::CollectReturnedGoods</c> S 0055e510), the collection with its
/// halving (<c>Village_SpillBuildingGoodsOnRemoval</c> S 005594e0) and the spill onto the flag
/// (<c>NTransport::System::SpillGoodsOntoFlag</c> S 0064d9d0). The upgrade cancel spills the refund of the upgrade's
/// construction the same way, without the halving (§3.13).
/// </summary>
public static class RemovalSpill
{
    /// <summary>
    /// The rounding term of the refund: the double 0.5 at S 007d4a90, added to the float32 product before the truncation
    /// (disassembly 0055e54e..0055e679; exact in float).
    /// </summary>
    public static float RefundRounding => 0.5f;

    /// <summary>
    /// <c>CollectReturnedGoods</c> S 0055e510: nothing when the type has no frame cost (not even its cost list).
    /// Otherwise the <b>first</b> frame-cost good with <c>trunc(amount × (1 - remainingB) + 0.5)</c> units, then
    /// <c>left = trunc(totalCostUnits × (1 - remainingA) + 0.5)</c> distributed over the cost entries in order
    /// (<c>min(left, amount)</c> each, <c>left -= amount</c>, stop when <c>left &lt;= 0</c>). The fractions are float32; for a
    /// ship site the caller passes the ship's (+0x48 / +0x4c). Units are added as <c>Stock::AddEntry</c> does.
    /// </summary>
    public static Stock CollectReturnedGoods(IReadOnlyList<GoodAmount> frameCost, IReadOnlyList<GoodAmount> cost, float remainingA, float remainingB)
    {
        var refund = new Stock();
        if (frameCost.Count == 0) return refund;
        float frameDone = 1f - remainingB;
        float mainDone = 1f - remainingA;
        var first = frameCost[0];
        if (GoodLists.GoodOf(first) is { } frameGood)
            refund.AddEntry(frameGood, (int)(first.Amount * frameDone + RefundRounding));
        if (cost.Count == 0) return refund;
        int left = (int)(GoodLists.TotalUnits(cost) * mainDone + RefundRounding);
        foreach (var entry in cost)
        {
            if (left < 1) break;
            if (GoodLists.GoodOf(entry) is { } good) refund.AddEntry(good, Math.Min(left, entry.Amount));
            left -= entry.Amount;
        }
        return refund;
    }

    /// <summary>
    /// The halving of the removal (S 005594e0): a refunded good in the owner tribe's goods list (<c>tp_addGood</c>,
    /// <c>TribeProperty+0x20</c>) keeps <c>(n + 1) / 2</c> units, any other good 0 (its entry stays, with 0).
    /// </summary>
    public static int Halve(int refunded, bool isTribeGood) => isTribeGood ? (refunded + 1) / 2 : 0;

    /// <summary>
    /// Whether a good is in a tribe's goods list (<c>StdVector32_Contains</c> on <c>TribeProperty+0x20</c>).
    /// </summary>
    public static bool IsTribeGood(TribeDef tribe, RegistryEntry good)
    {
        foreach (var g in tribe.Goods)
            if (ReferenceEquals(g.Entry, good)) return true;
        return false;
    }

    /// <summary>
    /// <c>Village_SpillBuildingGoodsOnRemoval</c> S 005594e0, steps 1 to 4, into a map in ascending good order:
    /// <list type="number">
    /// <item>the refund of the building's <b>own</b> construction, halved per <see cref="Halve"/>;</item>
    /// <item>the whole unused site stock of the effective construction, when it still has work (<c>siteStock</c>; null
    /// when it has none);</item>
    /// <item>every plain ware (good type 0) of the output stock, then of the input stock, in full.</item>
    /// </list>
    /// </summary>
    public static SortedDictionary<RegistryEntry, int> CollectGoods(Stock refund, TribeDef ownerTribe, Stock? siteStock, Stock output, Stock input)
    {
        var goods = new SortedDictionary<RegistryEntry, int>(GoodOrder.Instance);
        foreach (var (good, n) in refund.Entries) goods[good] = Halve(n, IsTribeGood(ownerTribe, good));
        if (siteStock is not null)
            foreach (var (good, n) in siteStock.Entries) Add(goods, good, n);
        foreach (var stock in new[] { output, input })
            foreach (var (good, n) in stock.Entries)
                if (good.Definition is GoodDef { Type: GoodType.Ware }) Add(goods, good, n);
        return goods;
    }

    static void Add(SortedDictionary<RegistryEntry, int> goods, RegistryEntry good, int n) =>
        goods[good] = (goods.TryGetValue(good, out int had) ? had : 0) + n;

    /// <summary>
    /// The counts of a spill's goods before it, in ascending good order (for <c>GoodsSpilled</c>: <see cref="Spill"/> counts
    /// them down).
    /// </summary>
    public static IReadOnlyList<(RegistryEntry Good, int Amount)> Amounts(SortedDictionary<RegistryEntry, int> goods)
    {
        var list = new List<(RegistryEntry, int)>(goods.Count);
        foreach (var (good, n) in goods) list.Add((good, n));
        return list;
    }

    /// <summary>
    /// <c>SpillGoodsOntoFlag</c> S 0064d9d0: passes over the goods in ascending order, one package per good with units
    /// left per pass (<c>placePackage</c>: create, attach, route, register as a free package; the count goes down by
    /// one), until every count is 0. The whole spill <b>stops</b> at the first good for which the flag is full
    /// (<c>isFlagFullForGood</c>, <c>FlagPackageStacks::IsFullForGood</c> S 0066b6f0); what is not placed, of any good,
    /// stays in the map and is lost. Returns the packages placed.
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4")]
    public static int Spill(SortedDictionary<RegistryEntry, int> goods, Func<RegistryEntry, bool> isFlagFullForGood, Action<RegistryEntry> placePackage)
    {
        int placed = 0;
        var keys = goods.Keys.ToArray();
        while (true)
        {
            bool anyLeft = false;
            foreach (var good in keys)
            {
                int n = goods[good];
                if (n <= 0) continue;
                if (isFlagFullForGood(good)) return placed;
                placePackage(good);
                placed++;
                goods[good] = n - 1;
                anyLeft |= n - 1 > 0;
            }
            if (!anyLeft) return placed;
        }
    }
}

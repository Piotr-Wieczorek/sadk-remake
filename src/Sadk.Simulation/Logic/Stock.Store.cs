using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Logic;

public sealed partial class Stock
{
    /// <summary>
    /// <c>Stock::Store</c> S 00539850 (logic-core.md §7): the tag <c>Stock</c> v1, the load flag (<c>flag04</c>), the entry
    /// count, then per entry in ascending signed good-id order the good id and the count. The running total is not written.
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Stock", 1);
        w.Bool(LoadFlag);
        w.Count(counts.Count);
        foreach (var (good, n) in counts)
        {
            w.Entry(good);
            w.Int32(n);
        }
    }

    /// <summary>
    /// <c>Stock::Load</c> S 00539fa0: the entries re-added unit by unit through <see cref="Load(bool, IEnumerable{KeyValuePair{RegistryEntry, int}})"/>,
    /// which rebuilds <see cref="TotalUnits"/> from them, as the original does (a total that a clamp had left above the
    /// sum comes back as the sum, save-format.md §8). Version 0 carried one more u32, read and discarded.
    /// </summary>
    public void LoadFrom(SaveReader r)
    {
        int v = r.Section("Stock", 0, 1);
        bool flag = r.Bool();
        if (v < 1) r.UInt32();
        int n = r.Count(8);
        var entries = new List<KeyValuePair<RegistryEntry, int>>(n);
        for (int i = 0; i < n; i++)
        {
            var good = r.Entry(BaseKinds.Good) ?? throw r.Fail("a stock entry without a good");
            entries.Add(new(good, r.Int32()));
        }
        Load(flag, entries);
    }

    /// <summary>
    /// <c>Stock::StoreContents</c> S 00539910, the form the checksum writers use: the entry count, then per entry in
    /// ascending order the good id and the count. Neither the load flag nor the total is hashed.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        w.UInt32((uint)counts.Count);
        foreach (var (good, n) in counts)
        {
            GoodOrder.WriteId(w, good);
            w.Int32(n);
        }
    }
}

using Sadk.Engine.Simulation;

namespace Core.Game.Net.Kernels;

public sealed partial class PathCostCache
{
    /// <summary>
    /// Item 4 of <c>NNet::System::Store</c> S 006640d0 (streets-transport.md §7, save-format.md §3.3 item 7): the 16 caches in
    /// index order <c>player × 2 + kind</c>; per cache the u32 count, per outer entry (ascending) the flag's <c>Unique</c>, the
    /// u32 inner count and per inner entry (ascending) the <c>Unique</c> and the i32 cost.
    /// </summary>
    public void Save(SaveWriter w)
    {
        foreach (var cache in caches)
        {
            w.Count(cache.Count);
            for (int i = 0; i < cache.Count; i++)
            {
                var inner = cache.GetValueAtIndex(i);
                w.Unique(unchecked((long)cache.GetKeyAtIndex(i)));
                w.Count(inner.Count);
                for (int j = 0; j < inner.Count; j++)
                {
                    w.Unique(unchecked((long)inner.GetKeyAtIndex(j)));
                    w.Int32(inner.GetValueAtIndex(j));
                }
            }
        }
    }

    /// <summary>
    /// The caches read back (<c>NNet::System::Load</c> S 00668050): emptied first, then inserted with <c>map[key][inner] =
    /// cost</c>, so a key the file repeats keeps its last value.
    /// </summary>
    public void LoadFrom(SaveReader r)
    {
        ClearAll();
        foreach (var cache in caches)
        {
            int n = r.Count(24);
            for (int i = 0; i < n; i++)
            {
                ulong from = unchecked((ulong)r.Unique().Value);
                if (!cache.TryGetValue(from, out var inner)) cache[from] = inner = new SortedList<ulong, int>();
                int m = r.Count(24);
                for (int j = 0; j < m; j++)
                {
                    ulong to = unchecked((ulong)r.Unique().Value);
                    inner[to] = r.Int32();
                }
            }
        }
    }
}

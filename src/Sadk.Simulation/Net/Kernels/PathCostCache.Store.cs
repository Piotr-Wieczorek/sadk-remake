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
            foreach (var (from, inner) in cache)
            {
                w.Unique(unchecked((long)from));
                w.Count(inner.Count);
                foreach (var (to, cost) in inner)
                {
                    w.Unique(unchecked((long)to));
                    w.Int32(cost);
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
                if (!cache.TryGetValue(from, out var inner)) cache[from] = inner = new SortedDictionary<ulong, int>();
                int m = r.Count(24);
                for (int j = 0; j < m; j++)
                {
                    ulong to = unchecked((ulong)r.Unique().Value);
                    inner[to] = r.Int32();
                }
            }
        }
    }

    /// <summary>
    /// The order of <c>NNet::System::Store</c> item 4: the 16 caches in index order; per cache the outer count, per outer
    /// entry (ascending) the id, the inner count and per inner entry (ascending) the id and the cost.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        foreach (var cache in caches)
        {
            w.UInt32((uint)cache.Count);
            foreach (var (from, inner) in cache)
            {
                w.UInt64(from);
                w.UInt32((uint)inner.Count);
                foreach (var (to, cost) in inner)
                {
                    w.UInt64(to);
                    w.Int32(cost);
                }
            }
        }
    }
}

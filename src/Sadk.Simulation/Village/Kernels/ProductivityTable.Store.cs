using Sadk.Engine.Simulation;

namespace Core.Game.Village.Kernels;

public sealed partial class ProductivityTable
{
    /// <summary>
    /// The productivity map of <c>NLogic::Statistics::Store</c> S 00537280 (quests-sacrifices-stats.md §7): the i32 entry count,
    /// then per entry in ascending id order the building's unique id and the item (<c>ProductivityItem::Store</c> S 00537110,
    /// no tag): i32 item+0x04 (written by none of the table's operations: 0), float productivity, i32 decay counter.
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Int32(entries.Count);
        foreach (var (building, e) in entries)
        {
            w.Unique(unchecked((long)building));
            w.Int32(0);
            w.Single(e.Value);
            w.Int32(e.DecayCount);
        }
    }

    /// <summary>
    /// The load of the same (<c>Statistics::Load</c> S 005384f0, <c>ProductivityItem::Load</c> S 00537150): each entry inserted
    /// or overwritten by its id, into the emptied table; item+0x04 is read and dropped.
    /// </summary>
    public void Load(SaveReader r)
    {
        entries.Clear();
        int n = r.Int32();
        if (n < 0 || (long)n * 32 > r.Remaining) throw r.Fail($"a productivity table of {n} entries");
        for (int i = 0; i < n; i++)
        {
            ulong building = unchecked((ulong)r.Unique().Value);
            r.Int32();
            float value = r.Single();
            entries[building] = new Entry { Value = value, DecayCount = r.Int32() };
        }
    }

    /// <summary>
    /// The entries in ascending id order: id, value, decay count. A canonical form of the remake: whether the original
    /// saves or hashes this map was not read.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        w.UInt32((uint)entries.Count);
        foreach (var (building, e) in entries)
        {
            w.UInt64(building);
            w.Single(e.Value);
            w.Int32(e.DecayCount);
        }
    }
}

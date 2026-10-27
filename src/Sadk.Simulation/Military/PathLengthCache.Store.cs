using Sadk.Engine.Simulation;

namespace Core.Game.Military;

public sealed partial class PathLengthCache
{
    /// <summary>
    /// <c>NMilitary::Attack::Store</c> S 00575740 (save-format.md §3.3 item 6, military.md §7): the tag <c>Military Attack</c>
    /// v1, the u32 stamp, the u32 entry count, per entry in ascending key order the u32 key and the i32 path length. Only the
    /// persistent cache is written (<c>DAT_0088a4d0</c>, <c>DAT_0088a4e0</c>).
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Military Attack", 1);
        w.UInt32(Stamp);
        w.Count(lengths.Count);
        foreach (var (key, length) in lengths)
        {
            w.UInt32(key);
            w.Int32(length);
        }
    }

    /// <summary>
    /// <c>NMilitary::Attack::Load</c> S 00576600: the map emptied, then the stamp and the entries; a version 0 record has no
    /// cache: it is left empty and stamped with <paramref name="tick"/> (military.md §7).
    /// </summary>
    internal void LoadFrom(SaveReader r, int tick)
    {
        int v = r.Section("Military Attack", 0, 1);
        lengths.Clear();
        if (v < 1)
        {
            Stamp = unchecked((uint)tick);
            return;
        }
        Stamp = r.UInt32();
        int n = r.Count(8);
        for (int i = 0; i < n; i++)
        {
            uint key = r.UInt32();
            lengths[key] = r.Int32();
        }
    }

    /// <summary>
    /// The checksum part: the stamp, the count, per entry its key and length.
    /// </summary>
    internal void WriteChecksum(ChecksumWriter w)
    {
        w.UInt32(Stamp);
        w.UInt32((uint)lengths.Count);
        foreach (var (key, length) in lengths)
        {
            w.UInt32(key);
            w.Int32(length);
        }
    }
}

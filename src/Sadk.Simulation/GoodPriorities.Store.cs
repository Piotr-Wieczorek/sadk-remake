using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <remarks>
/// <para>
/// The good priorities' serialisation (players-victory.md §7), in one place: the save record, the load and the checksum
/// part.
/// </para>
/// </remarks>
public sealed partial class GoodPriorities
{
    /// <summary>
    /// <c>NPlayer::GoodPriorities::Store</c>: the tag <c>Good Priorities</c> v1, the initialised bool, the count, each entry as
    /// <c>Good Priority</c> v0 { good id, rank } in list order (players-victory.md §7 item 4).
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Good Priorities", 1);
        w.Bool(Initialized);
        w.Count(entries.Count);
        foreach (var (good, rank) in entries)
        {
            w.Section("Good Priority", 0);
            w.Int32(good);
            w.Int32(rank);
        }
    }

    /// <summary>
    /// The load of the same: the list replaced in file order (unknown goods and duplicates included, as a command could have
    /// left them).
    /// </summary>
    public void Load(SaveReader r)
    {
        r.Section("Good Priorities", 1);
        entries.Clear();
        Initialized = r.Bool();
        int n = r.Count(20);
        for (int i = 0; i < n; i++)
        {
            r.Section("Good Priority", 0);
            int good = r.Int32();
            entries.Add((good, r.Int32()));
        }
    }

    /// <summary>
    /// <c>"Good Priorities"</c> v1 as the checksum stream sees it: the initialised byte, the count, each good and rank.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        w.Bool(Initialized);
        w.Int32(entries.Count);
        foreach (var (good, rank) in entries) { w.Int32(good); w.Int32(rank); }
    }
}

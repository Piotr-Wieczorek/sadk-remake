using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <remarks>
/// <para>
/// The goods distribution's serialisation (players-victory.md §7), in one place: the save record, the load and the
/// checksum part.
/// </para>
/// </remarks>
public sealed partial class GoodArrangement
{
    /// <summary>
    /// <c>NPlayer::GoodArrangement::Store</c>: the tag <c>Good Arrangement</c> v4, the initialised bool, the group count, then
    /// per group <c>Player GoodArrangementGroup</c> v0 { bool initialised, <c>Player ArrangementBase</c> v0 { count, each entry
    /// as <c>Player ArrangementObject</c> v0 { float weight, float accumulator, i32 building type } (S 005c2e20) }, i32 group
    /// id }. The entries' <c>used</c> byte is not written; it is 0 between two ticks anyway (the transport sets and clears it
    /// within one selection).
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Good Arrangement", 4);
        w.Bool(Initialized);
        w.Count(groups.Count);
        foreach (var g in groups)
        {
            w.Section("Player GoodArrangementGroup", 0);
            w.Bool(g.Initialized);
            w.Section("Player ArrangementBase", 0);
            w.Count(g.Entries.Count);
            foreach (var e in g.Entries)
            {
                w.Section("Player ArrangementObject", 0);
                w.Single(e.Weight);
                w.Single(e.Accumulator);
                w.Int32(e.BuildingType);
            }
            w.Int32(g.GroupId);
        }
    }

    /// <summary>
    /// The load of the same: the groups in file order; each entry appended as <c>ArrangementBase::Load</c> S 005c3930 appends
    /// it, with <c>used</c> 0. A version below 4 (the original discards it and rebuilds the defaults) is not read.
    /// </summary>
    public void Load(SaveReader r)
    {
        r.Section("Good Arrangement", 4);
        groups.Clear();
        Initialized = r.Bool();
        int n = r.Count(24);
        for (int i = 0; i < n; i++)
        {
            r.Section("Player GoodArrangementGroup", 0);
            bool initialized = r.Bool();
            r.Section("Player ArrangementBase", 0);
            int m = r.Count(24);
            var entries = new List<ArrangementEntry>(m);
            for (int j = 0; j < m; j++)
            {
                r.Section("Player ArrangementObject", 0);
                float weight = r.Single();
                float accumulator = r.Single();
                entries.Add(new ArrangementEntry { Weight = weight, Accumulator = accumulator, BuildingType = r.Int32() });
            }
            var g = new ArrangementGroup { GroupId = r.Int32(), Initialized = initialized };
            g.Entries.AddRange(entries);
            groups.Add(g);
        }
    }

    /// <summary>
    /// <c>"Good Arrangement"</c> v4 as the checksum stream sees it: the initialised byte, the count, per group its byte, its
    /// entry count and entries (weight, accumulator, building type), its id. The entries' <c>used</c> byte is not stored.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        w.Bool(Initialized);
        w.Int32(groups.Count);
        foreach (var g in groups)
        {
            w.Bool(g.Initialized);
            w.Int32(g.Entries.Count);
            foreach (var e in g.Entries) { w.Single(e.Weight); w.Single(e.Accumulator); w.Int32(e.BuildingType); }
            w.Int32(g.GroupId);
        }
    }
}

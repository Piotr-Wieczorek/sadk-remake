using Core.Game.Logic;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Statistics;

public sealed partial class PlayerStatistics
{
    /// <summary>
    /// <c>PlayerStatistics::Store</c> S 0053ab60 (quests-sacrifices-stats.md §7): the tag <c>LogicPlayerStatistics</c> v4,
    /// active, the eight series (i32 count, the samples oldest first), the histories (u32 count, then per good in ascending id
    /// order its property id, u32 element count, the elements), the coin, kill and region counters.
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("LogicPlayerStatistics", 4);
        w.Bool(Active);
        foreach (var s in series)
        {
            w.Int32(s.Count);
            foreach (int v in s) w.Int32(v);
        }
        w.Count(histories.Count);
        foreach (var (good, h) in histories)
        {
            w.Entry(good);
            w.Count(h.Count);
            foreach (int v in h) w.Int32(v);
        }
        w.Int32(CoinCount);
        w.Int32(KillCount);
        w.Int32(RegionSize);
    }

    /// <summary>
    /// <c>PlayerStatistics::Load</c> S 0053bad0 for the current version, into an emptied record.
    /// </summary>
    public void Load(SaveReader r)
    {
        r.Section("LogicPlayerStatistics", 4);
        foreach (var s in series) s.Clear();
        histories.Clear();
        Active = r.Bool();
        foreach (var s in series)
        {
            int n = r.Int32();
            if (n < 0 || (long)n * 4 > r.Remaining) throw r.Fail($"a statistics series of {n} samples");
            for (int i = 0; i < n; i++) s.Add(r.Int32());
        }
        int count = r.Count(8);
        for (int i = 0; i < count; i++)
        {
            var good = r.Entry(BaseKinds.Good) ?? throw r.Fail("a statistics history without a good");
            int n = r.Count(4);
            var h = new List<int>(n);
            for (int j = 0; j < n; j++) h.Add(r.Int32());
            histories[good] = h;
        }
        CoinCount = r.Int32();
        KillCount = r.Int32();
        RegionSize = r.Int32();
    }

    /// <summary>
    /// <c>"LogicPlayerStatistics"</c> v4 (S 0053ab60) as a canonical stream: active, the eight series, the histories (good,
    /// elements), coin count, kill count, region size.
    /// </summary>
    public void WriteState(ChecksumWriter w)
    {
        w.Bool(Active);
        foreach (var s in series)
        {
            w.Int32(s.Count);
            foreach (int v in s) w.Int32(v);
        }
        w.Int32(histories.Count);
        foreach (var (good, h) in histories)
        {
            GoodOrder.WriteId(w, good);
            w.Int32(h.Count);
            foreach (int v in h) w.Int32(v);
        }
        w.Int32(CoinCount);
        w.Int32(KillCount);
        w.Int32(RegionSize);
    }
}

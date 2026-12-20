using Core.Game.Logic;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Statistics;

public sealed partial class PlayerStatistics
{
    /// <summary>
    /// The kind of the records' tail (<see cref="RecordTails"/>, keyed by the player slot), written only when the match has a
    /// mod's series (<see cref="StatisticSeries"/>), so the base game's saves do not change: the count of the series beyond the
    /// base game's eight, then per series its id and its samples (i32 count, oldest first).
    /// </summary>
    public const string SeriesTail = "statistics.series";

    /// <summary>
    /// <c>PlayerStatistics::Store</c> S 0053ab60 (quests-sacrifices-stats.md §7): the tag <c>LogicPlayerStatistics</c> v4,
    /// active, the eight series (i32 count, the samples oldest first), the histories (u32 count, then per good in ascending id
    /// order its property id, u32 element count, the elements), the coin, kill and region counters; a mod's series in the
    /// record's tail (<see cref="SeriesTail"/>; <paramref name="series"/> the match's, <paramref name="player"/> the slot).
    /// </summary>
    public void Save(SaveWriter w, int player, IReadOnlyList<StatisticSeries> series)
    {
        w.Section("LogicPlayerStatistics", 4);
        w.Bool(Active);
        for (int k = 0; k < StatisticSeries.BaseCount; k++)
        {
            var s = this.series[k];
            w.Int32(s.Count);
            foreach (int v in s) w.Int32(v);
        }
        w.Count(histories.Count);
        for (int i = 0; i < histories.Count; i++)
        {
            var h = histories.Values[i];
            w.Entry(histories.Keys[i]);
            w.Count(h.Count);
            foreach (int v in h) w.Int32(v);
        }
        w.Int32(CoinCount);
        w.Int32(KillCount);
        w.Int32(RegionSize);
        if (series.Count <= StatisticSeries.BaseCount) return;
        var tail = w.Tail(SeriesTail, player);
        tail.Count(series.Count - StatisticSeries.BaseCount);
        for (int k = StatisticSeries.BaseCount; k < series.Count; k++)
        {
            tail.Int32(series[k].Id);
            tail.Int32(this.series[k].Count);
            foreach (int v in this.series[k]) tail.Int32(v);
        }
    }

    /// <summary>
    /// <c>PlayerStatistics::Load</c> S 0053bad0 for the current version, into an emptied record; a mod's series from the record's
    /// tail (<see cref="SeriesTail"/>), each by its id. A series the save has and the match does not is refused.
    /// </summary>
    public void Load(SaveReader r, int player, IReadOnlyList<StatisticSeries> series)
    {
        r.Section("LogicPlayerStatistics", 4);
        foreach (var s in this.series) s.Clear();
        histories.Clear();
        Active = r.Bool();
        for (int k = 0; k < StatisticSeries.BaseCount; k++) ReadSamples(r, this.series[k]);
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
        if (series.Count <= StatisticSeries.BaseCount || r.Tail(SeriesTail, player) is not { } tail) return;
        int more = tail.Count(8);
        for (int m = 0; m < more; m++)
        {
            int id = tail.Int32();
            int k = -1;
            for (int j = StatisticSeries.BaseCount; j < series.Count; j++)
                if (series[j].Id == id) k = j;
            if (k < 0) throw tail.Fail($"a statistics series {id}, which no mod of the match registers");
            ReadSamples(tail, this.series[k]);
        }
    }

    static void ReadSamples(SaveReader r, List<int> s)
    {
        int n = r.Int32();
        if (n < 0 || (long)n * 4 > r.Remaining) throw r.Fail($"a statistics series of {n} samples");
        for (int i = 0; i < n; i++) s.Add(r.Int32());
    }

    /// <summary>
    /// <c>"LogicPlayerStatistics"</c> v4 (S 0053ab60) as a canonical stream: active, the eight series, the histories (good,
    /// elements), coin count, kill count, region size; then, only in a match with a mod's series, each further series.
    /// </summary>
    public void WriteState(ChecksumWriter w)
    {
        w.Bool(Active);
        for (int k = 0; k < StatisticSeries.BaseCount; k++)
        {
            w.Int32(series[k].Count);
            foreach (int v in series[k]) w.Int32(v);
        }
        w.Int32(histories.Count);
        for (int i = 0; i < histories.Count; i++)
        {
            var h = histories.Values[i];
            GoodOrder.WriteId(w, histories.Keys[i]);
            w.Int32(h.Count);
            foreach (int v in h) w.Int32(v);
        }
        w.Int32(CoinCount);
        w.Int32(KillCount);
        w.Int32(RegionSize);
        for (int k = StatisticSeries.BaseCount; k < series.Count; k++)
        {
            w.Int32(series[k].Count);
            foreach (int v in series[k]) w.Int32(v);
        }
    }
}

using Sadk.Engine;
using Core.Game.Logic;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Statistics;

/// <summary>
/// One player's statistics (<c>NLogic::PlayerStatistics</c>, 0xb4 bytes, players-victory.md §2.5): whether it samples (+0x04),
/// the sampled series (+0x08: the original's eight, then a mod's (<see cref="StatisticSeries"/>), at most <see cref="Cap"/>
/// samples each), the cumulative history of every good and job of
/// the tribe (+0x88, one element per 600-tick period) and the three counters: coin events (+0x98), kills (+0x9c) and the
/// owned cells of the last territory sample (+0xa4).
/// </summary>
[ModApi(Since = "0.4")]
public sealed partial class PlayerStatistics
{
    /// <summary>
    /// The samples a series and a history keep (<c>0x3c0</c>, S 0053b2c0, S 0053b420): 960, about 576 000 ticks.
    /// </summary>
    public static int Cap => 960;

    /// <summary>
    /// The series this record keeps, by their place (<see cref="StatisticSeries.Index"/>): the original's eight (<c>AddSample</c>'s
    /// category, S 00537ba0: 0 territory percent, 1 buildings, 2 population, 3 stored goods, 4 military strength, 5 coin
    /// counter, 6 average productivity percent, 7 kills), then a mod's.
    /// </summary>
    public int SeriesCount => series.Count;

    readonly List<List<int>> series = Enumerable.Range(0, StatisticSeries.BaseCount).Select(_ => new List<int>()).ToList();

    /// <summary>
    /// The record keeps <paramref name="count"/> series (the match's, <see cref="StatisticsSystem.Series"/>).
    /// </summary>
    internal void EnsureSeries(int count)
    {
        while (series.Count < count) series.Add(new List<int>());
    }
    // a sorted list, read by index: the state hash and the sample period walk it without an enumerator object
    readonly SortedList<RegistryEntry, List<int>> histories = new(GoodOrder.Instance);

    /// <summary>
    /// +0x04: sampled only while set.
    /// </summary>
    public bool Active { get; private set; }

    /// <summary>
    /// +0x98 <c>counter98</c>: the calls of <c>AddGoodAmount</c> with the tribe's soldier upgrade good (the coin), whatever their
    /// amount; the value of win mode 3 and series 5.
    /// </summary>
    public int CoinCount { get; internal set; }

    /// <summary>
    /// +0x9c: the kills credited to the player (one per hit that leaves a soldier below 1 life point).
    /// </summary>
    public int KillCount { get; internal set; }

    /// <summary>
    /// +0xa4: the owned land cells of the last territory sample; the computer players read it (players-victory.md §5).
    /// </summary>
    public int RegionSize { get; internal set; }

    /// <summary>
    /// A series' samples, oldest first.
    /// </summary>
    public IReadOnlyList<int> Series(int index) => series[index];

    /// <summary>
    /// <c>PlayerStatistics::GetLatestValue</c> S 0053ad50: the newest sample of a series, 0 while it is empty.
    /// </summary>
    public int LatestValue(int index) => series[index] is { Count: > 0 } s ? s[^1] : 0;

    /// <summary>
    /// The histories by good, in the signed good-id order of the original's map.
    /// </summary>
    public IReadOnlyDictionary<RegistryEntry, List<int>> Histories => histories;

    /// <summary>
    /// <c>PlayerStatistics::GetGoodHistory</c> S 0053adc0: a good's cumulative history, null when the tribe has no such good or
    /// job.
    /// </summary>
    public IReadOnlyList<int>? History(RegistryEntry good) => histories.TryGetValue(good, out var h) ? h : null;

    /// <summary>
    /// <c>PlayerStatistics::Activate</c> S 0053bab0 (at tick 0 for every active player): active, the three counters 0, then
    /// <c>InitGoodAndJobHistories</c> S 0053b8f0: for every good of the tribe's goods list and then every good of its jobs list,
    /// in list order, a 0 appended to the good's history (made when missing; a good in both lists gets two). [deviation: crash]
    /// S 0053b8f0: a player without a tribe gets no history (the original reads the tribe unchecked).
    /// [decision: closed — a step of the statistics' tick 0]
    /// </summary>
    internal void Activate(TribeDef? tribe)
    {
        Active = true;
        CoinCount = 0;
        KillCount = 0;
        RegionSize = 0;
        if (tribe is null) return;
        foreach (var list in new[] { tribe.Goods, tribe.Jobs })
            foreach (var r in list)
                if (r.Entry is { } good)
                {
                    if (!histories.TryGetValue(good, out var h)) histories[good] = h = new List<int>();
                    h.Add(0);
                }
    }

    /// <summary>
    /// The deactivation before a new activation at tick 0 (<c>Generic_SetByte04False</c>): the samples stay.
    /// </summary>
    internal void Deactivate() => Active = false;

    /// <summary>
    /// <c>PlayerStatistics::AddGoodAmount</c> S 0053af40: the amount added to the last element of the good's history. The
    /// original's lookup fails on a good without a history (a good outside the tribe's lists); here it changes nothing.
    /// [decision: closed — a step of StatisticsSystem.AddGoodAmount, which is open]
    /// </summary>
    internal void AddGoodAmount(RegistryEntry good, int amount)
    {
        if (histories.TryGetValue(good, out var h) && h.Count > 0) h[^1] += amount;
    }

    /// <summary>
    /// <c>PlayerStatistics::AddSample</c> S 0053b2c0: appended, the oldest dropped above <see cref="Cap"/>.
    /// </summary>
    public void AddSample(int index, int value) => Append(series[index], value);

    /// <summary>
    /// <c>PlayerStatistics::CommitSamplePeriod</c> S 0053b420 (phase 0, after the territory sample): every history, in good
    /// order, gets a new last element equal to its previous last element (the histories are cumulative), capped at
    /// <see cref="Cap"/>. The original then appends the kill count to series 7: the statistics append it right after, as the
    /// series sampled at the commit (<see cref="IStatisticSeries.AtCommit"/>, <see cref="CoreGameKillsSeries"/>).
    /// </summary>
    public void CommitSamplePeriod()
    {
        var all = histories.Values;
        for (int i = 0; i < all.Count; i++)
            if (all[i] is { Count: > 0 } h) Append(h, h[^1]);
    }

    static void Append(List<int> list, int value)
    {
        list.Add(value);
        if (list.Count > Cap) list.RemoveAt(0);
    }
}

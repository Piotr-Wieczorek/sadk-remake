using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// What the statistics panel, the end-of-match dialogs and the scripts read of the statistics (<c>NLogic::Statistics</c>,
/// players-victory.md §2.5, §3.11; quests-sacrifices-stats.md §3.3): per player the sampled series by their id (the original's
/// eight: 0 territory percent, 1 buildings, 2 population, 3 stored goods, 4 military strength, 5 coin counter, 6 average
/// productivity percent, 7 kills; a mod's series from 8 on), the cumulative history of each good and job of the tribe, and the counters; per building its productivity.
/// </summary>
[ModApi]
[ReadModel.Asked]
public interface IStatisticsView
{
    /// <summary>
    /// The player's statistics sample (activated at tick 0 for every active player).
    /// </summary>
    bool IsActive(int player);

    /// <summary>
    /// A series' samples by the series' id, oldest first (one per 600 ticks, at most 960); empty for an id the match has not.
    /// </summary>
    IReadOnlyList<int> Series(int player, int series);

    /// <summary>
    /// The match's series beyond the original's eight (a mod's, registry <c>statistics.series</c>, ids from 8) in the order of
    /// their ids, each with its name: what the statistics screen's filter lists after the eight. Empty without one.
    /// </summary>
    [ModApi(Since = "0.4")]
    IReadOnlyList<StatisticSeriesInfo> ModSeries => Array.Empty<StatisticSeriesInfo>();

    /// <summary>
    /// <c>PlayerStatistics::GetLatestValue</c> S 0053ad50: the newest sample of a series, 0 while it is empty
    /// (<c>logic.pl_getMilitaryStrength</c> reads series 4).
    /// </summary>
    int LatestValue(int player, int series);

    /// <summary>
    /// A good's or job's cumulative history (one element per 600-tick period; the last is the running total,
    /// <c>logic.pl_getProducedGoodCount</c>); null when the tribe has no such good.
    /// </summary>
    IReadOnlyList<int>? History(int player, RegistryEntry good);

    /// <summary>
    /// The coin counter (<c>+0x98</c>): calls with the tribe's soldier upgrade good, the value of win mode 3.
    /// </summary>
    int CoinCount(int player);

    /// <summary>
    /// The kills credited to the player (<c>+0x9c</c>).
    /// </summary>
    int KillCount(int player);

    /// <summary>
    /// The owned land cells of the last territory sample (<c>+0xa4</c>, <c>logic.pl_getRegionSize</c>).
    /// </summary>
    int RegionSize(int player);

    /// <summary>
    /// <c>Statistics::GetProductivity</c> S 005373b0: a building's productivity 0..1; false for a building without an entry
    /// (the original answers −1).
    /// </summary>
    bool TryGetProductivity(EntityId building, out float productivity);
}

/// <summary>
/// A statistics series of the match as the interface lists it (<see cref="IStatisticsView.ModSeries"/>): its id and its name
/// in the registry <c>statistics.series</c>.
/// </summary>
/// <param name="Id">the series' id (a mod's from 8)</param>
/// <param name="Name">its name (<c>hill.held</c>)</param>
[ModApi(Since = "0.4")]
public readonly record struct StatisticSeriesInfo(int Id, string Name);

/// <summary>
/// One sample was appended to a player's series (<c>PlayerStatistics::AddSample</c> S 0053b2c0 and the kill sample of
/// <c>CommitSamplePeriod</c> S 0053b420; the original notifies its <c>IPlayerStatisticsListener</c>s): the statistics panel
/// redraws the curve.
/// </summary>
/// <param name="Player">The player 0..7.</param>
/// <param name="Series">The series' id (0..7 the original's, a mod's from 8).</param>
/// <param name="Value">The sample.</param>
[ModApi]
public sealed record StatisticsSampled(int Player, int Series, int Value) : SimEvent;

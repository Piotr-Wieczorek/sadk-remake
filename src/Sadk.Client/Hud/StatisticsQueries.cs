using Sadk.Engine;
using Core.Game.ReadModel.Queries;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// What the statistics panel shows of the world, as its question answers it (<see cref="StatisticsQuestion"/>): plain values,
/// filled again with every answer.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class StatisticsShown
{
    /// <summary>
    /// Each slot's samples of the question's series (<see cref="IStatisticsView.Series"/>).
    /// </summary>
    public int[][] Series = Array.Empty<int[]>();

    /// <summary>
    /// The match's series beyond the original's eight (<see cref="IStatisticsView.ModSeries"/>), which the filter lists after
    /// them; the same list with every answer of a match.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IReadOnlyList<StatisticSeriesInfo> ModSeries = Array.Empty<StatisticSeriesInfo>();

    /// <summary>
    /// The local player's stock and pending count of each of the question's goods (<see cref="IPlayerStockView.StockAndPending"/>);
    /// the default for a row without a good.
    /// </summary>
    public GoodBalance[] Goods = Array.Empty<GoodBalance>();

    /// <summary>
    /// The local player's stock history of each of the question's curves (<see cref="IStatisticsView.History"/>), empty without one.
    /// </summary>
    public int[][] Histories = Array.Empty<int[]>();

    /// <summary>
    /// The row of each of the question's building types (<see cref="StatisticsRules.BuildingRow"/>).
    /// </summary>
    public StatsBuildingRow[] Buildings = Array.Empty<StatsBuildingRow>();
}

/// <summary>
/// The statistics panel's question, watched while the panel is shown (sim-boundary.md §4.4): the series of the player graph,
/// the good lists' counts, the inventory graph's histories and the building rows, for the local player. The panel makes a new
/// question only when what it shows changes (the series chosen, a curve switched), so the lists are compared by reference.
/// </summary>
/// <param name="Local">the local player</param>
/// <param name="Category">the series the player graph shows</param>
/// <param name="Players">the number of slots the player graph has curves for</param>
/// <param name="Goods">the good lists' rows, in the lists' order (null for a row without a good)</param>
/// <param name="Curves">the goods the inventory graph has curves of</param>
/// <param name="Buildings">the building rows' types</param>
[ModApi(Since = "0.3")]
public sealed record StatisticsQuestion(int Local, int Category, int Players, IReadOnlyList<RegistryEntry?> Goods,
    IReadOnlyList<RegistryEntry> Curves, IReadOnlyList<RegistryEntry> Buildings) : IWorldRefill<StatisticsShown>
{
    /// <inheritdoc/>
    public StatisticsShown Answer(IWorldView live, StatisticsShown? into)
    {
        var a = into ?? new StatisticsShown();
        var stats = live.View<IStatisticsView>();
        if (a.Series.Length != Players) a.Series = new int[Players][];
        for (int i = 0; i < Players; i++) a.Series[i] = Copy(stats?.Series(i, Category), a.Series[i]);
        // made once per world and never changed (StatisticsSystem): the list is handed over as it is
        a.ModSeries = stats?.ModSeries ?? Array.Empty<StatisticSeriesInfo>();
        if (a.Goods.Length != Goods.Count) a.Goods = new GoodBalance[Goods.Count];
        var stock = PlayerTable.IsSlot(Local) ? live.View<IPlayerStockView>() : null;
        for (int i = 0; i < Goods.Count; i++)
            a.Goods[i] = stock is not null && Goods[i] is { } good ? stock.StockAndPending(Local, good) : default;
        if (a.Histories.Length != Curves.Count) a.Histories = new int[Curves.Count][];
        for (int i = 0; i < Curves.Count; i++) a.Histories[i] = Copy(stats?.History(Local, Curves[i]), a.Histories[i]);
        if (a.Buildings.Length != Buildings.Count) a.Buildings = new StatsBuildingRow[Buildings.Count];
        var buildings = PlayerTable.IsSlot(Local) ? live.View<IPlayerBuildingsView>() : null;
        for (int i = 0; i < Buildings.Count; i++)
            a.Buildings[i] = buildings is null ? default : StatisticsRules.BuildingRow(buildings, Local, Buildings[i]);
        return a;
    }

    // the samples into the array of the answer before, when it has their length
    static int[] Copy(IReadOnlyList<int>? from, int[]? into)
    {
        int n = from?.Count ?? 0;
        if (into is null || into.Length != n) into = n == 0 ? Array.Empty<int>() : new int[n];
        for (int i = 0; i < n; i++) into[i] = from![i];
        return into;
    }
}

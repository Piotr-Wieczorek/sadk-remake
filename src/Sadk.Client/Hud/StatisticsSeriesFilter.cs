using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The player graph's filter with a mod's statistics series (mod-surface.md A12): the layout's entries first, the original's
/// eight series under their numbers (<c>filter</c>'s <c>string0..7</c>, hud-panels.md §3.1.1, the entry's index the series'
/// id), then each series of the match beyond them (<see cref="IStatisticsView.ModSeries"/>, ids from 8) in the order of
/// their ids, titled by the text key <c>!</c> and its name (<c>!hill.held</c>, in the mod's text tables; a key without a text
/// reads as the key). A series the match no longer has (its mod is off) is no entry, and a graph that showed it shows
/// series 0 again.
/// </summary>
[ModApi(Since = "0.4")]
public static class StatisticsSeriesFilter
{
    /// <summary>
    /// The title of a mod's series in the filter: the text key <c>!</c> followed by the series' name.
    /// </summary>
    public static string TitleOf(string name) => "!" + name;

    /// <summary>
    /// The series' id of each entry: <paramref name="layoutEntries"/> entries for the series 0 onward, then the ids of
    /// <paramref name="modSeries"/> in their order.
    /// </summary>
    public static int[] Ids(int layoutEntries, IReadOnlyList<StatisticSeriesInfo> modSeries)
    {
        var ids = new int[layoutEntries + modSeries.Count];
        for (int i = 0; i < layoutEntries; i++) ids[i] = i;
        for (int i = 0; i < modSeries.Count; i++) ids[layoutEntries + i] = modSeries[i].Id;
        return ids;
    }

    /// <summary>
    /// The series a graph keeps when its entries change: the chosen one while an entry shows it, else series 0.
    /// </summary>
    public static int Kept(int category, IReadOnlyList<int> ids)
    {
        for (int i = 0; i < ids.Count; i++)
            if (ids[i] == category) return category;
        return 0;
    }
}

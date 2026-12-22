using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Hud;

/// <remarks>
/// <para>
/// The player graph's filter with a mod's statistics series (<see cref="StatisticsSeriesFilter"/>): the layout's entries for the
/// original's eight, then the match's series beyond them once the panel's question names them (<see cref="StatisticsShown.ModSeries"/>).
/// </para>
/// </remarks>
public sealed partial class StatisticsPanel
{
    // the filter's entries from the layout, and the series' id of each entry; the mod series the entries were made from
    int layoutEntries = StatisticsCurves.Series;
    int[] filterIds = StatisticsSeriesFilter.Ids(StatisticsCurves.Series, Array.Empty<StatisticSeriesInfo>());
    IReadOnlyList<StatisticSeriesInfo>? filterListed;
    // a mod's series asked for before the panel's first answer named the match's series (core.game.statistics?series=8)
    int? wanted;

    /// <summary>
    /// The series' id of each entry of the filter (the original's eight, then a mod's).
    /// </summary>
    public IReadOnlyList<int> FilterSeries => filterIds;

    /// <summary>
    /// The filter's entries, text keys (the layout's, then <see cref="StatisticsSeriesFilter.TitleOf"/> of a mod's series).
    /// </summary>
    public IReadOnlyList<string> FilterEntries => filter?.Entries ?? Array.Empty<string>();

    // the layout's combo box: its entries are the original's series 0 onward; a click on one chooses its series
    void FilterBuilt(UiCombo combo)
    {
        layoutEntries = combo.Entries.Count;
        filterIds = StatisticsSeriesFilter.Ids(layoutEntries, Array.Empty<StatisticSeriesInfo>());
        combo.ItemSelected += entry =>
        {
            if (entry >= 0 && entry < filterIds.Length) Choose(filterIds[entry]);
        };
    }

    // the filter's entry of a series, −1 for none
    int EntryOf(int series) => Array.IndexOf(filterIds, series);

    // the entries of the match's mod series, made again when the answer's list is another; true when the graph had to choose
    // another series (the one it showed is no entry any more), which asks the world anew
    bool RefreshFilterEntries(StatisticsShown shown)
    {
        if (ReferenceEquals(shown.ModSeries, filterListed)) return false;
        filterListed = shown.ModSeries;
        filterIds = StatisticsSeriesFilter.Ids(layoutEntries, shown.ModSeries);
        if (filter is not null)
        {
            filter.Truncate(layoutEntries);
            foreach (var s in shown.ModSeries) filter.Add(StatisticsSeriesFilter.TitleOf(s.Name));
        }
        // a mod's series asked for while the match has it, else the chosen one while it is an entry, else series 0
        int kept = wanted is { } w && EntryOf(w) >= 0 ? w : StatisticsSeriesFilter.Kept(category, filterIds);
        wanted = null;
        if (kept != category)
        {
            Choose(kept);
            return true;
        }
        if (filter is not null) filter.Selected = EntryOf(category);
        return false;
    }
}

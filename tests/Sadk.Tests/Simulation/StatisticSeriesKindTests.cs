using Core.Game.Statistics;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The statistics series as a kind (<see cref="IStatisticSeries"/>, docs/remake/mods.md §14.6): the base game's eight are the
/// original's series 0..7 on their phases of <c>NLogic::Statistics::Update</c> S 00537ba0; a mod's series samples on its own
/// phase, is kept beside them, saved in the records' tail and loaded back, and in the state hash only while it exists.
/// </summary>
public sealed class StatisticSeriesKindTests
{
    static List<SimEvent> Run(World world, int ticks)
    {
        var events = new List<SimEvent>();
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            events.AddRange(world.TakeEvents());
        }
        return events;
    }

    [Fact]
    public void TheBaseSeriesAreTheOriginalsEightOnTheirPhases()
    {
        var series = StatisticSeries.Resolve(SimKit.Catalog(SimKit.CoreGame).Named);
        Assert.Equal(Enumerable.Range(0, 8), series.Select(s => s.Id));
        Assert.Equal(Enumerable.Range(0, 8), series.Select(s => s.Index));
        Assert.Equal(new[] { 0, 2, 3, 1, 3, 1, 4, 0 }, series.Select(s => s.Phase));
        Assert.Equal(new[] { 7 }, series.Where(s => s.AtCommit).Select(s => s.Id));
        Assert.Throws<InvalidOperationException>(() => StatisticSeries.Resolve(
            SimKit.Catalog(SimKit.CoreGame, SimulationSource.Of("test", typeof(ClashingSeries))).Named));
        if (!MatchKit.Available) return;
        // the samples in the original's order: phase 0 the territory of every player, then per player its kills after the
        // history commit; phase 1 per player the stored goods, then the coins; phase 3 the population, then the strength
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var sampled = Run(world, 5).OfType<StatisticsSampled>().Select(e => (e.Player, e.Series)).ToList();
        Assert.Equal(new[] { (0, 0), (1, 0), (0, 7), (1, 7), (0, 3), (0, 5), (1, 3), (1, 5), (0, 1), (1, 1), (0, 2), (0, 4), (1, 2), (1, 4),
            (0, 6), (1, 6) }, sampled);
    }

    [Fact]
    public void AModsSeriesIsSampledSavedLoadedAndHashed()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.TickSeries)));
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"), catalog: catalog);
        var stats = world.System<StatisticsSystem>();
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 9 }, stats.Series.Select(s => s.Id));
        var events = Run(world, 605);
        IStatisticsView view = stats;
        Assert.Equal(new[] { 2, 602 }, view.Series(0, 9));
        Assert.Equal(new[] { 3, 603 }, view.Series(1, 9));
        Assert.Equal(603, view.LatestValue(1, 9));
        Assert.Empty(view.Series(0, 8));
        Assert.Contains(events, e => e is StatisticsSampled { Player: 1, Series: 9, Value: 603 });

        var save = world.Save(world.CurrentClock);
        var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(save, MatchKit.Registry));
        Assert.Equal(save, loaded.Save(loaded.CurrentClock));
        Assert.Equal(new[] { 3, 603 }, ((IStatisticsView)loaded.System<StatisticsSystem>()).Series(1, 9));
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
        Run(world, 600);
        Run(loaded, 600);
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
        Assert.Equal(new[] { 3, 603, 1203 }, ((IStatisticsView)loaded.System<StatisticsSystem>()).Series(1, 9));
    }

    /// <summary>
    /// A mod's series on the statistics screen: the view lists it (<see cref="IStatisticsView.ModSeries"/>) and the panel's
    /// question hands it over with its samples (<see cref="Core.Game.Rendering.Hud.StatisticsQuestion"/>): none before the first
    /// sample (no curve, the value axis at 0), its values after; the filter's entries are the layout's eight and then the
    /// mod's id, titled <c>!</c> and its name. Without the mod the view lists none, the filter has the eight, and a graph that
    /// showed the mod's series shows series 0.
    /// </summary>
    [Fact]
    public void AModsSeriesReachesTheStatisticsScreen()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, catalog: MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.TickSeries))));
        IStatisticsView view = world.System<StatisticsSystem>();
        Assert.Equal(new[] { new StatisticSeriesInfo(9, SimTestTypes.TickSeries.Name) }, view.ModSeries);
        Assert.Same(view.ModSeries, view.ModSeries);
        var question = new Core.Game.Rendering.Hud.StatisticsQuestion(0, 9, 8, Array.Empty<Sadk.Engine.Registry.RegistryEntry?>(),
            Array.Empty<Sadk.Engine.Registry.RegistryEntry>(), Array.Empty<Sadk.Engine.Registry.RegistryEntry>());
        var shown = question.Answer(world, null);
        Assert.Same(view.ModSeries, shown.ModSeries);
        Assert.All(shown.Series, s => Assert.Empty(s));
        Assert.Equal(("0", "0"), Core.Game.Rendering.Hud.StatisticsCurves.ValueLabels(int.MinValue));
        var ids = Core.Game.Rendering.Hud.StatisticsSeriesFilter.Ids(8, shown.ModSeries);
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 9 }, ids);
        Assert.Equal("!test.tickSeries", Core.Game.Rendering.Hud.StatisticsSeriesFilter.TitleOf(shown.ModSeries[0].Name));
        Assert.Equal(9, Core.Game.Rendering.Hud.StatisticsSeriesFilter.Kept(9, ids));
        Run(world, 605);
        shown = question.Answer(world, shown);
        Assert.Equal(new[] { 2, 602 }, shown.Series[0]);
        Assert.Equal(new[] { 3, 603 }, shown.Series[1]);
        Assert.Empty(shown.Series[2]);

        var plain = MatchKit.Build(map);
        IStatisticsView plainView = plain.System<StatisticsSystem>();
        Assert.Empty(plainView.ModSeries);
        var none = question.Answer(plain, null);
        Assert.Empty(none.ModSeries);
        Assert.All(none.Series, s => Assert.Empty(s));
        var baseIds = Core.Game.Rendering.Hud.StatisticsSeriesFilter.Ids(8, none.ModSeries);
        Assert.Equal(Enumerable.Range(0, 8), baseIds);
        Assert.Equal(0, Core.Game.Rendering.Hud.StatisticsSeriesFilter.Kept(9, baseIds));
        Assert.Equal(4, Core.Game.Rendering.Hud.StatisticsSeriesFilter.Kept(4, baseIds));
    }

    [Fact]
    public void AModsCodeFeedsAndReadsAPlayersStatisticsAndTheProductivityThroughTheMarkedSystem()
    {
        if (!MatchKit.Available) return;
        // the marked StatisticsSystem, PlayerStatistics and ProductivityTable: a kill counted, a building's
        // productivity raised by an event (RegisterProductionEvent S 00538460) and read back
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        Run(world, 2);
        var stats = world.System<StatisticsSystem>();
        PlayerStatistics p0 = stats[0];
        int kills = p0.KillCount;
        stats.AddKill(0);
        Assert.Equal(kills + 1, p0.KillCount);
        var castle = world.System<Core.Game.Village.VillageSystem>().Buildings.First(b => b.Owner == 0);
        Core.Game.Village.Kernels.ProductivityTable table = stats.Productivity;
        float before = table.Get((ulong)castle.Id.Value);
        table.RegisterEvent((ulong)castle.Id.Value);
        Assert.True(table.Get((ulong)castle.Id.Value) > before);
    }

    [SlotImplementation("test.clashingSeries")]
    sealed class ClashingSeries : StatisticSeriesKind
    {
        public override int Id => 3;
    }
}

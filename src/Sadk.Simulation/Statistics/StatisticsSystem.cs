using Sadk.Engine;
using Core.Game.Village;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Statistics;

/// <summary>
/// Step 15: statistics, when initialised (<c>NLogic::Statistics::Update</c> S 00537ba0).
/// <para>
/// The statistics' schedule (NLogic::Statistics::Update S 00537ba0, read 2026-10-16; players-victory.md §3.11): the tick-0
/// activation, the productivity decay and the five sampling phases of every 600-tick period. The statistics are not part of
/// the original's lockstep checksum (nGame::System::ComputeChecksum S 00784080 has no statistics section): everything here is
/// in the full state hash only.
/// </para>
/// </summary>
[SimSystem("core.game.statistics", After = "core.game.navy")]
[ModApi(Since = "0.4")]
public sealed partial class StatisticsSystem : SimSystem, IStatisticsView
{
    /// <summary>
    /// The sampling period in ticks (<c>tick % 600</c>, S 00537ba0).
    /// </summary>
    public static int Period => 600;

    readonly PlayerStatistics[] players = Enumerable.Range(0, PlayerTable.SlotCount).Select(_ => new PlayerStatistics()).ToArray();

    /// <summary>
    /// +0x08: set by <c>Statistics::Init</c> S 00537a60 at the set-up (<c>InitSubsystems</c>); the logic tick updates the
    /// statistics only while it is set.
    /// </summary>
    public bool Initialized { get; private set; }

    /// <summary>
    /// A player's statistics (+0x18, eight records made by <c>Init</c>).
    /// </summary>
    public PlayerStatistics this[int player] => players[player];

    /// <summary>
    /// <c>Statistics::Init</c> S 00537a60: the eight records exist, the productivity map is empty, initialised; the records keep
    /// the match's series (<see cref="Series"/>).
    /// </summary>
    public override void Start(MatchSetup setup)
    {
        Initialized = true;
        ResolveSeries();
    }

    /// <summary>
    /// The phase of a tick within the sampling period as <c>Statistics::Update</c> computes it: the counter converted to a
    /// float and back (<c>(uint)(float)tick % 600</c>), which differs from <c>tick % 600</c> only above 2^24 ticks.
    /// </summary>
    public static uint PhaseOf(int tick) => unchecked((uint)(long)(float)tick) % (uint)Period;

    StatisticSeries[]? series;
    StatisticSeries[]?[]? byPhase;
    StatisticSeries[] atCommit = Array.Empty<StatisticSeries>();
    int[][] values = Array.Empty<int[]>();

    /// <summary>
    /// The match's statistics series (<see cref="IStatisticSeries"/>, registry <see cref="StatisticSeriesNames.Registry"/>) in
    /// the order of their ids: the base game's eight, then a mod's.
    /// </summary>
    public IReadOnlyList<StatisticSeries> Series => ResolveSeries();

    /// <summary>
    /// The series with the id, or null.
    /// </summary>
    public StatisticSeries? SeriesOf(int id)
    {
        var all = ResolveSeries();
        if (id >= 0 && id < StatisticSeries.BaseCount) return all[id];
        foreach (var s in all)
            if (s.Id == id) return s;
        return null;
    }

    StatisticSeries[] ResolveSeries()
    {
        if (series is not null) return series;
        var all = StatisticSeries.Resolve(World.Named);
        byPhase = new StatisticSeries[Period][];
        foreach (var group in all.Where(s => !s.AtCommit).GroupBy(s => s.Phase)) byPhase[group.Key] = group.ToArray();
        atCommit = all.Where(s => s.AtCommit).ToArray();
        values = all.Select(_ => new int[PlayerTable.SlotCount]).ToArray();
        foreach (var p in players) p.EnsureSeries(all.Length);
        return series = all;
    }

    /// <summary>
    /// <c>Statistics::Update</c> S 00537ba0, step 15 of the logic tick, while <see cref="Initialized"/>:
    /// <list type="number">
    /// <item><description>at tick 0 (the float counter equal to 0): for every active player slot, a record that is still active
    /// is deactivated, then activated (<see cref="PlayerStatistics.Activate"/>: counters 0, every good and job of the tribe
    /// seeded with <c>[0]</c>);</description></item>
    /// <item><description>at every tick of the period, the series of its phase (<see cref="Series"/>): each samples every
    /// player (in the order of the ids), then each active record appends its samples, series by series; the base game's are
    /// phase 0 the territory (series 0, with <see cref="PlayerStatistics.RegionSize"/>), phase 1 the stored goods (3) and the
    /// coin counter (5), phase 2 the buildings (1), phase 3 the population (2) and the military strength (4), phase 4 the
    /// average productivity (6);</description></item>
    /// <item><description>phase 0 begins with the productivity decay (<see cref="Village.Kernels.ProductivityTable.Decay"/>)
    /// and ends with <see cref="PlayerStatistics.CommitSamplePeriod"/> for every active record, each followed by the series
    /// sampled at the commit (the kills, series 7).</description></item>
    /// </list>
    /// Only active records are sampled; the base game's samplers are in <c>StatisticsSystem.Samplers.cs</c>.
    /// </summary>
    public override void Update()
    {
        if (!Initialized) return;
        int tick = World.Tick;
        if ((float)tick == 0f)
        {
            var table = World.System<PlayerTable>();
            for (int i = 0; i < PlayerTable.SlotCount; i++)
            {
                if (!table[i].Active) continue;
                if (players[i].Active) players[i].Deactivate();
                players[i].Activate(table[i].TribeDef);
            }
        }
        ResolveSeries();
        uint phase = PhaseOf(tick);
        if (phase == 0) DecayProductivity();
        if (byPhase![phase] is { } group) SampleGroup(group);
        if (phase != 0) return;
        foreach (var s in atCommit) s.Kind.Sample(this, values[s.Index]);
        for (int i = 0; i < players.Length; i++)
        {
            if (!players[i].Active) continue;
            players[i].CommitSamplePeriod();
            foreach (var s in atCommit) Sample(i, s, values[s.Index][i]);
        }
    }

    void SampleGroup(StatisticSeries[] group)
    {
        foreach (var s in group) s.Kind.Sample(this, values[s.Index]);
        for (int i = 0; i < players.Length; i++)
        {
            if (!players[i].Active) continue;
            foreach (var s in group) Sample(i, s, values[s.Index][i]);
        }
    }

    void Sample(int player, StatisticSeries series, int value)
    {
        players[player].AddSample(series.Index, value);
        World.Emit(new StatisticsSampled(player, series.Id, value));
    }

    /// <summary>
    /// The productivity part of phase 0: entries of finished buildings lose 0.05 (not below 0), entries of buildings that no
    /// longer exist are erased (<see cref="Village.Kernels.ProductivityTable.Decay"/>).
    /// </summary>
    void DecayProductivity()
    {
        var village = World.TryGetSystem<VillageSystem>(out var v) ? v : null;
        Productivity.Decay(id => village?.ById(new EntityId(unchecked((long)id))) is { } b ? b.Finished : null);
    }

    bool IStatisticsView.IsActive(int player) => PlayerTable.IsSlot(player) && players[player].Active;

    IReadOnlyList<int> IStatisticsView.Series(int player, int series) =>
        PlayerTable.IsSlot(player) && SeriesOf(series) is { } s ? players[player].Series(s.Index) : Array.Empty<int>();

    // the mod's series as the interface lists them, made once: the series are resolved once per world
    StatisticSeriesInfo[]? modSeries;

    IReadOnlyList<StatisticSeriesInfo> IStatisticsView.ModSeries => modSeries ??=
        ResolveSeries().Where(s => s.Id >= StatisticSeries.BaseCount).Select(s => new StatisticSeriesInfo(s.Id, s.Name)).ToArray();

    int IStatisticsView.LatestValue(int player, int series) =>
        PlayerTable.IsSlot(player) && SeriesOf(series) is { } s ? players[player].LatestValue(s.Index) : 0;

    IReadOnlyList<int>? IStatisticsView.History(int player, RegistryEntry good) => PlayerTable.IsSlot(player) ? players[player].History(good) : null;

    int IStatisticsView.CoinCount(int player) => PlayerTable.IsSlot(player) ? players[player].CoinCount : 0;

    int IStatisticsView.KillCount(int player) => PlayerTable.IsSlot(player) ? players[player].KillCount : 0;

    int IStatisticsView.RegionSize(int player) => PlayerTable.IsSlot(player) ? players[player].RegionSize : 0;

    bool IStatisticsView.TryGetProductivity(EntityId building, out float productivity) =>
        Productivity.TryGet(unchecked((ulong)building.Value), out productivity);
}

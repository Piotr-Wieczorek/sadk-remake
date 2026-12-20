using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Statistics;

/// <summary>
/// The names of the statistics series (<see cref="IStatisticSeries"/>): the registry and the base game's eight, the original's
/// series under their numbers 0..7 (<c>PlayerStatistics::AddSample</c>'s category, <c>NLogic::Statistics::Update</c>
/// S 00537ba0).
/// </summary>
[ModApi(Since = "0.4")]
public static class StatisticSeriesNames
{
    /// <summary>
    /// The registry of the statistics series.
    /// </summary>
    public const string Registry = "statistics.series";

    /// <summary>
    /// 0, phase 0: the territory percent; the sample also sets <see cref="PlayerStatistics.RegionSize"/>, the owned land cells.
    /// </summary>
    public const string Territory = "statistics.territory";

    /// <summary>
    /// 1, phase 2: the buildings.
    /// </summary>
    public const string Buildings = "statistics.buildings";

    /// <summary>
    /// 2, phase 3: the population.
    /// </summary>
    public const string Population = "statistics.population";

    /// <summary>
    /// 3, phase 1: the stored goods.
    /// </summary>
    public const string StoredGoods = "statistics.storedGoods";

    /// <summary>
    /// 4, phase 3: the military strength.
    /// </summary>
    public const string Strength = "statistics.strength";

    /// <summary>
    /// 5, phase 1: the coin counter (<see cref="PlayerStatistics.CoinCount"/>).
    /// </summary>
    public const string Coins = "statistics.coins";

    /// <summary>
    /// 6, phase 4: the average productivity percent.
    /// </summary>
    public const string Productivity = "statistics.productivity";

    /// <summary>
    /// 7, phase 0 at the history commit: the kills (<see cref="PlayerStatistics.KillCount"/>, appended by
    /// <c>PlayerStatistics::CommitSamplePeriod</c> S 0053b420).
    /// </summary>
    public const string Kills = "statistics.kills";
}

/// <summary>
/// A statistics series, a kind of the statistics (docs/remake/mods.md §14.6): one value per player, sampled once per
/// <see cref="StatisticsSystem.Period"/> of 600 ticks at the tick <see cref="Phase"/> of the period, for every player whose
/// statistics record is active, and kept as the original keeps its eight series (the newest at the end, the oldest dropped
/// above <see cref="PlayerStatistics.Cap"/>); each sample is announced (<see cref="StatisticsSampled"/> with the series' id).
/// The base game's eight are the original's series under its numbers 0..7; a mod adds a series under a name of its own with an
/// id of 8 or more, whose samples are saved in the statistics records' tail and are in the state hash only while it exists
/// (the base game's saves do not change). A class with a parameterless constructor under a base name replaces that series (its
/// id must stay the same). One object serves every match: a series keeps nothing of its own.
/// <code><![CDATA[
/// [SlotImplementation("hill.held")]
/// public sealed class HeldTicks : StatisticSeriesKind
/// {
///     public override int Id => 8;
///     public override int Phase => 4;                                       // with the productivity
///     protected override int Sample(World world, int player) => Held.Of(world, player);
/// }
/// ]]></code>
/// <see cref="StatisticsSystem.Series"/> lists a match's series; <see cref="IStatisticsView.Series"/> reads one by its id.
/// </summary>
[ModApi(Since = "0.4")]
[Slot(StatisticSeriesNames.Registry, Pieces = true)]
public interface IStatisticSeries
{
    /// <summary>
    /// The series' number: the original's 0..7 for the base game's, 8 or more for a mod's. Unique in the mod set; within a
    /// phase the series are sampled in its order.
    /// </summary>
    int Id { get; }

    /// <summary>
    /// The tick within the period at which the series samples (0..599; the base game's sample at 0..4).
    /// </summary>
    int Phase { get; }

    /// <summary>
    /// Sampled at phase 0 after each player's history commit (<c>PlayerStatistics::CommitSamplePeriod</c> S 0053b420, the
    /// original's kills) instead of with the other series of its phase; <see cref="Phase"/> is then not read.
    /// </summary>
    bool AtCommit { get; }

    /// <summary>
    /// Every player's value now into <paramref name="values"/> (one per player slot 0..7); only the active records keep theirs.
    /// It runs inside the simulation's tick: it reads the world through its systems and changes only what the series is for.
    /// </summary>
    void Sample(StatisticsSystem statistics, int[] values);
}

/// <summary>
/// The base of a statistics series (<see cref="IStatisticSeries"/>): phase 0, not at the commit, every active player's value
/// from <see cref="Sample(World, int)"/>.
/// </summary>
[ModApi(Since = "0.4")]
public abstract class StatisticSeriesKind : IStatisticSeries
{
    /// <inheritdoc/>
    public abstract int Id { get; }

    /// <inheritdoc/>
    public virtual int Phase => 0;

    /// <inheritdoc/>
    public virtual bool AtCommit => false;

    /// <inheritdoc/>
    public virtual void Sample(StatisticsSystem statistics, int[] values)
    {
        for (int i = 0; i < values.Length; i++) values[i] = statistics[i].Active ? Sample(statistics.World, i) : 0;
    }

    /// <summary>
    /// One active player's value now; 0 unless overridden.
    /// </summary>
    protected virtual int Sample(World world, int player) => 0;
}

#pragma warning disable CS1591 // each is the original's series of its number (StatisticSeriesNames)
[ModApi(Since = "0.4"), SlotImplementation(StatisticSeriesNames.Territory)]
public sealed class CoreGameTerritorySeries : StatisticSeriesKind
{
    public override int Id => 0;

    /// <summary>
    /// The territory percent per player (<see cref="StatisticsSystem.ComputeTerritoryShare"/>), and each active record's
    /// <see cref="PlayerStatistics.RegionSize"/> = the owned land cells (S 00537ba0, phase 0).
    /// </summary>
    public override void Sample(StatisticsSystem statistics, int[] values)
    {
        var cells = new int[values.Length];
        var percent = statistics.ComputeTerritoryShare(cells);
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = percent[i];
            if (statistics[i].Active) statistics[i].RegionSize = cells[i];
        }
    }
}

[ModApi(Since = "0.4"), SlotImplementation(StatisticSeriesNames.Buildings)]
public sealed class CoreGameBuildingsSeries : StatisticSeriesKind
{
    public override int Id => 1;
    public override int Phase => 2;
    public override void Sample(StatisticsSystem statistics, int[] values) => statistics.CountBuildingsPerPlayer().CopyTo(values, 0);
}

[ModApi(Since = "0.4"), SlotImplementation(StatisticSeriesNames.Population)]
public sealed class CoreGamePopulationSeries : StatisticSeriesKind
{
    public override int Id => 2;
    public override int Phase => 3;
    public override void Sample(StatisticsSystem statistics, int[] values) => statistics.CountPopulationPerPlayer().CopyTo(values, 0);
}

[ModApi(Since = "0.4"), SlotImplementation(StatisticSeriesNames.StoredGoods)]
public sealed class CoreGameStoredGoodsSeries : StatisticSeriesKind
{
    public override int Id => 3;
    public override int Phase => 1;
    public override void Sample(StatisticsSystem statistics, int[] values) => statistics.SumStoredGoodsPerPlayer().CopyTo(values, 0);
}

[ModApi(Since = "0.4"), SlotImplementation(StatisticSeriesNames.Strength)]
public sealed class CoreGameStrengthSeries : StatisticSeriesKind
{
    public override int Id => 4;
    public override int Phase => 3;
    public override void Sample(StatisticsSystem statistics, int[] values) =>
        statistics.ComputeMilitaryStrengthPerPlayer().CopyTo(values, 0);
}

[ModApi(Since = "0.4"), SlotImplementation(StatisticSeriesNames.Coins)]
public sealed class CoreGameCoinsSeries : StatisticSeriesKind
{
    public override int Id => 5;
    public override int Phase => 1;
    public override void Sample(StatisticsSystem statistics, int[] values)
    {
        for (int i = 0; i < values.Length; i++) values[i] = statistics[i].CoinCount;
    }
}

[ModApi(Since = "0.4"), SlotImplementation(StatisticSeriesNames.Productivity)]
public sealed class CoreGameProductivitySeries : StatisticSeriesKind
{
    public override int Id => 6;
    public override int Phase => 4;
    public override void Sample(StatisticsSystem statistics, int[] values) =>
        statistics.ComputeAverageProductivityPerPlayer().CopyTo(values, 0);
}

[ModApi(Since = "0.4"), SlotImplementation(StatisticSeriesNames.Kills)]
public sealed class CoreGameKillsSeries : StatisticSeriesKind
{
    public override int Id => 7;
    public override bool AtCommit => true;
    public override void Sample(StatisticsSystem statistics, int[] values)
    {
        for (int i = 0; i < values.Length; i++) values[i] = statistics[i].KillCount;
    }
}
#pragma warning restore CS1591

/// <summary>
/// A statistics series of the match (<see cref="IStatisticSeries"/>), resolved once per world (<see cref="StatisticsSystem.Series"/>):
/// its name, its number, its place in the players' records and its schedule read into fields.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class StatisticSeries
{
    internal StatisticSeries(string name, int index, IStatisticSeries kind)
    {
        Name = name;
        Index = index;
        Id = kind.Id;
        Phase = kind.Phase;
        AtCommit = kind.AtCommit;
        Kind = kind;
    }

    /// <summary>
    /// The series' name (<see cref="StatisticSeriesNames"/>, a mod's own).
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// <see cref="IStatisticSeries.Id"/>.
    /// </summary>
    public int Id { get; }

    /// <summary>
    /// The series' place in a player's record (the series in the order of their ids): the id for the base game's eight.
    /// </summary>
    public int Index { get; }

    /// <summary>
    /// <see cref="IStatisticSeries.Phase"/>.
    /// </summary>
    public int Phase { get; }

    /// <summary>
    /// <see cref="IStatisticSeries.AtCommit"/>.
    /// </summary>
    public bool AtCommit { get; }

    /// <summary>
    /// The implementation that samples it.
    /// </summary>
    public IStatisticSeries Kind { get; }

    /// <summary>
    /// The base game's series (<see cref="StatisticSeriesNames"/>) are the original's eight.
    /// </summary>
    public static int BaseCount => 8;

    /// <inheritdoc/>
    public override string ToString() => $"{Name} ({Id})";

    /// <summary>
    /// The statistics series of a world: every name of <see cref="StatisticSeriesNames.Registry"/>, in the order of their ids.
    /// </summary>
    /// <exception cref="InvalidOperationException">a base series is missing, two series share an id, a mod's id is below 8, or a
    /// phase is outside the period</exception>
    public static StatisticSeries[] Resolve(NamedImplementations named)
    {
        var kinds = new List<(string Name, IStatisticSeries Kind)>();
        if (named.Registry(StatisticSeriesNames.Registry) is { } registry)
            foreach (var e in registry.Entries)
                if (named.TryGet<IStatisticSeries>(StatisticSeriesNames.Registry, e.Name, out var kind)) kinds.Add((e.Name, kind));
        kinds.Sort((a, b) => a.Kind.Id.CompareTo(b.Kind.Id));
        var result = new StatisticSeries[kinds.Count];
        for (int i = 0; i < result.Length; i++)
        {
            var (name, kind) = kinds[i];
            if (i > 0 && kind.Id == result[i - 1].Id)
                throw new InvalidOperationException($"the statistics series {result[i - 1].Name} and {name} share the id {kind.Id}");
            if (!kind.AtCommit && (kind.Phase < 0 || kind.Phase >= StatisticsSystem.Period))
                throw new InvalidOperationException($"the statistics series {name} samples at tick {kind.Phase} of a period of {StatisticsSystem.Period}");
            result[i] = new StatisticSeries(name, i, kind);
        }
        for (int id = 0; id < BaseCount; id++)
            if (id >= result.Length || result[id].Id != id)
                throw new InvalidOperationException($"the statistics series {id} of the base game is missing (a mod's series needs an id of {BaseCount} or more)");
        return result;
    }
}

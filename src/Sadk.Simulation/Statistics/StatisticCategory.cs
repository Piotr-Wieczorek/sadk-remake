using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Statistics;

/// <summary>
/// A statistics category a mod adds (docs/remake/mods.md §14.4, round 2): a system of the mod that samples one value per player
/// on the statistics' schedule (<c>NLogic::Statistics::Update</c> S 00537ba0: once per <see cref="StatisticsSystem.Period"/> of
/// 600 ticks, at the tick <see cref="Phase"/> of the period, for every player whose statistics record is active) and keeps the
/// samples as the original keeps its eight series (the newest at the end, the oldest dropped above
/// <see cref="PlayerStatistics.Cap"/>). The samples are <c>[Saved]</c>: saved, loaded and in the lockstep checksum with the
/// mod's system; each one is announced (<see cref="StatisticCategorySampled"/>). Place the system after the statistics, so it
/// sees the tick the statistics saw:
/// <code><![CDATA[
/// [SimSystem("hill.heldStat", After = "core.game.statistics")]
/// public sealed class HeldTicks : StatisticCategory
/// {
///     public override int Phase => 4;                                   // with the productivity
///     protected override int Sample(int player) => Held.Of(World, player);         // the player's component
/// }
/// ]]></code>
/// <see cref="StatisticsSystem.Categories"/> lists a match's categories in the systems' order.
/// </summary>
[ModApi]
public abstract class StatisticCategory : SimSystem
{
    /// <summary>
    /// The samples per player slot 0..7, oldest first.
    /// </summary>
    [Saved] public List<int>[] Samples = Enumerable.Range(0, PlayerTable.SlotCount).Select(_ => new List<int>()).ToArray();

    /// <summary>
    /// The tick within the period at which the category samples (0..599; the base game's series sample at 0..4,
    /// <see cref="StatisticsSystem.Update"/>).
    /// </summary>
    public virtual int Phase => 0;

    /// <summary>
    /// The player's value now.
    /// </summary>
    protected abstract int Sample(int player);

    /// <summary>
    /// The newest sample of a player, 0 while there is none (as <c>PlayerStatistics::GetLatestValue</c> S 0053ad50).
    /// </summary>
    public int LatestValue(int player) => PlayerTable.IsSlot(player) && Samples[player] is { Count: > 0 } s ? s[^1] : 0;

    /// <summary>
    /// At the category's tick of the period (the statistics' phase, <see cref="StatisticsSystem.PhaseOf"/>), while the
    /// statistics are initialised: a sample for every player whose record is active.
    /// </summary>
    public override void Update()
    {
        if (!World.TryGetSystem<StatisticsSystem>(out var stats) || !stats.Initialized) return;
        if (StatisticsSystem.PhaseOf(World.Tick) != (uint)Phase) return;
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            if (!stats[i].Active) continue;
            int value = Sample(i);
            var list = Samples[i];
            list.Add(value);
            if (list.Count > PlayerStatistics.Cap) list.RemoveAt(0);
            World.Emit(new StatisticCategorySampled(Id, i, value));
        }
    }
}

/// <summary>
/// A sample of a mod's statistics category (<see cref="StatisticCategory"/>): the category's system id, the player 0..7 and
/// the value.
/// </summary>
[ModApi]
public sealed record StatisticCategorySampled(string Category, int Player, int Value) : SimEvent;

public sealed partial class StatisticsSystem
{
    /// <summary>
    /// The statistics categories of the match's mods (<see cref="StatisticCategory"/>), in the systems' order.
    /// </summary>
    [ModApi]
    public IEnumerable<StatisticCategory> Categories => World.Systems.OfType<StatisticCategory>();
}

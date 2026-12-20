using Core.Game.Statistics;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// A mod's statistics series (StatisticSeriesKindTests), as a mod of owner "test" brings it.

/// <summary>
/// A mod's series 9 at tick 2 of the period: the match tick plus the player slot.
/// </summary>
[SlotImplementation(Name)]
public sealed class TickSeries : StatisticSeriesKind
{
    public const string Name = "test.tickSeries";

    public override int Id => 9;

    public override int Phase => 2;

    protected override int Sample(World world, int player) => world.Tick + player;
}

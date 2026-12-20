using Core.Game.Work;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// work.area and work.restTime layers for WorkAreaTests.

/// <summary>
/// <c>work.area</c>: the woodcutters' deposit search goes nowhere (radius 0); every other search as below.
/// </summary>
[SlotImplementation]
public sealed class NoDepositSearch(IWorkAreaRule below) : WorkAreaLayer(below)
{
    public override WorkArea Area(in WorkAreaQuery q) => q.Search == WorkSearch.Deposit ? new WorkArea(q.Center, 0) : base.Area(q);
}

/// <summary>
/// <c>work.area</c>: a radius the rule refuses.
/// </summary>
[SlotImplementation]
public sealed class NegativeArea(IWorkAreaRule below) : WorkAreaLayer(below)
{
    public override WorkArea Area(in WorkAreaQuery q) => new(q.Center, -1);
}

/// <summary>
/// <c>work.restTime</c>: every rest twice as long, plus one tick.
/// </summary>
[SlotImplementation]
public sealed class LongRests(IRestTimeRule below) : RestTimeLayer(below)
{
    public override int Ticks(in RestTimeQuery q) => base.Ticks(q) * 2 + 1;
}

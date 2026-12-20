using Core.Game.Map.Kernels;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Map;

/// <summary>
/// What <see cref="ITerrainWalkRule"/> is asked: a step of a slope class.
/// </summary>
/// <param name="SlopeClass">the slope class of the step, −4..4 (<see cref="SlopeRules.SlopeClass"/>: positive uphill from
/// the step's first cell; the free walkers' search asks it in the direction it expands, from the target)</param>
/// <param name="Deposit">the step enters a cell with the deposit bit (asked of <see cref="ITerrainWalkRule.StepCost"/>
/// only)</param>
[ModApi(Since = "0.4")]
public readonly record struct TerrainWalkQuery(int SlopeClass, bool Deposit);

/// <summary>
/// <c>terrain.walk</c>: how fast a step up or down a slope goes and what it costs a path search, answered once when a world
/// is built into its table (<see cref="TerrainWalk"/>, <see cref="MapSystem.Walk"/>), which the settlers' steps, a street's
/// length and every search built on the free walkers' step cost read. The base game's (core.game,
/// <see cref="CoreGameTerrainWalk"/>) is the original's: the speed factor <c>Movement_GetSlopeSpeedFactor</c> S 0052d9e0 and
/// the step cost <c>NMap::AStar::GetStepCost</c> S 00676840.
/// <para>
/// A layer changes walking for everything at once: a settler on a slope, the length of a street there (so its carriers'
/// route costs follow), the routes searched across it. The settlers' own speed per step stays <c>movement.stepSpeed</c>'s,
/// which gets the table's factor as its slope factor. The answers must be pure: a world asks each class once.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("terrain.walk")]
public interface ITerrainWalkRule
{
    /// <summary>
    /// The speed factor of a step of the slope class: finite and above 0 (a street step adds its inverse).
    /// </summary>
    float SpeedFactor(in TerrainWalkQuery query);

    /// <summary>
    /// The free walkers' path search cost of a step of the slope class onto a cell with or without the deposit bit: at
    /// least 0.
    /// </summary>
    int StepCost(in TerrainWalkQuery query);
}

/// <summary>
/// core.game's <c>terrain.walk</c> (<see cref="ITerrainWalkRule"/>): the original's factors (S 0052d9e0) and step costs
/// (S 00676840).
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameTerrainWalk : ITerrainWalkRule
{
    /// <summary>
    /// The deposit cell's surcharge of a step (S 00676840).
    /// </summary>
    public static int DepositSurcharge => 2;

    /// <summary>
    /// S 0052d9e0: class 1 → 0.8 (float S 007d9c3c), 2 → 0.6 (S 007e7ad0), 3 and 4 → 0.4 (S 007e77f0), any other → 1.0.
    /// </summary>
    public virtual float SpeedFactor(in TerrainWalkQuery q) => SlopeRules.SpeedFactor(q.SlopeClass);

    /// <summary>
    /// S 00676840: 7, 5, 4 for the classes −3, −2, −1, else 3; 2 more onto a deposit cell.
    /// </summary>
    public virtual int StepCost(in TerrainWalkQuery q) => SlopeRules.FreeWalkCost(q.SlopeClass) + (q.Deposit ? DepositSurcharge : 0);
}

/// <summary>
/// The walking table of a world (<c>terrain.walk</c>).
/// </summary>
[ModApi(Since = "0.4")]
public static class TerrainWalks
{
    /// <summary>
    /// The table of the world's <c>terrain.walk</c>: the original's (<see cref="TerrainWalk.Original"/>) while the rule's
    /// stack is the base game's alone, else the top layer's answers for the classes −4..4. A wrong answer stops the world's
    /// build with the class and the value.
    /// </summary>
    public static TerrainWalk Of(World world)
    {
        var slot = world.Rules.Slot<ITerrainWalkRule>();
        if (slot.IsBase) return TerrainWalk.Original;
        var rule = slot.Top;
        return new TerrainWalk(c => rule.SpeedFactor(new TerrainWalkQuery(c, false)), (c, deposit) => rule.StepCost(new TerrainWalkQuery(c, deposit)));
    }
}

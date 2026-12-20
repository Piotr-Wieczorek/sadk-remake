using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <summary>
/// What <see cref="IResourceConsumeRule.After"/> is asked: one unit of the cell's ground resource is taken (a mine's or a
/// fisher's product, a script's consume).
/// </summary>
/// <param name="Cell">the cell</param>
/// <param name="Before">what it holds: its type is the type consumed, never −1</param>
[ModApi(Since = "0.4")]
public readonly record struct ResourceConsumeQuery(MapPos Cell, CellResource Before);

/// <summary>
/// <c>map.resourceConsume</c> (mod-surface.md E7): what a cell of ground resources holds after one unit was taken
/// (<c>MapModifier::ConsumeResourceAtCell</c> S 00674650), so a mod can make a cell last longer, never run dry or turn into
/// another resource. The base game's (core.game, <see cref="CoreGameResourceConsume"/>) is the original's: an unlimited
/// cell (<see cref="GroundResources.Unlimited"/>) keeps its amount, any other loses one unit (capped at
/// <see cref="GroundResources.Cap"/>), and at 0 the cell is empty.
/// <para>
/// <see cref="GroundResources.ConsumeResourceAt"/> asks it only when the cell holds the type consumed and only while a mod
/// layers the rule; the answer is written as the cell's resource when it differs. An answer is empty (<c>{0, −1}</c>) or an
/// amount of 1..<see cref="GroundResources.Cap"/> or <see cref="GroundResources.Unlimited"/> with a type; any other is refused.
/// What a cell may hold is <see cref="GroundResources.CanHoldResourceAt"/>.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("map.resourceConsume")]
public interface IResourceConsumeRule
{
    /// <summary>
    /// The cell's resource after one unit was taken.
    /// </summary>
    CellResource After(in ResourceConsumeQuery query);
}

/// <summary>
/// core.game's <c>map.resourceConsume</c> (<see cref="IResourceConsumeRule"/>): S 00674650.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameResourceConsume : IResourceConsumeRule
{
    /// <summary>
    /// S 00674650: an unlimited cell unchanged; one unit less while the amount is positive (capped at 7); at 0 empty.
    /// </summary>
    public virtual CellResource After(in ResourceConsumeQuery q) => GroundResources.OriginalConsume(q.Before);
}

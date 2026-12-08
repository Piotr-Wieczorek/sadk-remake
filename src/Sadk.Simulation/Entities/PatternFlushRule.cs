using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <summary>
/// What <see cref="IPatternFlushRule"/> is asked: the cells whose pattern a map script's exchange changed (<paramref name="Dirty"/>,
/// not empty) and the map's size in cells.
/// </summary>
[ModApi]
public readonly record struct PatternFlushQuery(GridRect Dirty, int Width, int Height);

/// <summary>
/// <c>map.patternFlush</c>: the cells whose construction flags are recomputed after a map script exchanged patterns
/// (<c>logic.map_exchangePatternType</c> → <c>MapModifier::ExchangePatternInRect</c> S 00674470 →
/// <c>MapModifier_FlushDirtyRects</c> S 006730e0, map-resources.md §3.6). A building's flags depend on the cells around its
/// anchor, so the rectangle reaches past the changed cells. core.game's (<see cref="OriginalPatternFlush"/>) is the original's.
/// </summary>
[ModApi]
[GameRule("map.patternFlush")]
public interface IPatternFlushRule
{
    /// <summary>
    /// The rectangle whose construction flags are recomputed, within the map.
    /// </summary>
    GridRect ConstructionRect(in PatternFlushQuery query);
}

/// <summary>
/// The base of a layer of <c>map.patternFlush</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class PatternFlushLayer(IPatternFlushRule below) : StackedRule<IPatternFlushRule>(below), IPatternFlushRule
{
    /// <inheritdoc cref="IPatternFlushRule.ConstructionRect"/>
    public virtual GridRect ConstructionRect(in PatternFlushQuery query) => Below.ConstructionRect(query);
}

/// <summary>
/// core.game's <c>map.patternFlush</c>, the original's (<see cref="ResourceSystem.PatternFlushRect"/>): the dirty rectangle grown by
/// its own corners moved by −4 on both axes, so by 4 cells towards the origin only ([original-bug] S 006730e0; the Refined mod's
/// <c>Refined.PatternFlushBothWays</c> grows it both ways).
/// </summary>
[ModApi]
[Rule]
public class OriginalPatternFlush : IPatternFlushRule
{
    /// <inheritdoc/>
    public virtual GridRect ConstructionRect(in PatternFlushQuery query) => ResourceSystem.PatternFlushRect(query.Dirty, query.Width, query.Height);
}

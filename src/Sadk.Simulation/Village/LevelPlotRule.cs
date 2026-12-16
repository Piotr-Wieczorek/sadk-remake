using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// What <see cref="ILevelPlotRule"/> is asked: the building's anchor cell <paramref name="Anchor"/> and the type whose ground is
/// levelled (<paramref name="Type"/>, <paramref name="Building"/> its definition): the placed type, or an upgrade's target.
/// </summary>
[ModApi]
public readonly record struct LevelPlotQuery(MapPos Anchor, RegistryEntry Type, BuildingDef Building);

/// <summary>
/// <c>village.levelPlot</c>: whether levelling a building's plot (<c>Bulldozing::Begin</c> S 00568040, at the placement and at
/// an upgrade) also levels the anchor's six neighbour cells to the anchor's height, after the anchor's own vertex disk was
/// levelled to the average height around it (<c>LevelNeighboursAndStartConstruction</c> S 00567f70; asked only while the
/// ground around the anchor is not level). The anchor's disk reaches about half a cell; with the neighbours the levelled
/// ground reaches about one and a half cells, where a large house's base stands. core.game's
/// (<see cref="CoreGameLevelPlot"/>) levels the neighbours of every large type. A layer that answers yes for more types (a mine,
/// whose house reaches past its one cell onto a mountain side) levels the ground the house stands on, and with it the
/// neighbour cells' ground: the entrance flag's, the streets' beside it, the next house's edge.
/// </summary>
[ModApi]
[GameRule("village.levelPlot")]
public interface ILevelPlotRule
{
    /// <summary>
    /// Whether the anchor's six neighbour cells are levelled to the anchor's height.
    /// </summary>
    bool LevelsNeighbours(in LevelPlotQuery query);
}

/// <summary>
/// The base of a layer of <c>village.levelPlot</c> (<see cref="StackedRule{TRule}"/>): every member asks the layer below. A
/// mod's layer derives from it, passes the rule's interface on and overrides what it changes; <c>base.Member(query)</c> is
/// the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class LevelPlotLayer(ILevelPlotRule below) : StackedRule<ILevelPlotRule>(below), ILevelPlotRule
{
    /// <inheritdoc cref="ILevelPlotRule.LevelsNeighbours"/>
    public virtual bool LevelsNeighbours(in LevelPlotQuery query) => Below.LevelsNeighbours(query);
}

/// <summary>
/// core.game's <c>village.levelPlot</c>: the neighbours of every large type are levelled (<see cref="GameQuery.IsLarge"/>: the
/// size masks 4 and 0x44, the four-cell plots).
/// <para>
/// [original-bug] S 00567f70: the original tests the size mask for exactly 4 (<c>typeDef+0x3c == 4</c>), while every other
/// rule of a large plot asks <c>BuildingSize_IsLarge</c> S 0052d900 (the four-cell footprint, no other large building within
/// two cells), so the large military types (0x44, the fortresses) keep only the anchor's disk levelled and their house,
/// which reaches as far as a farm's, stands on the unlevelled slope: on the legal sites of five multiplayer maps a
/// fortress's base lay up to 3.1 units (median 0.33) above the ground, a farm's up to 0.31. The remake levels them as the
/// other large types.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
[Rule]
public class CoreGameLevelPlot : ILevelPlotRule
{
    /// <inheritdoc/>
    public virtual bool LevelsNeighbours(in LevelPlotQuery query) => GameQuery.IsLarge(query.Building.Size);
}

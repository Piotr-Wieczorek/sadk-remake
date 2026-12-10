using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// What <see cref="IWaterStreetRule.AllowsCell"/> is asked: a water cell a player's water street would cross.
/// </summary>
/// <param name="Player">the street's owner</param>
/// <param name="Cell">the cell</param>
/// <param name="Depth">its water depth: the map's water level minus the height of its centre vertex (above 0 on water)</param>
/// <param name="MaxDepth">the game config's <c>cfg_setMaxWaterStreetWaterDepth</c> (<see cref="Sadk.Engine.Content.GameConfigDef.MaxWaterStreetWaterDepth"/>)</param>
[ModApi]
public readonly record struct WaterStreetCellQuery(int Player, MapPos Cell, int Depth, int MaxDepth);

/// <summary>
/// What <see cref="IWaterStreetRule.AllowsLength"/> is asked: a water street about to be extended.
/// </summary>
/// <param name="Player">the street's owner</param>
/// <param name="WaterCells">the water cells of the street with the extension (its crossing's length)</param>
[ModApi]
public readonly record struct WaterStreetLengthQuery(int Player, int WaterCells);

/// <summary>
/// <c>net.waterStreet</c>: which water a player's water street may cross. The base game's (core.game,
/// <see cref="OriginalWaterStreet"/>): a cell of shallow water (<c>Map_IsShallowWaterCell</c> S 0052e550: depth above 0 and at
/// most the config's maximum), as the street's endpoint test (<c>GameQuery::CanStreetStepTo</c> S 0052f5c0) and the street
/// search's water step cost (<c>GetStepCostMode2</c> S 00776330) ask it; a crossing of any length (the original has no length
/// rule; <c>StreetPlanner::ExtendTo</c> S 00663bf0 asks the remake's question); with its match setting
/// <c>core.game.longWaterStreets</c> core.game's layer <see cref="WaterStreetsByLength"/> crosses any depth up to a length
/// instead. The territory test stays the original's: both
/// cells of a step the owner's. The computer players' own street estimates (their flag search and step costs) keep the
/// original's depth test.
/// </summary>
[ModApi]
[GameRule("net.waterStreet")]
public interface IWaterStreetRule
{
    /// <summary>
    /// The water cell may carry the street.
    /// </summary>
    bool AllowsCell(in WaterStreetCellQuery query);

    /// <summary>
    /// The street may be extended to this many water cells.
    /// </summary>
    bool AllowsLength(in WaterStreetLengthQuery query);
}

/// <summary>
/// The base of a layer of <c>net.waterStreet</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class WaterStreetLayer(IWaterStreetRule below) : StackedRule<IWaterStreetRule>(below), IWaterStreetRule
{
    /// <inheritdoc cref="IWaterStreetRule.AllowsCell"/>
    public virtual bool AllowsCell(in WaterStreetCellQuery query) => Below.AllowsCell(query);

    /// <inheritdoc cref="IWaterStreetRule.AllowsLength"/>
    public virtual bool AllowsLength(in WaterStreetLengthQuery query) => Below.AllowsLength(query);
}

/// <summary>
/// core.game's <c>net.waterStreet</c> (<see cref="IWaterStreetRule"/>): shallow water only (S 0052e550), any length.
/// </summary>
[ModApi]
[Rule]
public class OriginalWaterStreet : IWaterStreetRule
{
    /// <summary>
    /// <c>Map_IsShallowWaterCell</c> S 0052e550: <c>0 &lt; depth &lt;= maxDepth</c>.
    /// </summary>
    public virtual bool AllowsCell(in WaterStreetCellQuery q) => q.Depth > 0 && q.Depth <= q.MaxDepth;

    /// <summary>
    /// Any length (the original has no length rule).
    /// </summary>
    public virtual bool AllowsLength(in WaterStreetLengthQuery q) => true;
}

/// <summary>
/// <c>net.waterStreet</c> by length, core.game's change of taste (<see cref="CoreGameMatchSettings.LongWaterStreets"/>, off by
/// default): a water street crosses water of any depth, and its crossing is limited by its length, at most
/// <see cref="MaxWaterCells"/> water cells (<see cref="CoreGameMatchSettings.WaterStreetLength"/>). The original bounds a water
/// street only by the depth of each cell (<c>Map_IsShallowWaterCell</c> S 0052e550, <c>cfg_setMaxWaterStreetWaterDepth</c>) and
/// has no length rule, so a narrow but deep strait cannot be crossed while a wide shallow bay can. The territory test stays the
/// original's. A cell is asked to the layer below with the depth bound lifted, so a mod's layer below keeps its own tests of a
/// cell. Switched off, the layer is not in the match's stack and <see cref="OriginalWaterStreet"/> answers.
/// </summary>
[Rule(Setting = CoreGameMatchSettings.LongWaterStreets)]
public sealed class WaterStreetsByLength(IWaterStreetRule below) : WaterStreetLayer(below)
{
    /// <summary>
    /// The most water cells a water street crosses.
    /// </summary>
    [MatchSetting(CoreGameMatchSettings.WaterStreetLength)] public int MaxWaterCells { get; set; } = 12;

    public override bool AllowsCell(in WaterStreetCellQuery query) => base.AllowsCell(query with { MaxDepth = int.MaxValue });

    public override bool AllowsLength(in WaterStreetLengthQuery query) => query.WaterCells <= MaxWaterCells && base.AllowsLength(query);
}

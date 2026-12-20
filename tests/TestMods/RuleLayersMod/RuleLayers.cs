using Core.Game.Net;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace RuleLayers;

/// <summary>
/// Rule layers: a test mod of two layers over core.game's rules, on the <c>[ModApi]</c> surface only, each switched per match by
/// a match setting of its own (<see cref="RuleLayersSettings"/>) and one of them with a match setting as a parameter. The tests
/// of rule stacks, match settings, saves and identities load it as "a mod that layers rules".
/// </summary>
public sealed class RuleLayersMod : IMod
{
    public void OnLoad(ModContext ctx) { }
}

/// <summary>
/// The names of the mod's match settings, each declared on the class or property that reads it: a match starts with the
/// options' values and keeps them.
/// </summary>
[OptionsSection("rulelayers", Tab = "game")]
public static class RuleLayersSettings
{
    /// <summary>
    /// <see cref="DoubleHarvest"/> on or off (on).
    /// </summary>
    public const string DoubleHarvest = "doubleHarvest";

    /// <summary>
    /// <see cref="ShortWaterStreets"/> on or off (on).
    /// </summary>
    public const string ShortStreets = "shortStreets";

    /// <summary>
    /// The most water cells a water street of <see cref="ShortWaterStreets"/> crosses (6, from 2 to 40).
    /// </summary>
    public const string StreetLength = "streetLength";
}

/// <summary>
/// <c>production.productAmount</c>: every product slot yields twice what the layer below gives it.
/// </summary>
[SlotImplementation(Setting = RuleLayersSettings.DoubleHarvest)]
[MatchSetting(RuleLayersSettings.DoubleHarvest, Default = true, Description = "Every product amount doubled")]
public sealed class DoubleHarvest(IProductAmountRule below) : ProductAmountLayer(below)
{
    public override int Amount(in ProductAmountQuery query) => 2 * base.Amount(query);
}

/// <summary>
/// <c>net.waterStreet</c>: a water street crosses at most <see cref="MaxWaterCells"/> water cells, and what the layer below
/// allows.
/// </summary>
[SlotImplementation(Setting = RuleLayersSettings.ShortStreets)]
[MatchSetting(RuleLayersSettings.ShortStreets, Default = true, Description = "Water streets limited by their length")]
public sealed class ShortWaterStreets(IWaterStreetRule below) : WaterStreetLayer(below)
{
    /// <summary>
    /// The most water cells a water street crosses.
    /// </summary>
    [MatchSetting(RuleLayersSettings.StreetLength, Default = 6, Min = 2, Max = 40, Description = "The most water cells a water street crosses")]
    public int MaxWaterCells { get; set; }

    public override bool AllowsLength(in WaterStreetLengthQuery query) => query.WaterCells <= MaxWaterCells && base.AllowsLength(query);
}

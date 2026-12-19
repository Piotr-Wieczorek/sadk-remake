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
    public void OnLoad(ModContext ctx) => ctx.AddSettingsStage(new RuleLayersSettings());
}

/// <summary>
/// The mod's match settings: a match starts with the options' values and keeps them.
/// </summary>
public sealed class RuleLayersSettings : ISettingsStage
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

    public void Declare(ModSettings settings)
    {
        settings.Section("rulelayers", tab: "game");
        settings.Bool(DoubleHarvest, true, SettingScope.Match, "Every product amount doubled");
        settings.Bool(ShortStreets, true, SettingScope.Match, "Water streets limited by their length");
        settings.Int(StreetLength, 6, 2, 40, SettingScope.Match, "The most water cells a water street crosses");
    }
}

/// <summary>
/// <c>production.productAmount</c>: every product slot yields twice what the layer below gives it.
/// </summary>
[SlotImplementation(Setting = RuleLayersSettings.DoubleHarvest)]
public sealed class DoubleHarvest(IProductAmountRule below) : ProductAmountLayer(below)
{
    public override int Amount(in ProductAmountQuery query) => 2 * base.Amount(query);
}

/// <summary>
/// <c>net.waterStreet</c>: a water street crosses at most <see cref="MaxWaterCells"/> water cells, and what the layer below
/// allows.
/// </summary>
[SlotImplementation(Setting = RuleLayersSettings.ShortStreets)]
public sealed class ShortWaterStreets(IWaterStreetRule below) : WaterStreetLayer(below)
{
    /// <summary>
    /// The most water cells a water street crosses.
    /// </summary>
    [MatchSetting(RuleLayersSettings.StreetLength)] public int MaxWaterCells { get; set; } = 6;

    public override bool AllowsLength(in WaterStreetLengthQuery query) => query.WaterCells <= MaxWaterCells && base.AllowsLength(query);
}

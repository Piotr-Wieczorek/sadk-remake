using Core.Game.Military.Barracks;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace HighestFirst;

/// <summary>
/// Highest first: a barracks' promotion raises its highest soldier that can rise first, not its lowest. One rule layer over
/// <c>military.promotionOrder</c>, switched per match, on the <c>[ModApi]</c> surface only and without Harmony.
/// </summary>
public sealed class HighestFirstMod : IMod
{
    public void OnLoad(ModContext ctx) => ctx.AddSettingsStage(new HighestFirstSettings());
}

/// <summary>
/// The mod's switch, a match setting as core.game's are: a match starts with the options' value and keeps it.
/// </summary>
public sealed class HighestFirstSettings : ISettingsStage
{
    /// <summary>
    /// <see cref="HighestFirst"/> on or off.
    /// </summary>
    public const string Switch = "highestFirst";

    public void Declare(ModSettings settings)
    {
        settings.Section("highestfirst", "!highestfirst", tab: "game");
        settings.Bool(Switch, true, SettingScope.Match, "A barracks promotes its highest soldier first");
    }
}

/// <summary>
/// <c>military.promotionOrder</c> reversed: the target levels the rules below try, highest first. The level made is then the
/// highest one the output stock can pay for, so the highest soldier that can rise rises.
/// </summary>
[SlotImplementation(Setting = HighestFirstSettings.Switch)]
public sealed class HighestFirst(IPromotionOrderRule below) : PromotionOrderLayer(below)
{
    public override IReadOnlyList<int> Levels(in PromotionOrderQuery query)
    {
        var levels = base.Levels(query).ToArray();   // the order of the rules below
        Array.Reverse(levels);
        return levels;
    }
}

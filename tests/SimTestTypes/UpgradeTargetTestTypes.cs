using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// A mod's <c>village.upgradeTarget</c> over core.game's: a building skips a step of its type's chain (a guard house whose
/// tower has an upgrade of its own is upgraded to that one at once).
/// </summary>
[SlotImplementation]
public sealed class SkipAStep(IUpgradeTargetRule below) : UpgradeTargetLayer(below)
{
    public override RegistryEntry? Target(in UpgradeTargetQuery q) =>
        base.Target(q) is { Definition: BuildingDef { Military.Upgrade: { IsResolved: true } next } } ? next.Entry : base.Target(q);
}

/// <summary>
/// A mod's <c>village.upgradeTarget</c> that answers no target for any building.
/// </summary>
[SlotImplementation]
public sealed class NoUpgrades(IUpgradeTargetRule below) : UpgradeTargetLayer(below)
{
    public override RegistryEntry? Target(in UpgradeTargetQuery q) => null;
}

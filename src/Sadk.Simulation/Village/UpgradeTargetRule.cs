using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// What <see cref="IUpgradeTargetRule"/> is asked: the type the building <paramref name="Building"/> (of the type
/// <paramref name="Type"/>) is upgraded to. <paramref name="Upgrade"/> is the type's own <c>upgrade</c>
/// (<c>BuildingProperty+0xe8</c>, <c>bp_setUpgrade</c>; <see cref="MilitarySection.Upgrade"/>) resolved, null for none.
/// </summary>
/// <param name="Building">the building</param>
/// <param name="Type">its type</param>
/// <param name="Upgrade">its type's <c>upgrade</c>, null for −1 or an unresolved reference</param>
[ModApi(Since = "0.4")]
public readonly record struct UpgradeTargetQuery(Building Building, BuildingDef Type, RegistryEntry? Upgrade);

/// <summary>
/// <c>village.upgradeTarget</c>: the building type a building is upgraded to, or null when it has none
/// (<c>NVillage::Upgrade::GetBlockReason</c> S 005670c0 refuses with 1 then). The block reason, the upgrade's start
/// (<c>NVillage::Upgrade::Start</c> S 005671a0 takes its target here) and the read model's
/// <see cref="ReadModel.Queries.UpgradeTargetOf"/> ask it; a pure answer (asked by the command's check and again by its
/// execution in the same tick). The command names no target: a building has one at a time, this rule's answer. The answer is
/// a building type's entry; a building of another tribe than its owner's is refused before the rule is asked (block
/// reason 4).
/// </summary>
[ModApi(Since = "0.4")]
[Slot("village.upgradeTarget")]
public interface IUpgradeTargetRule
{
    /// <summary>
    /// The building type the building is upgraded to, null for none.
    /// </summary>
    RegistryEntry? Target(in UpgradeTargetQuery q);
}

/// <summary>
/// core.game's <c>village.upgradeTarget</c>: the type's own <c>upgrade</c> (S 005670c0, S 005671a0).
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameUpgradeTarget : IUpgradeTargetRule
{
    /// <inheritdoc/>
    public virtual RegistryEntry? Target(in UpgradeTargetQuery q) => q.Upgrade;
}

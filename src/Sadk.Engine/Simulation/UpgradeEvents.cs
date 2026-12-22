using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A building's upgrade started (command 0x2000f, <c>NVillage::Upgrade::Start</c> S 005671a0; the original's village
/// callback slot +0x10, <c>NotifyVillage_Slot10</c> S 00530520, raised last in <c>Start</c>): the type it is upgraded to.
/// The upgrade's construction starts at 1/1 (<see cref="UpgradeChanged"/> follows its progress); the building itself stays
/// finished and keeps working (village-buildings.md §3.13).
/// </summary>
[ModApi]
public sealed record UpgradeStarted(EntityId Id, RegistryEntry? Target) : SimEvent;

/// <summary>
/// A building's upgrade was cancelled (command 0x20010, <c>NVillage::Upgrade::Cancel</c> S 00567320; callback slot +0x14,
/// <c>NotifyVillage_Slot14</c> S 005305a0). A completed upgrade raises no event of its own: it is the building's
/// <see cref="EntityRemoved"/> (reason <see cref="RemoveReason.TypeChanged"/>) and <see cref="EntityAdded"/> (reason
/// <see cref="AddReason.TypeChanged"/>) of <c>Building::SetType</c> S 0055c110, in that order.
/// </summary>
[ModApi]
public sealed record UpgradeCancelled(EntityId Id) : SimEvent;

/// <summary>
/// The upgrade's construction changed (work done, paused, continued): its two remaining fractions and the pause. The
/// building's own construction keeps announcing itself with <see cref="ConstructionChanged"/>; while an upgrade runs, the
/// builder, the site stock and the pause act on the upgrade's construction (the effective construction,
/// <c>Building::GetConstruction</c> S 0055bf90), and this event carries them.
/// </summary>
[ModApi]
public sealed record UpgradeChanged(EntityId Id, float RemainingA, float RemainingB, bool Paused) : SimEvent;

/// <summary>
/// The pure upgrade query of the selection's action 5 (<c>RefreshAvailability</c> S 00623da0, game-commands.md §5.1): the
/// block reason of <c>NVillage::Upgrade::GetBlockReason</c> S 005670c0 for a building, read without changing anything.
/// </summary>
[ModApi]
[ReadModel.Asked]
public interface IUpgradeQueries
{
    /// <summary>
    /// 0 when the building can be upgraded now; 4 a building of another tribe than its owner's, 3 a building under
    /// construction, with a builder still bound or already upgrading, 1 a type without <c>upgrade</c>, 2 a target of another
    /// size that cannot be placed on the anchor; −1 when there is no such building.
    /// </summary>
    int GetUpgradeBlockReason(EntityId building);

    /// <summary>
    /// The building type the building is upgraded to (core.game's rule <c>village.upgradeTarget</c>: by default its type's
    /// <c>upgrade</c>), null for none or when there is no such building. Since 0.4; an implementation of its own that leaves
    /// it out answers null.
    /// </summary>
    [ModApi(Since = "0.4")]
    RegistryEntry? GetUpgradeTarget(EntityId building) => null;
}

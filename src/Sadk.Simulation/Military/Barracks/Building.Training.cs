using Core.Game.Military.Barracks;
using Sadk.Engine;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The barracks part of a building (military.md §2.5): the soldier training component every building carries, and the
/// production switch as the original asks it.
/// </para>
/// </remarks>
public sealed partial class Building
{
    /// <summary>
    /// +0x124 <c>soldierTraining</c>: made at placement for every building (<see cref="SoldierTraining"/>); null only for a
    /// building made outside the village's placement.
    /// </summary>
    public SoldierTraining? Training { get; internal set; }

    /// <summary>
    /// <c>Production::IsEnabled</c> S 00565580: for a <c>casern</c> type whether any part of its training is switched on
    /// (<see cref="SoldierTraining.IsAnyEnabled"/>), for any other the production's own switch (<c>bEnabled</c>). The worker's
    /// choice of work, command 0x2000a, the first-occupancy latch, the hit-point rebalancing and the mine search ask this.
    /// </summary>
    public bool ProductionEnabled => Definition.Military.Casern && Training is { } t ? t.IsAnyEnabled : Production.Enabled;

    /// <summary>
    /// <see cref="VillageSystem.SetTrainingSlot"/> (<c>SoldierTraining::SetSlotEnabled</c> S 00566db0): a training slot switched
    /// on or off, 0 the sword, 1 the bow.
    /// </summary>
    [ModApi]
    public void SetTrainingSlot(int slot, bool enabled) => Village.SetTrainingSlot(this, slot, enabled);

    /// <summary>
    /// <see cref="VillageSystem.SetTrainingUpgrade"/> (<c>SoldierTraining::SetUpgradeEnabled</c> S 00566dd0): the promotion
    /// switched on or off.
    /// </summary>
    [ModApi]
    public void SetTrainingUpgrade(bool enabled) => Village.SetTrainingUpgrade(this, enabled);
}

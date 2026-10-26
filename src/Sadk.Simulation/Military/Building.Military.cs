using Core.Game.Military;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

public sealed partial class Building : IMilitaryBuildingView, ISoldierTrainingView
{
    /// <summary>
    /// <c>+0xe0</c>: the military part (<see cref="MilitaryComponent"/>).
    /// </summary>
    public MilitaryComponent Military { get; } = new();

    /// <summary>
    /// The flag's soldier count and the zone, set by the military when they change (the view's copy).
    /// </summary>
    internal int ViewZone { get; set; } = -1;

    internal int ViewFlagSoldiers { get; set; }

    // the zone live (GetProximityZoneA S 0055fbb0): the copy changes only with the garrison and the distance pass, so it misses
    // the territory's activation
    int IMilitaryBuildingView.Zone => MilitarySystem.ProximityZoneA(this);
    bool IMilitaryBuildingView.TerritoryActive => TerritoryActive;
    int IMilitaryBuildingView.Capacity => MilitarySystem.Capacity(this);
    IReadOnlyList<RegistryEntry> IMilitaryBuildingView.OpenOrders => Orders.Select(o => o.Good).ToArray();
    bool ISoldierTrainingView.TrainingEnabled(int slot) => Training is { } t && slot is 0 or 1 && t.Slots[slot].Enabled;
    RegistryEntry? ISoldierTrainingView.TrainingGood(int slot) => Training is { } t && slot is 0 or 1 ? t.Slots[slot].Good : null;
    bool ISoldierTrainingView.UpgradeEnabled => Training?.Upgrade.Enabled ?? false;
    IReadOnlyList<(RegistryEntry Good, int Amount)> ISoldierTrainingView.UpgradeCost =>
        Training is { } t ? t.Upgrade.Cost.Where(c => c.Good?.Entry is not null).Select(c => (c.Good!.Entry!, c.Amount)).ToArray()
            : Array.Empty<(RegistryEntry, int)>();
    // a headquarters counts its store live (S 0055fd40): its stock changes without a garrison change
    int IMilitaryBuildingView.FlagSoldierCount =>
        VillageSystem.IsHeadquartersType(Definition) ? Math.Min(MilitarySystem.FlagSoldierCap, MilitarySystem.StoredSoldiers(this)) : ViewFlagSoldiers;
    IReadOnlyList<EntityId> IMilitaryBuildingView.Garrison => Military.Garrison;
    EntityId IMilitaryBuildingView.UnderAttackBy => Fight;
    int IMilitaryBuildingView.CatapultDirection => Military.Catapult.Direction;
    MapPos IMilitaryBuildingView.CatapultAim => Military.Catapult.Aim;
    float IMilitaryBuildingView.CatapultFireStamp => Military.Catapult.LastFireStamp;
}

public sealed partial class Building
{
    /// <summary>
    /// The reason the "building removed" event carries when the military removes it (a capture: transferred; a catapult or a
    /// castle conquest: destroyed); null for the village's own reasons.
    /// </summary>
    internal RemoveReason? RemovalReason { get; set; }
}

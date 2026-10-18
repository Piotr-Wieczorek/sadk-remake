using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// <c>NVillage::Military</c> (0x98, <c>Building+0xe0</c>; military.md §2.4): allocated for every building
/// (<c>Building::ctor_Place</c> S 0055d980), acting only on territory buildings. The wanted soldier kind (<c>+0x68</c>), the
/// fight reference (<c>+0x70</c>) and the destroy countdown (<c>+0x90</c>) stay on <see cref="Building"/>, where the village
/// placed them; this holds the rest.
/// </summary>
public sealed class MilitaryComponent
{
    /// <summary>
    /// <c>+0x08</c> <c>NVillage::Soldiers</c>: the garrison, soldiers on the way included, in linking order.
    /// </summary>
    public List<EntityId> Garrison { get; } = new();

    /// <summary>
    /// <c>+0x24..+0x2c</c>: the three exchange slots (0 promotion, 1 kind exchange, 2 replacement of the wounded).
    /// </summary>
    public MilitaryOrderSlot[] Slots { get; } = { new(0), new(1), new(2) };

    /// <summary>
    /// <c>+0x30</c> "list 30": the soldiers attacking this building.
    /// </summary>
    public List<EntityId> Attackers { get; } = new();

    /// <summary>
    /// <c>+0x44</c> "list 44": the soldiers defending this building.
    /// </summary>
    public List<EntityId> Defenders { get; } = new();

    /// <summary>
    /// <c>+0x58</c>: the distance to the nearest enemy without the ignore flags; −1 not computed.
    /// </summary>
    public int EnemyDistanceB { get; set; } = -1;

    /// <summary>
    /// <c>+0x5c</c>: the same with the owner's ignore flags; −1 not computed.
    /// </summary>
    public int EnemyDistanceA { get; set; } = -1;

    /// <summary>
    /// <c>+0x60</c>: one soldier leaves per 10 ticks (S 0055fc30 / S 0055fc40 set 10; the upkeep counts down).
    /// </summary>
    public int CooldownTicks { get; set; }

    /// <summary>
    /// <c>+0x64</c>: the owner's defence fraction copied when an attack on this building starts (S 00576500).
    /// </summary>
    public float DefenceFraction { get; set; } = 0.5f;

    /// <summary>
    /// <c>+0x94</c>: the counter of the "not connected" message; 500, never reset (S 005609b0).
    /// </summary>
    public int UnconnectedTicks { get; set; } = 500;

    /// <summary>
    /// <c>NVillage::Catapult</c> (<c>Building+0xf4</c>), allocated for every building.
    /// </summary>
    public CatapultState Catapult { get; } = new();
}

/// <summary>
/// <c>MilitaryOrderSlot</c> (0x34, S 00568800): the soldiers waiting to be exchanged, the slot's open orders and the load
/// weight of the promotion matching.
/// </summary>
public sealed class MilitaryOrderSlot(int index)
{
    /// <summary>
    /// <c>+0x30</c>: the slot index.
    /// </summary>
    public int Index { get; } = index;

    /// <summary>
    /// <c>+0x04</c>: the arriving soldiers (paired with a garrison soldier) in linking order.
    /// </summary>
    public List<EntityId> Waiting { get; } = new();

    /// <summary>
    /// <c>+0x18</c>: the slot's open orders.
    /// </summary>
    public List<SettlerOrder> Orders { get; } = new();

    /// <summary>
    /// <c>+0x2c</c>: the load weight (float32).
    /// </summary>
    public float LoadWeight { get; set; }
}

/// <summary>
/// <c>NVillage::Catapult</c> (<c>Building+0xf4</c>, S 00567640; military.md §2.7).
/// </summary>
public sealed class CatapultState
{
    /// <summary>
    /// <c>+0x08</c>: the target cell, (−1, −1) none.
    /// </summary>
    public MapPos Target { get; set; } = MapPos.None;

    /// <summary>
    /// <c>+0x10</c>: the aim cell, (−1, −1) none.
    /// </summary>
    public MapPos Aim { get; set; } = MapPos.None;

    /// <summary>
    /// <c>+0x18</c>: the f32 game time when fired; read by no rule.
    /// </summary>
    public float LastFireStamp { get; set; }

    /// <summary>
    /// <c>+0x1c</c>: the f32 game time when a rotation started; read only by <c>Serialize</c>.
    /// </summary>
    public float RotationStartStamp { get; set; }

    /// <summary>
    /// <c>+0x20</c>: the direction 0..5; 1 from the constructor.
    /// </summary>
    public int Direction { get; set; } = 1;

    /// <summary>
    /// <c>+0x24</c>: the direction the running rotation goes to; 8 from the constructor.
    /// </summary>
    public int PendingDirection { get; set; } = 8;

    /// <summary>
    /// <c>+0x28</c>: the projectile in the air.
    /// </summary>
    public EntityId Projectile { get; set; } = EntityId.None;

    /// <summary>
    /// <c>+0x48</c>: the number of attacks; the target is <c>candidates[seed mod count]</c>.
    /// </summary>
    public int TargetSeed { get; set; }
}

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

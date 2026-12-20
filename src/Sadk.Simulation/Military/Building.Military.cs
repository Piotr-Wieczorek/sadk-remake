using Core.Game.Military;
using Core.Game.Settlers;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

public sealed partial class Building : IMilitaryBuildingView, ISoldierTrainingView
{
    /// <summary>
    /// <c>+0xe0</c>: the military part (<see cref="MilitaryComponent"/>).
    /// </summary>
    [ModApi]
    public MilitaryComponent Military { get; } = new();

    /// <summary>
    /// The flag's soldier count and the zone, set by the military when they change (the view's copy).
    /// </summary>
    [ModApi]
    public int ViewZone { get; internal set; } = -1;

    internal int ViewFlagSoldiers
    {
        get => viewFlagSoldiers;
        set
        {
            if (viewFlagSoldiers == value) return;
            viewFlagSoldiers = value;
            MarkRenderInputs();
        }
    }

    int viewFlagSoldiers;

    // the zone live (GetProximityZoneA S 0055fbb0): the copy changes only with the garrison and the distance pass, so it misses
    // the territory's activation
    int IMilitaryBuildingView.Zone => Garrisons.ProximityZoneA(this);
    bool IMilitaryBuildingView.TerritoryActive => TerritoryActive;
    int IMilitaryBuildingView.Capacity =>
        Village.World.TryGetSystem<MilitarySystem>(out var military) ? military.Garrisons.CapacityOf(this) : Garrisons.Capacity(this);
    IReadOnlyList<RegistryEntry> IMilitaryBuildingView.OpenOrders
    {
        get
        {
            var view = openOrdersView ??= new();
            view.Clear();
            for (int i = 0; i < Orders.Count; i++) view.Add(Orders[i].Good);
            return view;
        }
    }
    bool ISoldierTrainingView.TrainingEnabled(int slot) => Training is { } t && slot is 0 or 1 && t.Slots[slot].Enabled;
    RegistryEntry? ISoldierTrainingView.TrainingGood(int slot) => Training is { } t && slot is 0 or 1 ? t.Slots[slot].Good : null;
    bool ISoldierTrainingView.UpgradeEnabled => Training?.Upgrade.Enabled ?? false;
    IReadOnlyList<(RegistryEntry Good, int Amount)> ISoldierTrainingView.UpgradeCost
    {
        get
        {
            var view = upgradeCostView ??= new();
            view.Clear();
            if (Training is { } t)
                for (int i = 0; i < t.Upgrade.Cost.Count; i++)
                    if (t.Upgrade.Cost[i] is { Good.Entry: { } entry } c) view.Add((entry, c.Amount));
            return view;
        }
    }

    // the lists the views above hand out, refilled at each read: view caches (never saved, hashed or read by the simulation), so
    // a read allocates nothing; valid until the next read
    List<RegistryEntry>? openOrdersView;
    List<(RegistryEntry Good, int Amount)>? upgradeCostView;
    // a headquarters counts its store live (S 0055fd40): its stock changes without a garrison change
    int IMilitaryBuildingView.FlagSoldierCount =>
        VillageSystem.IsHeadquartersType(Definition) ? Math.Min(Village.MilitaryConfig.Limits.FlagSoldierCap, Garrisons.StoredSoldiers(this)) : ViewFlagSoldiers;
    IReadOnlyList<EntityId> IMilitaryBuildingView.Garrison => Military.Garrison;
    EntityId IMilitaryBuildingView.UnderAttackBy => Fight;
    int IMilitaryBuildingView.CatapultDirection => Military.Catapult.Direction;
    MapPos IMilitaryBuildingView.CatapultAim => Military.Catapult.Aim;
    float IMilitaryBuildingView.CatapultFireStamp => Military.Catapult.LastFireStamp;
    MapPos IMilitaryBuildingView.CatapultTarget => Military.Catapult.Target;

    EntityId IMilitaryBuildingView.CatapultTargetBuilding =>
        Military.Catapult.Target is var target && Village.World.Map is { } map && map.InMap(target) ? Village.BuildingAt(target)?.Id ?? EntityId.None : EntityId.None;
}

public sealed partial class Building
{
    /// <summary>
    /// Shoots a projectile of <paramref name="type"/> from this building at <paramref name="target"/>
    /// (<see cref="MilitarySystem.ShootAt"/>): <paramref name="damage"/> to a soldier, death to another settler.
    /// </summary>
    [ModApi]
    public Projectile ShootAt(Settler target, int damage, ProjectileType type) =>
        Village.World.System<MilitarySystem>().ShootAt(this, target, damage, type);

    /// <summary>
    /// Shoots a projectile of <paramref name="type"/> from this building at <paramref name="cell"/> that lands with the mod's end
    /// named <paramref name="end"/> (<see cref="ProjectileList.ShootAt(Building, MapPos, int, ProjectileType, string)"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public Projectile ShootAt(MapPos cell, int damage, ProjectileType type, string end) =>
        Village.World.System<MilitarySystem>().ProjectileList.ShootAt(this, cell, damage, type, end);

    /// <summary>
    /// Shoots a projectile of <paramref name="type"/> from this building at <paramref name="target"/> that lands with the mod's
    /// end named <paramref name="end"/> (<see cref="ProjectileList.ShootAt(Building, Settler, int, ProjectileType, string)"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public Projectile ShootAt(Settler target, int damage, ProjectileType type, string end) =>
        Village.World.System<MilitarySystem>().ProjectileList.ShootAt(this, target, damage, type, end);

    /// <summary>
    /// Shoots a projectile of <paramref name="type"/> from this building at the building <paramref name="target"/> that lands
    /// with the mod's end named <paramref name="end"/> (<see cref="ProjectileList.ShootAt(Building, Building, int,
    /// ProjectileType, string)"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public Projectile ShootAt(Building target, int damage, ProjectileType type, string end) =>
        Village.World.System<MilitarySystem>().ProjectileList.ShootAt(this, target, damage, type, end);

    /// <summary>
    /// This building wants soldiers of the kind (a number of <see cref="MilitarySystem.Kinds"/>):
    /// <see cref="Garrisons.ChangeSoldierKind"/>.
    /// </summary>
    [ModApi(Since = "0.4")]
    public void ChangeSoldierKind(int kind) => Village.World.System<MilitarySystem>().Garrisons.ChangeSoldierKind(this, kind);

    /// <summary>
    /// The reason the "building removed" event carries when the military removes it (a capture: transferred; a catapult or a
    /// castle conquest: destroyed); null for the village's own reasons.
    /// </summary>
    [ModApi]
    public RemoveReason? RemovalReason { get; set; }
}

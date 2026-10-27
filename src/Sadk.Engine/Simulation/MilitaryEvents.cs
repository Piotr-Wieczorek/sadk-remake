using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A projectile was launched (the original's callback slot +0x98 "projectile source set", S 00531420, raised only when its
/// flight time is not 0): an <see cref="EntityAdded"/> of kind <see cref="EntityKind.Projectile"/> with what the presentation
/// needs to draw its whole flight at once (sim-boundary.md §5.1 <c>ProjectileLaunched</c>).
/// </summary>
/// <remarks>
/// <para>
/// The military's announcements (military.md §5 "Callbacks raised"; sim-boundary.md §5.1): fights and projectiles appear and go,
/// soldiers enter and leave fights, strikes land, a catapult turns. The original's callback slots are named on each.
/// </para>
/// </remarks>
/// <param name="Id">The projectile.</param>
/// <param name="Owner">The shooter's player.</param>
/// <param name="Cell">The cell it starts from.</param>
/// <param name="FinePos">The fine position it starts from.</param>
/// <param name="ProjectileType">The original's projectile type: 0 arrow, 1 catapult stone, 2 bolt, 3 sling stone.</param>
/// <param name="Source">The shooting soldier or catapult building.</param>
/// <param name="Target">The soldier or building it flies at; none for a position.</param>
/// <param name="TargetCell">The cell it lands on.</param>
/// <param name="LaunchTick">The logic tick of the launch.</param>
/// <param name="ImpactTick">The logic tick of the landing (launch plus the flight ticks).</param>
[ModApi]
public sealed record ProjectileAdded(EntityId Id, int Owner, MapPos Cell, FinePos FinePos, int ProjectileType, EntityId Source, EntityId Target,
    MapPos TargetCell, int LaunchTick, int ImpactTick)
    : EntityAdded(Id, EntityKind.Projectile, null, Owner, Cell, FinePos, AddReason.Spawned);

/// <summary>
/// A projectile ended (the original's slot +0x9c, S 005314a0): it landed and was deleted.
/// </summary>
/// <param name="Id">The projectile.</param>
/// <param name="Hit">True when it hit a soldier or a building, false when it landed on a position (a miss).</param>
[ModApi]
public sealed record ProjectileEnded(EntityId Id, bool Hit) : SimEvent;

/// <summary>
/// A soldier entered or left a fight (slots +0x28 / +0x2c, S 005308a0 / S 00530920).
/// </summary>
[ModApi]
public sealed record SoldierFightLinkChanged(EntityId Soldier, EntityId Fight, bool Entered) : SimEvent;

/// <summary>
/// A fight's phase, sides or gathering cells changed.
/// </summary>
[ModApi]
public sealed record FightChanged(EntityId Fight) : SimEvent;

/// <summary>
/// A strike or a projectile hit a soldier (slot +0x30, S 00531e20): for a melee strike at the striker's figure position, for a
/// projectile at the fine cell of its source.
/// </summary>
/// <param name="Attacker">The striking soldier or the projectile's source; none when unknown.</param>
/// <param name="Target">The soldier hit.</param>
/// <param name="At">The position the original passes.</param>
/// <param name="Damage">The life points taken.</param>
[ModApi]
public sealed record StrikeLanded(EntityId Attacker, EntityId Target, FinePos At, int Damage) : SimEvent;

/// <summary>
/// A catapult's direction, pending direction or aim changed (<c>NVillage::Catapult</c>, military.md §2.7).
/// </summary>
[ModApi]
public sealed record CatapultChanged(EntityId Building, int Direction, int PendingDirection, MapPos Aim) : SimEvent;

/// <summary>
/// A military building's garrison changed: the flag's soldier count and the zone stripes (military.md §5 "Offers").
/// </summary>
[ModApi]
public sealed record GarrisonChanged(EntityId Building, int FlagSoldiers, int Zone) : SimEvent;

/// <summary>
/// A soldier's life points changed (a hit, a heal, a restore from a building's memory).
/// </summary>
[ModApi]
public sealed record SoldierLifeChanged(EntityId Soldier, int LifePoints, float Ratio) : SimEvent;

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
/// How a fight ended (<see cref="FightEnded"/>), read from its target and its ending flag as <c>Fight::GetPhase</c> S 005708a0
/// reads them, at the fight's deletion.
/// </summary>
[ModApi]
public enum FightOutcome
{
    /// <summary>
    /// The target belongs to the attacker: captured (the phase <see cref="FightPhase.TargetCaptured"/>, or
    /// <see cref="FightPhase.Ending"/> with the target the attacker's).
    /// </summary>
    Won = 0,

    /// <summary>
    /// The target stands, is not the attacker's and the fight was not called off: every attacker fell or left
    /// (<see cref="FightPhase.Fighting"/>, or a fight that ended while it was still gathering).
    /// </summary>
    Lost = 1,

    /// <summary>
    /// The fight was called off while the target stood and was not the attacker's: its ending flag was set
    /// (<c>Military_RequestCancel</c> S 00570900, the retreat command; a player's peace time, <c>Fight::Update</c> S 005715a0).
    /// </summary>
    Cancelled = 2,

    /// <summary>
    /// The target was gone (<see cref="FightPhase.NoTarget"/>, also with the ending flag set: <c>Fight::ReleaseTargetBuilding</c>
    /// S 00571720 ends a fight whose target is removed while defenders stand). A target the attackers took down instead of
    /// capturing it ends so too (a castle, in <c>FightEndTests</c>): the event's <see cref="FightEnded.TargetCell"/> and the
    /// territory there tell the two apart.
    /// </summary>
    NoTarget = 3,
}

/// <summary>
/// A fight ended: it was deleted because no soldier and no ship was left in it (<c>Fight::dtor</c> S 00571790, from the fights'
/// pass of <c>NMilitary::System::Update</c> S 0056ffb0), right before its <see cref="EntityRemoved"/>. A remake event (the
/// original's "fight removed" slot carries no outcome); sent for every fight, whether anyone listens or not.
/// </summary>
/// <param name="Fight">The fight.</param>
/// <param name="Attacker">The attacking player.</param>
/// <param name="Defender">The defending player (the target's owner when it was bound); −1 when no target was ever bound.</param>
/// <param name="Target">The target building; none when it was gone. After a capture it is the attacker's building that replaced
/// the defender's (a new entity on the same cell, which the fight targets from then on).</param>
/// <param name="TargetCell">The target's cell when it was bound, (−1, −1) when never.</param>
/// <param name="Outcome">How it ended.</param>
[ModApi]
public sealed record FightEnded(EntityId Fight, int Attacker, int Defender, EntityId Target, MapPos TargetCell, FightOutcome Outcome)
    : SimEvent;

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
/// A catapult's stone hit a building (<c>Building::OnCatapultHit</c> S 0055e080; the remake's event, emitted by core.game's
/// <c>military.catapult</c> right before the damage is applied): the building's <c>HitpointsChanged</c> and, when the hit
/// destroyed it, its removal come after it.
/// </summary>
/// <param name="Building">The building hit.</param>
/// <param name="Owner">Its owner.</param>
/// <param name="Catapult">The catapult that shot the stone; it may be gone.</param>
/// <param name="Attacker">The catapult's owner when it shot.</param>
/// <param name="Damage">The hit points it takes (0 while a cinematic runs: no damage then).</param>
/// <param name="Destroyed">Whether it takes the building's last hit points.</param>
[ModApi(Since = "0.4")]
public sealed record BuildingHit(EntityId Building, int Owner, EntityId Catapult, int Attacker, int Damage, bool Destroyed) : SimEvent;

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

/// <summary>
/// A soldier fell (docs/remake/mod-api.md M5, api-27; <c>Soldier::TakeDamage</c> S 00659260 at its credit): a hit took its last
/// life point, the attacker's player is credited a kill and its fight state released. Once per fall: a hit on a soldier that is
/// down already (a second arrow of the same pass) credits nothing and is not announced, where the original counts the kill
/// again ([original-bug] S 00659260; docs/known-bugs.md "Bugs of the original that core.game fixes"); its
/// <see cref="SoldierLifeChanged"/> is. Emitted after its <see cref="SoldierLifeChanged"/>. Made while wanted
/// (<see cref="World.Wants{T}"/>).
/// </summary>
/// <param name="Victim">the soldier</param>
/// <param name="VictimPlayer">its owner</param>
/// <param name="VictimGood">its soldier good (kind and level)</param>
/// <param name="Killer">the striking soldier or the projectile's source; none where the caller named none</param>
/// <param name="KillerPlayer">the player credited (−1 for none)</param>
[ModApi(Since = "0.4")]
public sealed record SoldierKilled(EntityId Victim, int VictimPlayer, RegistryEntry? VictimGood, EntityId Killer, int KillerPlayer)
    : SimEvent;

/// <summary>
/// An attack started (docs/remake/mod-api.md M5, api-27; <c>NMilitary::Attack::StartAttack</c> S 00576500): the fight made and bound
/// to its target, the attackers dispatched, the defender told (<c>!You are under attack!</c>). Made while wanted
/// (<see cref="World.Wants{T}"/>).
/// </summary>
/// <param name="Fight">the new fight</param>
/// <param name="Target">the attacked building</param>
/// <param name="Attacker">the attacking player</param>
/// <param name="Defender">the target's owner</param>
/// <param name="Fraction">the share of each building's available soldiers sent</param>
[ModApi(Since = "0.4")]
public sealed record AttackStarted(EntityId Fight, EntityId Target, int Attacker, int Defender, float Fraction) : SimEvent;

/// <summary>
/// A soldier conquered its fight's target (docs/remake/mod-api.md M5, api-27; <c>Military_SoldierCaptureTargetBuilding</c>
/// S 00571af0, the base game's step of <c>military.fight</c>): an enemy's building changed owner (a new building of the capturer
/// on the same cell, <see cref="New"/>), or an enemy's headquarters was destroyed (<see cref="New"/> none). Emitted after the
/// transfer or the removal, before the capturer is taken in. Made while wanted (<see cref="World.Wants{T}"/>).
/// </summary>
/// <param name="Old">the conquered building</param>
/// <param name="New">the capturer's building in its place; none for a destroyed headquarters</param>
/// <param name="Type">the conquered building's type</param>
/// <param name="OldOwner">its owner before</param>
/// <param name="NewOwner">the capturer's player</param>
/// <param name="Capturer">the soldier that conquered it</param>
[ModApi(Since = "0.4")]
public sealed record BuildingConquered(EntityId Old, EntityId New, RegistryEntry? Type, int OldOwner, int NewOwner, EntityId Capturer) : SimEvent;

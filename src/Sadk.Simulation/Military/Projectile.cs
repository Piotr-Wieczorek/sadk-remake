using Core.Game.Settlers;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// <c>ai::military::MilitaryProjectile</c> (0xd8, S 00572b80; military.md §2.7, §3.7): an arrow, bolt, sling stone or catapult
/// stone in the air.
/// </summary>
public sealed class Projectile
{
    internal Projectile(EntityId id) => Id = id;

    /// <summary>
    /// <c>+0x00</c>.
    /// </summary>
    public EntityId Id { get; }

    /// <summary>
    /// <c>+0x10</c>: 0 arrow, 1 catapult stone, 2 bolt, 3 sling stone.
    /// </summary>
    public int Type { get; internal set; }

    /// <summary>
    /// <c>+0x14</c>.
    /// </summary>
    public int FlightTicks { get; internal set; }

    /// <summary>
    /// <c>+0x18</c>.
    /// </summary>
    public int ElapsedTicks { get; internal set; }

    /// <summary>
    /// <c>+0x20</c>: where it lands.
    /// </summary>
    public ProjectileOwner Target { get; } = new();

    /// <summary>
    /// <c>+0x78</c>: who shot it.
    /// </summary>
    public ProjectileOwner Source { get; } = new();

    /// <summary>
    /// <c>+0xd0</c>: the damage, taken when shot.
    /// </summary>
    public int Damage { get; internal set; }

    /// <summary>
    /// <c>MilitaryProjectile::StoreUntagged</c> S 00572f40: the global id counter, type, flight, elapsed, target, source, damage.
    /// </summary>
    internal void WriteChecksum(ChecksumWriter w, ulong next)
    {
        w.UInt64(next);
        w.Int32(Type);
        w.UInt32((uint)FlightTicks);
        w.UInt32((uint)ElapsedTicks);
        Target.WriteChecksum(w);
        Source.WriteChecksum(w);
        w.Int32(Damage);
    }
}

/// <summary>
/// <c>ProjectileOwner</c> (0x54): kind 0 soldier, 1 building, else a position; the references, the cell (<c>+0x48</c>) and the
/// player (<c>+0x50</c>, the kill credit).
/// </summary>
public sealed class ProjectileOwner
{
    public int Kind { get; internal set; } = 2;
    public EntityId Building { get; internal set; } = EntityId.None;
    public EntityId Settler { get; internal set; } = EntityId.None;
    public MapPos Cell { get; internal set; } = MapPos.None;
    public int Player { get; internal set; } = -1;

    internal void WriteChecksum(ChecksumWriter w)
    {
        w.Int32(Kind);
        w.Int64(Building.Value);
        w.Int64(Settler.Value);
        w.Int32(Cell.X); w.Int32(Cell.Y);
        w.Int32(Player);
    }
}

// Projectiles (military.md §3.7): Bow::Shoot S 0065f270, MilitaryProjectile::Update S 00572fa0, ProjectileOwner::ClearSettler
// S 00570530.
public sealed partial class MilitarySystem
{
    /// <summary>
    /// <c>ai::settlers::Bow::Shoot</c> S 0065f270: a projectile of the good's type at the target soldier, <c>flightTicks =
    /// trunc(hexDistance × cfg_setBowFlightTimeFactor)</c> (the FPU set to truncation, S 0065f2cd), the strike value as damage;
    /// a miss is unlinked from the target at once and lands as a position.
    /// </summary>
    void Shoot(Soldier shooter, Soldier target, bool miss)
    {
        var p = new Projectile(World.Ids.NewId())
        {
            Type = (int)(shooter.SoldierGood?.ProjectileType ?? Sadk.Engine.Content.ProjectileType.Arrow),
            FlightTicks = BowFlightTicks(HexGrid.Distance(target.Cell, shooter.Cell), GameConfig.BowFlightTimeFactor),
            Damage = shooter.FightState.Fight is { } f ? StrikeValue(f, shooter) : 0,
        };
        p.Target.Kind = 0;
        p.Target.Settler = target.Id;
        p.Target.Cell = target.Cell;
        p.Target.Player = target.Player;
        target.IncomingProjectiles.Add(p);
        p.Source.Kind = 0;
        p.Source.Settler = shooter.Id;
        p.Source.Cell = shooter.Cell;
        p.Source.Player = shooter.Player;
        shooter.LastProjectile = p;
        projectiles.Add(p);
        Launched(p, shooter.Id, shooter.Player, shooter.Cell, shooter.FinePos, target.Id);
        if (miss) ClearProjectileSettler(p, target);
    }

    /// <summary>
    /// The flight ticks of a projectile: the integer distance times the f32 factor, truncated (S 0065f2cd, S 005679b5).
    /// </summary>
    public static int BowFlightTicks(int distance, float factor) => (int)(distance * factor);

    void Launched(Projectile p, EntityId source, int owner, MapPos cell, FinePos fine, EntityId target)
    {
        if (p.FlightTicks == 0) return;
        World.Emit(new ProjectileAdded(p.Id, owner, cell, fine, p.Type, source, target, p.Target.Cell, World.Tick, World.Tick + p.FlightTicks));
    }

    /// <summary>
    /// <c>ProjectileOwner::ClearSettler</c> S 00570530 through <c>MilitaryLink_UnlinkProjectileFromTargetSettler</c> S 0053cee0:
    /// the soldier forgets the projectile, the target becomes a position at the soldier's current cell.
    /// </summary>
    void ClearProjectileSettler(Projectile p, Soldier target)
    {
        target.IncomingProjectiles.Remove(p);
        if (p.Target.Settler == target.Id)
        {
            p.Target.Settler = EntityId.None;
            p.Target.Cell = target.Cell;
            p.Target.Kind = 2;
        }
    }

    /// <summary>
    /// <c>MilitaryProjectile::Update</c> S 00572fa0 per projectile in list order: <c>elapsed += 1</c>; at the flight time a
    /// soldier target takes the damage (the source's player credited) with a strike event at the source's fine cell, a building
    /// target takes the catapult hit, a position nothing; the projectile is deleted.
    /// </summary>
    void UpdateProjectiles()
    {
        for (int i = 0; i < projectiles.Count;)
        {
            var p = projectiles[i];
            p.ElapsedTicks++;
            if (p.ElapsedTicks < p.FlightTicks)
            {
                i++;
                continue;
            }
            bool hit = false;
            if (p.Target.Kind == 0 && SoldierById(p.Target.Settler) is { } victim)
            {
                int dealt = TakeDamage(victim, p.Source.Player, p.Damage);
                World.Emit(new StrikeLanded(p.Source.Settler, victim.Id, p.Source.Cell.SampleVertex, dealt));
                hit = true;
            }
            else if (p.Target.Kind == 1 && BuildingById(p.Target.Building) is { } building)
            {
                OnCatapultHit(building, p);
                hit = true;
            }
            projectiles.RemoveAt(i);
            DeleteProjectile(p);
            World.Emit(new ProjectileEnded(p.Id, hit));
        }
    }

    // the projectile's destructor: its links to the target soldier, the shooter's bow and the catapult go
    void DeleteProjectile(Projectile p)
    {
        if (SoldierById(p.Target.Settler) is { } t) t.IncomingProjectiles.Remove(p);
        if (SoldierById(p.Source.Settler) is { } s && s.LastProjectile == p) s.LastProjectile = null;
        if (BuildingById(p.Source.Building) is { } c && c.Military.Catapult.Projectile == p.Id) c.Military.Catapult.Projectile = EntityId.None;
    }
}

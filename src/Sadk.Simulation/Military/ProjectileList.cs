using Core.Game.Settlers;
using Core.Game.Village;
using Core.Game.Village.Kernels;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// The projectiles in the air (military.md §3.7), owned by <see cref="MilitarySystem"/>: <c>Bow::Shoot</c> S 0065f270, the flight
/// (<c>MilitaryProjectile::Update</c> S 00572fa0), and the links to the soldiers and buildings they fly from and at
/// (<c>ProjectileOwner::ClearSettler</c> S 00570530, <c>ClearBuilding</c> S 005704c0).
/// </summary>
public sealed class ProjectileList : MilitaryPart
{
    internal ProjectileList(MilitarySystem military) : base(military) { }

    // the sibling parts it uses
    Catapults Catapults => Military.Catapults;

    StrikeRules StrikeRules => Military.StrikeRules;

    /// <summary>
    /// The projectiles in creation order.
    /// </summary>
    internal List<Projectile> List { get; } = new();

    /// <summary>
    /// <c>ai::settlers::Bow::Shoot</c> S 0065f270: a projectile of the good's type at the target soldier, <c>flightTicks =
    /// trunc(hexDistance × cfg_setBowFlightTimeFactor)</c> (the FPU set to truncation, S 0065f2cd), the strike value as damage;
    /// a miss is unlinked from the target at once and lands as a position.
    /// </summary>
    internal void Shoot(Soldier shooter, Soldier target, bool miss)
    {
        var p = new Projectile(World.Ids.NewId())
        {
            Type = (int)(shooter.SoldierGood?.ProjectileType ?? Sadk.Engine.Content.ProjectileType.Arrow),
            FlightTicks = BowFlightTicks(HexGrid.Distance(target.Cell, shooter.Cell), GameConfig.BowFlightTimeFactor),
            Damage = shooter.FightState.Fight is { } f ? StrikeRules.StrikeValue(f, shooter) : 0,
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
        List.Add(p);
        Launched(p, shooter.Id, shooter.Player, shooter.Cell, shooter.FinePos, target.Id);
        if (miss) ClearProjectileSettler(p, target);
    }

    /// <summary>
    /// The flight ticks of a projectile: the integer distance times the f32 factor, truncated (S 0065f2cd, S 005679b5).
    /// </summary>
    public static int BowFlightTicks(int distance, float factor) => (int)(distance * factor);

    internal void Launched(Projectile p, EntityId source, int owner, MapPos cell, FinePos fine, EntityId target)
    {
        if (p.FlightTicks == 0) return;
        World.Emit(new ProjectileAdded(p.Id, owner, cell, fine, p.Type, source, target, p.Target.Cell, World.Tick, World.Tick + p.FlightTicks));
    }

    /// <summary>
    /// <c>ProjectileOwner::ClearSettler</c> S 00570530 through <c>MilitaryLink_UnlinkProjectileFromTargetSettler</c> S 0053cee0:
    /// the soldier forgets the projectile, the target becomes a position at the soldier's current cell.
    /// </summary>
    internal void ClearProjectileSettler(Projectile p, Soldier target)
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
    internal void Update()
    {
        for (int i = 0; i < List.Count;)
        {
            var p = List[i];
            p.ElapsedTicks++;
            if (p.ElapsedTicks < p.FlightTicks)
            {
                i++;
                continue;
            }
            bool hit = false;
            if (p.Target.Kind == 0 && SoldierById(p.Target.Settler) is { } victim)
            {
                int dealt = StrikeRules.TakeDamage(victim, p.Source.Player, p.Damage);
                World.Emit(new StrikeLanded(p.Source.Settler, victim.Id, p.Source.Cell.SampleVertex, dealt));
                hit = true;
            }
            else if (p.Target.Kind == 1 && BuildingById(p.Target.Building) is { } building)
            {
                Catapults.OnCatapultHit(building, p);
                hit = true;
            }
            List.RemoveAt(i);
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

    /// <summary>
    /// The projectile links of <c>Building::dtor</c> S 0055ce70: every projectile flying at the building
    /// (<c>MilitaryLink_UnlinkProjectileFromTargetBuilding</c> S 0053ce30) and the catapult's own projectile
    /// (<c>Catapult::dtor</c> S 005676d0 → S 0053cdd0, its source) lose the building: <c>ProjectileOwner::ClearBuilding</c>
    /// S 005704c0 keeps the building's anchor as the cell and makes the owner a position (kind 2); the player stays.
    /// </summary>
    internal void UnlinkBuildingProjectiles(Building b)
    {
        foreach (var p in List)
            if (p.Target.Kind == 1 && p.Target.Building == b.Id) ClearProjectileBuilding(p.Target, b);
        var c = b.Military.Catapult;
        if (c.Projectile.IsValid && List.FirstOrDefault(p => p.Id == c.Projectile) is { } own) ClearProjectileBuilding(own.Source, b);
        c.Projectile = EntityId.None;
    }

    static void ClearProjectileBuilding(ProjectileOwner o, Building b)
    {
        o.Building = EntityId.None;
        o.Cell = b.Cell;
        o.Kind = 2;
    }

    /// <summary>
    /// <c>ProjectileList::FindById</c> S 00573de0: the projectile with the id, linear; null when none.
    /// </summary>
    public Projectile? ProjectileById(EntityId id)
    {
        if (!id.IsValid) return null;
        foreach (var p in List)
            if (p.Id == id) return p;
        return null;
    }
}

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
    /// A projectile from a building at a settler (a remake addition for mods: in the original only soldiers shoot at soldiers,
    /// <c>Bow::Shoot</c> S 0065f270, and only catapults shoot from a building, at buildings): the flight as a bow's,
    /// <c>trunc(hexDistance × cfg_setBowFlightTimeFactor)</c>, the building its source as the catapult is
    /// (<c>SetSourceCatapult</c> S 00572de0: kind 1, its anchor and owner, the kill credit), the settler its target (kind 0;
    /// a soldier knows the projectile as one shot by a bow); <paramref name="damage"/> as the strike value. It lands as every
    /// projectile does (<see cref="Update"/>): a soldier takes the damage (<see cref="StrikeRules.TakeDamage"/>), another
    /// settler, which has no life points, is killed (<see cref="StrikeRules.HitSettler"/>); a target gone lands as nothing.
    /// </summary>
    public Projectile ShootAt(Building source, Settler target, int damage, Sadk.Engine.Content.ProjectileType type)
    {
        var p = new Projectile(World.Ids.NewId())
        {
            Type = (int)type,
            FlightTicks = BowFlightTicks(HexGrid.Distance(target.Cell, source.Cell), GameConfig.BowFlightTimeFactor),
            Damage = damage,
        };
        p.Target.Kind = 0;
        p.Target.Settler = target.Id;
        p.Target.Cell = target.Cell;
        p.Target.Player = target.Owner;
        if (target is Soldier soldier) soldier.IncomingProjectiles.Add(p);
        p.Source.Kind = 1;
        p.Source.Building = source.Id;
        p.Source.Cell = source.Cell;
        p.Source.Player = source.Owner;
        List.Add(p);
        Launched(p, source.Id, source.Owner, source.Cell, source.FinePos, target.Id);
        return p;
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
        RemoveReference(target.IncomingProjectiles, p);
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
            else if (p.Target.Kind == 0 && SettlerById(p.Target.Settler) is { } settler)
            {
                // a settler without life points (ShootAt; the original's projectiles fly only at soldiers)
                int dealt = StrikeRules.HitSettler(settler, p.Source.Player, p.Damage);
                World.Emit(new StrikeLanded(p.Source.Settler, settler.Id, p.Source.Cell.SampleVertex, dealt));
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

    Settler? SettlerById(EntityId id) => id.IsValid && World.TryGetSystem<SettlerSystem>(out var s) ? s.ById(id) : null;

    // the projectile's destructor (MilitaryProjectile::Destruct S 00572ca0): its links to the target soldier or building, the
    // shooter's bow and the catapult go
    void DeleteProjectile(Projectile p)
    {
        if (p.Target.Kind == 0 && SoldierById(p.Target.Settler) is { } t) RemoveReference(t.IncomingProjectiles, p);
        else if (p.Target.Kind == 1 && BuildingById(p.Target.Building) is { } target) RemoveReference(target.IncomingProjectiles, p.Id);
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
        b.IncomingProjectiles.Clear();
        var c = b.Military.Catapult;
        if (c.Projectile.IsValid && List.FirstOrDefault(p => p.Id == c.Projectile) is { } own) ClearProjectileBuilding(own.Source, b);
        c.Projectile = EntityId.None;
    }

    /// <summary>
    /// <c>NLogic::ReferencesProjectile::Remove</c> S 0053dff0, a soldier's (+0x1f4) or a building's (+0x110) list of the
    /// projectiles flying at it: the first match erased by moving the last entry into its place; nothing when absent.
    /// </summary>
    public static void RemoveReference<T>(List<T> references, T projectile)
    {
        int i = references.IndexOf(projectile);
        if (i < 0) return;
        references[i] = references[^1];
        references.RemoveAt(references.Count - 1);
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

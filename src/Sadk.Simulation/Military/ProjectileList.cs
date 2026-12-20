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
    public void Shoot(Soldier shooter, Soldier target, bool miss)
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
    /// A projectile from a building at a cell that lands with a mod's end (<see cref="IProjectileEnd"/>, a remake addition): the
    /// flight as a bow's (<c>trunc(hexDistance × cfg_setBowFlightTimeFactor)</c>), the building its source as the catapult is
    /// (kind 1, its anchor and owner, the kill credit), the target the cell with the end's id as its kind and no player;
    /// <paramref name="damage"/> is the end's to read. At its flight time the end lands it.
    /// </summary>
    /// <exception cref="ArgumentException">no end of the match has the name</exception>
    public Projectile ShootAt(Building source, MapPos cell, int damage, Sadk.Engine.Content.ProjectileType type, string end)
    {
        var p = FromBuilding(source, cell, damage, type, ModEndKind(end));
        List.Add(p);
        Launched(p, source.Id, source.Owner, source.Cell, source.FinePos, EntityId.None);
        return p;
    }

    /// <summary>
    /// A projectile from a building at a settler that lands with a mod's end (<see cref="IProjectileEnd"/>, a remake addition):
    /// the flight and the source as <see cref="ShootAt(Building, MapPos, int, Sadk.Engine.Content.ProjectileType, string)"/>;
    /// the target the settler with its cell and owner and the end's id as its kind. A soldier knows the projectile as one flying
    /// at it (its incoming projectiles, as a bow's shot); when it dies first, the projectile keeps its end and lands at the cell
    /// where the soldier was, without a settler (<see cref="ClearProjectileSettler"/>); another settler that is gone by then is
    /// the end's to find gone. At its flight time the end lands it; the end's <see cref="IProjectileEnd.Unlink"/> lets the
    /// target forget it (<see cref="UnlinkTarget"/>, the default of <see cref="ProjectileEndKind"/>).
    /// </summary>
    /// <exception cref="ArgumentException">no end of the match has the name, or it is one of the base game's</exception>
    public Projectile ShootAt(Building source, Settler target, int damage, Sadk.Engine.Content.ProjectileType type, string end)
    {
        var p = FromBuilding(source, target.Cell, damage, type, ModEndKind(end));
        p.Target.Settler = target.Id;
        p.Target.Player = target.Owner;
        if (target is Soldier soldier) soldier.IncomingProjectiles.Add(p);
        List.Add(p);
        Launched(p, source.Id, source.Owner, source.Cell, source.FinePos, target.Id);
        return p;
    }

    /// <summary>
    /// A projectile from a building at a building that lands with a mod's end (<see cref="IProjectileEnd"/>, a remake addition):
    /// the flight and the source as <see cref="ShootAt(Building, MapPos, int, Sadk.Engine.Content.ProjectileType, string)"/>;
    /// the target the building with its anchor and owner and the end's id as its kind, linked as a catapult's stone is
    /// (<c>MilitaryLink_LinkProjectileToTargetBuilding</c> S 0053ce00: the building's incoming projectiles). When the building
    /// goes first, the projectile keeps its end and lands at the building's anchor without a building
    /// (<see cref="UnlinkBuildingProjectiles"/>). At its flight time the end lands it; the end's
    /// <see cref="IProjectileEnd.Unlink"/> lets the target forget it (<see cref="UnlinkTarget"/>, the default of
    /// <see cref="ProjectileEndKind"/>).
    /// </summary>
    /// <exception cref="ArgumentException">no end of the match has the name, or it is one of the base game's</exception>
    public Projectile ShootAt(Building source, Building target, int damage, Sadk.Engine.Content.ProjectileType type, string end)
    {
        var p = FromBuilding(source, target.Cell, damage, type, ModEndKind(end));
        p.Target.Building = target.Id;
        p.Target.Player = target.Owner;
        target.IncomingProjectiles.Add(p.Id);
        List.Add(p);
        Launched(p, source.Id, source.Owner, source.Cell, source.FinePos, target.Id);
        return p;
    }

    // a mod's end by its name: the base game's ends have shots of their own (Shoot, ShootAt, the catapult's)
    int ModEndKind(string end)
    {
        int kind = Military.ProjectileEndId(end) ?? throw new ArgumentException($"no projectile end is named {end}", nameof(end));
        if (kind < ProjectileEnds.BaseCount) throw new ArgumentException($"{end} is a projectile end of the base game", nameof(end));
        return kind;
    }

    // a projectile from a building at a cell with the end's kind, the flight a bow's, the building its source as the
    // catapult's is (kind 1, its anchor and owner, the kill credit); no player at the target
    Projectile FromBuilding(Building source, MapPos cell, int damage, Sadk.Engine.Content.ProjectileType type, int kind)
    {
        var p = new Projectile(World.Ids.NewId())
        {
            Type = (int)type,
            FlightTicks = BowFlightTicks(HexGrid.Distance(cell, source.Cell), GameConfig.BowFlightTimeFactor),
            Damage = damage,
        };
        p.Target.Kind = kind;
        p.Target.Cell = cell;
        p.Source.Kind = 1;
        p.Source.Building = source.Id;
        p.Source.Cell = source.Cell;
        p.Source.Player = source.Owner;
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
    /// the soldier forgets the projectile, the target becomes a position at the soldier's current cell. A projectile of a mod's
    /// end keeps its end (a remake addition): it lands at that cell without a settler.
    /// [decision: closed — one side of the projectile's target link, under the miss and the target's death]
    /// </summary>
    internal void ClearProjectileSettler(Projectile p, Soldier target)
    {
        RemoveReference(target.IncomingProjectiles, p);
        if (p.Target.Settler == target.Id)
        {
            p.Target.Settler = EntityId.None;
            p.Target.Cell = target.Cell;
            if (p.Target.Kind < ProjectileEnds.BaseCount) p.Target.Kind = 2;
        }
    }

    /// <summary>
    /// <c>MilitaryProjectile::Update</c> S 00572fa0 per projectile in list order: <c>elapsed += 1</c>; at the flight time its
    /// target's end lands it (<see cref="IProjectileEnd"/>: the original's kind 0 a soldier takes the damage, the source's player
    /// credited, with a strike event at the source's fine cell; kind 1 a building takes the catapult hit; else a position,
    /// nothing); the projectile is deleted.
    /// [decision: closed — a step of the military's tick; a projectile's landing is its end's (military.projectileEnd)]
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
            bool hit = Military.ProjectileEndOf(p.Target.Kind).Land(Military, p);
            List.RemoveAt(i);
            DeleteProjectile(p);
            World.Emit(new ProjectileEnded(p.Id, hit));
        }
    }

    /// <summary>
    /// The landing of the settler end (<see cref="CoreGameSettlerEnd"/>, kind 0, S 00572fa0): a soldier target takes the damage
    /// (the source's player credited), another settler, which has no life points, is killed (<see cref="ShootAt(Building,
    /// Settler, int, Sadk.Engine.Content.ProjectileType)"/>; the original's projectiles fly only at soldiers), each with a strike
    /// event at the source's fine cell; a target gone lands as nothing.
    /// </summary>
    public bool LandOnSettler(Projectile p)
    {
        if (SoldierById(p.Target.Settler) is { } victim)
        {
            int dealt = StrikeRules.TakeDamage(victim, p.Source.Player, p.Damage, p.Source.Settler);
            World.Emit(new StrikeLanded(p.Source.Settler, victim.Id, p.Source.Cell.SampleVertex, dealt));
            return true;
        }
        if (SettlerById(p.Target.Settler) is { } settler)
        {
            int dealt = StrikeRules.HitSettler(settler, p.Source.Player, p.Damage, p.Source.Settler);
            World.Emit(new StrikeLanded(p.Source.Settler, settler.Id, p.Source.Cell.SampleVertex, dealt));
            return true;
        }
        return false;
    }

    /// <summary>
    /// The landing of the building end (<see cref="CoreGameBuildingEnd"/>, kind 1, S 00572fa0): the building takes the
    /// catapult's hit (<see cref="Catapults.OnCatapultHit"/>); a building gone lands as nothing.
    /// </summary>
    public bool LandOnBuilding(Projectile p)
    {
        if (BuildingById(p.Target.Building) is not { } building) return false;
        Catapults.OnCatapultHit(building, p);
        return true;
    }

    /// <summary>
    /// The settler end's link (<c>MilitaryProjectile::Destruct</c> S 00572ca0): the target soldier forgets the projectile.
    /// </summary>
    public void UnlinkTargetSettler(Projectile p)
    {
        if (SoldierById(p.Target.Settler) is { } t) RemoveReference(t.IncomingProjectiles, p);
    }

    /// <summary>
    /// The building end's link (S 00572ca0): the target building forgets the projectile.
    /// </summary>
    public void UnlinkTargetBuilding(Projectile p)
    {
        if (BuildingById(p.Target.Building) is { } target) RemoveReference(target.IncomingProjectiles, p.Id);
    }

    /// <summary>
    /// The links at the target of a projectile a mod's end flies (the default of <see cref="ProjectileEndKind.Unlink"/>): the
    /// target soldier and the target building forget it (<see cref="UnlinkTargetSettler"/>, <see cref="UnlinkTargetBuilding"/>);
    /// nothing for a cell.
    /// </summary>
    public void UnlinkTarget(Projectile p)
    {
        UnlinkTargetSettler(p);
        UnlinkTargetBuilding(p);
    }

    Settler? SettlerById(EntityId id) => id.IsValid && World.TryGetSystem<SettlerSystem>(out var s) ? s.ById(id) : null;

    // the projectile's destructor (MilitaryProjectile::Destruct S 00572ca0): its link at the target (its end's), the shooter's
    // bow and the catapult go
    // [decision: closed — a step of the projectiles' pass, after a projectile landed]
    void DeleteProjectile(Projectile p)
    {
        Military.ProjectileEndOf(p.Target.Kind).Unlink(Military, p);
        if (SoldierById(p.Source.Settler) is { } s && s.LastProjectile == p) s.LastProjectile = null;
        if (BuildingById(p.Source.Building) is { } c && c.Military.Catapult.Projectile == p.Id) c.Military.Catapult.Projectile = EntityId.None;
    }

    /// <summary>
    /// The projectile links of <c>Building::dtor</c> S 0055ce70: every projectile flying at the building
    /// (<c>MilitaryLink_UnlinkProjectileFromTargetBuilding</c> S 0053ce30) and the catapult's own projectile
    /// (<c>Catapult::dtor</c> S 005676d0 → S 0053cdd0, its source) lose the building: <c>ProjectileOwner::ClearBuilding</c>
    /// S 005704c0 keeps the building's anchor as the cell and makes the owner a position (kind 2); the player stays. A projectile
    /// of a mod's end flying at the building (<see cref="ShootAt(Building, Building, int, Sadk.Engine.Content.ProjectileType,
    /// string)"/>) keeps its end, a remake addition: it lands at the anchor without a building.
    /// [decision: closed — a step of the building's removal (RemoveBuilding, open)]
    /// </summary>
    internal void UnlinkBuildingProjectiles(Building b)
    {
        foreach (var p in List)
        {
            if (p.Target.Kind == 1 && p.Target.Building == b.Id) ClearProjectileBuilding(p.Target, b);
            else if (p.Target.Kind >= ProjectileEnds.BaseCount && p.Target.Building == b.Id)
            {
                p.Target.Building = EntityId.None;
                p.Target.Cell = b.Cell;
            }
        }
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

using Core.Game.Map;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// Step 13: the field military (<c>NMilitary::System</c>, 0x20, <c>GameSystem+0x40</c>, S 00570260; military.md). It owns the
/// fights and the fight groups (<see cref="FightController"/>, with the assignment pass <see cref="FightAssigner"/> and the cell
/// searches <see cref="FightCellSearch"/>), the strikes (<see cref="StrikeRules"/>), the projectiles (<see cref="ProjectileList"/>),
/// the catapults (<see cref="Catapults"/>), the garrisons (<see cref="Garrisons"/>, <see cref="EnemyDistances"/>,
/// <see cref="GarrisonAllocation"/>), the attacks (<see cref="AttackDispatch"/>) and the soldiers' states
/// (<see cref="SoldierJobs"/>, called from the settler step as its <see cref="ISoldierJobs"/>); the per-building upkeep is called
/// from the village step. The system keeps the tick order, the save sections and the seams. <c>Update</c> S 0056ffb0, in this
/// order (military.md §4):
/// <list type="number">
/// <item><description>the enemy distances, every 11th update (<see cref="EnemyDistances.Countdown"/>, S 00574e40);</description></item>
/// <item><description>the garrison allocation, every 21st update (<see cref="GarrisonAllocation.Countdown"/>, S 00574a00);</description></item>
/// <item><description>the projectiles in list order, the finished ones deleted;</description></item>
/// <item><description>the fight groups: those with an invalid target or no member deleted (S 005744c0);</description></item>
/// <item><description>the fights in creation order: updated, then deleted when inactive.</description></item>
/// </list>
/// </summary>
[ModApi]
[SimSystem("core.game.military", After = "core.game.doodads")]
public sealed partial class MilitarySystem : SimSystem, ISoldierJobs, IEntityProvider, IFightListView, IAttackQueries, IMilitaryQueries
{
    MilitaryConfigDef? config;
    GameConfigDef? gameConfig;

    public MilitarySystem()
    {
        FightController = new FightController(this);
        FightAssigner = new FightAssigner(this);
        FightCellSearch = new FightCellSearch(this);
        StrikeRules = new StrikeRules(this);
        ProjectileList = new ProjectileList(this);
        Catapults = new Catapults(this);
        Garrisons = new Garrisons(this);
        EnemyDistances = new EnemyDistances(this);
        GarrisonAllocation = new GarrisonAllocation(this);
        AttackDispatch = new AttackDispatch(this);
        SoldierJobs = new SoldierJobs(this);
    }

    /// <summary>
    /// The fights and the fight groups.
    /// </summary>
    public FightController FightController { get; }

    /// <summary>
    /// The assignment pass of the fights.
    /// </summary>
    public FightAssigner FightAssigner { get; }

    /// <summary>
    /// The cell searches and the gathering positions of the fights.
    /// </summary>
    public FightCellSearch FightCellSearch { get; }

    /// <summary>
    /// The strikes and the combat formulas.
    /// </summary>
    public StrikeRules StrikeRules { get; }

    /// <summary>
    /// The projectiles in the air.
    /// </summary>
    public ProjectileList ProjectileList { get; }

    /// <summary>
    /// The catapults' targets, aim, rotation and shot.
    /// </summary>
    public Catapults Catapults { get; }

    /// <summary>
    /// The garrisons of the military buildings and their upkeep.
    /// </summary>
    public Garrisons Garrisons { get; }

    /// <summary>
    /// <c>NMilitary::Distances</c>.
    /// </summary>
    public EnemyDistances EnemyDistances { get; }

    /// <summary>
    /// <c>NMilitary::Allocation</c>.
    /// </summary>
    public GarrisonAllocation GarrisonAllocation { get; }

    /// <summary>
    /// <c>NMilitary::Attack</c>.
    /// </summary>
    public AttackDispatch AttackDispatch { get; }

    /// <summary>
    /// The soldiers' states.
    /// </summary>
    public SoldierJobs SoldierJobs { get; }

    /// <summary>
    /// <c>+0x04</c>: set by <c>Init</c> S 0056ff50 at the game start, read by no rule.
    /// </summary>
    public bool Initialised { get; private set; }

    /// <summary>
    /// The soldier states of <c>Soldier::Update</c> (settlers-jobs.md §2.4 numbering).
    /// </summary>
    public static class States
    {
        public const int Created = 1, Entered = 2, GoingHome = 3, ToBuilding = 4, LeaveToFight = 7, InBuilding = 0x0c, ToTargetFlag = 0x0d,
            WalkingHome = 0x0e, WaitingToLeave = 0x0f, LeavingSupplier = 0x11, GoHome = 0x21, ShipArrived = 0x26, EnteredFight = 0x28,
            Decide = 0x29, WalkToCell = 0x2a, AtCell = 0x2b, StepToSlot = 0x2c, LeavingFight = 0x2d, Fighting = 0x2e, BackToGrid = 0x2f,
            Striking = 0x30, HomeToShip = 0x31, HomeAboard = 0x32, FightAboard = 0x33, FightToShip = 0x34, FightAtShip = 0x37;
    }

    /// <summary>
    /// The cinematic flag (<c>GameSystem+0xec</c>, S 00782b60 / S 00782bb0) through the sacrifices' seam
    /// (<see cref="IMilitarySacrifices"/>); false without one.
    /// </summary>
    [ModApi]
    public bool CinematicActive => Sacrifices?.CinematicActive ?? false;

    /// <summary>
    /// The projectiles in creation order.
    /// </summary>
    public IReadOnlyList<Projectile> Projectiles => ProjectileList.List;

    /// <summary>
    /// The fights in creation order.
    /// </summary>
    public IReadOnlyList<Fight> Fights => FightController.List;

    /// <summary>
    /// The fight groups in creation order.
    /// </summary>
    public IReadOnlyList<FightGroup> Groups => FightController.GroupList;

    /// <summary>
    /// The registry's military configuration (<c>mi_*</c>); its constructor defaults without one.
    /// </summary>
    public MilitaryConfigDef Config => config ??= World.Config<MilitaryConfigDef>(BaseKinds.MilitaryConfigKey) ?? new MilitaryConfigDef();

    /// <summary>
    /// The registry's game configuration (<c>cfg_*</c>).
    /// </summary>
    public GameConfigDef GameConfig => gameConfig ??= World.Config<GameConfigDef>(BaseKinds.GameConfigKey) ?? new GameConfigDef();

    internal VillageSystem Village => World.System<VillageSystem>();

    internal MapSystem Map => World.System<MapSystem>();

    internal PlayerTable Players => World.System<PlayerTable>();

    /// <summary>
    /// A soldier by id, null when it is gone or no soldier.
    /// </summary>
    public Soldier? SoldierById(EntityId id) => id.IsValid && World.TryGetSystem<SettlerSystem>(out var s) ? s.ById(id) as Soldier : null;

    internal Building? BuildingById(EntityId id) => id.IsValid && World.TryGetSystem<VillageSystem>(out var v) ? v.ById(id) : null;

    public override void Start(MatchSetup setup)
    {
        Initialised = true;
        ResolveSeams();
        _ = KindTable;
        // the constructors' countdowns (S 00574e40: 10, S 00574a00: 0x14) are the periods of the data
        EnemyDistances.Countdown = Config.Limits.EnemyDistancePeriod;
        GarrisonAllocation.Countdown = Config.Limits.GarrisonAllocationPeriod;
    }

    // ── the soldier kinds ─────────────────────────────────────────────────────────────────────────────────────────────

    SoldierKind[]? kinds;
    int[]? meleeKinds, targetOrder;

    /// <summary>
    /// The world's soldier kinds (<see cref="ISoldierKind"/>, docs/remake/mods.md §14.6), in the order of their numbers: a kind's
    /// number is its place here and in every per-kind array of the match. Resolved once per world, when the military starts.
    /// </summary>
    public IReadOnlyList<SoldierKind> Kinds => KindTable;

    internal SoldierKind[] KindTable => kinds ??= SoldierKind.Resolve(World.Named, World.Registry);

    IProjectileEnd[]? projectileEnds;
    Dictionary<string, int>? projectileEndIds;

    /// <summary>
    /// The world's projectile ends (<see cref="IProjectileEnd"/>, docs/remake/mods.md §14.6), in the order of their ids: the base
    /// game's three (the original's target kinds 0..2), then a mod's. Resolved once per world.
    /// </summary>
    public IReadOnlyList<IProjectileEnd> ProjectileEnds => projectileEnds ??= Core.Game.Military.ProjectileEnds.Resolve(World.Named);

    /// <summary>
    /// The end a projectile's target kind names; a kind no end has lands as a position (the original's <c>else</c>,
    /// S 00572fa0).
    /// </summary>
    public IProjectileEnd ProjectileEndOf(int kind)
    {
        var ends = projectileEnds ??= Core.Game.Military.ProjectileEnds.Resolve(World.Named);
        if (kind >= 0 && kind < Core.Game.Military.ProjectileEnds.BaseCount) return ends[kind];
        foreach (var e in ends)
            if (e.Id == kind) return e;
        return ends[2];
    }

    /// <summary>
    /// The id of the end registered under the name, or null.
    /// </summary>
    public int? ProjectileEndId(string name)
    {
        if (projectileEndIds is null)
        {
            var ids = new Dictionary<string, int>();
            if (World.Named.Registry(ProjectileEndNames.Registry) is { } registry)
                foreach (var e in registry.Entries)
                    if (World.Named.TryGet<IProjectileEnd>(ProjectileEndNames.Registry, e.Name, out var end)) ids[e.Name] = end.Id;
            projectileEndIds = ids;
        }
        return projectileEndIds.TryGetValue(name, out int id) ? id : null;
    }

    /// <summary>
    /// The number of soldier kinds of the match (2 with the base game alone).
    /// </summary>
    public int KindCount => KindTable.Length;

    /// <summary>
    /// The kind with the number, null for a number no kind has.
    /// </summary>
    public SoldierKind? KindOf(int kind)
    {
        var table = KindTable;
        return (uint)kind < (uint)table.Length ? table[kind] : null;
    }

    /// <summary>
    /// Whether the kind with the number fights at close quarters (not <see cref="ISoldierKind.Ranged"/>); false for a number no
    /// kind has.
    /// </summary>
    public bool IsMeleeKind(int kind) => KindOf(kind) is { Ranged: false };

    /// <summary>
    /// The numbers of the kinds that fight at close quarters, ascending (the original's sword alone).
    /// </summary>
    public IReadOnlyList<int> MeleeKinds => MeleeKindTable;

    int[] MeleeKindTable => meleeKinds ??= Array.ConvertAll(Array.FindAll(KindTable, k => !k.Ranged), k => k.Id);

    /// <summary>
    /// The order in which a side looks for the enemy's soldiers to fight (<c>FightAssigner::Update</c> S 00577ec0: the sword,
    /// else the bow): the kinds that fight at close quarters by their numbers, then those that shoot.
    /// </summary>
    public IReadOnlyList<int> TargetOrder => TargetOrderTable;

    int[] TargetOrderTable => targetOrder ??= MeleeKindTable.Concat(Array.ConvertAll(Array.FindAll(KindTable, k => k.Ranged), k => k.Id)).ToArray();

    /// <summary>
    /// Whether a side has no current soldier of a kind that fights at close quarters (the original's <c>countByKind[0] == 0</c>,
    /// S 00577210, S 005715a0).
    /// </summary>
    public bool HasNoMelee(FightSoldierList side)
    {
        foreach (int kind in MeleeKindTable)
            if (side.CountByKind[kind] != 0) return false;
        return true;
    }

    /// <summary>
    /// The kind a side fights of <paramref name="enemy"/> (S 00577ec0: the enemy's swords, else its bows): the first kind of
    /// <see cref="TargetOrder"/> the enemy has current soldiers of, else the last.
    /// </summary>
    public int TargetKindAgainst(FightSoldierList enemy)
    {
        var order = TargetOrderTable;
        for (int i = 0; i < order.Length - 1; i++)
            if (enemy.CountByKind[order[i]] != 0) return order[i];
        return order[^1];
    }

    /// <summary>
    /// <c>NMilitary::System::Update</c> S 0056ffb0.
    /// </summary>
    public override void Update()
    {
        EnemyDistances.Update();
        GarrisonAllocation.Update();
        ProjectileList.Update();
        FightController.RemoveDeadGroups();
        FightController.UpdateFights();
    }

    // ── the village's and the queries' side ────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The village removes a building (<c>Military::dtor</c>): the fight's target released
    /// (<see cref="FightController.ReleaseTargetBuilding"/>), the exchange slots cleared, the garrison released
    /// (<c>Soldiers::ReleaseAll</c>), the attacker and defender links ended; the projectiles flying at it and the catapult's own
    /// lose it (<see cref="ProjectileList.UnlinkBuildingProjectiles"/>). Returns the soldiers that attacked it, for a transfer.
    /// </summary>
    public List<EntityId> BuildingRemoved(Building b)
    {
        if (FightController.FightOf(b) is { } f) FightController.ReleaseTargetBuilding(f, b);
        for (int slot = 0; slot < 3; slot++) Garrisons.ClearSlot(b, slot);
        // [TODO] S 005665f0: under batch editing Soldiers::ReleaseAll removes the garrison soldiers (NSettlers::System::RemoveSettler)
        // instead of unlinking them
        foreach (var id in b.Military.Garrison.ToArray())
            if (SoldierById(id) is { } s) Garrisons.UnlinkSoldier(b, s);
        b.Military.Garrison.Clear();
        var attackers = b.Military.Attackers.ToList();
        foreach (var id in attackers)
            if (SoldierById(id) is { } a && a.FightState.AttackedBuilding == b.Id) a.FightState.AttackedBuilding = EntityId.None;
        foreach (var id in b.Military.Defenders)
            if (SoldierById(id) is { } d && d.FightState.DefendedBuilding == b.Id) d.FightState.DefendedBuilding = EntityId.None;
        b.Military.Attackers.Clear();
        b.Military.Defenders.Clear();
        b.Fight = EntityId.None;
        ProjectileList.UnlinkBuildingProjectiles(b);
        return attackers;
    }

    /// <inheritdoc cref="ProjectileList.ShootAt(Village.Building, Settlers.Settler, int, Sadk.Engine.Content.ProjectileType)"/>
    public Projectile ShootAt(Building source, Settler target, int damage, ProjectileType type) => ProjectileList.ShootAt(source, target, damage, type);

    /// <inheritdoc cref="Garrisons.IsPresentInBuilding"/>
    public bool IsPresentInBuilding(Soldier s, bool ignoreFight) => Garrisons.IsPresentInBuilding(s, ignoreFight);

    /// <inheritdoc cref="Garrisons.LevelOf"/>
    public int LevelOf(Soldier s) => Garrisons.LevelOf(s);

    /// <inheritdoc cref="FightController.IsPlayerInvolved"/>
    public bool IsPlayerInvolved(int player) => FightController.IsPlayerInvolved(player);

    /// <summary>
    /// <c>FightList::IsPlayerAttackingPlayer</c> S 005738c0: a fight, in creation order, whose attacker (+0x18) is
    /// <paramref name="attacker"/> and whose attacked player (+0x1c) is <paramref name="attacked"/>.
    /// </summary>
    public bool IsPlayerAttacking(int attacker, int attacked)
    {
        foreach (var f in Fights)
            if (f.AttackerPlayer == attacker && f.DefenderPlayer == attacked) return true;
        return false;
    }

    /// <inheritdoc cref="AttackDispatch.Availability(int, EntityId)"/>
    public int Availability(int player, EntityId target) => AttackDispatch.Availability(player, target);

    /// <inheritdoc cref="AttackDispatch.MinAttackerFraction(int, EntityId)"/>
    public float MinAttackerFraction(int player, EntityId target) => AttackDispatch.MinAttackerFraction(player, target);

    /// <inheritdoc cref="AttackDispatch.CountAttackersByKind(int, EntityId, float, bool)"/>
    public (int Sword, int Bow) CountAttackersByKind(int player, EntityId target, float scale, bool checkAvailability) =>
        AttackDispatch.CountAttackersByKind(player, target, scale, checkAvailability);

    int IAttackQueries.AvailableAttackers(EntityId target, EntityId building) =>
        BuildingById(target) is { } t && BuildingById(building) is { } b ? (int)AttackDispatch.AvailableAttackers(t, b, false) : 0;

    int IMilitaryQueries.ToggleSoldierKindBlockReason(EntityId building) =>
        BuildingById(building) is { } b ? Garrisons.ToggleSoldierKindBlockReason(b) : -1;

    bool IMilitaryQueries.IsOccupied(EntityId building) => BuildingById(building) is { } b && Village.IsOccupied(b);

    // ── the settler step's side (ISoldierJobs) ─────────────────────────────────────────────────────────────────────────

    bool ISoldierJobs.HasLinks(Soldier soldier) => SoldierJobs.HasLinks(soldier);

    bool ISoldierJobs.TryCompleteOrderAtCurrentPos(Soldier soldier) => SoldierJobs.TryCompleteOrderAtCurrentPos(soldier);

    void ISoldierJobs.Explore(Soldier soldier, MapPos previousCell) => SoldierJobs.Explore(soldier, previousCell);

    void ISoldierJobs.UpdateRegeneration(Soldier soldier) => SoldierJobs.UpdateRegeneration(soldier);

    void ISoldierJobs.Update(Soldier soldier) => SoldierJobs.Update(soldier);

    void ISoldierJobs.ReleaseHomeAndProjectiles(Soldier soldier) => SoldierJobs.ReleaseHomeAndProjectiles(soldier);

    void ISoldierJobs.ReleaseLinks(Soldier soldier) => SoldierJobs.ReleaseLinks(soldier);

    void ISoldierJobs.Destroyed(Soldier soldier) => SoldierJobs.Destroyed(soldier);

    // ── entities ───────────────────────────────────────────────────────────────────────────────────────────────────────

    public bool TryGetEntity(EntityId id, out object entity)
    {
        foreach (var f in Fights)
            if (f.Id == id)
            {
                entity = f;
                return true;
            }
        entity = null!;
        return false;
    }

    public void Query(EntityKind kind, GridRect cells, ICollection<EntityId> into)
    {
        if (kind != EntityKind.Fight) return;
        foreach (var f in Fights)
            if (cells.Contains(f.TargetCell)) into.Add(f.Id);
    }

}

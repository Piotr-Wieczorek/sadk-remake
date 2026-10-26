using Core.Game.Map;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// Step 13: the field military (<c>NMilitary::System</c>, 0x20, <c>GameSystem+0x40</c>, S 00570260; military.md). It owns the
/// fights, the fight groups and the projectiles, runs the soldiers' states (<see cref="ISoldierJobs"/>, called from the settler
/// step), the per-building upkeep (called from the village step) and the passes of its own step. <c>Update</c> S 0056ffb0, in
/// this order (military.md §4):
/// <list type="number">
/// <item><description>the enemy distances, every 11th update (<see cref="DistancesCountdown"/>, S 00574e40);</description></item>
/// <item><description>the garrison allocation, every 21st update (<see cref="AllocationCountdown"/>, S 00574a00);</description></item>
/// <item><description>the projectiles in list order, the finished ones deleted;</description></item>
/// <item><description>the fight groups: those with an invalid target or no member deleted (S 005744c0);</description></item>
/// <item><description>the fights in creation order: updated, then deleted when inactive.</description></item>
/// </list>
/// </summary>
[SimSystem("core.game.military", After = "core.game.doodads")]
public sealed partial class MilitarySystem : SimSystem, ISoldierJobs, IEntityProvider, IFightListView
{
    readonly List<Projectile> projectiles = new();
    readonly List<Fight> fights = new();
    readonly List<FightGroup> groups = new();
    MilitaryConfigDef? config;
    GameConfigDef? gameConfig;

    /// <summary>
    /// <c>+0x04</c>: set by <c>Init</c> S 0056ff50 at the game start, read by no rule.
    /// </summary>
    public bool Initialised { get; private set; }

    /// <summary>
    /// <c>Distances+4</c>: 10 from the constructor; a pass runs when it is 0, then it is 10 again (S 00574e40).
    /// </summary>
    public int DistancesCountdown { get; private set; } = DistancesPeriod;

    /// <summary>
    /// <c>Allocation+4</c>: 20 from the constructor; a pass runs when it is 0, then it is 20 again (S 00574a00).
    /// </summary>
    public int AllocationCountdown { get; private set; } = AllocationPeriod;

    /// <summary>
    /// The distances' countdown reset (S 00574e40).
    /// </summary>
    public const int DistancesPeriod = 10;

    /// <summary>
    /// The allocation's countdown reset (S 00574a00: <c>0x14</c>).
    /// </summary>
    public const int AllocationPeriod = 20;

    /// <summary>
    /// The cinematic flag (<c>GameSystem+0xec</c>, S 00782b60 / S 00782bb0) through the sacrifices' seam
    /// (<see cref="IMilitarySacrifices"/>); false without one.
    /// </summary>
    public bool CinematicActive => Sacrifices?.CinematicActive ?? false;

    /// <summary>
    /// The projectiles in creation order.
    /// </summary>
    public IReadOnlyList<Projectile> Projectiles => projectiles;

    /// <summary>
    /// The fights in creation order.
    /// </summary>
    public IReadOnlyList<Fight> Fights => fights;

    /// <summary>
    /// <c>FightList::IsPlayerInvolved</c> S 00573ad0, over the fights in list order: the player is a fight's attacker, or the owner
    /// of its target building while the target reference is valid, or the owner of the first soldier of its second side
    /// (<c>+0x7c</c>, the defenders). Reads only.
    /// </summary>
    public bool IsPlayerInvolved(int player)
    {
        foreach (var f in fights)
        {
            if (f.AttackerPlayer == player) return true;
            if (f.Target.IsValid && World.TryGet<IBuildingView>(f.Target, out var target) && target.Owner == player) return true;
            if (f.Sides[1].Soldiers.Count > 0 && World.TryGet<IEntityView>(f.Sides[1].Soldiers[0], out var soldier) && soldier.Owner == player)
                return true;
        }
        return false;
    }

    /// <summary>
    /// The fight groups in creation order.
    /// </summary>
    public IReadOnlyList<FightGroup> Groups => groups;

    /// <summary>
    /// The registry's military configuration (<c>mi_*</c>); its constructor defaults without one.
    /// </summary>
    public MilitaryConfigDef Config => config ??= World.Registry is { } r && r.TryGet(BaseKinds.Config, BaseKinds.MilitaryConfigKey, out var e)
        && e.Definition is MilitaryConfigDef c ? c : new MilitaryConfigDef();

    /// <summary>
    /// The registry's game configuration (<c>cfg_*</c>).
    /// </summary>
    public GameConfigDef GameConfig => gameConfig ??= World.Registry is { } r && r.TryGet(BaseKinds.Config, BaseKinds.GameConfigKey, out var e)
        && e.Definition is GameConfigDef c ? c : new GameConfigDef();

    VillageSystem Village => World.System<VillageSystem>();

    MapSystem Map => World.System<MapSystem>();

    PlayerTable Players => World.System<PlayerTable>();

    /// <summary>
    /// A soldier by id, null when it is gone or no soldier.
    /// </summary>
    public Soldier? SoldierById(EntityId id) => id.IsValid && World.TryGetSystem<SettlerSystem>(out var s) ? s.ById(id) as Soldier : null;

    Building? BuildingById(EntityId id) => id.IsValid && World.TryGetSystem<VillageSystem>(out var v) ? v.ById(id) : null;

    public override void Start(MatchSetup setup)
    {
        Initialised = true;
        ResolveSeams();
    }

    /// <summary>
    /// <c>NMilitary::System::Update</c> S 0056ffb0.
    /// </summary>
    public override void Update()
    {
        UpdateDistances();
        UpdateAllocation();
        UpdateProjectiles();
        RemoveDeadGroups();
        for (int i = 0; i < fights.Count;)
        {
            var f = fights[i];
            UpdateFight(f);
            if (!f.IsActive(this))
            {
                DeleteFight(f);
                continue;
            }
            i++;
        }
    }

    /// <summary>
    /// <c>FightGroupList::Update</c> S 005744c0: groups whose target is gone or that have no member are deleted.
    /// </summary>
    void RemoveDeadGroups()
    {
        for (int i = 0; i < groups.Count;)
        {
            var g = groups[i];
            if (SoldierById(g.Target) is null || g.Members.Count == 0)
            {
                DeleteGroup(g);
                continue;
            }
            i++;
        }
    }

    // ── entities ───────────────────────────────────────────────────────────────────────────────────────────────────────

    public bool TryGetEntity(EntityId id, out object entity)
    {
        foreach (var f in fights)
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
        foreach (var f in fights)
            if (cells.Contains(f.TargetCell)) into.Add(f.Id);
    }

    // ── checksum ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NMilitary::System::StoreUntagged</c> S 00570120 (military.md §7): the initialised byte and the two countdowns; the
    /// persistent path cache (stamp, count, per entry in ascending key order its key and length); the projectiles, the fights
    /// and the groups, each list with a bool and its count, each object with the global next-id counter in place of its own id
    /// (<c>LogicId_StoreGlobal</c> S 00538760). A fight leaves out its contact bytes, a side its <c>everAddedByKind</c>.
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w)
    {
        w.Bool(Initialised);
        w.Int32(DistancesCountdown);
        w.Int32(AllocationCountdown);
        persistentCache.WriteChecksum(w);
        ulong next = World.Ids.Next;
        w.Bool(true);
        w.UInt32((uint)projectiles.Count);
        foreach (var p in projectiles) p.WriteChecksum(w, next);
        w.Bool(true);
        w.UInt32((uint)fights.Count);
        foreach (var f in fights) f.WriteChecksum(w, next);
        w.Bool(true);
        w.UInt32((uint)groups.Count);
        foreach (var g in groups) g.WriteChecksum(w, next);
    }

    /// <summary>
    /// The whole state: the checksum, then the own ids and what the checksum leaves out (the contact bytes, the counts by kind,
    /// the transient path cache).
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        WriteChecksum(w);
        foreach (var p in projectiles) w.Int64(p.Id.Value);
        foreach (var f in fights)
        {
            w.Int64(f.Id.Value);
            w.Bool(f.Contact[0]);
            w.Bool(f.Contact[1]);
            for (int side = 0; side < 2; side++)
            {
                w.Int32(f.Sides[side].CountByKind[0]); w.Int32(f.Sides[side].CountByKind[1]);
                w.Int32(f.Sides[side].EverAddedByKind[0]); w.Int32(f.Sides[side].EverAddedByKind[1]);
            }
        }
        foreach (var g in groups) w.Int64(g.Id.Value);
        transientCache.WriteChecksum(w);
    }
}

using Core.Game;
using Core.Game.Military;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace ArcheryMod;

/// <summary>
/// The archery tower's bow: <c>&lt;Component use="archery.shooter" level="1" rangeOf="bavarians"/&gt;</c> on a finished
/// tower shoots at the nearest enemy settler within its range, a carrier before any other (the point is the enemy's
/// logistics), with the hit damage, cooldown and projectile of the owner's tribe's bow soldier of the level index (the
/// owner's damage bonus applied as the soldier's would be). The range is the same for every tribe: the bow range of the
/// <c>rangeOf</c> tribe's bow soldier of that level (the Bavarian crossbowman: 7 cells at level 1) plus
/// <see cref="RangeBonus"/>, since the archers stand high up; without <c>rangeOf</c> the owner's tribe's bow soldier's.
/// An arrow hits by core.game's bow roll (<see cref="StrikeRules.HitThreshold"/>:
/// the target's blocking chance, none for a settler that is no soldier, +50 against a moving target, the owner's archer
/// sacrifice) and then by the distance: the
/// chance falls from full next to the tower to <see cref="FarHitPercent"/> % of it at the range's edge. A settler that is
/// no soldier has <see cref="SettlerLife"/> life points here (the mod's <see cref="Wounds"/>; the original gives it none),
/// a soldier takes the damage as from a bowman. After a kill the tower rests <see cref="RestAfterKill"/> ticks. The tower
/// needs no explorer inside and cannot be attacked or captured (its soldier limit is the watchtower's 0).
/// </summary>
[SlotImplementation(Name)]
public sealed class ShooterType : IComponentType
{
    public const string Name = "archery.shooter";

    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry)
    {
        if (use.Int("level", 1) is < 0 or > 4) yield return "level must be 0 to 4";
        if (use.Get("rangeOf") is { } tribe && !registry.TryGet(BaseKinds.Tribe, tribe, out _)) yield return $"rangeOf names no tribe '{tribe}'";
    }

    /// <summary>
    /// The cells a tower reaches beyond the <c>rangeOf</c> bow soldier (<c>archery.rangeBonus</c>).
    /// </summary>
    [StartupSetting("rangeBonus")] public int RangeBonus { get; set; } = 2;

    /// <summary>
    /// The life points of a settler that is no soldier (<c>archery.settlerLife</c>).
    /// </summary>
    [StartupSetting("settlerLife")] public int SettlerLife { get; set; } = 30;

    /// <summary>
    /// The hit chance's share at the range's edge, in percent (<c>archery.farHitPercent</c>).
    /// </summary>
    [StartupSetting("farHitPercent")] public int FarHitPercent { get; set; } = 50;

    /// <summary>
    /// The ticks a tower rests after a kill (<c>archery.restAfterKill</c>).
    /// </summary>
    [StartupSetting("restAfterKill")] public int RestAfterKill { get; set; } = 300;

    public ComponentState Create(in ComponentContext component) => new ShooterState(component.Use.Int("level", 1), this);
}

/// <summary>
/// The archery tower's settings: its startup settings on core.game's GAME tab.
/// </summary>
public sealed class ArcheryMod : IMod
{
    public void OnLoad(ModContext ctx) => ctx.AddSettingsStage(new ArcherySettings());
}

/// <summary>
/// <see cref="ShooterType"/>'s numbers as startup settings.
/// </summary>
public sealed class ArcherySettings : ISettingsStage
{
    public void Declare(ModSettings settings)
    {
        settings.Section("archery", "!archery", tab: "game");
        settings.Int("settlerLife", 30, 1, 200, SettingScope.Startup, "The life points of a settler the archery tower shoots at");
        settings.Int("farHitPercent", 50, 0, 100, SettingScope.Startup, "The archery tower's hit chance at the edge of its range, in percent of the near one");
        settings.Int("restAfterKill", 300, 0, 3000, SettingScope.Startup, "The ticks an archery tower rests after a kill");
        settings.Int("rangeBonus", 2, 0, 10, SettingScope.Startup, "The cells an archery tower reaches beyond the Bavarian crossbowman");
    }
}

/// <summary>
/// The wounds of the settlers without life points the archery towers hit: the damage each has taken, saved and hashed with
/// the match; a settler's entry goes with it.
/// </summary>
[SimSystem("archery.wounds", After = "core.game.military")]
public sealed class Wounds : GameSystem, ISaveSection
{
    readonly SortedDictionary<long, int> taken = new();

    public override void Start(MatchSetup setup) => On<EntityRemoved>(e => taken.Remove(e.Id.Value));

    /// <summary>
    /// The damage the settler has taken with this hit added.
    /// </summary>
    public int Add(Settler settler, int damage) => taken[settler.Id.Value] = taken.GetValueOrDefault(settler.Id.Value) + damage;

    /// <summary>
    /// The damage the settler has taken.
    /// </summary>
    public int Of(Settler settler) => taken.GetValueOrDefault(settler.Id.Value);

    public void Save(SaveWriter w)
    {
        w.Int32(taken.Count);
        foreach (var (id, damage) in taken)
        {
            w.Int64(id);
            w.Int32(damage);
        }
    }

    public void Load(SaveReader r, SaveLoad load)
    {
        taken.Clear();
        int n = r.Int32();
        for (int i = 0; i < n; i++) taken[r.Int64()] = r.Int32();
    }

    public override void WriteState(ChecksumWriter w)
    {
        foreach (var (id, damage) in taken)
        {
            w.Int64(id);
            w.Int32(damage);
        }
    }
}

/// <summary>
/// One tower's cooldown and the arrows it shot.
/// </summary>
public sealed class ShooterState(int level, ShooterType type) : ComponentState
{
    public int Level { get; } = level;

    /// <summary>
    /// The settlers this tower has killed.
    /// </summary>
    public int Kills { get; set; }

    /// <summary>
    /// The ticks until the next shot may leave.
    /// </summary>
    public int Cooldown { get; set; }

    /// <summary>
    /// The arrows shot so far.
    /// </summary>
    public int Shots { get; set; }

    public override void Tick(in ComponentContext component)
    {
        if (Cooldown > 0)
        {
            Cooldown--;
            return;
        }
        var world = component.World;
        if (world.System<VillageSystem>().ById(component.Entity) is not { Finished: true } tower) return;
        var military = world.System<MilitarySystem>();
        if (military.Garrisons.TribeOf(tower.Owner) is not { } tribe
            || SoldierTable.GetSoldier(military.Config, tribe, 1, Level)?.Definition?.Soldier is not { } bow) return;
        // the range: the rangeOf tribe's bow soldier of the level (the same for every tribe), else the owner's, plus the bonus
        var rangeTribe = component.Use.Get("rangeOf") is { } key && world.Registry is { } registry
            && registry.TryGet(BaseKinds.Tribe, key, out var named) ? named : tribe;
        int range = (SoldierTable.GetSoldier(military.Config, rangeTribe, 1, Level)?.Definition?.Soldier?.BowRange ?? bow.BowRange)
            + type.RangeBonus;
        if (Target(world, tower, range) is not { } target) return;
        Cooldown = bow.AttackTime;
        // the original's bow roll (NMovie::Fight::Start S 007798d0: a hit when the threshold is below rand % 100), then the
        // distance's: full next to the tower, FarHitPercent % of it at the range's edge
        int threshold = military.StrikeRules.HitThresholdOf(new HitThresholdQuery(tower.Owner, bow.BlockingChance,
            (target as Soldier)?.SoldierGood?.BlockingChance ?? 0, target.Movement.IsBusy, true, military.Sacrifices?.ArcherHitChanceFactor(tower.Owner) ?? 1f));
        bool hit = threshold < (int)(world.Random.Next() % 100);
        int d = Math.Max(1, HexGrid.Distance(tower.Cell, target.Cell));
        int share = 100 - (100 - type.FarHitPercent) * (d - 1) / Math.Max(1, range - 1);
        hit &= (int)(world.Random.Next() % 100) < share;
        int damage = military.StrikeRules.HitDamageOf(bow, tower.Owner);
        if (target is Soldier)
        {
            // a soldier takes any arrow's damage (at least 1): only a hit flies at him
            if (!hit) return;
            tower.ShootAt(target, damage, bow.ProjectileType);
        }
        else
        {
            // a settler without life points: the wound is counted at the shot, the arrow that reaches the life kills
            bool lethal = hit && world.System<Wounds>().Add(target, damage) >= type.SettlerLife;
            tower.ShootAt(target, lethal ? damage : 0, bow.ProjectileType);
            if (lethal)
            {
                Kills++;
                Cooldown = Math.Max(Cooldown, type.RestAfterKill);
            }
        }
        Shots++;
    }

    // the nearest living enemy settler within range, carriers first, ties in list order; soldiers inside their building
    // are out of reach
    static Settler? Target(World world, Building tower, int range)
    {
        var players = world.System<PlayerTable>();
        var military = world.System<MilitarySystem>();
        Settler? best = null;
        int bestRank = int.MaxValue;
        foreach (var s in world.System<SettlerSystem>().All)
        {
            if (!PlayerTable.IsSlot(s.Owner) || !players[tower.Owner].IsEnemyOf(players[s.Owner]) || s.IsDying) continue;
            int d = HexGrid.Distance(tower.Cell, s.Cell);
            if (d > range) continue;
            if (s is Soldier soldier && military.IsPresentInBuilding(soldier, true)) continue;
            int rank = (s.SettlerType == SettlerType.Carrier ? 0 : 1000) + d;
            if (rank < bestRank)
            {
                bestRank = rank;
                best = s;
            }
        }
        return best;
    }

    public override void Save(SaveWriter w)
    {
        w.Int32(Cooldown);
        w.Int32(Shots);
        w.Int32(Kills);
    }

    public override void Load(SaveReader r, SaveLoad load)
    {
        Cooldown = r.Int32();
        Shots = r.Int32();
        Kills = r.Int32();
    }

    public override void WriteChecksum(ChecksumWriter w)
    {
        w.Int32(Cooldown);
        w.Int32(Shots);
        w.Int32(Kills);
    }
}

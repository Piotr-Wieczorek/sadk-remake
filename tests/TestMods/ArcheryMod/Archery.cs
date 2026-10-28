using Core.Game;
using Core.Game.Military;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace ArcheryMod;

/// <summary>
/// The archery tower's bow (idea 1): <c>&lt;Component use="archery.shooter" level="1"/&gt;</c> on a finished tower shoots at
/// the nearest enemy settler within the bow's range, a carrier before any other (the point is the enemy's logistics),
/// with the hit damage, range, cooldown and projectile of the tribe's bow soldier of the level index (the owner's damage
/// bonus applied as the soldier's would be). An arrow kills a settler without life points and hurts a soldier. The tower
/// needs no explorer inside, cannot be attacked or captured (its soldier limit is the watchtower's 0), and every arrow hits.
/// </summary>
[ComponentType(Name)]
public sealed class ShooterType : IComponentType
{
    public const string Name = "archery.shooter";

    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry)
    {
        if (use.Int("level", 1) is < 0 or > 4) yield return "level must be 0 to 4";
    }

    public ComponentState Create(in ComponentContext component) => new ShooterState(component.Use.Int("level", 1));
}

/// <summary>
/// One tower's cooldown and the arrows it shot.
/// </summary>
public sealed class ShooterState(int level) : ComponentState
{
    public int Level { get; } = level;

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
        if (Target(world, tower, bow.BowRange) is not { } target) return;
        tower.ShootAt(target, military.StrikeRules.HitDamageOf(bow, tower.Owner), bow.ProjectileType);
        Cooldown = bow.AttackTime;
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
    }

    public override void Load(SaveReader r, SaveLoad load)
    {
        Cooldown = r.Int32();
        Shots = r.Int32();
    }

    public override void WriteChecksum(ChecksumWriter w)
    {
        w.Int32(Cooldown);
        w.Int32(Shots);
    }
}

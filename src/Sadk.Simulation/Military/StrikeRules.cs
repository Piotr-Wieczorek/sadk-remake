using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Navy;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Statistics;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// The strike of a soldier (military.md §3.7), owned by <see cref="MilitarySystem"/>: its start with the hit roll
/// (<c>NMovie::Fight::Start</c> S 007798d0), its hit (<c>TryApplyStrike</c> S 00779980), and the combat formulas: the strike value
/// (<c>Fight::ComputeSoldierStrikeValue</c> S 005721a0), the hit threshold, the group multiplier
/// (<c>FightGroup::GetStrikeMultiplier</c> S 005735b0), the damage taken (<c>Soldier::TakeDamage</c> S 00659260). The hit
/// threshold, the strike value and the damage are asked of the world's <c>military.strike</c> rule (<see cref="IStrikeRule"/>),
/// the group's superiority of <c>military.groupSuperiority</c>.
/// </summary>
public sealed class StrikeRules : MilitaryPart
{
    internal StrikeRules(MilitarySystem military) : base(military) { }

    // the sibling parts it uses
    FightController FightController => Military.FightController;

    ProjectileList ProjectileList => Military.ProjectileList;

    /// <summary>
    /// The moving-target penalty of the hit threshold (S 007798d0).
    /// </summary>
    public const int MovingPenalty = 50;

    /// <summary>
    /// The superiority per extra group member, the f32 0.2 widened (S 007e6d70).
    /// </summary>
    public const double Superiority = 0.2f;

    /// <summary>
    /// The strike value's rounding, the f32 0.99 widened (S 007dee80).
    /// </summary>
    public const double StrikeRounding = 0.99f;

    // ── strike (military.md §3.7) ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NMovie::Fight::Start</c> S 007798d0: duration, threshold, one draw <c>% 100</c>, the hit flag, the timer (kind 4).
    /// [decision: closed — a step of the fight movie, one call per fighting soldier per strike; the hit is military.strike's]
    /// </summary>
    internal void StartStrike(Soldier s)
    {
        var good = s.SoldierGood;
        int attackTime = good?.AttackTime ?? 0;
        int duration = !s.IsRanged ? attackTime : (int)(attackTime * (double)(Sacrifices?.ArcherAttackSpeedFactor(s.Player) ?? 1f));
        var opponent = SoldierById(s.FightState.Opponent);
        bool moving = opponent is not null && opponent.Movement.IsBusy;
        // the query carries both chances; core.game's rule takes the opponent's (CoreGameStrike: [original-bug] S 007798d0, the
        // original takes the striker's own gp_setBlockingChance, soldier data +0x98)
        int threshold = HitThresholdOf(new HitThresholdQuery(s.Player, good?.BlockingChance ?? 0, opponent?.SoldierGood?.BlockingChance ?? 0,
            moving, s.IsRanged, Sacrifices?.ArcherHitChanceFactor(s.Player) ?? 1f));
        int roll = (int)(World.Random.Next() % 100);
        if (threshold < roll) s.FightState.StrikeHits = true;
        s.Timer.Start(ActionKinds.Work, duration);
    }

    /// <summary>
    /// <c>NMovie::Fight::TryApplyStrike</c> S 00779980: a hit time of the good in <c>(from, to]</c> fires: a sword soldier with the
    /// hit flag and an opponent deals its strike value (<see cref="TakeDamage"/>, the strike event at its figure); a bow shoots
    /// at its opponent (<see cref="ProjectileList.Shoot"/>), the projectile unlinked at once when the hit flag is clear.
    /// [decision: closed — a step of the fight movie, one call per fighting soldier per tick; the hit is military.strike's]
    /// </summary>
    internal void TryApplyStrike(Soldier s, float from, float to)
    {
        var good = s.SoldierGood;
        if (good is null) return;
        bool fires = false;
        foreach (int h in good.HitTimes)
            if (from < h && h <= to)
            {
                fires = true;
                break;
            }
        if (!fires || SoldierById(s.FightState.Opponent) is not { } o) return;
        if (!s.IsRanged)
        {
            if (!s.FightState.StrikeHits || s.FightState.Fight is not { } f) return;
            int value = StrikeValue(f, s);
            int dealt = TakeDamage(o, s.Player, value, s.Id);
            World.Emit(new StrikeLanded(s.Id, o.Id, s.FinePos, dealt));
            return;
        }
        ProjectileList.Shoot(s, o, !s.FightState.StrikeHits);
    }

    /// <summary>
    /// <c>Soldier::GetHitDamage</c> S 00658f20 (<c>SacrificeModifiers::GetSoldierHitDamage</c> S 00663610): the good's hit damage
    /// times its owner's damage bonus, + 0.5, truncated.
    /// </summary>
    [ModApi]
    public int HitDamageOf(Soldier s) => HitDamageOf(s.SoldierGood, s.Player);

    /// <summary>
    /// <see cref="HitDamageOf(Soldier)"/> for a soldier good of <paramref name="player"/>: the good's hit damage times the
    /// player's damage bonus, + 0.5, truncated (S 00658f20); what a soldier of that good would deal, for a shot without a soldier.
    /// </summary>
    [ModApi]
    public int HitDamageOf(SoldierSection? good, int player) =>
        (int)((good?.HitDamage ?? 0) * (double)(Sacrifices?.SoldierDamageFactor(player) ?? 1f) + 0.5);

    /// <summary>
    /// <c>Soldier::GetArmor</c> S 00658f00 (<c>SacrificeModifiers::GetArmorForProperty</c> S 00663370): the good's armour times its
    /// owner's armour bonus, + 0.5, truncated.
    /// </summary>
    [ModApi]
    public int ArmorOf(Soldier s) => (int)((s.SoldierGood?.Armor ?? 0) * (double)(Sacrifices?.SoldierArmorFactor(s.Player) ?? 1f) + 0.5);

    /// <summary>
    /// <c>Fight::ComputeSoldierStrikeValue</c> S 005721a0: <c>trunc(f32(base × m) + 0.99)</c>, <c>base</c> the hit damage times the
    /// owner's damage bonus (+0.5, truncated; S 00658f20), <c>m</c> the group multiplier of a soldier in a group (its kind's,
    /// <see cref="ISoldierKind.StrikeMultiplier"/>: a sword soldier's group formula, a bow's 1), else 1.
    /// </summary>
    public int StrikeValue(Fight f, Soldier s)
    {
        var good = s.SoldierGood!;
        int baseValue = HitDamageOf(s);
        float m = 1f;
        int standing = 0;
        if (FightController.GroupContaining(f, FightController.SideOf(f, s), s) is { } g)
        {
            foreach (var id in g.Members)
                if (SoldierById(id) is { } member && !member.Movement.IsBusy) standing++;
            var target = SoldierById(g.Target);
            double superiority = s.IsRanged ? Superiority : SuperiorityOf(s.Player, standing);
            m = Military.KindTable[s.SoldierKind].Kind.StrikeMultiplier(new GroupStrikeQuery(s.Player, s.IsRanged, standing, good.HitDamage,
                target?.SoldierGood?.Armor, target is not null, superiority));
        }
        return StrikeValueOf(new StrikeValueQuery(s.Player, baseValue, m, s.IsRanged, standing));
    }

    IStrikeRule? strikeRule;

    /// <summary>
    /// The world's <c>military.strike</c> rule (<see cref="IStrikeRule"/>).
    /// </summary>
    public IStrikeRule StrikeRule => strikeRule ??= World.Rules.TryGet<IStrikeRule>(out var r) ? r : CoreGameStrike.Instance;

    /// <summary>
    /// The hit threshold of a strike by the world's <c>military.strike</c> rule: it hits when the threshold is below a draw
    /// <c>% 100</c> (S 007798d0). A mod's own shot (a tower's) asks it too, so the rule of another mod holds for it.
    /// </summary>
    [ModApi]
    public int HitThresholdOf(in HitThresholdQuery query) => StrikeRule.HitThreshold(query);

    /// <summary>
    /// The value a sword's hit deals before the victim's armour, by the world's <c>military.strike</c> rule (S 005721a0).
    /// </summary>
    [ModApi]
    public int StrikeValueOf(in StrikeValueQuery query) => StrikeRule.StrikeValue(query);

    /// <summary>
    /// The life points a hit takes, by the world's <c>military.strike</c> rule (S 00659260).
    /// </summary>
    [ModApi]
    public int DamageOf(in DamageQuery query) => StrikeRule.Damage(query);

    IGroupSuperiorityRule? superiorityRule;

    /// <summary>
    /// The world's <c>military.groupSuperiority</c> rule (<see cref="IGroupSuperiorityRule"/>).
    /// </summary>
    public IGroupSuperiorityRule SuperiorityRule => superiorityRule ??= World.Rules.TryGet<IGroupSuperiorityRule>(out var r) ? r : OriginalGroupSuperiority.Instance;

    /// <summary>
    /// The superiority of a sword group of the player with <paramref name="standing"/> members standing, from the world's
    /// <c>military.groupSuperiority</c> rule, kept in <c>[0, 1]</c> (<see cref="IGroupSuperiorityRule"/>).
    /// </summary>
    [ModApi]
    public double SuperiorityOf(int player, int standing) =>
        Math.Clamp(SuperiorityRule.Superiority(new GroupSuperiorityQuery(player, standing, World.View<ISacrificesView>())), 0.0, 1.0);

    /// <summary>
    /// <c>trunc(f32(base × m) + 0.99)</c> (S 005721a0).
    /// </summary>
    [ModApi]
    public static int StrikeValue(int baseValue, float m)
    {
        float product = (float)(baseValue * (double)m);
        return (int)(product + StrikeRounding);
    }

    /// <summary>
    /// The hit threshold of a strike (S 007798d0): the striker's blocking chance, +50 against a moving opponent; a bow's
    /// <c>threshold − trunc(hitChanceFactor × 100) + 100</c>. The strike hits when the threshold is below the roll <c>% 100</c>.
    /// </summary>
    [ModApi]
    public static int HitThreshold(int blockingChance, bool opponentMoving, bool bow, float archerHitChanceFactor)
    {
        int threshold = blockingChance + (opponentMoving ? MovingPenalty : 0);
        if (bow) threshold = threshold - (int)(archerHitChanceFactor * 100.0) + 100;
        return threshold;
    }

    /// <summary>
    /// <c>FightGroup::GetStrikeMultiplier</c> S 005735b0: 1 for a bow (the original tests the group's kind 1; the caller passes
    /// whether the soldier fights from afar, <see cref="Soldier.IsRanged"/>); for a sword with <paramref name="standing"/> members
    /// not moving: <c>r = max(n, 1)</c>, <c>f = (max((r − 1) × 0.2, 0) + 1) / r</c> (S 0052de30), then with a valid target
    /// <c>(A + (D − A) × f) / D</c> (<c>D</c> the striker's hit damage, <c>A</c> the target's armor).
    /// </summary>
    public static float StrikeMultiplier(bool ranged, int standing, int hitDamage, int? targetArmor, bool targetValid) =>
        StrikeMultiplier(ranged, standing, hitDamage, targetArmor, targetValid, Superiority);

    /// <summary>
    /// <see cref="StrikeMultiplier(bool, int, int, int?, bool)"/> with the superiority <paramref name="superiority"/> in place of
    /// the constant 0.2 (S 0052de30; the world's is <see cref="SuperiorityOf"/>); the base of every kind's
    /// <see cref="ISoldierKind.StrikeMultiplier"/>.
    /// </summary>
    [ModApi]
    public static float StrikeMultiplier(bool ranged, int standing, int hitDamage, int? targetArmor, bool targetValid, double superiority)
    {
        if (ranged) return 1f;
        double r = Math.Max(standing, 1);
        float f = (float)((Math.Max((r - 1) * superiority, 0) + 1) / r);
        // a striker without hit damage (a mod's soldier) has no armor term: the original divides by D = 0 and gets an
        // infinity or NaN, which its float-to-int truncation makes 0x80000000; here the strike keeps the superiority factor,
        // so its value, 0 × f, is 0
        if (!targetValid || hitDamage <= 0) return f;
        double d = hitDamage, a = targetArmor ?? 0;
        return (float)((a + (d - a) * f) / d);
    }

    /// <summary>
    /// <c>Soldier::TakeDamage</c> S 00659260: armor <c>trunc(armor × factor + 0.5)</c>, the damage of the world's
    /// <c>military.strike</c> rule taken (the original's <c>max(1, value − armor)</c>; not while the cinematic flag is set);
    /// below 1 life point afterwards the fight state is released and, when the hit took the soldier's last life point, the
    /// attacker's player is credited a kill (<see cref="StatisticsSystem.AddKill"/>). Returns the net damage.
    /// <para>
    /// [original-bug] S 00659260: the original credits the kill for every hit that leaves the soldier below 1 life point, a hit
    /// on a soldier that is down already too. A fallen soldier lets the projectiles flying at it go only in its own update
    /// (<c>Soldier::Update</c> S 0065a130 → <c>ReleaseHomeAndProjectiles</c> S 00659400), and <c>MilitaryProjectile::Update</c>
    /// S 00572fa0 lands a settler projectile without asking its target's life points: a second arrow landing in the same
    /// projectile pass, or an arrow landing before the update of a soldier a sword felled, counts the fall again in the kill
    /// statistics. core.game credits it once.
    /// </para>
    /// </summary>
    [ModApi]
    public int TakeDamage(Soldier victim, int attackerPlayer, int value) => TakeDamage(victim, attackerPlayer, value, EntityId.None);

    /// <summary>
    /// <see cref="TakeDamage(Soldier, int, int)"/> by <paramref name="attacker"/> (the striking soldier or the projectile's
    /// source): a fall is announced as <see cref="SoldierKilled"/> at the credit, once per fall, made while wanted.
    /// </summary>
    [ModApi(Since = "0.4")]
    public int TakeDamage(Soldier victim, int attackerPlayer, int value, EntityId attacker)
    {
        int armor = ArmorOf(victim);
        int net = DamageOf(new DamageQuery(attackerPlayer, victim.Player, value, armor));
        bool fallen = victim.HitPoints < 1;
        victim.Damage(net);
        LifeChanged(victim);
        if (victim.HitPoints < 1)
        {
            // a soldier down already is not credited again (the original's double count, S 00659260)
            if (!fallen)
            {
                if (PlayerTable.IsSlot(attackerPlayer) && World.TryGetSystem<StatisticsSystem>(out var stats)) stats.AddKill(attackerPlayer);
                if (World.Wants<SoldierKilled>())
                    World.Emit(new SoldierKilled(victim.Id, victim.Player, victim.Profession, attacker, attackerPlayer));
            }
            if (victim.FightState.IsInFight) FightController.ReleaseAll(victim);
        }
        return net;
    }

    /// <summary>
    /// A hit on a settler that is no soldier (a remake addition for mods, <see cref="ProjectileList.ShootAt(Village.Building, Settlers.Settler, int, Sadk.Engine.Content.ProjectileType)"/>): it has no life
    /// points, so a hit with damage kills it through the dying path (<see cref="Settler.Kill"/>), one without (0: a miss, or a
    /// wound a mod counts itself) harms nothing; not while the cinematic flag is set, as <c>Livepoints::Damage</c> S 0065dc20
    /// takes no damage then. No kill is credited (the statistics count soldiers). Returns the damage dealt:
    /// <paramref name="value"/> when it killed, else 0.
    /// </summary>
    [ModApi]
    public int HitSettler(Settler victim, int attackerPlayer, int value) => HitSettler(victim, attackerPlayer, value, EntityId.None);

    /// <summary>
    /// <see cref="HitSettler(Settler, int, int)"/> by <paramref name="attacker"/>, which a soldier's fall names
    /// (<see cref="TakeDamage(Soldier, int, int, EntityId)"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public int HitSettler(Settler victim, int attackerPlayer, int value, EntityId attacker)
    {
        if (victim is Soldier soldier) return TakeDamage(soldier, attackerPlayer, value, attacker);
        if (value <= 0 || CinematicActive || !victim.Kill()) return 0;
        return value;
    }

    internal void LifeChanged(Soldier s) =>
        World.Emit(new SoldierLifeChanged(s.Id, s.HitPoints, s.MaxHealth <= 0 ? 1f : (float)s.HitPoints / s.MaxHealth));
}

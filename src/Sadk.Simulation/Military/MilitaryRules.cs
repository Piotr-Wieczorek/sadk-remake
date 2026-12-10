using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// The query of <c>military.groupSuperiority</c> (<see cref="IGroupSuperiorityRule"/>): the striker's owner, the members of
/// its sword group standing (not moving), and the sacrifices' view, through which a rule asks what runs for the owner
/// (<see cref="ISacrificesView.RunningOf"/>).
/// </summary>
[ModApi]
public readonly record struct GroupSuperiorityQuery(int Player, int Standing, ISacrificesView? Sacrifices);

/// <summary>
/// The superiority per extra member of a sword group (<c>FightGroup::GetStrikeMultiplier</c> S 005735b0, the f32 0.2 at
/// S 007e6d70): each strike of a member is <c>armour + (damage − armour) × f</c>, <c>f = (1 + s(r − 1)) / r</c> for
/// <c>r</c> members standing, so a group deals <c>1 + s(r − 1)</c> times one soldier's net damage. 0 makes a group as strong
/// as one soldier, 1 removes the dampening; a value above 1 is taken as 1 (a group would outgrow its numbers), one below 0
/// as 0. Asked only for sword soldiers in a group (a bow's multiplier is 1).
/// <code><![CDATA[
/// [Rule]
/// public sealed class HumanWave(IGroupSuperiorityRule below) : GroupSuperiorityLayer(below)
/// {
///     public override double Superiority(in GroupSuperiorityQuery q) => Doctrine.RunsFor(q) ? 0.5 : base.Superiority(q);
/// }
/// ]]></code>
/// </summary>
[ModApi]
[GameRule("military.groupSuperiority")]
public interface IGroupSuperiorityRule
{
    double Superiority(in GroupSuperiorityQuery query);
}

/// <summary>
/// The base of a layer of <c>military.groupSuperiority</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class GroupSuperiorityLayer(IGroupSuperiorityRule below) : StackedRule<IGroupSuperiorityRule>(below), IGroupSuperiorityRule
{
    /// <inheritdoc cref="IGroupSuperiorityRule.Superiority"/>
    public virtual double Superiority(in GroupSuperiorityQuery query) => Below.Superiority(query);
}

/// <summary>
/// core.game's <c>military.groupSuperiority</c> (<see cref="IGroupSuperiorityRule"/>), the original's: the constant
/// <see cref="StrikeRules.Superiority"/> (S 007e6d70) for every player.
/// </summary>
[Rule]
public sealed class OriginalGroupSuperiority : IGroupSuperiorityRule
{
    /// <summary>
    /// The one object the formulas fall back on without a world (tests).
    /// </summary>
    public static OriginalGroupSuperiority Instance { get; } = new();

    public double Superiority(in GroupSuperiorityQuery query) => StrikeRules.Superiority;
}

/// <summary>
/// The query of <see cref="IStrikeRule.HitThreshold"/>: the striker's owner, its good's blocking chance
/// (<c>gp_setBlockingChance</c>, soldier data +0x98) and its opponent's (0 without one), whether the opponent moves, whether the
/// striker fights from afar (<see cref="Settlers.Soldier.IsRanged"/>), and its owner's archer hit-chance factor (the
/// sacrifices'; 1 without one).
/// </summary>
[ModApi]
public readonly record struct HitThresholdQuery(int Player, int BlockingChance, int OpponentBlockingChance, bool OpponentMoving, bool Ranged,
    float ArcherHitChanceFactor);

/// <summary>
/// The query of <see cref="IStrikeRule.StrikeValue"/>: the striker's owner, its base value (the hit damage times its owner's
/// damage bonus, + 0.5, truncated: <see cref="StrikeRules.HitDamageOf(Settlers.Soldier)"/>), the group multiplier (1 outside a sword
/// group: <see cref="StrikeRules.StrikeMultiplier(int, int, int, int?, bool, double)"/>), whether it fights from afar, and
/// its group's members standing (0 outside one).
/// </summary>
[ModApi]
public readonly record struct StrikeValueQuery(int Player, int BaseValue, float Multiplier, bool Ranged, int Standing);

/// <summary>
/// The query of <see cref="IStrikeRule.Damage"/>: the attacker's owner (−1 without one: a mod's shot), the victim's owner,
/// the strike's value and the victim's armour (its good's times its owner's armour bonus, + 0.5, truncated:
/// <see cref="StrikeRules.ArmorOf"/>).
/// </summary>
[ModApi]
public readonly record struct DamageQuery(int AttackerPlayer, int VictimPlayer, int Value, int Armor);

/// <summary>
/// <c>military.strike</c>: a soldier's strike in numbers (military.md §3.7). <see cref="HitThreshold"/> decides whether a
/// strike hits (it hits when the threshold is below a draw <c>% 100</c>, <c>NMovie::Fight::Start</c> S 007798d0),
/// <see cref="StrikeValue"/> what a sword's hit deals (<c>Fight::ComputeSoldierStrikeValue</c> S 005721a0), <see cref="Damage"/>
/// what a hit takes from the victim's life points (<c>Soldier::TakeDamage</c> S 00659260, a sword's hit and a projectile's
/// alike). core.game's (<see cref="CoreGameStrike"/>) measures the hit against the defender's blocking chance; a wrapper
/// builds on the answer below:
/// <code><![CDATA[
/// [Rule]
/// public sealed class ShieldWall(IStrikeRule below) : StrikeLayer(below)
/// {
///     public override int Damage(in DamageQuery q) => Math.Max(1, base.Damage(q) - 2);   // two points less, never none
/// }
/// ]]></code>
/// </summary>
[ModApi]
[GameRule("military.strike")]
public interface IStrikeRule
{
    /// <summary>
    /// The hit threshold: the strike hits when it is below the draw <c>% 100</c>.
    /// </summary>
    int HitThreshold(in HitThresholdQuery query);

    /// <summary>
    /// The value a sword's hit deals before the victim's armour.
    /// </summary>
    int StrikeValue(in StrikeValueQuery query);

    /// <summary>
    /// The life points a hit takes.
    /// </summary>
    int Damage(in DamageQuery query);
}

/// <summary>
/// The base of a layer of <c>military.strike</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class StrikeLayer(IStrikeRule below) : StackedRule<IStrikeRule>(below), IStrikeRule
{
    /// <inheritdoc cref="IStrikeRule.HitThreshold"/>
    public virtual int HitThreshold(in HitThresholdQuery query) => Below.HitThreshold(query);

    /// <inheritdoc cref="IStrikeRule.StrikeValue"/>
    public virtual int StrikeValue(in StrikeValueQuery query) => Below.StrikeValue(query);

    /// <inheritdoc cref="IStrikeRule.Damage"/>
    public virtual int Damage(in DamageQuery query) => Below.Damage(query);
}

/// <summary>
/// core.game's <c>military.strike</c> (<see cref="IStrikeRule"/>): the hit threshold is the defender's blocking chance
/// (<c>gp_setBlockingChance</c> of the opponent's soldier good), +50 against a moving opponent, a bow's
/// <c>threshold − trunc(factor × 100) + 100</c> (S 007798d0), so a higher-level defender blocks more often;
/// <c>trunc(f32(base × m) + 0.99)</c> (S 005721a0); <c>max(1, value − armour)</c> (S 00659260).
/// <para>
/// [original-bug] S 007798d0: <c>NMovie::Fight::Start</c> takes the striker's own blocking chance (soldier data +0x98), so it
/// acts as the striker's miss chance and grows with the striker's level (military.md §3.7). The remake takes the defender's.
/// </para>
/// </summary>
[Rule]
public sealed class CoreGameStrike : IStrikeRule
{
    /// <summary>
    /// The one object the formulas fall back on without a world (tests).
    /// </summary>
    public static CoreGameStrike Instance { get; } = new();

    public int HitThreshold(in HitThresholdQuery q) =>
        StrikeRules.HitThreshold(q.OpponentBlockingChance, q.OpponentMoving, q.Ranged, q.ArcherHitChanceFactor);

    public int StrikeValue(in StrikeValueQuery q) => StrikeRules.StrikeValue(q.BaseValue, q.Multiplier);

    public int Damage(in DamageQuery q) => Math.Max(1, q.Value - q.Armor);
}

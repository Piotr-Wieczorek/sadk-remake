using Core.Game.Military;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Military;

/// <summary>
/// The candidate of an attack decision (<see cref="IAiAttackRule"/>): the computer player, the enemy building, the player's
/// profile (its military mode, <c>bp_setAiMilitaryMode</c>) and the strength ratio of the attack that would be sent
/// (<see cref="AiMilitarySystem.EstimateStrengthRatio"/>, 0 or more).
/// </summary>
[ModApi]
public readonly record struct AiAttackQuery(int Player, Building Target, AiProfileDef Profile, float Ratio)
{
    /// <summary>
    /// The profile's military mode.
    /// </summary>
    public AiMilitaryMode Mode => Profile.MilitaryMode;
}

/// <summary>
/// What the attack test of a candidate that is not too weak weighs (<see cref="IAiAttackRule.Attacks"/>): the mode's factor
/// <c>k</c>, drawn by the attack execution before the test (Safe <c>1.25 − (r % 100 − 35) / 100</c>, Normal
/// <c>1 − (r % 60 − 30) / 100</c>, Aggressive <c>0.75 − (r % 50 − 25) / 100</c>, another mode 1 without a draw), both players'
/// military strengths (<see cref="AiMilitarySystem.MilitaryStrength"/>) and the attacks of the target's area that captured
/// nothing (<see cref="Expansion.TerritoryMapElement.AttacksWithoutCapture"/>).
/// </summary>
[ModApi]
public readonly record struct AiAttackWeights(float ModeFactor, float OwnStrength, float EnemyStrength, uint AttacksWithoutCapture);

/// <summary>
/// Whether a computer player attacks an enemy building it may reach (<c>AttackExecution::Update</c> S 005a0dd0, ai-player.md
/// §3.7), asked per candidate in the order of their worth: <see cref="TooWeak"/> first (a too weak candidate becomes the
/// fallback, the area's expansion request and the weakest-candidate test), then, after the mode's draw,
/// <see cref="Attacks"/> (true sends the attack and ends the slot's update; false makes the candidate the fallback). A rule is
/// a pure function of its query: the draw stays with the attack execution, so a rule changes no random sequence.
/// <code><![CDATA[
/// [Rule]
/// public sealed class Cautious(IAiAttackRule below) : AiAttackLayer(below)
/// {
///     public override bool TooWeak(in AiAttackQuery q) => q.Ratio < 1f || base.TooWeak(q);   // twice as strong at least
/// }
/// ]]></code>
/// </summary>
[ModApi]
[GameRule("ai.attack")]
public interface IAiAttackRule
{
    /// <summary>
    /// The candidate is too weak a chance to test (no draw follows).
    /// </summary>
    bool TooWeak(in AiAttackQuery query);

    /// <summary>
    /// The attack test of a candidate that is not too weak.
    /// </summary>
    bool Attacks(in AiAttackQuery query, in AiAttackWeights weights);
}

/// <summary>
/// The base of a layer of <c>ai.attack</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class AiAttackLayer(IAiAttackRule below) : StackedRule<IAiAttackRule>(below), IAiAttackRule
{
    /// <inheritdoc cref="IAiAttackRule.TooWeak"/>
    public virtual bool TooWeak(in AiAttackQuery query) => Below.TooWeak(query);

    /// <inheritdoc cref="IAiAttackRule.Attacks"/>
    public virtual bool Attacks(in AiAttackQuery query, in AiAttackWeights weights) => Below.Attacks(query, weights);
}

/// <summary>
/// core.game's <c>ai.attack</c>, the original's tests of S 005a0dd0 [known: disassembly S 005a0dd0..005a163a]: too weak below a
/// ratio of 0.25 (0.5 in the Safe mode); an attack when <c>sqrt(enemyStrength / max(ownStrength, 1)) · k + failed · 0.1 &lt;=
/// ratio</c>, each step a float.
/// </summary>
[Rule]
public sealed class OriginalAiAttack : IAiAttackRule
{
    /// <summary>
    /// The one object a world without a rule set falls back on (tests).
    /// </summary>
    public static OriginalAiAttack Instance { get; } = new();

    public bool TooWeak(in AiAttackQuery query) => query.Ratio < 0.25f || (query.Mode == AiMilitaryMode.Safe && query.Ratio < 0.5f);

    public bool Attacks(in AiAttackQuery query, in AiAttackWeights weights)
    {
        float divisor = 1f <= weights.OwnStrength ? weights.OwnStrength : 1f;
        float quotient = weights.EnemyStrength / divisor;
        float threshold = MathF.Sqrt(quotient) * weights.ModeFactor + (float)weights.AttacksWithoutCapture * 0.1f;
        return threshold <= query.Ratio;
    }
}

/// <summary>
/// One soldier as the computer player's strength estimate weighs it (<see cref="IAiStrengthRule.Soldier"/>): its owner, its
/// good's soldier section, its hit points (the full health for a soldier in a depot's stock) and the owner's sacrifice
/// factors on the hit damage and the armour.
/// </summary>
[ModApi]
public readonly record struct AiSoldierStrengthQuery(int Player, SoldierSection Good, int Health, float DamageFactor, float ArmorFactor);

/// <summary>
/// The two tallies the strength estimate compares (<see cref="IAiStrengthRule.Ratio"/>): per soldier kind the summed strength
/// and the count of the side that would attack (or fights, <see cref="AiMilitarySystem.LiveStrengthRatio"/>) and of the
/// other side.
/// </summary>
[ModApi]
public readonly record struct AiStrengthRatioQuery(StrengthTally Ours, StrengthTally Theirs);

/// <summary>
/// The computer player's strength estimate (ai-player.md §3.7): what one soldier is worth (<see cref="Soldier"/>,
/// <c>AiMilitary_ComputeSoldierStrength</c> S 0059e6c0) and how two tallied sides compare (<see cref="Ratio"/>,
/// <c>AiStrengthTally_ComputeRatioSquared</c> S 0059f0b0), used by the attack decision (<see cref="IAiAttackRule"/>, through
/// <see cref="AiMilitarySystem.EstimateStrengthRatio"/>) and by the defence's retreat test
/// (<see cref="AiMilitarySystem.LiveStrengthRatio"/>).
/// <code><![CDATA[
/// [Rule]
/// public sealed class VeteransCount(IAiStrengthRule below) : AiStrengthLayer(below)
/// {
///     public override float Soldier(in AiSoldierStrengthQuery q) => base.Soldier(q) * (q.Good.Health > 100 ? 1.5f : 1f);
/// }
/// ]]></code>
/// </summary>
[ModApi]
[GameRule("ai.strength")]
public interface IAiStrengthRule
{
    /// <summary>
    /// One soldier's strength.
    /// </summary>
    float Soldier(in AiSoldierStrengthQuery query);

    /// <summary>
    /// Our side's strength over theirs (1000 when theirs is next to nothing).
    /// </summary>
    float Ratio(in AiStrengthRatioQuery query);
}

/// <summary>
/// The base of a layer of <c>ai.strength</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class AiStrengthLayer(IAiStrengthRule below) : StackedRule<IAiStrengthRule>(below), IAiStrengthRule
{
    /// <inheritdoc cref="IAiStrengthRule.Soldier"/>
    public virtual float Soldier(in AiSoldierStrengthQuery query) => Below.Soldier(query);

    /// <inheritdoc cref="IAiStrengthRule.Ratio"/>
    public virtual float Ratio(in AiStrengthRatioQuery query) => Below.Ratio(query);
}

/// <summary>
/// core.game's <c>ai.strength</c>, the original's formulas: S 0059e6c0 (<see cref="AiMilitarySystem.SoldierStrength(int, int, int, int, int, int)"/>
/// with the hit damage and armour scaled by the sacrifice factors, <c>trunc(f32(value · factor) + 0.5)</c>) and S 0059f0b0
/// (<see cref="StrengthTally.RatioSquared"/>).
/// </summary>
[Rule]
public sealed class OriginalAiStrength : IAiStrengthRule
{
    /// <summary>
    /// The one object a world without a rule set falls back on (tests).
    /// </summary>
    public static OriginalAiStrength Instance { get; } = new();

    public float Soldier(in AiSoldierStrengthQuery query)
    {
        var good = query.Good;
        int bonus = AttackDispatch.ScaledAttackerCount(good.HitDamage, query.DamageFactor);
        int armor = AttackDispatch.ScaledAttackerCount(good.Armor, query.ArmorFactor);
        return AiMilitarySystem.SoldierStrength(good.Health, bonus, armor, good.AttackWaitTime, good.BlockingChance, query.Health);
    }

    public float Ratio(in AiStrengthRatioQuery query) => StrengthTally.RatioSquared(query.Ours, query.Theirs);
}

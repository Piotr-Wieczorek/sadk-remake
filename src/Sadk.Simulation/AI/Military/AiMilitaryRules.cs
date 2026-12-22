using Core.Game.Military;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Military;

/// <summary>
/// The candidate of an attack decision (<see cref="IAiAttackRule"/>): the computer player, the enemy building (its id and its
/// read-only view), the player's profile (its military mode, <c>bp_setAiMilitaryMode</c>) and the strength ratio of the attack
/// that would be sent (<see cref="AiMilitarySystem.EstimateStrengthRatio"/>, 0 or more).
/// </summary>
/// <param name="Player">the computer player's index</param>
/// <param name="TargetId">the enemy building</param>
/// <param name="TargetView">the enemy building's view (its cell, owner, type, military values)</param>
/// <param name="Profile">the player's AI profile</param>
/// <param name="Ratio">the strength ratio of the attack that would be sent</param>
[ModApi]
public readonly record struct AiAttackQuery(int Player, EntityId TargetId, IBuildingView TargetView, AiProfileDef Profile, float Ratio)
{
    /// <summary>
    /// The candidate of an attack decision on the building <paramref name="Target"/> (0.3's shape).
    /// </summary>
    [Obsolete(AiAttackDeprecation.Message, DiagnosticId = AiAttackDeprecation.DiagnosticId)]
    public AiAttackQuery(int Player, Building Target, AiProfileDef Profile, float Ratio) : this(Player, Target.Id, Target, Profile, Ratio) { }

    /// <summary>
    /// The enemy building as the simulation's class (0.3's member): <see cref="TargetId"/> and <see cref="TargetView"/>.
    /// </summary>
    [Obsolete(AiAttackDeprecation.Message, DiagnosticId = AiAttackDeprecation.DiagnosticId)]
    public Building Target => (Building)TargetView;

    /// <summary>
    /// 0.3's deconstruction: the player, the enemy building as the simulation's class, the profile, the ratio.
    /// </summary>
    [Obsolete(AiAttackDeprecation.Message, DiagnosticId = AiAttackDeprecation.DiagnosticId)]
    public void Deconstruct(out int Player, out Building Target, out AiProfileDef Profile, out float Ratio)
    {
        Player = this.Player;
        Target = (Building)TargetView;
        Profile = this.Profile;
        Ratio = this.Ratio;
    }

    /// <summary>
    /// The profile's military mode.
    /// </summary>
    public AiMilitaryMode Mode => Profile.MilitaryMode;
}

/// <summary>
/// The deprecation of <see cref="AiAttackQuery"/>'s concrete building (0.4.0): a rule's query names the entity by id and carries
/// its read-only view (docs/remake/mod-surface.md, decision 2).
/// </summary>
[ModApi(Since = "0.4")]
public static class AiAttackDeprecation
{
    /// <summary>
    /// The compiler diagnostic (<c>docs/development.md</c> "Versions").
    /// </summary>
    public const string DiagnosticId = "SADK0007";

    /// <summary>
    /// The message of the deprecated members.
    /// </summary>
    public const string Message = "use TargetId and TargetView (IBuildingView); the building as the simulation's class goes in a future version";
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
/// [SlotImplementation]
/// public sealed class Cautious(IAiAttackRule below) : AiAttackLayer(below)
/// {
///     public override bool TooWeak(in AiAttackQuery q) => q.Ratio < 1f || base.TooWeak(q);   // twice as strong at least
/// }
/// ]]></code>
/// </summary>
[ModApi]
[Slot("ai.attack")]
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
/// core.game's <c>ai.attack</c>, the original's tests of S 005a0dd0 [known: disassembly S 005a0dd0..005a163a]: too weak below a
/// ratio of 0.25 (0.5 in the Safe mode; the profile's <see cref="AiLimitsSection.AttackWeakRatio"/> and
/// <see cref="AiLimitsSection.SafeAttackWeakRatio"/>); an attack when <c>sqrt(enemyStrength / max(ownStrength, 1)) · k + failed · 0.1 &lt;=
/// ratio</c>, each step a float.
/// </summary>
[SlotImplementation]
public sealed class OriginalAiAttack : IAiAttackRule
{
    /// <summary>
    /// The one object a world without a rule set falls back on (tests).
    /// </summary>
    public static OriginalAiAttack Instance { get; } = new();

    public bool TooWeak(in AiAttackQuery query) => query.Ratio < query.Profile.Limits.AttackWeakRatio || (query.Mode == AiMilitaryMode.Safe && query.Ratio < query.Profile.Limits.SafeAttackWeakRatio);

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
/// [SlotImplementation]
/// public sealed class VeteransCount(IAiStrengthRule below) : AiStrengthLayer(below)
/// {
///     public override float Soldier(in AiSoldierStrengthQuery q) => base.Soldier(q) * (q.Good.Health > 100 ? 1.5f : 1f);
/// }
/// ]]></code>
/// </summary>
[ModApi]
[Slot("ai.strength")]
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
/// core.game's <c>ai.strength</c>, the original's formulas: S 0059e6c0 (<see cref="AiMilitarySystem.SoldierStrength(int, int, int, int, int, int)"/>
/// with the hit damage and armour scaled by the sacrifice factors, <c>trunc(f32(value · factor) + 0.5)</c>) and S 0059f0b0
/// (<see cref="StrengthTally.RatioSquared"/>).
/// </summary>
[SlotImplementation]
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

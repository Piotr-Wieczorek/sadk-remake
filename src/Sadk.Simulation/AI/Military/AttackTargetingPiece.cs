using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Military;

/// <summary>
/// The names of the computer players' attack targeting (<see cref="IAiAttackTargeting"/>).
/// </summary>
[ModApi(Since = "0.4")]
public static class AiAttackTargetingNames
{
    /// <summary>
    /// The registry of the attack targeting's decisions.
    /// </summary>
    public const string Registry = "aiAttackTargeting";

    /// <summary>
    /// The base game's attack targeting (<see cref="AiAttackTargeting"/>, S 005a8750 and S 005a0dd0).
    /// </summary>
    public const string AttackTargeting = "ai.attackTargeting";
}

/// <summary>
/// <c>ai.attackTargeting</c>: where a computer player looks for its attacks (mod-surface.md A6): which players are its
/// targets, how much a low-resolution area of an enemy is worth, how wide the chosen area is
/// (<c>AttackTargetSelection::ChooseNewTarget</c> S 005a8750), and the key its candidate buildings in an area are tried by,
/// the highest first (<c>AttackExecution::Update</c> S 005a0dd0). The grid walk (x outer, y inner, the cells a slot holds
/// skipped), the start of −100, "strictly greater", the candidates' filter and the attack decision (<c>ai.attack</c>, a rule)
/// stay in <see cref="AiMilitarySystem"/>. Registered by name; extend it through <see cref="AiAttackTargeting"/>, the original's.
/// <para>
/// One object serves every match of the mod set: a piece keeps no state of a match. Asked only while a mod registers its own;
/// the base game runs the original's loops directly.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot(AiAttackTargetingNames.Registry, Pieces = true)]
public interface IAiAttackTargeting
{
    /// <summary>
    /// Whether the player at slot <paramref name="other"/> is one the computer player looks for targets of.
    /// </summary>
    bool IsTargetPlayer(AiPlayer player, int other);

    /// <summary>
    /// The worth of the low-resolution area <paramref name="cell"/> of the target player <paramref name="enemy"/>: the best
    /// area of every target player wins when strictly greater than the start, −100; <see cref="float.NegativeInfinity"/> for an
    /// area that is no candidate.
    /// </summary>
    float AreaValue(AiPlayer player, GridPos cell, int enemy);

    /// <summary>
    /// The radius (in map cells around <c>cell · 8</c>) of the chosen area, within which its candidate buildings lie.
    /// </summary>
    int Radius(AiPlayer player, GridPos cell, int enemy);

    /// <summary>
    /// The key a candidate building of an area is tried by (descending; an equal key keeps the first).
    /// </summary>
    float CandidateKey(AiPlayer player, Building candidate, AttackTarget area);
}

/// <summary>
/// The base game's attack targeting, <see cref="AiAttackTargetingNames.AttackTargeting"/> (<see cref="IAiAttackTargeting"/>): the
/// original's, S 005a8750 and S 005a0dd0.
/// <para>
/// A mod extends it by deriving from it and registering its class under the same name; a class that wraps the one before it
/// (a constructor taking <see cref="IAiAttackTargeting"/>) keeps every step it does not override.
/// </para>
/// <code><![CDATA[
/// [SlotImplementation(AiAttackTargetingNames.AttackTargeting)]
/// public sealed class HarbourRaids(IAiAttackTargeting below) : AiAttackTargeting(below)
/// {
///     // a harbour is tried before every other building of the area
///     public override float CandidateKey(AiPlayer player, Building candidate, AttackTarget area) =>
///         base.CandidateKey(player, candidate, area) + ((candidate.Definition.Size & 0x10) != 0 ? 1e6f : 0f);
/// }
/// ]]></code>
/// <para>
/// Completeness: the decisions of S 005a8750 (the players, the value, the radius 12) and the candidates' key of S 005a0dd0
/// complete; the loops are <see cref="AiMilitarySystem.ChooseNewAttackTarget"/> and the attack execution's.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(AiAttackTargetingNames.AttackTargeting)]
public class AiAttackTargeting : StackedPiece<AiAttackTargeting, IAiAttackTargeting>, IAiAttackTargeting
{
    /// <summary>
    /// The radius of a chosen area, 12 (S 005a8750).
    /// </summary>
    public const int OriginalRadius = 12;

    /// <summary>
    /// The base game's attack targeting (or a mod's that replaces it).
    /// </summary>
    public AiAttackTargeting() { }

    /// <summary>
    /// An attack targeting over the one registered before it.
    /// </summary>
    protected AiAttackTargeting(IAiAttackTargeting below) : base(below) { }

    /// <summary>
    /// The original's: an active player (<see cref="PlayerTable"/>) that is an enemy (<see cref="AiPlayer.IsEnemy"/>).
    /// </summary>
    public virtual bool IsTargetPlayer(AiPlayer player, int other) =>
        Below?.IsTargetPlayer(player, other) ?? (player.System.Players[other].Active && player.IsEnemy(other));

    /// <summary>
    /// The original's value of S 005a8750 (<see cref="AiMilitarySystem.AreaValueOf"/>).
    /// </summary>
    public virtual float AreaValue(AiPlayer player, GridPos cell, int enemy) =>
        Below?.AreaValue(player, cell, enemy) ?? player.Military.AreaValueOf(cell, enemy);

    /// <summary>
    /// The original's, <see cref="OriginalRadius"/>.
    /// </summary>
    public virtual int Radius(AiPlayer player, GridPos cell, int enemy) => Below?.Radius(player, cell, enemy) ?? OriginalRadius;

    /// <summary>
    /// The original's: the weight of the owner's buildings around the candidate (<see cref="Core.Game.Map.GameQuery.SumOwnBuildingWeightAround"/>).
    /// </summary>
    public virtual float CandidateKey(AiPlayer player, Building candidate, AttackTarget area) =>
        Below?.CandidateKey(player, candidate, area) ?? player.Map.Query.SumOwnBuildingWeightAround(candidate);
}

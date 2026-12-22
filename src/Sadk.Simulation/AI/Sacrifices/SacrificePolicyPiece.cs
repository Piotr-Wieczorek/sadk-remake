using Core.Game.Military;
using Core.Game.Navy;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Sacrifices;

/// <summary>
/// The names of the computer players' sacrifice policy (<see cref="IAiSacrificePolicy"/>).
/// </summary>
[ModApi(Since = "0.4")]
public static class AiSacrificePolicyNames
{
    /// <summary>
    /// The registry of the sacrifice policy's decisions.
    /// </summary>
    public const string Registry = "aiSacrificePolicy";

    /// <summary>
    /// The base game's sacrifice policy (<see cref="AiSacrificePolicy"/>, S 0059ce50, S 0059cb10, S 0059d120).
    /// </summary>
    public const string SacrificePolicy = "ai.sacrificePolicy";
}

/// <summary>
/// <c>ai.sacrificePolicy</c>: which sacrifices a computer player may use and at whom (mod-surface.md A7): whether a sacrifice is
/// usable by its category (<c>AiSacrificeState::CanUseSacrifice</c> S 0059ce50), whether its category's condition holds at the
/// start (<c>IsCategoryConditionMet</c> S 0059cb10), and the players it may be aimed at (<c>PickRandomTargetPlayer</c>
/// S 0059d120). The tests that stay in <see cref="AiSacrificeState"/>: a sacrifice in progress or without a definition is never
/// usable; the one logic random number that picks among the candidates (<c>rand % count</c>, none drawn without a candidate);
/// the manager's scoring, research and order. Registered by name; extend it through <see cref="AiSacrificePolicy"/>, the
/// original's.
/// <para>
/// One object serves every match of the mod set: a piece keeps no state of a match. The state's per-update facts
/// (<see cref="AiSacrificeState.HasSpottedEnemy"/>, <see cref="AiSacrificeState.OwnShipReady"/>,
/// <see cref="AiSacrificeState.EnemyShipReady"/>, <see cref="AiSacrificeState.InvolvedInFight"/>) are passed in with it. Asked
/// only while a mod registers its own; the base game runs <see cref="AiSacrificePolicy"/>'s static originals.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot(AiSacrificePolicyNames.Registry, Pieces = true)]
public interface IAiSacrificePolicy
{
    /// <summary>
    /// Whether the computer player may use the sacrifice <paramref name="def"/> (not in progress: tested before).
    /// </summary>
    bool CanUse(AiSacrificeState state, SacrificeDef def);

    /// <summary>
    /// Whether the condition of the sacrifice's category holds as it is started.
    /// </summary>
    bool ConditionMet(AiSacrificeState state, SacrificeDef def);

    /// <summary>
    /// The players the sacrifice may be aimed at, into <paramref name="candidates"/> (empty when asked; a player may stand more
    /// than once, which makes it likelier): one is drawn from them.
    /// </summary>
    void TargetCandidates(AiSacrificeState state, SacrificeDef def, List<int> candidates);
}

/// <summary>
/// The base game's sacrifice policy, <see cref="AiSacrificePolicyNames.SacrificePolicy"/> (<see cref="IAiSacrificePolicy"/>): the
/// original's, S 0059ce50, S 0059cb10 and S 0059d120.
/// <para>
/// A mod extends it by deriving from it and registering its class under the same name; a class that wraps the one before it
/// (a constructor taking <see cref="IAiSacrificePolicy"/>) keeps every step it does not override.
/// </para>
/// <code><![CDATA[
/// [SlotImplementation(AiSacrificePolicyNames.SacrificePolicy)]
/// public sealed class PeacefulPriests(IAiSacrificePolicy below) : AiSacrificePolicy(below)
/// {
///     // no sacrifice aimed at enemies
///     public override bool CanUse(AiSacrificeState state, SacrificeDef def) =>
///         def.Target != SacrificeTarget.Enemies && base.CanUse(state, def);
/// }
/// ]]></code>
/// <para>
/// Completeness: S 0059ce50, S 0059cb10 and the candidates of S 0059d120 complete (the draw in
/// <see cref="AiSacrificeState.PickTarget"/>).
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(AiSacrificePolicyNames.SacrificePolicy)]
public class AiSacrificePolicy : StackedPiece<AiSacrificePolicy, IAiSacrificePolicy>, IAiSacrificePolicy
{
    /// <summary>
    /// The base game's sacrifice policy (or a mod's that replaces it).
    /// </summary>
    public AiSacrificePolicy() { }

    /// <summary>
    /// A sacrifice policy over the one registered before it.
    /// </summary>
    protected AiSacrificePolicy(IAiSacrificePolicy below) : base(below) { }

    /// <inheritdoc/>
    public virtual bool CanUse(AiSacrificeState state, SacrificeDef def) => Below?.CanUse(state, def) ?? OriginalCanUse(state, def);

    /// <inheritdoc/>
    public virtual bool ConditionMet(AiSacrificeState state, SacrificeDef def) => Below?.ConditionMet(state, def) ?? OriginalConditionMet(state, def);

    /// <inheritdoc/>
    public virtual void TargetCandidates(AiSacrificeState state, SacrificeDef def, List<int> candidates)
    {
        if (Below is { } below) below.TargetCandidates(state, def, candidates);
        else OriginalTargetCandidates(state, def, candidates);
    }

    /// <summary>
    /// <c>CanUseSacrifice</c> S 0059ce50 by the category: economic needs an enemy when it is aimed at enemies
    /// (<see cref="PlayerTable.HasEnemyOf"/>; while a mod layers <c>sacrifice.targets</c>, a player the rule allows,
    /// <see cref="AiSacrificeState.HasTarget"/>); military and fight need a spotted enemy; navy a ready own ship when aimed at the
    /// owner, a ready enemy ship when aimed at enemies; an exchange is never usable here (the manager scores those); another
    /// category always.
    /// </summary>
    public static bool OriginalCanUse(AiSacrificeState state, SacrificeDef def) => def.Category switch
    {
        SacrificeCategory.Economic => def.Target != SacrificeTarget.Enemies || state.HasTarget(def),
        SacrificeCategory.Military or SacrificeCategory.Fight => state.HasSpottedEnemy,
        SacrificeCategory.Navy => def.Target switch
        {
            SacrificeTarget.Owner => state.OwnShipReady,
            SacrificeTarget.Enemies => state.EnemyShipReady,
            _ => true,
        },
        SacrificeCategory.Exchange => false,
        _ => true,
    };

    /// <summary>
    /// <c>IsCategoryConditionMet</c> S 0059cb10: military needs a spotted enemy; navy a ready own ship aimed at the owner, a ready
    /// enemy ship aimed at enemies; fight that the player is in a fight (not a spotted enemy, as <see cref="OriginalCanUse"/>
    /// asks); every other category holds.
    /// </summary>
    public static bool OriginalConditionMet(AiSacrificeState state, SacrificeDef def) => def.Category switch
    {
        SacrificeCategory.Military => state.HasSpottedEnemy,
        SacrificeCategory.Navy when def.Target == SacrificeTarget.Owner => state.OwnShipReady,
        SacrificeCategory.Navy when def.Target == SacrificeTarget.Enemies => state.EnemyShipReady,
        SacrificeCategory.Fight => state.InvolvedInFight,
        _ => true,
    };

    /// <summary>
    /// The candidates of <c>PickRandomTargetPlayer</c> S 0059d120 by the category, players in slot order: economic every active
    /// enemy (<see cref="AiPlayer.IsEnemy"/>); military every active enemy the player has spotted; navy the owner of every ready
    /// enemy ship in the navy's order; fight every active enemy the player attacks or is attacked by
    /// (<c>FightList::IsPlayerAttackingPlayer</c> S 005738c0, both ways). While a mod layers <c>sacrifice.targets</c> a candidate
    /// is a player the rule allows in place of an enemy (<see cref="AiSacrificeState.MayAimAt"/>): the start then accepts every
    /// one of them; with core.game's rule alone the candidates are the original's.
    /// </summary>
    public static void OriginalTargetCandidates(AiSacrificeState state, SacrificeDef def, List<int> candidates)
    {
        var player = state.Player;
        var players = player.System.Players;
        switch (def.Category)
        {
            case SacrificeCategory.Economic:
                for (int i = 0; i < PlayerTable.SlotCount; i++)
                    if (players[i].Active && state.MayAimAt(def, i)) candidates.Add(i);
                break;
            case SacrificeCategory.Military:
                for (int i = 0; i < PlayerTable.SlotCount; i++)
                    if (players[i].Active && state.MayAimAt(def, i) && player.GamePlayer.HasSpotted(i)) candidates.Add(i);
                break;
            case SacrificeCategory.Navy:
                if (player.World.TryGetSystem<NavySystem>(out var navy))
                    foreach (var ship in navy.Ships)
                        if (state.MayAimAt(def, ship.Owner) && AiSacrificeState.IsReady(ship)) candidates.Add(ship.Owner);
                break;
            case SacrificeCategory.Fight:
                if (player.World.TryGetSystem<MilitarySystem>(out var military))
                {
                    int me = player.GamePlayer.Index;
                    for (int i = 0; i < PlayerTable.SlotCount; i++)
                        if (players[i].Active && state.MayAimAt(def, i)
                            && (military.IsPlayerAttacking(me, i) || military.IsPlayerAttacking(i, me)))
                            candidates.Add(i);
                }
                break;
        }
    }
}

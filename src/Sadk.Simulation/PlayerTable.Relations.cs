using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <remarks>
/// <para>
/// The relations table of the remake (mod-surface.md A1): one symmetric relation per pair of slots, every pair
/// <see cref="PlayerRelation.ByTeam"/> until a mod sets another, kept in the players' rows and their record tails, and the rule
/// <c>players.hostility</c> (<see cref="IHostilityRule"/>) that reads it. The original has only the teams
/// (<c>Player::IsEnemyOf</c> S 005be280).
/// </para>
/// </remarks>
public sealed partial class PlayerTable
{
    RuleSlot<IHostilityRule>? hostility;

    /// <summary>
    /// The rule <see cref="Player.IsEnemyOf"/> and <see cref="Player.SharesSightWith"/> ask: the match's <c>players.hostility</c>
    /// while a mod layers it or a pair has a relation other than <see cref="PlayerRelation.ByTeam"/>; null while neither holds,
    /// when they compute the original's formula without asking.
    /// </summary>
    public IHostilityRule? Hostility { get; private set; }

    /// <summary>
    /// The relation of two slots (<see cref="PlayerRelation.ByTeam"/> for a slot with itself or an index that is no slot).
    /// </summary>
    [ModApi(Since = "0.4")]
    public PlayerRelation RelationOf(int player, int other) =>
        IsSlot(player) && player != other ? players[player].RelationTo(other) : PlayerRelation.ByTeam;

    /// <summary>
    /// Sets the relation of two distinct slots, for both (the table is symmetric), and announces it
    /// (<see cref="PlayerRelationChanged"/>) when it changed: a remake addition, which the base game never calls. Who is an enemy
    /// follows at once (<see cref="Player.IsEnemyOf"/>); what the two have seen is not changed: sight is shared from their next
    /// exploration on, and <see cref="RevealAllies"/> marks the players that now share it as spotted.
    /// </summary>
    [ModApi(Since = "0.4")]
    public void SetRelation(int player, int other, PlayerRelation relation)
    {
        if (!IsSlot(player) || !IsSlot(other) || player == other) return;
        var before = players[player].RelationTo(other);
        if (before == relation) return;
        players[player].SetRelation(other, relation);
        players[other].SetRelation(player, relation);
        UpdateHostility();
        World.Emit(new PlayerRelationChanged(Math.Min(player, other), Math.Max(player, other), before, relation));
    }

    /// <summary>
    /// <see cref="Player.IsEnemyOf"/> of two slots: false for an index that is no slot.
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool IsEnemy(int player, int other) => IsSlot(player) && IsSlot(other) && players[player].IsEnemyOf(players[other]);

    /// <summary>
    /// <see cref="Player.SharesSightWith"/> of two slots: false for an index that is no slot.
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool SharesSight(int player, int other) => IsSlot(player) && IsSlot(other) && players[player].SharesSightWith(players[other]);

    // the rule is held while a mod layers it or a relation is set; the players ask it then (Hostility)
    void UpdateHostility()
    {
        if (hostility is null) return;
        bool asked = !hostility.IsBase;
        for (int i = 0; i < SlotCount && !asked; i++)
            for (int j = 0; j < SlotCount && !asked; j++)
                asked = players[i].RelationTo(j) != PlayerRelation.ByTeam;
        Hostility = asked ? hostility.Top : null;
    }
}

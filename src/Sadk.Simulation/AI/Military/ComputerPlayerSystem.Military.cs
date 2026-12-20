using Core.Game.Military;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <remarks>
/// <para>
/// The fight hooks of the computer players (ai-player.md §3.13, §4 "Event-driven entries"): the military calls them through
/// IMilitaryAi. Each forwards to the computer player of the fight's attacker (+0x18), then of its defender (+0x1c), when that
/// one is active (bActive), as the original's free functions do; the attack watches, their rolls and the fight history are
/// the player's (AI/Military/AiPlayer.Military.cs).
/// </para>
/// </remarks>
public sealed partial class ComputerPlayerSystem
{
    /// <summary>
    /// <c>Fight::SetTargetBuilding</c> S 00570760 (only while the fight has no defender) → <c>AIPlayers_AddAttackWatchForFight</c>
    /// S 0053be90: <c>MilitarySystem::AddAttackWatch</c> S 00585cd0 for the attacker's, then the defender's active computer player
    /// (the defender draws its defence score and the ignore roll, §3.13).
    /// </summary>
    public void FightCreated(Fight fight)
    {
        if (Party(fight.AttackerPlayer) is { } attacker) attacker.Military.AddAttackWatch(fight);
        if (Party(fight.DefenderPlayer) is { } defender) defender.Military.AddAttackWatch(fight);
    }

    /// <summary>
    /// <c>Fight::dtor</c> S 00571790 → <c>AIPlayers_RemoveAttackWatchForFight</c> S 0053bed0: <c>MilitarySystem::RemoveAttackWatch</c>
    /// S 00585810 for both parties' active computer players.
    /// </summary>
    public void FightRemoved(Fight fight)
    {
        if (Party(fight.AttackerPlayer) is { } attacker) attacker.Military.RemoveAttackWatch(fight);
        if (Party(fight.DefenderPlayer) is { } defender) defender.Military.RemoveAttackWatch(fight);
    }

    /// <summary>
    /// <c>AIPlayers_RecordFightInHistory</c> S 0053bf10, when the start countdown runs out in <c>Fight::Update</c> S 005715a0 right
    /// after the defenders were dispatched: <c>MilitarySystem::RecordFightStart</c> S 005855e0 for both parties' active computer
    /// players.
    /// </summary>
    public void RecordFight(Fight fight)
    {
        if (Party(fight.AttackerPlayer) is { } attacker) attacker.Military.RecordFightStart(fight);
        if (Party(fight.DefenderPlayer) is { } defender) defender.Military.RecordFightStart(fight);
    }

    // [deviation: crash] S 0053bf10: the original indexes players[] with the fight's player unchecked; a non-slot index (none)
    // has no computer player here
    public AI.AiPlayer? Party(int player) =>
        PlayerTable.IsSlot(player) && player < players.Length && players[player].Active ? players[player] : null;
}

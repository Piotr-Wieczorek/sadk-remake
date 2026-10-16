namespace Sadk.Engine.Simulation;

/// <summary>
/// A player was eliminated: the victory tick found no headquarters-type building (depot, casern and territory building: the
/// castle) of the slot (<c>VictoryConditions::CheckPlayerEliminated</c> S 00535b90; players-victory.md §3.6.1). The original
/// also eliminates the unused slots on the first tick; the event is raised for them too. What the local player is told
/// (the <c>!DEFEAT</c> letter) comes as <see cref="MessagePosted"/>.
/// </summary>
/// <param name="Index">The player slot 0..7.</param>
/// <param name="Tick">The logic tick of the elimination (the slot's <c>stateTime</c>).</param>
/// <param name="WasActive">The slot holds a player (false for the unused slots of the first tick).</param>
public sealed record PlayerDefeated(int Index, int Tick, bool WasActive) : SimEvent;

/// <summary>
/// A side has won (<c>VictoryConditions::DeclareWinner</c> S 00535990; players-victory.md §3.7): the winner's side has
/// <c>won</c> set, its still-playing enemies have lost. The original's own consumers of the moment are services and
/// presentation: the referee's <c>FinishGame</c> (0xDC0) with the avatar of <paramref name="Declared"/>'s slot, the user profile's
/// map completion when the local player is among <paramref name="Winners"/>, and the victory or defeat screen. The simulation
/// goes on ticking.
/// </summary>
/// <param name="Winners">The slots with <c>won</c> set after the declaration, ascending (allies eliminated earlier included).</param>
/// <param name="Declared">The slot the declaration was made for: the lowest index of the winning side that was still playing.</param>
/// <param name="Losers">The slots that lost by this declaration (state 2), ascending.</param>
/// <param name="Tick">The logic tick.</param>
public sealed record MatchDecided(IReadOnlyList<int> Winners, int Declared, IReadOnlyList<int> Losers, int Tick) : SimEvent;

/// <summary>
/// The win condition became quest 0 of the quest list (<c>VictoryCond_ActivateQuest</c> S 0053a8b0 at tick 0 in every mode but
/// 5; quests-sacrifices-stats.md §3.1.4): the quest panel shows the text key <paramref name="Key"/>
/// (<c>!VictoryCond_&lt;mode&gt;</c>, with a <c>_desc</c> key beside it).
/// </summary>
/// <param name="WinCondition">The match's win condition (0 endless, 1 destroy all enemies, 2 conquer, 3 coins).</param>
/// <param name="Key">The quest's text key.</param>
public sealed record VictoryQuestStarted(int WinCondition, string Key) : SimEvent;

/// <summary>
/// A player's progress towards the win condition changed (<c>VictoryCond_UpdateProgress</c> S 0053a770; the quest-0 text
/// <c>"&lt;current&gt;/&lt;goal&gt;"</c> of <c>VictoryCond_UpdateQuestText</c> S 0053a9d0, which the original writes for its local
/// player only): mode 1 enemies without a castle of all enemies, mode 2 the territory percent of 75, mode 3 the coins of 100.
/// The values are the player's own, not the team sum the win test adds up.
/// </summary>
/// <param name="Player">The player slot.</param>
/// <param name="Current">The current value.</param>
/// <param name="Goal">The goal.</param>
public sealed record VictoryProgress(int Player, int Current, int Goal) : SimEvent;

/// <summary>
/// What the presentation reads of the victory conditions (<c>ai::game::VictoryConditions</c>, players-victory.md §2.3): per
/// slot the state, the <c>won</c> flag, the state's tick and the progress; whether a slot's side has reached the condition
/// (the quest-0 finished flag of the local player). The victory conditions are not saved and not in the checksum.
/// </summary>
public interface IVictoryView
{
    /// <summary>
    /// The match's win condition (<c>MapInfo+0x1c8</c>): 0 endless, 1 destroy all enemies, 2 conquer, 3 coins, 5 scenario.
    /// </summary>
    int WinCondition { get; }

    /// <summary>
    /// The slot's state: 0 playing, 1 eliminated, 2 lost (another side won), 3 quest failed.
    /// </summary>
    int StateOf(int player);

    /// <summary>
    /// The slot is on the winning side.
    /// </summary>
    bool HasWon(int player);

    /// <summary>
    /// The slot's <c>stateTime</c>: the tick of its elimination, or of a declaration made for it (players-victory.md §3.7: a
    /// declaration writes the winner's entry only).
    /// </summary>
    int StateTimeOf(int player);

    /// <summary>
    /// <c>VictoryConditions::IsVictoryReached</c> S 00535870 for the slot (the quest-0 finished flag when it is the local
    /// player's).
    /// </summary>
    bool IsVictoryReached(int player);

    /// <summary>
    /// The slot's own progress and goal (<see cref="VictoryProgress"/>); (0, 0) in modes without one.
    /// </summary>
    (int Current, int Goal) ProgressOf(int player);
}

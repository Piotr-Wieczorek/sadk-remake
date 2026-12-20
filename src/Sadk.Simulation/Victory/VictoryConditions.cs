using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Victory;

/// <summary>
/// One slot's progress record (<c>ai::game::VictoryPlayerEntry</c>, 0x1c bytes, players-victory.md §2.3), refreshed every tick
/// while the slot plays (<c>VictoryCond_UpdateProgress</c> S 0053a770). The original's <c>active</c> (+0x04) and +0x18 bytes
/// have no reader and are left out. Free state: core.game's conditions write it in their <see cref="IVictoryCondition.UpdateProgress"/>,
/// and a mod's condition that derives from one of them may too.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class VictoryEntry
{
    /// <summary>
    /// +0x08: the player's coin counter (mode 3).
    /// </summary>
    public int Mode3Value { get; set; }

    /// <summary>
    /// +0x0c: the player's latest territory percent (mode 2).
    /// </summary>
    public int Mode2Value { get; set; }

    /// <summary>
    /// +0x10: the active players that are enemies of this one (mode 1).
    /// </summary>
    public int EnemyCount { get; set; }

    /// <summary>
    /// +0x14: <see cref="EnemyCount"/> minus the castles of enemies (mode 1): a count of buildings, so an enemy with two
    /// castles lowers it by two.
    /// </summary>
    public int EnemiesWithoutHq { get; set; }
}

/// <summary>
/// The victory conditions (<c>ai::game::VictoryConditions</c>, 0x12c bytes, <c>NLogic::System+0xf0</c>; players-victory.md
/// §2.3): a progress record per slot, and per slot the <c>won</c> flag (+0xe0), the state (+0xe8: 0 playing, 1 eliminated,
/// 2 lost, 3 quest failed) and the state's tick (+0x108). <c>VictoryConditions::Init</c> S 005357c0 sets them all to 0 at the
/// set-up. The original neither saves them nor hashes them (§7, §8): a loaded game re-derives the eliminations and declares
/// the winner again; the remake saves them in a section of its own (<see cref="VictorySystem.Save"/>), so a loaded match goes on
/// as the uninterrupted one. The states are written by the victory system's operations (<see cref="VictorySystem.CheckPlayerEliminated"/>,
/// <see cref="VictorySystem.DeclareWinner"/>, <see cref="VictorySystem.DeclareLoser"/>), which emit their events.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class VictoryConditions
{
    /// <summary>
    /// The states of a slot.
    /// </summary>
    public const int Playing = 0, Eliminated = 1, Lost = 2, QuestFailed = 3;

    readonly VictoryEntry[] entries = Enumerable.Range(0, PlayerTable.SlotCount).Select(_ => new VictoryEntry()).ToArray();

    /// <summary>
    /// +0x00: the progress records.
    /// </summary>
    public IReadOnlyList<VictoryEntry> Entries => entries;

    /// <summary>
    /// +0xe0: the slot is on the winning side.
    /// </summary>
    public bool[] Won { get; } = new bool[PlayerTable.SlotCount];

    /// <summary>
    /// +0xe8: the slot's state.
    /// </summary>
    public int[] State { get; } = new int[PlayerTable.SlotCount];

    /// <summary>
    /// +0x108: the tick of the slot's state change, with the original's indexing (players-victory.md §3.7: a declaration
    /// writes the winner's entry, never the loser's or the ally's).
    /// </summary>
    public int[] StateTime { get; } = new int[PlayerTable.SlotCount];

    /// <summary>
    /// The canonical form for the full state hash: per slot the record, won, state and tick.
    /// </summary>
    public void WriteState(ChecksumWriter w)
    {
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            var e = entries[i];
            w.Int32(e.Mode3Value);
            w.Int32(e.Mode2Value);
            w.Int32(e.EnemyCount);
            w.Int32(e.EnemiesWithoutHq);
            w.Bool(Won[i]);
            w.Int32(State[i]);
            w.Int32(StateTime[i]);
        }
    }
}

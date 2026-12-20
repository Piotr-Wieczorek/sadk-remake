using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.ReadModel.Queries;

// The players as the interface shows them (docs/remake/sim-boundary.md §4.4, "The interface's reads"): the player table's rows
// as plain data, watched for the whole match, so the panels, the avatars, the music and the rules of who is shown to whom read
// a copy on the main thread and never the table.

/// <summary>
/// What the interface reads of a player (<see cref="IPlayerView"/>) with the slot's victory state, as plain data of one tick.
/// </summary>
/// <param name="Index">the slot</param>
/// <param name="Active">the slot holds a player</param>
/// <param name="Name">the name, a text key when <paramref name="NameIsKey"/></param>
/// <param name="NameIsKey">the name is a text key (a computer's localised name)</param>
/// <param name="Kind">the slot's kind</param>
/// <param name="Tribe">the tribe, null for none</param>
/// <param name="ColorIndex">the colour index</param>
/// <param name="Team">the team, −1 for none</param>
/// <param name="State">the start resources the player was created with (<see cref="IPlayerView.State"/>)</param>
/// <param name="MinesNeedFood"><c>Player::IsStateNotDefault</c> S 005be330</param>
/// <param name="Spotted">bit <c>i</c>: the player has spotted slot <c>i</c>'s</param>
/// <param name="Reached">bit <c>i</c>: the player has reached slot <c>i</c>'s</param>
/// <param name="VictoryState">the slot's victory state (<see cref="IVictoryView.StateOf"/>: 0 playing), 0 without the view</param>
[ModApi(Since = "0.3")]
public readonly record struct PlayerRow(int Index, bool Active, string Name, bool NameIsKey, SlotKind Kind, RegistryEntry? Tribe,
                                        int ColorIndex, int Team, int State, bool MinesNeedFood, uint Spotted, uint Reached, int VictoryState)
{
    /// <summary>
    /// The row of a slot without a player.
    /// </summary>
    public static PlayerRow None(int index) => new(index, false, "", false, SlotKind.Closed, null, 0, -1, 0, false, 0, 0, 0);

    /// <summary>
    /// Bit <c>i</c>: the player is slot <c>i</c>'s enemy (<see cref="IPlayerView.IsEnemyOf"/>: <c>players.hostility</c>, the
    /// original's team formula S 005be280 in the base game).
    /// </summary>
    [ModApi(Since = "0.4")]
    public uint Enemies { get; init; }

    /// <summary>
    /// The player is the other slot's enemy (<see cref="Enemies"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool IsEnemyOf(int other) => other is >= 0 and < 32 && (Enemies >> other & 1) != 0;

    /// <summary>
    /// The player has spotted the other slot's (<see cref="IPlayerView.HasSpotted"/>).
    /// </summary>
    public bool HasSpotted(int other) => other is >= 0 and < 32 && (Spotted >> other & 1) != 0;

    /// <summary>
    /// The player has reached the other slot's (<see cref="IPlayerView.HasReached"/>).
    /// </summary>
    public bool HasReached(int other) => other is >= 0 and < 32 && (Reached >> other & 1) != 0;

    /// <summary>
    /// The row of a player as its view answers now; on the thread that holds the world.
    /// </summary>
    public static PlayerRow Of(IPlayerView p, IVictoryView? victory, int slots)
    {
        uint spotted = 0, reached = 0, enemies = 0;
        for (int other = 0; other < slots && other < 32; other++)
        {
            if (p.HasSpotted(other)) spotted |= 1u << other;
            if (p.HasReached(other)) reached |= 1u << other;
            if (p.IsEnemyOf(other)) enemies |= 1u << other;
        }
        return new(p.Index, p.Active, p.Name, p.NameIsKey, p.Kind, p.Tribe, p.ColorIndex, p.Team, p.State, p.MinesNeedFood, spotted, reached,
            victory?.StateOf(p.Index) ?? 0) { Enemies = enemies };
    }
}

/// <summary>
/// Every slot's row of the player table (<see cref="PlayerRow"/>), in slot order; empty without the table. Watched by the match
/// for as long as it runs: the answer is filled into the array it gave before.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record PlayerRows : IWorldRefill<PlayerRow[]>
{
    public PlayerRow[] Answer(IWorldView live, PlayerRow[]? into)
    {
        if (live.View<IPlayersView>() is not { } players) return Array.Empty<PlayerRow>();
        int slots = PlayerTable.SlotCount;
        if (into is null || into.Length != slots) into = new PlayerRow[slots];
        var victory = live.View<IVictoryView>();
        for (int i = 0; i < slots; i++)
            into[i] = PlayerRow.Of(players.PlayerOf(i), victory, slots);   // an empty slot's player answers too, with Active false
        return into;
    }
}

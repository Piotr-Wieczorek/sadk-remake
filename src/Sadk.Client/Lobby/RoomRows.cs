using Sadk.Session.Net;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// The room's player rows (<see cref="LobbySetupGameDialog"/>) as rules without Godot: which rows the layout has, how many seats a
/// room on a map opens, which row shows its slot, and the team and start position buttons' next values
/// (<c>docs/sim/match-setup-room.md</c> §2.1, §3.6; docs/remake/multiplayer.md §2 "The slot count").
/// </summary>
public static class RoomRows
{
    /// <summary>
    /// The rows of <c>lobbySetupGameDialog.xml</c>, row <c>i</c> = slot <c>i</c> of the session: the original's six
    /// (<c>PlayerOne</c> .. <c>PlayerSix</c>, table S 0087a720) and the remake's <c>PlayerSeven</c> and <c>PlayerEight</c>
    /// (core.game's <c>patches/lobby-rows.xml</c>), as many as a session has slots (<see cref="SessionDescription.MaxSlots"/>).
    /// </summary>
    public static readonly IReadOnlyList<string> Names =
        ["PlayerOne", "PlayerTwo", "PlayerThree", "PlayerFour", "PlayerFive", "PlayerSix", "PlayerSeven", "PlayerEight"];

    /// <summary>
    /// How many rows the room has.
    /// </summary>
    public static int Count => Names.Count;

    /// <summary>
    /// The seats a room on a map of <paramref name="mapPlayers"/> players opens: at least two, at most the rows. A map of up to six
    /// keeps the session's six slots (<see cref="SessionDescription.DefaultSlotCount"/>); one of seven or eight grows it.
    /// </summary>
    public static int Seats(int mapPlayers) => Math.Clamp(mapPlayers, 2, Count);

    /// <summary>
    /// Whether row <paramref name="row"/> shows its slot (<c>UpdatePlayerRow</c> S 00454cf0): the description has the slot, it lies
    /// below the room's player count and is not cleared. Any other row shows <c>!LOBBY_SLOT_DISABLED</c> with its controls hidden and
    /// sends nothing: in a room of six slots rows seven and eight, in a room on a map of four rows five to eight.
    /// </summary>
    public static bool Shows(SessionDescription d, int row) =>
        row >= 0 && row < d.Slots.Length && row < d.MaxPlayers && d.Slots[row].State != SlotState.Cleared;

    /// <summary>
    /// The team button's next value (<c>OnCycleTeam</c> S 00453290): the team + 1, and -1 (a random team, drawn at the loading
    /// start, <c>AssignRandomPlayerIndicesAndTeams</c> S 00413930) once that reaches the human and computer slots. With eight
    /// such slots eight teams can be chosen, so eight players can each have their own (the maintainer, 2026-12-21: no cap); a
    /// team without an emblem shows its number (<see cref="TeamEmblems"/>).
    /// </summary>
    public static sbyte NextTeam(SessionDescription d, int row)
    {
        int occupied = d.Slots.Count(s => s.Kind is SlotKindNet.Human or SlotKindNet.Ai);
        int next = d.Slots[row].Team + 1;
        return (sbyte)(next >= Math.Max(1, occupied) ? -1 : next);
    }

    /// <summary>
    /// The start position button's next value (<c>OnCycleStartPosition</c> S 00453460): the position + 1, and -1 (random) once that
    /// reaches the room's player count.
    /// </summary>
    public static sbyte NextStart(SessionDescription d, int row)
    {
        int current = d.Slots[row].PlayerIndex == 0xff ? -1 : d.Slots[row].PlayerIndex;
        int next = current + 1;
        return (sbyte)(next >= d.MaxPlayers ? -1 : next);
    }
}

using Sadk.Net.Lobby;
using Sadk.Session.Net;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// The online lobby's rooms are the remake's: a host opens a room on the remake's protocol
/// (<see cref="NetSession.RemakeProtocolVersion"/>) with the mod set's content hash as the join's second gate, as a LAN host
/// does (<see cref="LanOverlay"/>), and announces it with that protocol in its description; the game list shows only such
/// rooms. The lobby server keeps a game's description as the host sends it and hands it to every browser unread, so the
/// version in it is what tells a remake's room from an original client's.
/// </summary>
public static class LobbyRooms
{
    /// <summary>
    /// A listed game is a remake's room: its description (<see cref="LobbyGameInfo.TryParseDescription"/>) carries the
    /// remake's protocol. An original client's game (its build version, 34688) or one whose description does not read is
    /// not.
    /// </summary>
    public static bool IsRemakeRoom(LobbyGameInfo game) => game.BuildVersion == NetSession.RemakeProtocolVersion;

    /// <summary>
    /// The games of the lobby's list a remake can join, in the list's order (<see cref="IsRemakeRoom"/>).
    /// </summary>
    public static IReadOnlyList<LobbyGameInfo> RemakeRooms(IEnumerable<LobbyGameInfo> games) => games.Where(IsRemakeRoom).ToList();

    /// <summary>
    /// The session options of a lobby host: the player's lobby name and id, the remake's protocol, the mod set's content
    /// hash (<see cref="NetSession.ContentHash(Sadk.Engine.Simulation.MatchIdentity)"/>).
    /// </summary>
    public static NetSessionOptions HostOptions(string userName, uint permId, int contentHash) => new()
    {
        Name = userName,
        ProtocolVersion = NetSession.RemakeProtocolVersion,
        ContentHash = contentHash,
        AvatarId = (int)permId,
    };

    /// <summary>
    /// The session options of a lobby joiner: as the host's (<see cref="HostOptions"/>), with the password typed for the
    /// room and the lookup of the room's map among the installed ones.
    /// </summary>
    public static NetSessionOptions JoinOptions(string userName, uint permId, int contentHash, string? password, Func<NetGuid, string, string?> findMap) =>
        HostOptions(userName, permId, contentHash) with { Password = password, FindMap = findMap };

    /// <summary>
    /// The description a host announces its room with (<c>LobbyServerList_BuildGameDescription</c> S 0046a850,
    /// <see cref="LobbyGameInfo.BuildDescription"/>): the remake's protocol, the room's start resources, win condition, fog of
    /// war and wager, the names of the humans in its slots, and what the room needs of a player (<see cref="RoomNeeds"/>).
    /// </summary>
    public static string Description(SessionDescription room) =>
        LobbyGameInfo.BuildDescription(NetSession.RemakeProtocolVersion, room.StartResources, room.WinCondition, room.FogOfWar, room.Wager,
            HumanNames(room), room.Needs?.ToText(RoomNeeds.EntryLength) ?? "");

    /// <summary>
    /// What a listed room needs of a player; null for one that does not say.
    /// </summary>
    public static RoomNeeds? NeedsOf(LobbyGameInfo game) => RoomNeeds.Parse(game.Needs, game.MapName);

    /// <summary>
    /// The names of the room's humans, in slot order.
    /// </summary>
    public static string[] HumanNames(SessionDescription room) =>
        room.Slots.Where(s => s.Kind == SlotKindNet.Human && s.IsFilled).Select(s => s.Name).ToArray();
}

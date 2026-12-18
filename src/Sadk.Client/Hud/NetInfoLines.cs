using Sadk.Session.Net;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The texts of the network info dialog (<see cref="NetInfoDialog"/>), without Godot: <c>nMenu::NetInfo::RefreshInfo</c> S 005fd5a0
/// (frontend-screens.md §3.11). One line per active player: <c>Player #&lt;n + 1&gt;: </c>, the name, <c>!Team &lt;team + 1&gt;</c>,
/// the session slot's kind (<c>!OPEN</c>, <c>!USER</c>, <c>!AI</c>, <c>!CLOSED</c>) and the connection column: <c>!Host</c> or
/// <c>!Client</c>, <c>, </c> and the connection, then <c>(+)</c> for a filled slot (<c>PlayerInfo::IsFilled</c> S 00414ed0), else
/// <c>(-)</c>. The original names the line the player chose in its options there (<c>!NONE</c>, <c>!MODEM</c>, <c>!ISDN</c>,
/// <c>!DSL/CABLE</c>, <c>!LAN</c>; <c>PlayerInfo::GetConnectionType</c> S 00414d50); the remake names the way the player came in to
/// the host instead (<see cref="NetSession.WayInOf"/>, docs/remake/multiplayer.md §3): its own network, direct, punched or relayed,
/// <c>!NONE</c> for the host and the computer players, who came by none. The last line: <c>V&lt;version&gt;, Synchron: </c>,
/// <c>!Yes</c> or <c>!No</c> and in a network match <c>, &lt;net tick length&gt;</c>.
/// </summary>
public static class NetInfoLines
{
    /// <summary>
    /// One player's line: the five columns <c>id</c>, <c>name</c>, <c>team</c>, <c>controller</c> and <c>net</c>, in the game's
    /// language.
    /// </summary>
    public readonly record struct Line(string Id, string Name, string Team, string Controller, string Net);

    /// <summary>
    /// The text key of a way in: the remake's four words (core.game's text tables), <c>!NONE</c> (the original's) for none.
    /// </summary>
    public static string WayKey(LinkPath way) => way switch
    {
        LinkPath.Lan => "!core.game.net.way.lan",
        LinkPath.Direct => "!core.game.net.way.direct",
        LinkPath.Punched => "!core.game.net.way.punched",
        LinkPath.Relayed => "!core.game.net.way.relayed",
        _ => "!NONE",
    };

    /// <summary>
    /// The text key of a session slot's kind (<c>PlayerInfo::GetKind</c> S 00414d70): 0 <c>!OPEN</c>, 1 <c>!USER</c>, 2 <c>!AI</c>,
    /// 3 <c>!CLOSED</c>.
    /// </summary>
    public static string KindKey(SlotKindNet kind) => kind switch
    {
        SlotKindNet.Open => "!OPEN",
        SlotKindNet.Human => "!USER",
        SlotKindNet.Ai => "!AI",
        SlotKindNet.Closed => "!CLOSED",
        _ => "",
    };

    /// <summary>
    /// A player's line.
    /// </summary>
    /// <param name="index">the player index (the row)</param>
    /// <param name="name">the player's name as shown</param>
    /// <param name="team">the player's team (the player table's; shown plus one). A player without a team (-1) shows an empty
    /// column: the original asks its table for <c>!Team 0</c>, a key it does not have, and shows the key (a UI fix of the remake)</param>
    /// <param name="slot">the session slot of that player index (<c>EventGameInformation::FindSlotByPlayerIndex</c> S 00413380),
    /// null for none: then the controller and connection columns stay empty</param>
    /// <param name="way">how the slot's player came in to the host</param>
    /// <param name="localize">a text key in the game's language</param>
    public static Line Of(int index, string name, int team, SessionSlot? slot, LinkPath way, Func<string, string> localize)
    {
        string controller = slot is null ? "" : localize(KindKey(slot.Kind));
        string net = slot is null ? ""
            : localize(slot.PlayerId == NetIds.Host ? "!Host" : "!Client") + ", " + localize(WayKey(way)) + (slot.IsFilled ? "(+)" : "(-)");
        return new Line($"Player #{index + 1}: ", name, team < 0 ? "" : localize($"!Team {team + 1}"), controller, net);
    }

    /// <summary>
    /// The last line (<c>sync</c>): the version, <c>Synchron: </c> (the original's words, not a text key) with <c>!Yes</c> or
    /// <c>!No</c>, and the net tick length when there is a session (the original's role is not 0). The separator is <c>, </c>:
    /// the original's <c> - </c> needs a global that only ever holds 0 [inferred] (frontend-screens.md §3.11).
    /// </summary>
    public static string Sync(string version, bool inSync, int? netTickLength, Func<string, string> localize) =>
        $"V{version}, Synchron: {localize(inSync ? "!Yes" : "!No")}" + (netTickLength is { } n ? $", {n}" : "");
}

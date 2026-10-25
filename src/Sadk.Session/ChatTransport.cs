namespace Sadk.Session;

/// <summary>
/// Who a chat line goes to: every player (<c>EventText 0x30006</c>, <c>NComm_Manager::SendChatToAll</c> S 00410410), or the
/// sender's team (<c>0x30007</c>, <c>SendTeamChat</c> S 00409f60; the in-match chat sends it while Shift is held).
/// </summary>
public enum ChatScope : byte
{
    All = 0,
    Team = 1,
}

/// <summary>
/// A chat line as it arrives: the sender's player index (<c>PlayerInfo::GetPlayerIndex</c>, the line's sender tag), the
/// sender's name (<c>PlayerInfo::GetPlayerName</c> of its session slot), who it went to and the text.
/// </summary>
public readonly record struct ChatMessage(int Sender, string SenderName, ChatScope Scope, string Text);

/// <summary>
/// The seam between the in-match chat and the way its lines travel: the original's <c>NComm_Manager</c> chat calls, reduced
/// to what the chat needs. The chat hands a typed line to <see cref="Send"/> and shows only what comes back through
/// <see cref="Received"/>: the original adds nothing to its chat in the send path; its manager applies a line it broadcasts
/// locally as well (<c>BroadcastEvent</c> S 0040fd80 → <c>HandleEvent</c> S 0040e560 → <c>OnChatToAll</c> S 0040e400 → the
/// chat sink, <c>nMenu::Game::OnChatToAll</c> S 005ef320), and a team line reaches the sender as one of its team's targets
/// (<c>SendEvent</c> S 00408b60 to the local id dispatches locally; <c>ArePlayersAllied</c> S 00413780 is true for the same
/// index), so a sender sees its own line. Chat lines are session events, not game commands: they do not pass the command
/// queue, the command log or the checksums.
/// <para>
/// <see cref="OfflineChat"/> is the offline game (role 0, <c>DummyNetwork</c>). A network transport implements the same two
/// members with the original's events: [TODO] S 00410410, S 00409f60, S 0040e560: <c>EventText</c> (sender net id, sender
/// slot, text) broadcast to every peer for <see cref="ChatScope.All"/>, sent to each human, filled slot of the sender's team
/// for <see cref="ChatScope.Team"/>; on receipt a team line is shown only when <c>ArePlayersAllied(sender, local)</c>.
/// </para>
/// </summary>
public interface IChatTransport
{
    /// <summary>
    /// Sends a line of the local player. An empty line sends nothing (S 00410410 logs "Empty Chat Message" and returns true).
    /// </summary>
    void Send(ChatScope scope, string text);

    /// <summary>
    /// A line arrived, the local player's own lines included.
    /// </summary>
    event Action<ChatMessage>? Received;
}

/// <summary>
/// The offline game's chat (role 0): the manager runs on <c>DummyNetwork</c>, whose send is a stub (<c>Broadcast_Stub</c>
/// S 0041eca0), and is in the state <c>GameStarting</c> from <c>Game::OnEnter</c> on (<c>BeginGameStarting</c> S 0040b170),
/// so <c>BroadcastEvent</c> S 0040fd80 applies a line locally at once; the local session slot is the only human one, so a
/// team line comes back to it as well. Every line is therefore shown as the local player's, at once, inside the call.
/// </summary>
/// <param name="player">the local player's index (the line's sender tag)</param>
/// <param name="name">the local player's session name (<c>NComm_GetLocalPlayerName</c> S 0041f4e0)</param>
public sealed class OfflineChat(int player, string name) : IChatTransport
{
    public event Action<ChatMessage>? Received;

    public void Send(ChatScope scope, string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        Received?.Invoke(new ChatMessage(player, name, scope, text));
    }

    /// <summary>
    /// The local player's session name offline: <c>NComm_GetLocalPlayerName</c> S 0041f4e0 takes the user profile's name
    /// (<c>UserProfile +0x40</c>) and, when it is empty, the program's literal <c>default</c>. The remake has no user profile
    /// yet ([TODO] S 0041f4e0: the profile's name), so the name is that literal.
    /// </summary>
    public static string LocalName(string? profileName) => string.IsNullOrEmpty(profileName) ? "default" : profileName;
}

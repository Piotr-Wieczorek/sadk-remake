using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Session.Net;

namespace Core.Game.Rendering.Messages;

/// <summary>
/// The game screen as the network session's message sink (<c>NComm::IMessageCallbacks</c>, face Game+0x1c4, registered at
/// manager +0x3c4 by <c>nMenu::Game::OnEnter</c> S 005eed00 before the world is built): all three of its slots are
/// <c>nMenu::Game::ShowCommMessageAsLetter</c> S 005eb120, which adds the sink's text as a letter (message type 8,
/// <c>PlayerMessages_SendLetterToPlayer</c> S 005c05b0, an empty second text, no cell) to the local player's message list
/// (Game+0xfff4, the entry <c>PlayerTable::FindLocalPlayer</c> S 005bdda0 found at the match's start). So a join, a leave,
/// a kick and the checksum letters (<c>!DESYNC DETECTED</c>, <c>!RESYNC DETECTED</c>, <c>!NO SYNC START</c>) stand in the
/// match's message list (<c>menuingame.xml</c> <c>messages</c>) as any letter does: the letter's icon and the list's sound of
/// a new message (<c>uiMessage0</c>; the kind <see cref="MessageKinds.Letter"/>), the message lifetime of 600 s, saved with the
/// game.
/// The text is composed when it is added, in the local language, as the original's stringstream composes it before the
/// call (<see cref="MessagePosted.TextFormat"/>).
/// </summary>
public static class SessionLetters
{
    /// <summary>
    /// The letter's message type (<c>PlayerMessages_SendLetterToPlayer</c> S 005c05b0: 8).
    /// </summary>
    public static int MessageType => 8;

    /// <summary>
    /// The letter a session notice adds to <paramref name="localPlayer"/>'s list, null for a notice the original's sink does
    /// not get (<see cref="SessionNotice.Message"/>).
    /// </summary>
    public static MessagePosted? For(in SessionNotice notice, int localPlayer)
    {
        if (notice.Message is not { } m) return null;
        var args = m.TranslateArgs ? m.Args.Select(Locale.Fetch).ToArray() : m.Args.ToArray();
        return new MessagePosted(localPlayer, m.Key, MessageType, MapPos.None) { TextFormat = m.Format, Args = args };
    }
}

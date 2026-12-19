using Core.Game.Rendering.Messages;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Session.Net;
using Xunit;

namespace Sadk.Tests.Renderer;

/// <summary>
/// A network match's session notices become letters in the local player's message list, as the game screen takes the
/// session manager's message sink (<c>nMenu::Game::ShowCommMessageAsLetter</c> S 005eb120 for all three slots of
/// <c>NComm::IMessageCallbacks</c>).
/// </summary>
public sealed class SessionLetterTests
{
    static readonly CommandRegistry Commands = new();

    static void PumpUntil(Func<bool> done, params NetSession[] sessions)
    {
        for (int i = 0; i < 200 && !done(); i++)
            foreach (var s in sessions) s.Pump();
        Assert.True(done(), "the session did not reach the expected state");
    }

    static PlayerMessage Letter(MessageStore store, SessionNotice notice, int player)
    {
        var post = SessionLetters.For(notice, player);
        Assert.NotNull(post);
        Assert.Equal(player, post!.Player);
        return store.Post(post);
    }

    [Fact]
    public void AJoinAndAKickReachTheMessageListAsLetters()
    {
        var hub = new LoopbackHub();
        var guid = new NetGuid(new Guid("0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0"));
        using var host = NetSession.HostRoom(hub.Host(), Commands, new NetSessionOptions { Name = "host", PingSeconds = null }, "MP_x", guid, maxPlayers: 2);
        using var client = NetSession.Join(hub.Join(), Commands, new NetSessionOptions { Name = "Ada", PingSeconds = null, FindMap = (_, _) => null });
        PumpUntil(() => client.Failure is not null, host, client);

        var store = new MessageStore();
        // the host's: "<name> tr(!Player joined game)", slot 0 of the sink
        var joined = host.Notices.Single(n => n.Kind == SessionNoticeKind.Joined && n.Slot == 1);
        Assert.Equal(SessionMessageChannel.Notification, joined.Message!.Channel);
        var joinLetter = Letter(store, joined, 0);
        Assert.Equal(SessionLetters.MessageType, joinLetter.Type);
        Assert.Equal(MapPos.None, joinLetter.Cell);
        Assert.Equal($"Ada {Locale.FetchMap("!Player joined game")}", joinLetter.Key);
        Assert.Equal("", joinLetter.Arg);

        // the client's: "tr(!You were kicked!) - tr(reason)", slot 2
        var kicked = client.Notices.Single(n => n.Kind == SessionNoticeKind.Kicked);
        Assert.Equal(SessionMessageChannel.Kick, kicked.Message!.Channel);
        var kickLetter = Letter(store, kicked, 1);
        Assert.Equal($"{Locale.FetchMap("!You were kicked!")} - {Locale.Fetch("!MAP NOT EXISTING")}", kickLetter.Key);
        Assert.Equal(2, store.Messages.Count);
    }

    [Fact]
    public void TheChecksumLettersCarryOnlyTheirTextAndTheLogsNoticesNone()
    {
        var desync = new SessionNotice(SessionNoticeKind.Desync, "!DESYNC DETECTED at net tick 9: report") { Message = SessionMessage.SyncStatus("!DESYNC DETECTED") };
        var letter = Letter(new MessageStore(), desync, 3);
        Assert.Equal(Locale.FetchMap("!DESYNC DETECTED"), letter.Key);

        Assert.Null(SessionLetters.For(new SessionNotice(SessionNoticeKind.StartLoading, "loading MP_x"), 0));
        Assert.Null(SessionLetters.For(new SessionNotice(SessionNoticeKind.StallTimeout, "the host sent nothing for 30 s"), 0));
        Assert.Null(SessionLetters.For(new SessionNotice(SessionNoticeKind.Refused, "Ada: !GAME FULL"), 0));
    }

    /// <summary>
    /// A network match's list carried over its own resync keeps its letters (the desync's included); a save's list loses them, as
    /// the original's load does (<c>NPlayer::Messages::Load</c> S 005c2520).
    /// </summary>
    [Fact]
    public void AListCarriedOverAResyncKeepsItsLettersALoadedOneDropsThem()
    {
        var store = new MessageStore();
        var desync = new SessionNotice(SessionNoticeKind.Desync, "!DESYNC DETECTED at net tick 9: report") { Message = SessionMessage.SyncStatus("!DESYNC DETECTED") };
        Letter(store, desync, 1);
        store.Post(new MessagePosted(1, "!some message", 2, MapPos.None));
        var kept = store.Archive();
        var carried = new MessageStore();
        carried.Restore(kept, letters: true);
        Assert.Equal(store.Messages.Select(m => (m.Key, m.Type)), carried.Messages.Select(m => (m.Key, m.Type)));
        var loaded = new MessageStore();
        loaded.Restore(kept);
        Assert.Equal(new[] { "!some message" }, loaded.Messages.Select(m => m.Key));
    }
}

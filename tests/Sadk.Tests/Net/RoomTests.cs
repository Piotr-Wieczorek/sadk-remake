using System.Net;
using Core.Game.Rendering.Lobby;
using Sadk.Engine.Simulation;
using Sadk.Net.Lobby;
using Sadk.Session.Net;
using Xunit;

namespace Sadk.Tests.Net;

/// <summary>
/// The session before the match: the host's setup and match settings on the remake's wire, the pre-game room protocol
/// (<c>0x30002</c>, <c>0x30011</c>, <c>SetSlotSetup</c>, <c>SetGameSettings</c>, <c>CloseSession</c>,
/// <c>AssignRandomPlayerIndicesAndTeams</c>), and the online lobby's rooms (<see cref="LobbyRooms"/>).
/// </summary>
public sealed class RoomTests
{
    static readonly CommandRegistry EmptyCommands = new();

    static void PumpUntil(Func<bool> condition, params NetSession[] sessions)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            foreach (var s in sessions) s.Pump();
            if (DateTime.UtcNow >= deadline)
                throw new TimeoutException("Timed out waiting for NetSession condition.");
            Thread.Sleep(5);
        }
        foreach (var s in sessions) s.Pump();
    }

    [Fact]
    public void TheHostsSetupAndMatchSettingsReachTheJoiner()
    {
        var hub = new LoopbackHub();
        var setup = new MatchSetup
        {
            Map = new MapRef("maps/enhanced", "abc"),
            Slots = new[]
            {
                new MatchSlot(SlotKind.LocalHuman, 10, 0, 0, 0, "Host"),
                new MatchSlot(SlotKind.RemoteHuman, 20, 1, 1, 0, "Client"),
            },
        };
        using var host = NetSession.Host(hub.Host(), EmptyCommands, new NetSessionOptions { Name = "Host", Guid = NetGuid.New() }, setup, new[] { ("opt", "42") });
        using var client = NetSession.Join(hub.Join(), EmptyCommands, new NetSessionOptions { Name = "Client", Guid = NetGuid.New() });

        PumpUntil(() => client.LocalSlot == 1, host, client);

        Assert.Equal("maps/enhanced", client.LocalSetup.Map?.Path);
        Assert.Single(client.MatchSettings);
        Assert.Equal(("opt", "42"), client.MatchSettings[0]);
    }

    [Fact]
    public void TheRoomOverUdpEditsSlotsSwapsColoursReadiesAndStartsTheLoading()
    {
        using var hostLink = UdpLink.Listen(IPAddress.Loopback, 0);
        var hostOpts = new NetSessionOptions { Name = "Host", Guid = NetGuid.New(), Tribe = 0 };
        using var host = NetSession.HostRoom(hostLink, EmptyCommands, hostOpts, "MP_4P_icicles", NetGuid.Empty, maxPlayers: 4);

        // Host adds an AI in slot 2 and closes slot 3
        Assert.True(host.SetSlotSetup(2, SlotKindNet.Ai, tribe: 2, team: 2, colour: 2, playerIndex: 2));
        Assert.True(host.SetSlotAiLevel(2, 2));
        Assert.True(host.SetSlotSetup(3, SlotKindNet.Closed, tribe: -1, team: -1, colour: -1, playerIndex: -1));

        using var clientLink = UdpLink.Connect(new IPEndPoint(IPAddress.Loopback, hostLink.Port));
        var clientOpts = new NetSessionOptions { Name = "Joiner", Guid = NetGuid.New(), Tribe = 1 };
        using var client = NetSession.Join(clientLink, EmptyCommands, clientOpts);

        PumpUntil(() => client.LocalSlot == 1, host, client);

        Assert.Equal(1, client.Description.Slots[1].Tribe);
        Assert.Equal(1, client.Description.Slots[1].PlayerIndex);
        Assert.Equal(SlotKindNet.Ai, client.Description.Slots[2].Kind);
        Assert.Equal(2, client.Description.Slots[2].AiLevel);
        Assert.Equal(SlotKindNet.Closed, client.Description.Slots[3].Kind);

        // Client requests host's colour (0) -> unique-colour loop skips human slot 0 and takes 1;
        // Client requests AI's colour (2) -> swaps colour with AI slot 2!
        sbyte prevClientColour = client.Description.Slots[1].Colour;
        Assert.True(client.SendPlayerInformation(tribe: 2, team: 1, colour: 2, playerIndex: 1));
        PumpUntil(() => client.Description.Slots[1].Colour == 2 && client.Description.Slots[1].Tribe == 2, host, client);
        Assert.Equal(prevClientColour, host.Description.Slots[2].Colour);
        Assert.True(host.Description.AreColorsUnique());

        // Duplicate start position (both on 0) blocks ready!
        Assert.True(client.SendPlayerInformation(tribe: 2, team: 1, colour: 2, playerIndex: 0));
        PumpUntil(() => client.Description.Slots[1].PlayerIndex == 0, host, client);
        Assert.False(host.Description.ArePlayerIndicesUnique());

        Assert.True(client.SendPlayerReady(true));
        PumpUntil(() => host.Description.Slots[1].ReadyState == 0, host, client);
        Assert.Equal(0, host.Description.Slots[1].ReadyState);

        // Set client start position to random (-1) and team to none (-1), then ready up both peers
        Assert.True(client.SendPlayerInformation(tribe: 2, team: -1, colour: 2, playerIndex: -1));
        PumpUntil(() => client.Description.Slots[1].PlayerIndex == 0xff, host, client);
        Assert.True(host.Description.ArePlayerIndicesUnique());
        Assert.True(host.Description.CountParties() >= 2);

        Assert.True(host.SendPlayerReady(true));
        Assert.True(client.SendPlayerReady(true));
        PumpUntil(() => host.Description.AreAllSlotsReady() && client.Description.AreAllSlotsReady(), host, client);

        // Changing start position alone does NOT clear ReadyState; changing settings DOES clear human ReadyStates
        Assert.True(host.SetWager(500));
        PumpUntil(() => client.Description.Wager == 500 && client.Description.Slots[1].ReadyState == 0, host, client);
        Assert.Equal(0, host.Description.Slots[0].ReadyState);

        // Set password and re-ready
        Assert.True(host.SetGamePassword("secret"));
        Assert.True(host.SetGameIdAndBroadcast(1234));
        Assert.True(host.SetGameSeedIfState2(0x5EED1234));
        Assert.True(host.SendPlayerReady(true));
        Assert.True(client.SendPlayerReady(true));
        PumpUntil(() => host.Description.AreAllSlotsReady() && client.Description.GameId == 1234, host, client);

        // StartLoading resolves random playerIndex/team and closes the room to late joiners
        Assert.True(host.StartLoading());
        PumpUntil(() => client.LoadingRequested && host.LoadingRequested, host, client);

        Assert.NotEqual(0xff, client.Description.Slots[1].PlayerIndex);
        Assert.True(client.Description.Slots[1].Team >= 0);
        Assert.Equal(0x5EED1234u, client.Description.GameSeed);

        // Late joiner cannot connect once CloseSession stopped accepting new connections
        using var late = UdpLink.Connect(new IPEndPoint(IPAddress.Loopback, hostLink.Port));
        var deadline = DateTime.UtcNow.AddSeconds(5);
        NetLinkEvent report = default;
        while (DateTime.UtcNow < deadline && !late.TryReceive(out report)) Thread.Sleep(5);
        Assert.Equal(NetLinkEventKind.Disconnected, report.Kind);
    }

    [Fact]
    public void AnOnlineLobbyHostOpensARemakeRoomThatOnlyRemakesListAndJoin()
    {
        var hub = new LoopbackHub();
        const int contentHash = 0x1234abcd;
        var settings = new[] { ("core.game.sample", "1") };
        using var host = NetSession.HostRoom(hub.Host(), EmptyCommands, LobbyRooms.HostOptions("Host", 7, contentHash), "MP_2P_steinfjord",
            NetGuid.New(), maxPlayers: 2, matchSettings: settings);
        Assert.Equal(NetSession.RemakeProtocolVersion, host.Options.ProtocolVersion);
        Assert.Equal(7u, host.Description.Slots[0].AvatarId);

        // the description the lobby server keeps and hands every browser reads back with the remake's protocol
        var listed = new LobbyGameInfo { ServerId = 2 };
        Assert.True(listed.TryParseDescription(LobbyRooms.Description(host.Description)));
        Assert.Equal(NetSession.RemakeProtocolVersion, listed.BuildVersion);
        Assert.Equal(new[] { "Host" }, listed.PlayerNames);
        Assert.True(LobbyRooms.IsRemakeRoom(listed));

        // an original client's game (its build version 34688) and one whose description does not read are not listed
        var original = new LobbyGameInfo { ServerId = 1 };
        Assert.True(original.TryParseDescription("34688|2|1|0|0|Someone"));
        var unreadable = new LobbyGameInfo { ServerId = 3 };
        Assert.False(unreadable.TryParseDescription("garbage"));
        Assert.Equal(new[] { listed }, LobbyRooms.RemakeRooms(new[] { original, listed, unreadable }));

        // a remake joins with the same content hash and takes the host's match settings
        using var client = NetSession.Join(hub.Join(), EmptyCommands,
            LobbyRooms.JoinOptions("Guest", 8, contentHash, password: null, findMap: (_, _) => "MP_2P_steinfjord"));
        PumpUntil(() => client.LocalSlot == 1 && host.Description.Slots[1].IsFilled, host, client);
        Assert.Null(client.Failure);
        Assert.Equal(settings, client.MatchSettings.ToArray());
        Assert.Equal(8u, host.Description.Slots[1].AvatarId);
        Assert.Equal(new[] { "Host", "Guest" }, LobbyRooms.HumanNames(host.Description));

        // a set with another content hash is refused at the second gate
        using var other = NetSession.Join(hub.Join(), EmptyCommands,
            LobbyRooms.JoinOptions("Other", 9, contentHash + 1, password: null, findMap: (_, _) => "MP_2P_steinfjord"));
        PumpUntil(() => other.Failure is not null, host, client, other);
        Assert.Equal("!CHECKSUM MISMATCH", other.Failure);
    }
}

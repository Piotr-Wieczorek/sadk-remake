using System.Net;
using Sadk.Engine.Simulation;
using Sadk.Session.Net;
using Xunit;

namespace Sadk.Tests.Net;

/// <summary>
/// Crossplay protocol versions (<see cref="NetSession.RemakeProtocolVersion"/> = 0x5adc0001,
/// <see cref="NetSession.OriginalProtocolVersion"/> = 34688), original-wire <c>0x66660101</c> encoding,
/// suppression of remake-only events in crossplay mode, and the pre-game room protocol (<c>0x30002</c>,
/// <c>0x30011</c>, <c>SetSlotSetup</c>, <c>SetGameSettings</c>, <c>CloseSession</c>,
/// <c>AssignRandomPlayerIndicesAndTeams</c>).
/// </summary>
public sealed class CrossplayRoomTests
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
    public void ProtocolVersion_Constants_MatchRequirements()
    {
        Assert.Equal(0x5adc0001, NetSession.RemakeProtocolVersion);
        Assert.Equal(34688, NetSession.OriginalProtocolVersion);
        Assert.Equal(0x5adc0001, new NetSessionOptions().ProtocolVersion);
        Assert.Equal(34688, new NetSessionOptions().AsCrossplay().ProtocolVersion);
    }

    [Fact]
    public void CrossplayMode_StripsRemakeTail_AndRejectsVersionMismatch()
    {
        var hub = new LoopbackHub();
        var hostLink = hub.Host();
        var crossplayClientLink = hub.Join();
        var remakeClientLink = hub.Join();

        var hostOpts = new NetSessionOptions { Name = "Host", Guid = NetGuid.New() }.AsCrossplay();
        var setup = new MatchSetup
        {
            Map = new MapRef("maps/test", "hash"),
            Slots = new[]
            {
                new MatchSlot(SlotKind.LocalHuman, 1, 0, 0, 0, "Host"),
                new MatchSlot(SlotKind.RemoteHuman, 2, 1, 1, 0, "Guest"),
            },
        };

        using var host = NetSession.Host(hostLink, EmptyCommands, hostOpts, setup, new[] { ("k", "v") });
        using var cpClient = NetSession.Join(crossplayClientLink, EmptyCommands, new NetSessionOptions { Name = "Guest", Guid = NetGuid.New() }.AsCrossplay());
        using var rmClient = NetSession.Join(remakeClientLink, EmptyCommands, new NetSessionOptions { Name = "Remake", Guid = NetGuid.New() });

        Assert.True(host.IsCrossplay);
        Assert.True(cpClient.IsCrossplay);
        Assert.False(rmClient.IsCrossplay);

        PumpUntil(() => cpClient.LocalSlot >= 0 && rmClient.Failure == "!VERSION MISMATCH", host, cpClient, rmClient);

        // Crossplay client received original 0x66660101 GameInformation: Setup and MatchSettings are null on the wire!
        var desc = cpClient.Description;
        Assert.Null(desc.Setup);
        Assert.Null(desc.MatchSettings);
        Assert.Equal("maps/test", desc.MapName);
        Assert.Equal("!VERSION MISMATCH", rmClient.Failure);

        // Crossplay client can still synthesize a playable MatchSetup via BuildCrossplaySetup
        var synthesized = cpClient.BuildCrossplaySetup(new MapRef("maps/test", "hash"), idx => 100 + idx);
        Assert.Equal("maps/test", synthesized.Map?.Path);
        Assert.Equal(SlotKind.RemoteHuman, synthesized.Slots[0].Kind);
        Assert.Equal(SlotKind.LocalHuman, synthesized.Slots[1].Kind);
        Assert.Equal("Guest", synthesized.Slots[1].Name);
    }

    [Fact]
    public void RemakeWire_PreservesRemakeSetupAndMatchSettings()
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

        Assert.False(host.IsCrossplay);
        Assert.Equal("maps/enhanced", client.LocalSetup.Map?.Path);
        Assert.Single(client.MatchSettings);
        Assert.Equal(("opt", "42"), client.MatchSettings[0]);
    }

    [Fact]
    public void RoomProtocol_OverTinCatLink_SlotEdits_ColourSwap_Ready_AndStartLoading()
    {
        using var hostLink = TinCatLink.Listen(IPAddress.Loopback, 0);
        var hostOpts = new NetSessionOptions { Name = "Host", Guid = NetGuid.New(), Tribe = 0 }.AsCrossplay();
        using var host = NetSession.HostRoom(hostLink, EmptyCommands, hostOpts, "MP_4P_icicles", NetGuid.Empty, maxPlayers: 4);

        // Host adds an AI in slot 2 and closes slot 3
        Assert.True(host.SetSlotSetup(2, SlotKindNet.Ai, tribe: 2, team: 2, colour: 2, playerIndex: 2));
        Assert.True(host.SetSlotAiLevel(2, 2));
        Assert.True(host.SetSlotSetup(3, SlotKindNet.Closed, tribe: -1, team: -1, colour: -1, playerIndex: -1));

        using var clientLink = TinCatLink.Connect("127.0.0.1", hostLink.Port, TimeSpan.FromSeconds(5));
        var clientOpts = new NetSessionOptions { Name = "Joiner", Guid = NetGuid.New(), Tribe = 1 }.AsCrossplay();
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

        // StartLoading resolves random playerIndex/team and closes the TinCat session to late joiners
        Assert.True(host.StartLoading());
        PumpUntil(() => client.LoadingRequested && host.LoadingRequested, host, client);

        Assert.NotEqual(0xff, client.Description.Slots[1].PlayerIndex);
        Assert.True(client.Description.Slots[1].Team >= 0);
        Assert.Equal(0x5EED1234u, client.Description.GameSeed);

        // Late joiner cannot connect once CloseSession stopped accepting new connections
        Assert.ThrowsAny<Exception>(() => TinCatLink.Connect("127.0.0.1", hostLink.Port, TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void CrossplayMode_SuppressesStateHashesOnWire()
    {
        var hub = new LoopbackHub();
        var setup = new MatchSetup
        {
            Map = new MapRef("maps/test", "hash"),
            Slots = new[]
            {
                new MatchSlot(SlotKind.LocalHuman, 1, 0, 0, 0, "Host"),
                new MatchSlot(SlotKind.RemoteHuman, 2, 1, 1, 0, "Client"),
            },
        };
        using var host = NetSession.Host(hub.Host(), EmptyCommands, new NetSessionOptions { Name = "Host", Guid = NetGuid.New() }.AsCrossplay(), setup, Array.Empty<(string, string)>());
        using var client = NetSession.Join(hub.Join(), EmptyCommands, new NetSessionOptions { Name = "Client", Guid = NetGuid.New() }.AsCrossplay());

        PumpUntil(() => client.LocalSlot == 1, host, client);

        host.ShareStateHashes(10, new[] { ("world", 0x1234u) });
        client.ShareStateHashes(10, new[] { ("world", 0x5678u) });
        for (int i = 0; i < 10; i++) { host.Pump(); client.Pump(); }

        // Neither peer transmitted 0x3f001 over the wire in crossplay mode
        Assert.Empty(host.CompareHashes(10));
        Assert.Empty(client.CompareHashes(10));
    }

    [Fact]
    public void CrossplayHost_AcceptsBothKnownBuildChecksums_AndRejectsUnknown()
    {
        var hub = new LoopbackHub();
        var accepted = NetSession.BuildCrossplayChecksums(NetSession.OriginalRetailBuildChecksum);
        Assert.Equal(new[] { NetSession.OriginalRetailBuildChecksum, NetSession.OriginalDrmFreeBuildChecksum }, accepted);

        var hostOpts = new NetSessionOptions
        {
            Name = "Host",
            Guid = NetGuid.New(),
            ContentHash = NetSession.OriginalDrmFreeBuildChecksum,
            AcceptedContentHashes = accepted,
        }.AsCrossplay();

        var setup = new MatchSetup
        {
            Map = new MapRef("maps/test", "hash"),
            Slots = new[]
            {
                new MatchSlot(SlotKind.LocalHuman, 1, 0, 0, 0, "Host"),
                new MatchSlot(SlotKind.RemoteHuman, 2, 1, 1, 0, "Guest2014"),
                new MatchSlot(SlotKind.RemoteHuman, 3, 2, 2, 0, "GuestRetail"),
                new MatchSlot(SlotKind.RemoteHuman, 4, 3, 3, 0, "GuestBad"),
            },
        };

        using var host = NetSession.Host(hub.Host(), EmptyCommands, hostOpts, setup, Array.Empty<(string, string)>());
        using var client2014 = NetSession.Join(hub.Join(), EmptyCommands, new NetSessionOptions
        {
            Name = "Guest2014",
            Guid = NetGuid.New(),
            ContentHash = NetSession.OriginalDrmFreeBuildChecksum,
        }.AsCrossplay());
        using var clientRetail = NetSession.Join(hub.Join(), EmptyCommands, new NetSessionOptions
        {
            Name = "GuestRetail",
            Guid = NetGuid.New(),
            ContentHash = NetSession.OriginalRetailBuildChecksum,
        }.AsCrossplay());
        using var clientBad = NetSession.Join(hub.Join(), EmptyCommands, new NetSessionOptions
        {
            Name = "GuestBad",
            Guid = NetGuid.New(),
            ContentHash = 0x12345678,
        }.AsCrossplay());

        PumpUntil(() => client2014.LocalSlot >= 0 && clientRetail.LocalSlot >= 0 && clientBad.Failure == "!CHECKSUM MISMATCH",
            host, client2014, clientRetail, clientBad);

        Assert.Null(client2014.Failure);
        Assert.Null(clientRetail.Failure);
        Assert.Equal("!CHECKSUM MISMATCH", clientBad.Failure);
    }

    [Fact]
    public void BuildCrossplayChecksums_DeduplicatesAndPlacesInstalledFirst()
    {
        Assert.Equal(
            new[] { NetSession.OriginalDrmFreeBuildChecksum, NetSession.OriginalRetailBuildChecksum },
            NetSession.BuildCrossplayChecksums(0));
        Assert.Equal(
            new[] { NetSession.OriginalDrmFreeBuildChecksum, NetSession.OriginalRetailBuildChecksum },
            NetSession.BuildCrossplayChecksums(NetSession.OriginalDrmFreeBuildChecksum));
        Assert.Equal(
            new[] { 0x11223344, NetSession.OriginalDrmFreeBuildChecksum, NetSession.OriginalRetailBuildChecksum },
            NetSession.BuildCrossplayChecksums(0x11223344));
    }
}

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Core.Game;
using Sadk.Net.TinCat;
using Sadk.Net.Transport;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Net;

/// <summary>
/// A crossplay match on the original's wire between two remakes over TinCat (the room, the setup each peer builds from the
/// session as the original's <c>SetupSession</c> S 004562d0 does, the lockstep with commands in the original's event form),
/// and the transport's guards against what a peer sends.
/// </summary>
public sealed class CrossplayStabilityTests
{
    static readonly SimulationCatalog TestCatalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);

    static void PumpUntil(Func<bool> done, params NetSession[] sessions)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline && !done())
        {
            foreach (var s in sessions) s.Pump();
            Thread.Sleep(2);
        }
        Assert.True(done(), "the sessions did not reach the expected state in time");
    }

    [Fact]
    public void CrossplayRoomOverTinCatRunsInLockstepAndRefusesRemakeOnlyCommands()
    {
        using var hostLink = TinCatLink.Listen(IPAddress.Loopback, 0);
        var hostOpts = new NetSessionOptions { Name = "host", Guid = NetGuid.New(), PingSeconds = null }.AsCrossplay();
        using var host = NetSession.HostRoom(hostLink, TestCatalog.Commands, hostOpts, "test", NetGuid.New(), maxPlayers: 2);
        // the joiner's connection comes about in the background (the game's join does not wait in its frame)
        using var clientLink = TinCatLink.ConnectInBackground("127.0.0.1", hostLink.Port, TimeSpan.FromSeconds(5));
        var clientOpts = new NetSessionOptions { Name = "join", Guid = NetGuid.New(), PingSeconds = null }.AsCrossplay();
        using var client = NetSession.Join(clientLink, TestCatalog.Commands, clientOpts);
        var sessions = new[] { host, client };

        PumpUntil(() => client.LocalSlot == 1 && host.Description.Slots[1].IsFilled, sessions);
        Assert.Null(client.Description.Setup);
        Assert.True(host.StartLoading());
        PumpUntil(() => host.LoadingRequested && client.LoadingRequested, sessions);

        var worlds = new World[2];
        var hosts = new SimHost[2];
        for (int i = 0; i < 2; i++)
        {
            var s = sessions[i];
            // a world without a map takes its players from Players; the seats are the session's start positions
            var setup = s.BuildCrossplaySetup(new MapRef("test", ""), t => t) with { Map = null, Players = new[] { 0, 1 } };
            Assert.Equal(MapTypes.FreeGame, setup.MapType);
            Assert.True(setup.Network);
            Assert.Equal(i == 0 ? SlotKind.LocalHuman : SlotKind.RemoteHuman, setup.Slots[0].Kind);
            Assert.Equal(i == 1 ? SlotKind.LocalHuman : SlotKind.RemoteHuman, setup.Slots[1].Kind);
            worlds[i] = new World(TestCatalog, setup, new WorldInputs());
            hosts[i] = new SimHost(worlds[i], s, SimKit.Options() with { LocalPlayer = s.LocalPlayer });
        }
        PumpUntil(() => sessions.All(s => s.State == NetSessionState.GameRunning), sessions);

        bool refused = false;
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (worlds.Any(w => w.Tick < 120) && DateTime.UtcNow < deadline)
        {
            for (int i = 0; i < 2; i++)
            {
                if (worlds[i].Tick >= 120) continue;
                if (i == 1 && worlds[i].Tick == 10 && !refused)
                {
                    // a command without the original's event form would stop an original peer's package: refused
                    var note = hosts[i].Submit(new Note(7));
                    Assert.False(note.Queued);
                    // one with it travels in that form
                    Assert.True(hosts[i].Submit(new SetDefenseFactor(0.25f)).Queued);
                    refused = true;
                }
                hosts[i].Step(1);
            }
            Thread.Sleep(1);
        }
        Assert.True(refused);
        Assert.All(worlds, w => Assert.Equal(120, w.Tick));
        Assert.Equal(hosts[0].Log.Checksums, hosts[1].Log.Checksums);
        Assert.Equal(worlds[0].ComputeStateHash(), worlds[1].ComputeStateHash());
        Assert.All(sessions, s => Assert.True(s.InSync, s.ChecksumReport));
        Assert.Contains(hosts[0].Log.Commands, c => c.Command is SetDefenseFactor && c.Sender == 1);
        Assert.DoesNotContain(hosts[0].Log.Commands, c => c.Command is Note);
    }

    [Fact]
    public void TheSetupIsFilledSlotBySlotIntoTheSeatsOfTheirStartPositions()
    {
        var hub = new LoopbackHub();
        var opts = new NetSessionOptions { Name = "host", Guid = NetGuid.New(), Tribe = 2 }.AsCrossplay();
        using var host = NetSession.HostRoom(hub.Host(), TestCatalog.Commands, opts, "map", NetGuid.Empty, maxPlayers: 3);
        // slot 1 an AI at start position 2; slot 2 closed, also at start position 2: the later slot takes the seat
        Assert.True(host.SetSlotSetup(1, SlotKindNet.Ai, tribe: 1, team: 1, colour: 3, playerIndex: 2));
        Assert.True(host.SetSlotSetup(2, SlotKindNet.Closed, tribe: -1, team: -1, colour: -1, playerIndex: 2));

        var setup = host.BuildCrossplaySetup(new MapRef("maps/map", "h"), t => t < 0 ? -1 : 100 + t);

        Assert.Equal(MapTypes.FreeGame, setup.MapType);
        Assert.Equal(SlotKind.LocalHuman, setup.Slots[0].Kind);
        Assert.Equal(102, setup.Slots[0].Tribe);
        Assert.Equal(0, setup.Slots[0].Colour);
        Assert.Equal(0, setup.Slots[0].Team);
        Assert.Equal("host", setup.Slots[0].Name);
        // seat 1: no slot has start position 1 (slot 2 has one now): the seat stays as it was
        Assert.Equal(MatchSetup.DefaultSlots[1], setup.Slots[1]);
        // seat 2: the AI's values overwritten by the closed slot after it
        Assert.Equal(SlotKind.Closed, setup.Slots[2].Kind);
        Assert.Equal(-1, setup.Slots[2].Tribe);
        // the slots at and above the player count, without a start position, go into the seats of their slot indices
        for (int seat = 3; seat < SessionDescription.SlotCount; seat++)
            Assert.Equal(SlotKind.Closed, setup.Slots[seat].Kind);
    }

    [Fact]
    public void RandomStartPositionsGoToEverySlotBelowThePlayerCountWhateverItsKind()
    {
        var d = new SessionDescription { MaxPlayers = 3 };
        d.Slots[0].Kind = SlotKindNet.Human;
        d.Slots[0].PlayerIndex = 0;
        d.Slots[0].Team = 0;
        d.Slots[1].ResetToOpenRoom(1);
        d.Slots[1].Team = -1;
        d.Slots[2].SetupClosed();
        for (int i = 3; i < SessionDescription.SlotCount; i++) d.Slots[i].Clear();

        Assert.True(d.AssignRandomPlayerIndicesAndTeams(new Random(5)));

        Assert.Equal(0, d.Slots[0].PlayerIndex);
        Assert.Equal(0, d.Slots[0].Team);
        // the open and the closed slot take positions as well; neither holds one for the other
        Assert.Contains(d.Slots[1].PlayerIndex, new byte[] { 1, 2 });
        Assert.Contains(d.Slots[2].PlayerIndex, new byte[] { 1, 2 });
        Assert.InRange(d.Slots[1].Team, 0, 2);
        Assert.InRange(d.Slots[2].Team, 0, 2);
        for (int i = 3; i < SessionDescription.SlotCount; i++) Assert.Equal(0xff, d.Slots[i].PlayerIndex);
    }

    [Fact]
    public void TheReconnectorTakesItsListFromTheHostOnlyAndSurvivesALengthThatOverflows()
    {
        using var server = TinCatPeer.Listen(IPAddress.Loopback, 0);
        using var peer = TinCatPeer.Connect("127.0.0.1", server.Port, TimeSpan.FromSeconds(5), waitForLogon: true);
        var reconnector = new TinCatReconnector(peer);

        var add = new byte[2 + ReconnectorPeer.WireSize];
        BinaryPrimitives.WriteUInt16LittleEndian(add, (ushort)ReconnectorSubtype.AddPeer);
        new ReconnectorPeer(1, 7, 127, 0, 0, 1, 5479).WriteTo(add.AsSpan(2));
        var clear = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(clear, (ushort)ReconnectorSubtype.ClearList);

        Assert.True(reconnector.HandleReceivedData(TinCatConstants.ServerId, TinCatConstants.ModuleReconnector, TinCatConstants.ReconnectorMessageType, add));
        Assert.Single(reconnector.Peers);
        // another client's clear or entry is ignored
        Assert.True(reconnector.HandleReceivedData(2, TinCatConstants.ModuleReconnector, TinCatConstants.ReconnectorMessageType, clear));
        Assert.True(reconnector.HandleReceivedData(2, TinCatConstants.ModuleReconnector, TinCatConstants.ReconnectorMessageType, add));
        Assert.Single(reconnector.Peers);

        // user data whose length passes the end of the message (10 + len overflows an int): dropped, no exception
        var data = new byte[12];
        BinaryPrimitives.WriteUInt16LittleEndian(data, (ushort)ReconnectorSubtype.UserData);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(2), 9);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(6), 0x7FFFFFF8);
        Assert.True(reconnector.HandleReceivedData(TinCatConstants.ServerId, TinCatConstants.ModuleReconnector, TinCatConstants.ReconnectorMessageType, data));
        Assert.Null(reconnector.GetUserData(9));

        Assert.True(reconnector.HandleReceivedData(TinCatConstants.ServerId, TinCatConstants.ModuleReconnector, TinCatConstants.ReconnectorMessageType, clear));
        Assert.Empty(reconnector.Peers);
    }

    [Fact]
    public void AServerDropsAConnectionThatSendsMoreThanAHandshakeBeforeItsLogonAndKeepsListening()
    {
        using var server = TinCatPeer.Listen(IPAddress.Loopback, 0);
        using (var raw = new TcpClient())
        {
            raw.Connect(IPAddress.Loopback, server.Port);
            // a frame header announcing a payload far above the handshake's size, before any LOGMEON
            var stream = raw.GetStream();
            TinCatFrame.WriteToStream(stream, TinCatConstants.NoId, TinCatConstants.ServerId, TinCatFrameType.CustomData, new byte[0x400]);
            var buffer = new byte[16];
            raw.ReceiveTimeout = 5000;
            // the server closes it: the read ends (0 bytes) or fails
            try { Assert.Equal(0, stream.Read(buffer, 0, buffer.Length)); }
            catch (IOException) { }
        }
        // the server still takes a proper client
        using var client = TinCatPeer.Connect("127.0.0.1", server.Port, TimeSpan.FromSeconds(5), waitForLogon: true);
        Assert.True(client.IsConnected);
    }

    [Fact]
    public void ABackgroundConnectToNoServerReportsThatTheConnectionDidNotComeAbout()
    {
        int port;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        var started = DateTime.UtcNow;
        using var link = TinCatLink.ConnectInBackground("127.0.0.1", port, TimeSpan.FromMilliseconds(400));
        // the call itself does not wait for the connection
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromMilliseconds(300));
        var deadline = DateTime.UtcNow.AddSeconds(5);
        NetLinkEvent report = default;
        while (DateTime.UtcNow < deadline && !link.TryReceive(out report)) Thread.Sleep(10);
        Assert.Equal(NetLinkEventKind.Disconnected, report.Kind);
        Assert.Equal(NetIds.None, link.LocalId);
    }
}

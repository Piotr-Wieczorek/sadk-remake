using System.Net;
using System.Text;
using Sadk.Engine.Simulation;
using Sadk.Session.Net;
using Xunit;

namespace Sadk.Tests.Net;

/// <summary>
/// The LAN game over the session (<see cref="LanAnnouncement"/>, <see cref="LanBrowser"/>, <see cref="NetworkIni"/>,
/// <see cref="LanAddress"/>; docs/remake/multiplayer.md §2): the host's record follows its room, a client finds it on the
/// loopback, joins it at the record's port, and the announcement stops when the match starts loading.
/// </summary>
public sealed class LanGameTests
{
    static readonly CommandRegistry EmptyCommands = new();

    static byte[] Ini(string text, bool bom = false) =>
        (bom ? new byte[] { 0xEF, 0xBB, 0xBF } : Array.Empty<byte>()).Concat(Encoding.ASCII.GetBytes(text.Replace("\n", "\r\n"))).ToArray();

    [Fact]
    public void TheByteOrderMarkHidesTheFirstSectionAsGetPrivateProfileIntDoes()
    {
        // the install's file: the mark directly before [Basics], so gamePort = 5478 is not found (network-session.md §6)
        var shipped = NetworkIni.Parse(Ini("[Basics]\ngamePort = 5478\n\n[Broadcast]\nbroadcastPort = 6582\nbroadcastTimeout = 10000\n", bom: true));
        Assert.Equal(5479, shipped.GamePort);
        Assert.Equal(6582, shipped.BroadcastPort);
        Assert.Equal(10000, shipped.BroadcastTimeoutMs);

        // without the mark the section is read; a second section of the name after a hidden first is the one found
        Assert.Equal(5478, NetworkIni.Parse(Ini("[Basics]\ngamePort = 5478\n")).GamePort);
        Assert.Equal(6000, NetworkIni.Parse(Ini("[Basics]\ngamePort = 5478\n[Basics]\ngamePort = 6000\n", bom: true)).GamePort);
        // only the first section of a name counts, keys and sections ignore case, the value is its leading integer
        Assert.Equal(1234, NetworkIni.Parse(Ini("[basics]\nGAMEPORT=1234 ; comment\n[Basics]\ngamePort = 6000\n")).GamePort);
        Assert.Equal(7000, NetworkIni.Parse(Ini("[Broadcast]\nbroadcastPort = 7000\n")).BroadcastPort);
        Assert.Equal(new NetworkIni(), NetworkIni.Parse(Array.Empty<byte>()));
    }

    [Fact]
    public void TheConvertedNetworkIniGivesTheOriginalsEffectiveValues()
    {
        if (TestPaths.Conversion() is not { } conversion) return;
        var path = Path.Combine(conversion, "data", NetworkIni.FileName);
        if (!File.Exists(path)) return;
        var ini = NetworkIni.Parse(File.ReadAllBytes(path));
        Assert.Equal(new NetworkIni { GamePort = 5479, BroadcastPort = 6582, BroadcastTimeoutMs = 10000 }, ini);
    }

    [Fact]
    public void JoinWithIpTakesAnIpAndAPort()
    {
        Assert.True(LanAddress.TryParse(" 192.168.1.20:5479 ", out var ip, out int port));
        Assert.Equal((IPAddress.Parse("192.168.1.20"), 5479), (ip, port));
        Assert.True(LanAddress.TryParse("10.0.0.1:65535", out ip, out port));
        Assert.Equal((IPAddress.Parse("10.0.0.1"), 65535), (ip, port));
        // the port is part of the form; a host name, a short or hex address, an IPv6 address or a port out of range is not
        foreach (var wrong in new[] { "", "192.168.1.20", "192.168.1.20:", ":5479", "game-pc:5479", "10.1:5479", "0x0a.0.0.1:5479",
                                      "256.0.0.1:5479", "10.0.0.1:0", "10.0.0.1:70000", "10.0.0.1:54 79", "::1:5479", "10.0.0.1:+80" })
            Assert.False(LanAddress.TryParse(wrong, out _, out _), wrong);
        Assert.Equal("10.0.0.5:5479", LanAddress.Format(new LanRoomInfo { HostAddress = IPAddress.Parse("10.0.0.5"), GamePort = 5479 }));
    }

    [Fact]
    public void APeerOfTheHostsNetworksOrTheLoopbackIsLocal()
    {
        var subnets = new[] { (IPAddress.Parse("192.168.1.10"), IPAddress.Parse("255.255.255.0")), (IPAddress.Parse("10.147.17.3"), IPAddress.Parse("255.255.240.0")) };
        Assert.True(LanNetworks.IsLocal(IPAddress.Parse("192.168.1.20"), subnets));
        Assert.True(LanNetworks.IsLocal(IPAddress.Parse("10.147.30.9"), subnets));
        Assert.True(LanNetworks.IsLocal(IPAddress.Loopback, subnets));
        Assert.True(LanNetworks.IsLocal(IPAddress.Parse("192.168.1.20").MapToIPv6(), subnets));
        Assert.False(LanNetworks.IsLocal(IPAddress.Parse("192.168.2.20"), subnets));
        Assert.False(LanNetworks.IsLocal(IPAddress.Parse("203.0.113.7"), subnets));
        Assert.False(LanNetworks.IsLocal(IPAddress.Parse("203.0.113.7"), Array.Empty<(IPAddress, IPAddress)>()));
    }

    [Fact]
    public void AHostThatIsNotPublicTurnsAPeerAwayBeforeItsLogon()
    {
        // the filter decides; a refused peer's connection ends without a greeting, an accepted one is greeted
        using var refusing = UdpLink.Listen(IPAddress.Loopback, 0, acceptRemote: _ => false);
        using var refused = UdpLink.Connect(new IPEndPoint(IPAddress.Loopback, refusing.Port));
        Until(() => Drain(refused).Contains(NetLinkEventKind.Disconnected), () => { Drain(refusing); });
        Assert.DoesNotContain(refusing.Users, u => u != NetIds.Host);

        using var accepting = UdpLink.Listen(IPAddress.Loopback, 0, acceptRemote: ep => LanNetworks.IsLocal(ep.Address));
        using var accepted = UdpLink.Connect(new IPEndPoint(IPAddress.Loopback, accepting.Port));
        Until(() => Drain(accepted).Contains(NetLinkEventKind.Connected), () => { Drain(accepting); });
    }

    static List<NetLinkEventKind> Drain(INetLink link)
    {
        var kinds = new List<NetLinkEventKind>();
        while (link.TryReceive(out var e)) kinds.Add(e.Kind);
        return kinds;
    }

    [Fact]
    public void TheListShowsAMapByItsNameNotItsPath()
    {
        Assert.Equal("MP_2P_steinfjord", Core.Game.Rendering.Lobby.LanBrowseGameDialog.MapTitle("maps/MP_2P_steinfjord.sadkmap"));
        Assert.Equal("MP_4P_icicles", Core.Game.Rendering.Lobby.LanBrowseGameDialog.MapTitle(@"maps\MP_4P_icicles.sadkmap"));
        Assert.Equal("MP_4P_icicles", Core.Game.Rendering.Lobby.LanBrowseGameDialog.MapTitle("MP_4P_icicles"));
    }

    [Fact]
    public void ADirectedBroadcastSetsTheHostBits()
    {
        Assert.Equal(IPAddress.Parse("192.168.1.255"), LanBrowser.DirectedBroadcast(IPAddress.Parse("192.168.1.42"), IPAddress.Parse("255.255.255.0")));
        Assert.Equal(IPAddress.Parse("10.147.31.255"), LanBrowser.DirectedBroadcast(IPAddress.Parse("10.147.17.3"), IPAddress.Parse("255.255.240.0")));
        Assert.Null(LanBrowser.DirectedBroadcast(IPAddress.Parse("10.0.0.1"), IPAddress.Parse("255.255.255.255")));
        Assert.Null(LanBrowser.DirectedBroadcast(IPAddress.Parse("10.0.0.1"), IPAddress.Parse("0.0.0.0")));
    }

    [Fact]
    public void AHostsRoomIsFoundJoinedAndItsRecordFollowsTheRoom()
    {
        var ini = new NetworkIni();
        using var hostLink = UdpLink.Listen(IPAddress.Loopback, 0);
        var guid = NetGuid.New();
        using var host = NetSession.HostRoom(hostLink, EmptyCommands, new NetSessionOptions { Name = "Host", Guid = NetGuid.New(), Password = "pw" },
            "MP_4P_icicles", guid, maxPlayers: 4);
        using var browser = new LanBrowser(ini, IPAddress.Loopback, listenPort: 0);
        using var announcement = new LanAnnouncement(host, ini, browser.ListenPort, new[] { IPAddress.Loopback });
        Assert.Equal(new LanRoomInfo { GameName = "Host", MapName = "MP_4P_icicles", MapGuid = guid, ConnectedHumans = 1, MaxPlayers = 4, GamePort = hostLink.Port, HasPassword = true }, announcement.Info);

        Until(() => browser.Games.Count == 1, () => { host.Pump(); announcement.Pump(); browser.Pump(); });
        var found = browser.Games[0];
        Assert.Equal(announcement.Info with { HostAddress = IPAddress.Loopback }, found);

        // the join goes to the record's address and port, on the remake's wire
        Assert.True(LanAddress.TryParse(LanAddress.Format(found), out var address, out var port));
        using var clientLink = UdpLink.Connect(new IPEndPoint(address, port));
        using var client = NetSession.Join(clientLink, EmptyCommands, new NetSessionOptions { Name = "Guest", Guid = NetGuid.New(), Password = "pw" });
        void PumpAll() { host.Pump(); client.Pump(); announcement.Pump(); browser.Pump(); }
        Until(() => client.LocalSlot == 1 && announcement.Info.ConnectedHumans == 2, PumpAll);

        // the next record carries the room as it is now; an emptied list fills again
        Until(() => browser.Games.Single().ConnectedHumans == 2, PumpAll);
        browser.Refresh();
        Assert.Empty(browser.Games);
        Until(() => browser.Games.Count == 1, PumpAll);

        // a datagram of another program, or a record of another protocol, is no game
        Assert.Null(LanRoomInfo.Parse(new byte[] { 1, 2, 3 }));
        Assert.Null(LanRoomInfo.Parse(found.ToBytes().AsSpan(0, 20)));

        // at the start of the match: the room's announcement ends, the session goes on (the two open slots closed first)
        Assert.True(host.SetSlotSetup(2, SlotKindNet.Closed, tribe: -1, team: -1, colour: -1, playerIndex: -1));
        Assert.True(host.SetSlotSetup(3, SlotKindNet.Closed, tribe: -1, team: -1, colour: -1, playerIndex: -1));
        Assert.True(host.SendPlayerReady(true));
        Assert.True(client.SendPlayerReady(true));
        Until(() => host.Description.AreAllSlotsReady(), PumpAll);
        Assert.True(host.StartLoading());
        Until(() => !announcement.Active, PumpAll);
        Until(() => client.LoadingRequested, PumpAll);
        Assert.NotEqual(NetSessionState.None, host.State);
    }

    static void Until(Func<bool> condition, Action pump)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            pump();
            if (DateTime.UtcNow >= deadline) throw new TimeoutException("the LAN condition did not come about");
            Thread.Sleep(5);
        }
    }
}

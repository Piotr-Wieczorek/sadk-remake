using System.Net;
using Core.Game.Rendering.Hud;
using Sadk.Engine.Simulation;
using Sadk.Session.Net;
using Xunit;

namespace Sadk.Tests.Session;

/// <summary>
/// How a player came in to the host (<see cref="NetSession.WayInOf"/>, docs/remake/multiplayer.md §3), as the room's rows and the
/// match's network info show it, and the network info's lines (<see cref="NetInfoLines"/>, <c>RefreshInfo</c> S 005fd5a0).
/// </summary>
public sealed class NetInfoTests
{
    static readonly UdpNodeOptions Network = new() { DisconnectTimeoutMs = 2000, PingIntervalMs = 100, MaxConnectAttempts = 4, ReconnectDelayMs = 100 };

    static void PumpUntil(Func<bool> done, params NetSession[] sessions)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!done() && DateTime.UtcNow < deadline)
        {
            foreach (var s in sessions) s.Pump();
            Thread.Sleep(1);
        }
        Assert.True(done(), "the sessions did not reach the expected state");
    }

    [Fact]
    public void TheRoomsPlayersKnowHowEachPlayerCameInToTheHost()
    {
        var commands = new CommandRegistry();
        using var host = NetSession.HostRoom(UdpLink.Listen(IPAddress.Loopback, 0, Network), commands,
            new NetSessionOptions { Name = "host", PingSeconds = null }, "maps/x.sadkmap", NetGuid.New(), maxPlayers: 3);
        int port = ((UdpLink)host.Link).Port;
        var annGuid = NetGuid.New();
        var bobGuid = NetGuid.New();
        using var ann = NetSession.Join(UdpLink.Connect(new IPEndPoint(IPAddress.Loopback, port), new UdpHello(LinkPath.Lan), Network), commands,
            new NetSessionOptions { Name = "ann", Guid = annGuid, PingSeconds = null });
        PumpUntil(() => ann.LocalSlot >= 0, host, ann);
        using var bob = NetSession.Join(UdpLink.Connect(new IPEndPoint(IPAddress.Loopback, port), new UdpHello(LinkPath.Relayed), Network), commands,
            new NetSessionOptions { Name = "bob", Guid = bobGuid, PingSeconds = null });
        PumpUntil(() => bob.LocalSlot >= 0 && ann.WayInOf(bobGuid) != LinkPath.Unknown, host, ann, bob);
        // the host from its link, the players from the host's peer list, sent in the room on every join
        Assert.Equal(LinkPath.Lan, host.WayInOf(annGuid));
        Assert.Equal(LinkPath.Relayed, host.WayInOf(bobGuid));
        Assert.Equal(LinkPath.Relayed, ann.WayInOf(bobGuid));
        Assert.Equal(LinkPath.Lan, bob.WayInOf(annGuid));
        Assert.Equal(LinkPath.Lan, ann.WayInOf(annGuid));
        // the host came by no way, and nobody is no one
        var hostGuid = host.Description.Slots.First(s => s.PlayerId == NetIds.Host).Owner;
        Assert.Equal(LinkPath.Unknown, ann.WayInOf(hostGuid));
        Assert.Equal(LinkPath.Unknown, host.WayInOf(hostGuid));
        Assert.Equal(LinkPath.Unknown, host.WayInOf(NetGuid.Empty));
    }

    [Fact]
    public void TheNetworkInfosLinesNameTheKindTheHostAndTheWayIn()
    {
        static string Localize(string key) => key.StartsWith('!') ? $"<{key[1..]}>" : key;
        var host = new SessionSlot { Kind = SlotKindNet.Human, State = SlotState.Occupied, PlayerId = NetIds.Host, Owner = NetGuid.New(), PlayerIndex = 0 };
        var line = NetInfoLines.Of(0, "Ann", 0, host, LinkPath.Unknown, Localize);
        Assert.Equal(new NetInfoLines.Line("Player #1: ", "Ann", "<Team 1>", "<USER>", "<Host>, <NONE>(+)"), line);
        // a player who came through the lobby's relay and dropped: filled no more
        var dropped = new SessionSlot { Kind = SlotKindNet.Human, State = SlotState.Dropped, PlayerId = 7, Owner = NetGuid.New(), PlayerIndex = 2 };
        Assert.Equal("<Client>, <core.game.net.way.relayed>(-)", NetInfoLines.Of(2, "Bob", 1, dropped, LinkPath.Relayed, Localize).Net);
        // a computer player: its slot is filled, it came by no way
        var ai = new SessionSlot { Kind = SlotKindNet.Ai, PlayerIndex = 3 };
        Assert.Equal(new NetInfoLines.Line("Player #4: ", "CPU", "<Team 4>", "<AI>", "<Client>, <NONE>(+)"),
            NetInfoLines.Of(3, "CPU", 3, ai, LinkPath.Unknown, Localize));
        // a player without a team: no team shown (the original's "!Team 0" is a key it does not have)
        Assert.Equal("", NetInfoLines.Of(1, "Eve", -1, host, LinkPath.Unknown, Localize).Team);
        // a player without a session slot keeps the controller and the connection empty
        Assert.Equal(("", ""), (NetInfoLines.Of(4, "X", 0, null, LinkPath.Lan, Localize).Controller, NetInfoLines.Of(4, "X", 0, null, LinkPath.Lan, Localize).Net));
        Assert.Equal("V0.3.2, Synchron: <Yes>, 4", NetInfoLines.Sync("0.3.2", true, 4, Localize));
        Assert.Equal("V0.3.2, Synchron: <No>", NetInfoLines.Sync("0.3.2", false, null, Localize));
        Assert.Equal("!core.game.net.way.punched", NetInfoLines.WayKey(LinkPath.Punched));
    }
}

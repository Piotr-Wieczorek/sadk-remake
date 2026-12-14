using System.Net;
using System.Net.Sockets;
using Sadk.Net.TinCat;
using Sadk.Net.Transport;

namespace Sadk.Tests.Net;

/// <summary>
/// Live TCP tests for <see cref="TinCatPeer"/> (the lobby's and the referee's transport):
/// logon id allocation, routing &amp; relay semantics, loopback delivery, pings, <c>CloseSession</c>,
/// <c>LOGMEOFF</c>.
/// </summary>
public sealed class TinCatTransportTests
{
    static List<TinCatEvent> DrainUntil(TinCatPeer peer, Func<List<TinCatEvent>, bool> done, int timeoutMs = 4000)
    {
        var list = new List<TinCatEvent>();
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline && !done(list))
        {
            while (peer.TryReceive(out var ev)) list.Add(ev);
            if (!done(list)) Thread.Sleep(5);
        }
        return list;
    }

    [Fact]
    public void StarTopologyRoutesBroadcastsUnicastRelayAndLocalLoopback()
    {
        using var host = TinCatPeer.Listen(IPAddress.Loopback, 0);
        using var c1 = TinCatPeer.Connect("127.0.0.1", host.Port, TimeSpan.FromSeconds(5), waitForLogon: true);
        using var c2 = TinCatPeer.Connect("127.0.0.1", host.Port, TimeSpan.FromSeconds(5), waitForLogon: true);

        Assert.Equal(TinCatConstants.ServerId, host.LocalId);
        Assert.Equal(1u, c1.LocalId);
        Assert.Equal(2u, c2.LocalId);

        // Drain LoggedIn events
        var hostLogins = DrainUntil(host, l => l.Count(e => e.Kind == TinCatEventKind.LoggedIn) == 2);
        Assert.Equal(2, hostLogins.Count(e => e.Kind == TinCatEventKind.LoggedIn));
        DrainUntil(c1, l => l.Any(e => e.Kind == TinCatEventKind.LoggedIn));
        DrainUntil(c2, l => l.Any(e => e.Kind == TinCatEventKind.LoggedIn));

        // 1. Host broadcast -> delivered to c1 and c2 with To = each client's id; NOT delivered to host itself
        Assert.True(host.SendData(TinCatConstants.AllUsersId, TinCatConstants.ModuleMatch, 1000, new byte[] { 1, 2, 3 }));
        var c1Rx = DrainUntil(c1, l => l.Any(e => e.Kind == TinCatEventKind.DataReceived));
        var c2Rx = DrainUntil(c2, l => l.Any(e => e.Kind == TinCatEventKind.DataReceived));
        Assert.Equal(TinCatConstants.ServerId, c1Rx.First(e => e.Kind == TinCatEventKind.DataReceived).From);
        Assert.Equal(1u, c1Rx.First(e => e.Kind == TinCatEventKind.DataReceived).To);
        Assert.Equal(2u, c2Rx.First(e => e.Kind == TinCatEventKind.DataReceived).To);
        Assert.False(host.TryReceive(out _));

        // 2. Client 1 broadcast -> relayed to c2 AND delivered to host; NOT echoed back to c1
        Assert.True(c1.SendData(TinCatConstants.AllUsersId, TinCatConstants.ModuleMatch, 1000, new byte[] { 4, 5 }));
        var hostRx = DrainUntil(host, l => l.Any(e => e.Kind == TinCatEventKind.DataReceived));
        var c2Relay = DrainUntil(c2, l => l.Any(e => e.Kind == TinCatEventKind.DataReceived));
        Assert.Equal(1u, hostRx.First(e => e.Kind == TinCatEventKind.DataReceived).From);
        Assert.Equal(1u, c2Relay.First(e => e.Kind == TinCatEventKind.DataReceived).From);
        Assert.Equal(new byte[] { 4, 5 }, c2Relay.First(e => e.Kind == TinCatEventKind.DataReceived).Body);
        Thread.Sleep(25);
        Assert.False(c1.TryReceive(out _));

        // 3. Client 1 unicast to Client 2 -> relayed to c2 only; NOT delivered to host
        Assert.True(c1.SendData(2u, TinCatConstants.ModuleMatch, 1000, new byte[] { 9 }));
        var c2Direct = DrainUntil(c2, l => l.Any(e => e.Kind == TinCatEventKind.DataReceived));
        Assert.Equal(1u, c2Direct.First(e => e.Kind == TinCatEventKind.DataReceived).From);
        Assert.Equal(new byte[] { 9 }, c2Direct.First(e => e.Kind == TinCatEventKind.DataReceived).Body);
        Thread.Sleep(25);
        Assert.False(host.TryReceive(out _));

        // 4. Local loopback (0xEFFFFF88) delivers locally without socket traffic
        Assert.True(c1.SendData(TinCatConstants.LocalId, TinCatConstants.ModuleMatch, 1000, new byte[] { 42 }));
        Assert.True(c1.TryReceive(out var localEv));
        Assert.Equal(TinCatEventKind.DataReceived, localEv.Kind);
        Assert.Equal(new byte[] { 42 }, localEv.Body);
    }

    [Fact]
    public void PingMeasuresLatencyAndCloseSessionRefusesNewcomers()
    {
        using var host = TinCatPeer.Listen(IPAddress.Loopback, 0);
        using var c1 = TinCatPeer.Connect("127.0.0.1", host.Port, TimeSpan.FromSeconds(5), waitForLogon: true);
        DrainUntil(host, l => l.Any(e => e.Kind == TinCatEventKind.LoggedIn));

        Assert.True(host.SendPing(TinCatConstants.AllUsersId));
        var pong = DrainUntil(host, l => l.Any(e => e.Kind == TinCatEventKind.PingReceived));
        Assert.Contains(pong, e => e.Kind == TinCatEventKind.PingReceived && e.From == c1.LocalId && e.PingMs >= 1);
        Assert.True(host.GetLatestPingMs(c1.LocalId) >= 1);
        Assert.True(host.GetMaxPingMs(c1.LocalId) >= 1);
        // Unknown peer returns 0 safely (original crashes on empty ping list)
        Assert.Equal(0, host.GetLatestPingMs(999));

        // CloseSession closes listener while keeping c1 connected
        host.CloseSession();
        Assert.ThrowsAny<Exception>(() => TinCatPeer.Connect("127.0.0.1", host.Port, TimeSpan.FromMilliseconds(350), waitForLogon: true));

        // Existing client can still exchange frames
        Assert.True(c1.SendData(TinCatConstants.ServerId, TinCatConstants.ModuleMatch, 1000, new byte[] { 77 }));
        var afterClose = DrainUntil(host, l => l.Any(e => e.Kind == TinCatEventKind.DataReceived));
        Assert.Equal(new byte[] { 77 }, afterClose.First(e => e.Kind == TinCatEventKind.DataReceived).Body);
    }

}

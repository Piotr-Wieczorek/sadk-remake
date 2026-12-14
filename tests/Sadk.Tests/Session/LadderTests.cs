using System.Net;
using System.Net.Sockets;
using System.Text;
using Sadk.Session.Net;

namespace Sadk.Tests.Session;

/// <summary>
/// The connection ladder of a lobby game (docs/remake/multiplayer.md §3) on 127.0.0.1, with a rendezvous and relay that speak the
/// lobby's protocol (sadk-resurrected lobby docs/rendezvous-protocol.md; the lobby's own tests run its Python server): a dead direct
/// address gives way to the punched one, the relay carries a pair both ways, and a joiner the host is reached by no way is told so once.
/// </summary>
public sealed class LadderTests : IDisposable
{
    // the lobby's rendezvous in miniature: ECHO, HOST, MEET with a relay socket per pair that forwards after both bound. Its loops
    // run on threads of their own, not the pool: under the full suite the pool is busy with blocking tests and a loop on it may
    // not run for seconds, longer than a joiner meets
    sealed class FakeLobby : IDisposable
    {
        readonly UdpClient main = new(new IPEndPoint(IPAddress.Loopback, 0));
        volatile bool stopping;
        readonly List<UdpClient> relays = new();
        IPEndPoint? host;
        public bool Relay = true;
        public int Forwarded;

        public FakeLobby() => Run(Serve);

        static void Run(Action loop) => new Thread(() => loop()) { IsBackground = true, Name = "fake lobby" }.Start();

        // the next datagram, or null once the lobby stops
        UdpReceiveResult? Next(UdpClient socket)
        {
            while (!stopping)
            {
                try
                {
                    IPEndPoint? from = null;
                    var data = socket.Receive(ref from);
                    return new UdpReceiveResult(data, from!);
                }
                catch (SocketException) when (!stopping) { } // an ICMP answer to an earlier send; the socket lives on
                catch (Exception) { return null; }
            }
            return null;
        }

        public IPEndPoint EndPoint => (IPEndPoint)main.Client.LocalEndPoint!;

        void Send(UdpClient from, string text, IPEndPoint to) => from.Send(Encoding.ASCII.GetBytes(text), to);

        void Serve()
        {
            while (Next(main) is { } r)
            {
                // only its own lines, as the lobby: another test's stray datagram can reach a port on 127.0.0.1 that was freed and reused
                var w = Encoding.ASCII.GetString(r.Buffer).Split(' ');
                if (w[0] != "SADKU1" || w.Length < 3) continue;
                switch (w[1])
                {
                    case "ECHO": Send(main, $"SADKU1 SEEN {w[2]} {r.RemoteEndPoint}", r.RemoteEndPoint); break;
                    case "HOST":
                        host = r.RemoteEndPoint;
                        Send(main, $"SADKU1 HOSTED {w[2]} {r.RemoteEndPoint}", r.RemoteEndPoint);
                        break;
                    case "MEET" when w.Length >= 5:
                        if (host is null) { Send(main, $"SADKU1 REFUSED {w[2]} {w[3]} nohost", r.RemoteEndPoint); break; }
                        string relay = "-", token = "-";
                        if (Relay)
                        {
                            var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                            lock (relays) relays.Add(socket);
                            token = "t" + relays.Count;
                            relay = socket.Client.LocalEndPoint!.ToString()!;
                            var hostAt = host;
                            Run(() => Forward(socket, token, hostAt, r.RemoteEndPoint));
                        }
                        Send(main, $"SADKU1 PEER {w[2]} {w[3]} {host} - {relay} {token}", r.RemoteEndPoint);
                        Send(main, $"SADKU1 PEER {w[2]} {w[3]} {r.RemoteEndPoint} {w[4]} {relay} {token}", host);
                        break;
                }
            }
        }

        void Forward(UdpClient socket, string token, IPEndPoint hostAt, IPEndPoint joinerAt)
        {
            IPEndPoint? h = null, j = null;
            while (Next(socket) is { } r)
            {
                if (Encoding.ASCII.GetString(r.Buffer) == $"SADKU1 BIND {token}")
                {
                    if (r.RemoteEndPoint.Equals(hostAt)) h = r.RemoteEndPoint;
                    else if (r.RemoteEndPoint.Equals(joinerAt)) j = r.RemoteEndPoint;
                    continue;
                }
                var to = r.RemoteEndPoint.Equals(h) ? j : r.RemoteEndPoint.Equals(j) ? h : null;
                if (to is null) continue;
                Interlocked.Add(ref Forwarded, r.Buffer.Length);
                socket.Send(r.Buffer, to);
            }
        }

        public void Dispose()
        {
            stopping = true;
            main.Dispose();
            lock (relays) foreach (var s in relays) s.Dispose();
        }
    }

    readonly FakeLobby lobby = new();
    readonly double rung = LadderLink.RungSeconds;

    public LadderTests() => LadderLink.RungSeconds = 1.5;

    public void Dispose()
    {
        LadderLink.RungSeconds = rung;
        lobby.Dispose();
        silent.Dispose();
    }

    // a socket that stays bound and never answers, for the test's life: a port freed again could go to another test's host meanwhile
    readonly UdpClient silent = new(new IPEndPoint(IPAddress.Loopback, 0));

    int DeadPort() => ((IPEndPoint)silent.Client.LocalEndPoint!).Port;

    // the host with its rendezvous, pumped with the joiner until it connects or gives up
    static List<NetLinkEvent> Climb(UdpLink host, Rendezvous rendezvous, LadderLink joiner, int timeoutMs = 20_000)
    {
        var got = new List<NetLinkEvent>();
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline && !got.Any(e => e.Kind is NetLinkEventKind.Connected or NetLinkEventKind.Disconnected))
        {
            rendezvous.Pump();
            while (host.TryReceive(out _)) { }
            while (joiner.TryReceive(out var e)) got.Add(e);
            Thread.Sleep(2);
        }
        return got;
    }

    [Fact]
    public void ADeadDirectAddressGivesWayToThePunchedOne()
    {
        using var host = UdpLink.Listen(IPAddress.Loopback, 0);
        using var rendezvous = new Rendezvous(host.Node, lobby.EndPoint);
        rendezvous.Register(7, Array.Empty<IPEndPoint>());
        rendezvous.Pump();
        Thread.Sleep(100);
        using var joiner = LadderLink.Connect(new IPEndPoint(IPAddress.Loopback, DeadPort()), lobby.EndPoint, 7, rungs: LadderRungs.Direct | LadderRungs.Punched);
        var got = Climb(host, rendezvous, joiner);

        Assert.Contains(got, e => e.Kind == NetLinkEventKind.Connected);
        Assert.Equal(LinkPath.Punched, joiner.Path);
        Assert.Contains(joiner.Failures, f => f.StartsWith("Direct", StringComparison.Ordinal));
        Assert.Equal(LinkPath.Punched, host.PeerOf(joiner.LocalId)!.Path);
        Assert.Equal(new IPEndPoint(IPAddress.Loopback, host.Port), rendezvous.Seen);
    }

    [Fact]
    public void TheRelayCarriesThePairBothWays()
    {
        using var host = UdpLink.Listen(IPAddress.Loopback, 0);
        using var rendezvous = new Rendezvous(host.Node, lobby.EndPoint);
        rendezvous.Register(7, Array.Empty<IPEndPoint>());
        rendezvous.Pump();
        Thread.Sleep(100);
        using var joiner = LadderLink.Connect(null, lobby.EndPoint, 7, rungs: LadderRungs.Relayed);
        var got = Climb(host, rendezvous, joiner);
        Assert.Contains(got, e => e.Kind == NetLinkEventKind.Connected);
        Assert.Equal(LinkPath.Relayed, joiner.Path);
        Assert.Equal(LinkPath.Relayed, host.PeerOf(joiner.LocalId)!.Path);

        joiner.Send(NetIds.Host, NetChannel.Immediate, new byte[] { 1, 2, 3 });
        host.Send(joiner.LocalId, NetChannel.Immediate, new byte[] { 4, 5 });
        NetLinkEvent? atHost = null, atJoiner = null;
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while ((atHost is null || atJoiner is null) && DateTime.UtcNow < deadline)
        {
            while (host.TryReceive(out var e)) if (e.Kind == NetLinkEventKind.Received) atHost = e;
            while (joiner.TryReceive(out var e)) if (e.Kind == NetLinkEventKind.Received) atJoiner = e;
            Thread.Sleep(2);
        }
        Assert.Equal(new byte[] { 1, 2, 3 }, atHost?.Data);
        Assert.Equal(new byte[] { 4, 5 }, atJoiner?.Data);
        Assert.True(lobby.Forwarded > 0);
    }

    [Fact]
    public void AHostReachedByNoWayIsSaidOnce()
    {
        using var host = UdpLink.Listen(IPAddress.Loopback, 0);
        using var rendezvous = new Rendezvous(host.Node, lobby.EndPoint);   // never registers: the lobby knows no host
        using var joiner = LadderLink.Connect(new IPEndPoint(IPAddress.Loopback, DeadPort()), lobby.EndPoint, 7);
        var got = Climb(host, rendezvous, joiner);
        var end = Assert.Single(got, e => e.Kind == NetLinkEventKind.Disconnected);
        Assert.Contains("reached by no way", end.Reason);
        Assert.Contains("nohost", end.Reason);
        Assert.Equal(LinkPath.Unknown, joiner.Path);
    }

    [Fact]
    public void RendezvousDatagramsPassUnderTheLibraryBothWays()
    {
        // a plain socket stands for the lobby: what the node sends arrives as plain text, and plain text sent to it reaches Raw
        using var plain = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var node = UdpNode.Open(IPAddress.Loopback, 0);
        string? raw = null;
        node.Raw += (_, data) => raw = Encoding.ASCII.GetString(data);
        Assert.True(node.SendRaw((IPEndPoint)plain.Client.LocalEndPoint!, "SADKU1 ECHO 42"));
        Assert.False(node.SendRaw((IPEndPoint)plain.Client.LocalEndPoint!, "something else"));
        var from = new IPEndPoint(IPAddress.Any, 0);
        plain.Client.ReceiveTimeout = 5000;
        Assert.Equal("SADKU1 ECHO 42", Encoding.ASCII.GetString(plain.Receive(ref from)));
        plain.Send(Encoding.ASCII.GetBytes("SADKU1 SEEN 42 1.2.3.4:5"), new IPEndPoint(IPAddress.Loopback, node.Port));
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (raw is null && DateTime.UtcNow < deadline) Thread.Sleep(5);
        Assert.Equal("SADKU1 SEEN 42 1.2.3.4:5", raw);
    }
}

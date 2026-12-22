using System.Net;
using Sadk.Session.Net;

namespace Sadk.Tests.Session;

/// <summary>
/// A host that gives way (<see cref="IHostLink.BecomeClient"/>, docs/remake/multiplayer.md §5 rule 3) lets each player go only once
/// the player acknowledged the frames sent to it: the last of them names the host to follow (<see cref="NetEventIds.HostMoves"/>),
/// and a player whose copy was lost on the way gets it again before its connection ends. The library's own queue count drops a
/// frame once it went out the first time; a host that waited on it let a player go whose copy was lost, and the player, not knowing
/// whom to follow, hosted alone (the network soak's partition, seeds 2, 3 and 12).
/// </summary>
public sealed class UdpLinkGiveWayTests
{
    static readonly UdpNodeOptions Slow = new() { DisconnectTimeoutMs = 5000, PingIntervalMs = 100, MaxConnectAttempts = 4, ReconnectDelayMs = 100 };

    [Theory]
    [InlineData(16)]
    [InlineData(200_000)]
    public void AHostThatGivesWayLetsAPlayerGoOnlyWithItsLastFrames(int size)
    {
        using var host = UdpLink.Listen(IPAddress.Loopback, 0, Slow);
        using var player = UdpLink.Connect(new IPEndPoint(IPAddress.Loopback, host.Port), new UdpHello(LinkPath.Lan), Slow);
        var until = DateTime.UtcNow.AddSeconds(3);
        bool connected = false;
        while (!connected && DateTime.UtcNow < until)
        {
            while (player.TryReceive(out var e)) connected |= e.Kind == NetLinkEventKind.Connected;
            while (host.TryReceive(out _)) { }
            Thread.Sleep(5);
        }
        Assert.True(connected, "the player joined");

        // the player hears nothing while the host sends its last frames (one datagram, or many fragments) and gives way
        player.Node.Layer.Deaf = true;
        var payload = Enumerable.Range(0, size).Select(i => (byte)(i * 31 + 7)).ToArray();
        byte[] last = [9, 9, 9];
        host.Send(NetIds.All, NetChannel.Immediate, payload);
        host.Send(NetIds.All, NetChannel.Immediate, last);
        using var gaveWay = host.BecomeClient();
        Thread.Sleep(300);
        player.Node.Layer.Deaf = false;
        var heard = DateTime.UtcNow;

        var got = new List<byte[]>();
        double endedAfter = -1;
        until = DateTime.UtcNow.AddSeconds(4);
        while (endedAfter < 0 && DateTime.UtcNow < until)
        {
            while (player.TryReceive(out var e))
            {
                if (e.Kind == NetLinkEventKind.Received) got.Add(e.Data!);
                if (e.Kind == NetLinkEventKind.Disconnected) endedAfter = (DateTime.UtcNow - heard).TotalSeconds;
            }
            Thread.Sleep(5);
        }
        // both frames before the end, and the end soon after they arrived: their acknowledgement let the player go, not the timeout
        Assert.Equal(2, got.Count);
        Assert.Equal(payload, got[0]);
        Assert.Equal(last, got[1]);
        Assert.InRange(endedAfter, 0, 2.5);
    }
}

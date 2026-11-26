using System.Net;
using Sadk.Net.Lan;
using Sadk.Net.S2Tftp;
using Sadk.Net.TinCat;
using Sadk.Net.Transport;

namespace Sadk.Tests.Net;

/// <summary>
/// Unit and loopback integration tests for TinCat UDP LAN discovery (<see cref="TinCatLanAnnouncer"/>,
/// <see cref="TinCatLanBrowser"/>) and S2TFTP file transfer (<see cref="S2TftpManager"/>).
/// </summary>
public sealed class TinCatLanAndS2TftpTests
{
    [Fact]
    public void LanGameInfoAndBroadcastDatagramRoundTrip()
    {
        var original = new LanGameInfo
        {
            ServerId = -1,
            GameName = "Steinfjord 2v2",
            MapName = "MP_4P_icicles",
            ConnectedHumans = 2,
            MaxPlayers = 4,
            GamePort = 5479,
        };
        var blob = original.Serialize();
        var deserialised = LanGameInfo.Deserialize(blob);
        Assert.Equal(original.GameName, deserialised.GameName);
        Assert.Equal(original.MapName, deserialised.MapName);
        Assert.Equal(2, deserialised.ConnectedHumans);
        Assert.Equal(4, deserialised.MaxPlayers);
        Assert.Equal(5479, deserialised.GamePort);

        var replyPayload = TinCatBroadcastWire.BuildReplyPayload(TinCatConstants.LanQueryKey, original.GameName, original.GamePort, blob);
        Assert.Equal(TinCatConstants.LanReplyPayloadSize, replyPayload.Length);

        var datagram = TinCatBroadcastWire.BuildDatagram(TinCatConstants.ModuleMatch, replyPayload);
        Assert.Equal(TinCatConstants.LanHeaderSize + TinCatConstants.LanReplyPayloadSize, datagram.Length);
        Assert.Equal(0xDE, datagram[0]); // 0xFADE little-endian
        Assert.Equal(0xFA, datagram[1]);

        Assert.True(TinCatBroadcastWire.TryParseDatagram(datagram, TinCatConstants.ModuleMatch, out var unwrapped));
        Assert.True(TinCatBroadcastWire.TryParseReplyPayload(unwrapped, TinCatConstants.LanQueryKey, IPAddress.Parse("192.168.1.42"), out var parsed));
        Assert.Equal("Steinfjord 2v2", parsed.GameName);
        Assert.Equal("MP_4P_icicles", parsed.MapName);
        Assert.Equal(IPAddress.Parse("192.168.1.42"), parsed.HostAddress);
        Assert.Equal(5479, parsed.GamePort);

        // Corrupt CRC rejected
        datagram[^1] ^= 0x01;
        Assert.False(TinCatBroadcastWire.TryParseDatagram(datagram, TinCatConstants.ModuleMatch, out _));
    }

    [Fact]
    public void LanAnnouncerAndBrowserDiscoverUpdateAndExpireHost()
    {
        var initial = new LanGameInfo
        {
            GameName = "Remake Host",
            MapName = "MP_2P_steinfjord",
            ConnectedHumans = 1,
            MaxPlayers = 2,
            GamePort = 5479,
        };

        using var announcer = new TinCatLanAnnouncer(initial, bindAddress: IPAddress.Loopback, listenPort: 0);
        using var browser = new TinCatLanBrowser(
            bindAddress: IPAddress.Loopback,
            listenPort: 0,
            queryAddress: IPAddress.Loopback,
            queryPort: announcer.ListenPort,
            listTimeoutMs: 250);

        var added = new List<LanGameInfo>();
        var updated = new List<LanGameInfo>();
        var removed = new List<int>();
        int listCompleted = 0;
        browser.ServerAdded += added.Add;
        browser.ServerUpdated += updated.Add;
        browser.ServerRemoved += removed.Add;
        browser.ListUpdated += () => listCompleted++;

        // Cycle 1: host discovered
        Assert.True(browser.RequestList());
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline && listCompleted < 1)
        {
            announcer.Poll();
            browser.Poll();
            Thread.Sleep(5);
        }
        Assert.Single(added);
        Assert.Equal("Remake Host", added[0].GameName);
        Assert.Equal(1, added[0].ConnectedHumans);
        Assert.Equal(IPAddress.Loopback, added[0].HostAddress);
        Assert.True(browser.TryGetGame(added[0].ServerId, out var lookedUp));
        Assert.Equal("MP_2P_steinfjord", lookedUp.MapName);

        // Cycle 2: host updates human count -> ServerUpdated
        announcer.Update(initial with { ConnectedHumans = 2 });
        Assert.True(browser.RequestList());
        deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline && listCompleted < 2)
        {
            announcer.Poll();
            browser.Poll();
            Thread.Sleep(5);
        }
        Assert.Single(updated);
        Assert.Equal(2, updated[0].ConnectedHumans);

        // Cycle 3: host stops answering -> ServerRemoved at timeout
        announcer.Dispose();
        Assert.True(browser.RequestList());
        deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline && listCompleted < 3)
        {
            browser.Poll();
            Thread.Sleep(5);
        }
        Assert.Single(removed);
        Assert.Equal(added[0].ServerId, removed[0]);
        Assert.Empty(browser.Games);
    }

    [Fact]
    public void S2TftpTransfersMultiBlockExactMultipleQueuedFilesAndReportsErrors()
    {
        Assert.Equal(512, S2TftpPacket.BlockSizeForConnectionType(0));
        Assert.Equal(512, S2TftpPacket.BlockSizeForConnectionType(1));
        Assert.Equal(1024, S2TftpPacket.BlockSizeForConnectionType(2));
        Assert.Equal(2048, S2TftpPacket.BlockSizeForConnectionType(3));
        Assert.Equal(4096, S2TftpPacket.BlockSizeForConnectionType(4));

        // 1) Normal multi-block file (not multiple of 512)
        var fileA = Enumerable.Range(0, 1300).Select(i => (byte)(i * 31 & 0xFF)).ToArray();
        // 2) Exact multiple of block size (1024 = 2 * 512) — tests trailing 0-byte terminator block
        var fileB = Enumerable.Range(0, 1024).Select(i => (byte)((i ^ 0x5A) & 0xFF)).ToArray();

        var files = new Dictionary<string, byte[]>
        {
            ["SAdK\\maps\\test.s2m"] = fileA,
            ["SAdK\\maps\\exact.bmp"] = fileB,
        };

        using var host = TinCatPeer.Listen(IPAddress.Loopback, 0);
        using var client = TinCatPeer.Connect("127.0.0.1", host.Port, TimeSpan.FromSeconds(5), waitForLogon: true);

        // Connection type 1 -> 512-byte blocks
        var hostTftp = new S2TftpManager(host, name => files.GetValueOrDefault(name), connectionType: 1);
        var clientTftp = new S2TftpManager(client, fileProvider: null, connectionType: 4);

        var received = new Dictionary<string, byte[]>();
        var errors = new List<(string Name, S2TftpErrorCode Code)>();
        clientTftp.FileReceived += (_, remote, _, data) => received[remote] = data;
        clientTftp.TransferFailed += (_, remote, code, _) => errors.Add((remote, code));

        // Queue both files plus a missing file (tests queuing & dedupe)
        Assert.True(clientTftp.RequestFile(TinCatConstants.ServerId, "SAdK\\maps\\test.s2m"));
        Assert.True(clientTftp.RequestFile(TinCatConstants.ServerId, "SAdK\\maps\\test.s2m")); // duplicate ignored
        Assert.True(clientTftp.RequestFile(TinCatConstants.ServerId, "SAdK\\maps\\exact.bmp"));
        Assert.True(clientTftp.RequestFile(TinCatConstants.ServerId, "SAdK\\maps\\missing.s2m"));

        void Pump(TinCatPeer peer, S2TftpManager mgr)
        {
            while (peer.TryReceive(out var ev))
            {
                if (ev.Kind == TinCatEventKind.DataReceived)
                    mgr.HandleReceivedData(ev.From, ev.ModuleId, ev.MessageType, ev.Body!);
            }
            mgr.ProcessQueue();
        }

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && (received.Count < 2 || errors.Count < 1))
        {
            Pump(host, hostTftp);
            Pump(client, clientTftp);
            Thread.Sleep(2);
        }

        Assert.Equal(fileA, received["SAdK\\maps\\test.s2m"]);
        Assert.Equal(fileB, received["SAdK\\maps\\exact.bmp"]);
        Assert.Contains(errors, e => e.Name == "SAdK\\maps\\missing.s2m" && e.Code == S2TftpErrorCode.FileNotFound);

        // WriteRequest must be answered with Error 5 (!TFTP_ERROR_NO_WRQ_ALLOWED)
        errors.Clear();
        client.SendData(TinCatConstants.ServerId, TinCatConstants.ModuleMatch, TinCatConstants.MatchFileTransfer,
            new S2TftpWriteRequest("evil.bin").Encode());
        deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline && errors.Count == 0)
        {
            Pump(host, hostTftp);
            Pump(client, clientTftp);
            Thread.Sleep(2);
        }
        Assert.Contains(errors, e => e.Code == S2TftpErrorCode.NoWriteRequestsAllowed);
    }
}

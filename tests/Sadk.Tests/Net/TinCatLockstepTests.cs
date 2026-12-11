using System.Net;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Net;

/// <summary>
/// Full <see cref="NetSession"/> lockstep matches running over <see cref="TinCatLink"/> (real TinCat 3 TCP framing,
/// <c>0xDABAFBEF</c> + TinCat CRC-32 + <c>LOGMEON</c>/<c>LOGONACCEPTED</c> + module <c>0x27D9</c> + ping module 99 +
/// reconnector module <c>0x61</c>).
/// </summary>
public sealed class TinCatLockstepTests
{
    sealed class Peer(string name, TinCatLink link, NetSession session) : IDisposable
    {
        public readonly string Name = name;
        public readonly TinCatLink Link = link;
        public readonly NetSession Session = session;
        public World? World;
        public SimHost? Host;
        public bool Stopped;

        public void Dispose()
        {
            Session.Shutdown();
            Link.Dispose();
        }
    }

    static readonly SimulationCatalog TestCatalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);

    static MatchSetup TestSetup(int humans)
    {
        var slots = new MatchSlot[MatchSetup.SlotCount];
        for (int i = 0; i < slots.Length; i++)
            slots[i] = i < humans ? new MatchSlot(i == 0 ? SlotKind.LocalHuman : SlotKind.RemoteHuman, Colour: i, Team: i, Name: $"p{i}") : new MatchSlot();
        return new MatchSetup { Players = Enumerable.Range(0, humans).ToArray(), Slots = slots };
    }

    static void PumpUntil(IReadOnlyList<Peer> peers, Func<bool> done, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline && !done())
        {
            foreach (var p in peers) p.Session.Pump();
            Thread.Sleep(2);
        }
        Assert.True(done(), "the TinCat session did not reach the expected state in time");
    }

    static Peer[] StartMatch(int clientCount, double? pingSeconds = null)
    {
        var hostLink = TinCatLink.Listen(IPAddress.Loopback, 0);
        var hostOpts = new NetSessionOptions { Name = "host", PingSeconds = pingSeconds };
        var hostSession = NetSession.Host(hostLink, TestCatalog.Commands, hostOpts, TestSetup(clientCount + 1), Array.Empty<(string, string)>());

        var peers = new List<Peer> { new("host", hostLink, hostSession) };
        for (int i = 1; i <= clientCount; i++)
        {
            var clientLink = TinCatLink.Connect("127.0.0.1", hostLink.Port, TimeSpan.FromSeconds(5));
            var clientOpts = new NetSessionOptions { Name = $"c{i}", PingSeconds = pingSeconds };
            var clientSession = NetSession.Join(clientLink, TestCatalog.Commands, clientOpts);
            peers.Add(new Peer($"c{i}", clientLink, clientSession));
        }

        PumpUntil(peers, () =>
            peers.Skip(1).All(c => c.Session.LocalSlot >= 0) &&
            peers[0].Session.Description.Slots.Count(s => s.IsFilled && s.Kind == SlotKindNet.Human) == clientCount + 1);
        Assert.True(peers[0].Session.StartLoading());
        PumpUntil(peers, () => peers.All(p => p.Session.LoadingRequested));

        foreach (var p in peers)
        {
            p.World = new World(TestCatalog, p.Session.LocalSetup, new WorldInputs { MatchSettings = p.Session.MatchSettings });
            p.Host = new SimHost(p.World, p.Session, SimKit.Options() with { LocalPlayer = p.Session.LocalPlayer });
            p.Session.StateHashes = p.World.ComputeStateHashes;
        }
        PumpUntil(peers, () => peers.All(p => p.Session.State == NetSessionState.GameRunning));
        return peers.ToArray();
    }

    static void Run(Peer[] peers, int targetTick, Action<Peer, int>? beforeStep = null, int timeoutMs = 15_000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            bool allDone = true;
            foreach (var p in peers)
            {
                if (p.Stopped || p.World!.Tick >= targetTick) continue;
                allDone = false;
                beforeStep?.Invoke(p, p.World.Tick);
                p.Host!.Step(1);
            }
            if (allDone) return;
            if (peers.All(p => p.Stopped || p.World!.Tick >= targetTick || !string.IsNullOrEmpty(p.Session.Waiting)))
                Thread.Sleep(1);
        }
        Assert.Fail($"TinCat peers did not reach tick {targetTick}: {string.Join(", ", peers.Select(p => $"{p.Name}@{p.World?.Tick} ({p.Session.Waiting})"))}");
    }

    [Fact]
    public void ThreePeersOverTinCatLinkStayInSyncWithCommandsChatAndPingAdaptation()
    {
        var peers = StartMatch(clientCount: 2, pingSeconds: 0.05);
        try
        {
            var receivedChat = new List<ChatMessage>();
            using var chat = new NetChat(peers[2].Session);
            chat.Received += receivedChat.Add;

            Run(peers, 120, (p, tick) =>
            {
                if (tick == 10)
                {
                    int idx = Array.IndexOf(peers, p);
                    Assert.True(p.Host!.Submit(new Note(idx * 100 + tick)).Queued);
                    if (idx == 1) p.Session.SendChat(ChatScope.All, "hello over tincat");
                }
                if (tick == 30 && p == peers[0]) Thread.Sleep(70);
            });

            var expectedChecksums = peers[0].Host!.Log.Checksums;
            uint expectedHash = peers[0].World!.ComputeStateHash();
            foreach (var p in peers)
            {
                Assert.Equal(expectedChecksums, p.Host!.Log.Checksums);
                Assert.Equal(expectedHash, p.World!.ComputeStateHash());
                Assert.True(p.Session.InSync, p.Session.ChecksumReport);
                // the length the pings give depends on the machine's load (real sockets, real waits): every peer applies the
                // host's, within the rule's bounds (the formula itself: LockstepTests, NetTickLengthFor)
                Assert.Equal(peers[0].World!.Session.NetTickLength, p.World.Session.NetTickLength);
                Assert.InRange(p.World.Session.NetTickLength, 1, 10);
            }
            // Client 1's chat relayed via host to Client 2 over TinCat CUSTOMDATA
            Assert.Contains(receivedChat, m => m.Text == "hello over tincat");
        }
        finally
        {
            foreach (var p in peers) p.Dispose();
        }
    }

    [Fact]
    public void TinCatLinkHandlesAbruptDisconnectAndInducedDesync()
    {
        // Disconnect mid-match
        var peers = StartMatch(clientCount: 1, pingSeconds: null);
        try
        {
            Run(peers, 40);
            peers[1].Stopped = true;
            peers[1].Link.Dispose();
            Run(new[] { peers[0] }, 100);
            Assert.Contains(peers[0].Session.Notices, n => n.Kind == SessionNoticeKind.Left);
            Assert.Equal(SlotState.Left, peers[0].Session.Description.Slots[1].State);
            Assert.True(peers[0].Session.InSync, peers[0].Session.ChecksumReport);
        }
        finally
        {
            foreach (var p in peers) p.Dispose();
        }

        // Induced desync
        peers = StartMatch(clientCount: 1, pingSeconds: null);
        try
        {
            Run(peers, 120, (p, tick) =>
            {
                if (p == peers[0] && tick == 40) p.World!.System<Recorder>().Journal.Add("tincat-desync");
            });
            foreach (var p in peers)
            {
                Assert.False(p.Session.InSync);
                Assert.Contains(p.Session.Notices, n => n.Kind == SessionNoticeKind.Desync);
                var report = Assert.Single(p.Session.DesyncReports);
                Assert.Contains(report.Systems, s => s.System == "test.recorder");
            }
        }
        finally
        {
            foreach (var p in peers) p.Dispose();
        }
    }
}

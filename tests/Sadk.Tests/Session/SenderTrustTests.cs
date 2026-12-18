using System.Reflection;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;
using SimTestTypes;
using Xunit;

namespace Sadk.Tests.Session;

/// <summary>
/// Who may send what (docs/remake/multiplayer.md §5 "Who may send what"): the sender of an event is the link's peer, a client's
/// package carries only what that client may send for its own slot, host-only events come only from the host, and a returning
/// player proves its slot with its secret, not with its public GUID. Each forgery the original took is refused here, and the
/// honest traffic beside it runs as before.
/// </summary>
public sealed class SenderTrustTests
{
    sealed class Peer(string name, NetSession session)
    {
        public readonly string Name = name;
        public readonly NetSession Session = session;
        public World? World;
        public SimHost? Host;
        public uint Id => Session.Link.LocalId;
    }

    static readonly SimulationCatalog Catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
    static readonly NetCodec Codec = new(Catalog.Commands);

    static MatchSetup Setup(int humans)
    {
        var slots = new MatchSlot[MatchSetup.SlotCount];
        for (int i = 0; i < slots.Length; i++)
            slots[i] = i < humans ? new MatchSlot(i == 0 ? SlotKind.LocalHuman : SlotKind.RemoteHuman, Colour: i, Team: i, Name: $"p{i}") : new MatchSlot();
        return new MatchSetup { Players = Enumerable.Range(0, humans).ToArray(), Slots = slots };
    }

    static NetSessionOptions Options(string name) => new() { Name = name, PingSeconds = null, ReconnectSeconds = 60, Resyncs = 0 };

    static void PumpUntil(IEnumerable<Peer> peers, Func<bool> done, int rounds = 200)
    {
        for (int i = 0; i < rounds && !done(); i++)
            foreach (var p in peers) p.Session.Pump();
        Assert.True(done(), "the session did not reach the expected state");
    }

    static void Pump(IEnumerable<Peer> peers, int rounds = 20)
    {
        for (int i = 0; i < rounds; i++)
            foreach (var p in peers) p.Session.Pump();
    }

    static (LoopbackHub Hub, Peer Host, Peer[] Clients) Room(int clients)
    {
        var hub = new LoopbackHub();
        var host = new Peer("host", NetSession.Host(hub.Host(), Catalog.Commands, Options("host"), Setup(clients + 1), Array.Empty<(string, string)>()));
        var joined = Enumerable.Range(1, clients).Select(i => new Peer($"c{i}", NetSession.Join(hub.Join(), Catalog.Commands, Options($"c{i}")))).ToArray();
        var all = joined.Prepend(host).ToArray();
        PumpUntil(all, () => joined.All(c => c.Session.LocalSlot >= 0) && host.Session.Description.Slots.Count(s => s.IsFilled && s.Kind == SlotKindNet.Human) == clients + 1);
        return (hub, host, joined);
    }

    static (LoopbackHub Hub, Peer Host, Peer[] Clients) Match(int clients)
    {
        var (hub, host, joined) = Room(clients);
        var all = joined.Prepend(host).ToArray();
        Assert.True(host.Session.StartLoading());
        PumpUntil(all, () => all.All(p => p.Session.LoadingRequested));
        foreach (var p in all)
        {
            p.World = new World(Catalog, p.Session.LocalSetup, new WorldInputs { MatchSettings = p.Session.MatchSettings });
            p.Host = new SimHost(p.World, p.Session, SimKit.Options() with { LocalPlayer = p.Session.LocalPlayer });
        }
        PumpUntil(all, () => all.All(p => p.Session.State == NetSessionState.GameRunning));
        return (hub, host, joined);
    }

    static void Run(Peer[] peers, int tick, Action<Peer, int>? atTick = null)
    {
        for (int round = 0; round < 100_000; round++)
        {
            bool all = true;
            foreach (var p in peers)
            {
                if (p.World!.Tick >= tick) continue;
                all = false;
                atTick?.Invoke(p, p.World.Tick);
                p.Host!.Step(1);
            }
            if (all) return;
        }
        Assert.Fail($"the peers did not reach tick {tick}");
    }

    // a modified peer: an event put into its own outgoing package as it is, sender slot and all (the session's AddOutgoing
    // stamps only an unset slot)
    static void Smuggle(Peer p, NetEvent e) =>
        typeof(NetSession).GetMethod("AddOutgoing", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(p.Session, new object[] { e });

    static IEnumerable<(int Sender, string Command)> Commands(Peer p) =>
        p.Host!.Log.Commands.Where(c => c.Phase == CommandPhase.NetTickBoundary).Select(c => (c.Sender, c.Command.ToString()!));

    [Fact]
    public void ACommandInAnotherSlotsNameIsLeftOutOfThePackageAndTheRestRuns()
    {
        var (_, host, clients) = Match(1);
        var client = clients[0];
        var peers = new[] { host, client };
        Run(peers, 120, (p, tick) =>
        {
            if (p != client || tick != 30) return;
            // the host's slot is 0: the forged note would run as the host's player
            Smuggle(client, new CommandEvent(new Note(666)) { SenderSlot = host.Session.LocalSlot });
            Assert.True(client.Host!.Submit(new Note(1030)).Queued);
        });
        var commands = Commands(host).ToList();
        Assert.Equal(commands, Commands(client));
        Assert.DoesNotContain(commands, c => c.Command == new Note(666).ToString());
        Assert.Contains(commands, c => c.Sender == 1 && c.Command == new Note(1030).ToString());
        Assert.Contains(host.Session.Notices, n => n.Kind == SessionNoticeKind.Error && n.Text.Contains("in slot 0's name"));
        Assert.Equal(host.World!.ComputeStateHash(), client.World!.ComputeStateHash());
        Assert.True(host.Session.InSync && client.Session.InSync, host.Session.ChecksumReport);
    }

    [Fact]
    public void HostOnlyEventsAndCommandsFromAClientAreRefused()
    {
        var (_, host, clients) = Match(2);
        var (a, b) = (clients[0], clients[1]);
        var peers = new[] { host, a, b };
        Run(peers, 60, (p, tick) =>
        {
            if (p != a || tick != 20) return;
            // in its package: a net tick length (the host's), the leave command for player 2 (queued only by the host's session)
            Smuggle(a, new IntEvent(NetEventIds.ChangeNetTickLength, 9));
            Assert.True(Catalog.Commands.TryGetByOriginal(NetSession.PlayerLeftCommand, out _));
            Smuggle(a, new CommandEvent(new Core.Game.Victory.PlayerLeft(2)));
            // on the immediate channel: a kick for b, through the host's relay, and a start of the loading for the host
            a.Session.Link.Send(b.Id, NetChannel.Immediate, Codec.Encode(new KickUserEvent("forged") { SenderId = NetIds.Host, SenderSlot = 0 }));
            a.Session.Link.Send(NetIds.Host, NetChannel.Immediate, Codec.Encode(new GameInformationEvent(NetEventIds.StartLoading, new SessionDescription())));
            // a leave in b's name
            a.Session.Link.Send(NetIds.Host, NetChannel.Immediate, Codec.Encode(new UserLeaveEvent(b.Session.Options.Guid)));
        });
        Assert.All(peers, p => Assert.Equal(NetSessionState.GameRunning, p.Session.State));
        Assert.DoesNotContain(Commands(host), c => c.Command.StartsWith("PlayerLeft"));
        Assert.NotEqual(9, host.Session.NetTickLength);
        Assert.Equal(3, host.Session.Description.Slots.Count(s => s.IsFilled && s.Kind == SlotKindNet.Human));
        Assert.DoesNotContain(b.Session.Notices, n => n.Kind == SessionNoticeKind.Kicked);
        Assert.Contains(b.Session.Notices, n => n.Kind == SessionNoticeKind.Error && n.Text.Contains("only the host sends it"));
        Assert.Contains(host.Session.Notices, n => n.Text.Contains("an event only the host puts into a package"));
        Assert.Contains(host.Session.Notices, n => n.Text.Contains("a command only the host sends"));
        Assert.Contains(host.Session.Notices, n => n.Text.Contains("only the host sends it"));
        Assert.Contains(host.Session.Notices, n => n.Text.Contains("it names another player"));
        Assert.True(host.Session.InSync && a.Session.InSync && b.Session.InSync, host.Session.ChecksumReport);
    }

    [Fact]
    public void AReturnWithTheBroadcastGuidButNoSecretIsKicked()
    {
        var (hub, host, clients) = Match(1);
        var client = clients[0];
        var peers = new[] { host, client };
        Run(peers, 40);
        // the GUID every game information carries; the secret is the client's own
        var description = client.Session.Description;
        int slot = client.Session.LocalSlot;
        var guid = description.Slots[slot].Owner;
        uint holder = host.Session.Description.Slots[slot].PlayerId;
        var thief = hub.Join();
        Pump(peers);
        thief.Send(NetIds.Host, NetChannel.Immediate, Codec.Encode(new RejoinEvent(guid, 0, 0, default, new byte[RejoinEvent.SecretBytes])));
        Pump(peers);
        Assert.Equal(holder, host.Session.Description.Slots[slot].PlayerId);
        var kicks = new List<string>();
        while (thief.TryReceive(out var report))
            if (report.Kind == NetLinkEventKind.Received && report.Channel == NetChannel.Immediate && Codec.Decode(report.Data!) is KickUserEvent kick)
                kicks.Add(kick.Reason);
        Assert.Contains("!COULD NOT RECONNECT", kicks);
        Run(peers, 80);
        Assert.True(host.Session.InSync && client.Session.InSync, host.Session.ChecksumReport);
    }

    [Fact]
    public void AJoinWithAnotherPlayersGuidDoesNotTakeItsSlot()
    {
        var (hub, host, clients) = Room(1);
        var client = clients[0];
        var peers = new[] { host, client };
        int slot = client.Session.LocalSlot;
        uint holder = host.Session.Description.Slots[slot].PlayerId;
        var thief = hub.Join();
        Pump(peers);
        var join = new UserInformationEvent { Name = "thief", Guid = client.Session.Options.Guid, BuildVersion = host.Session.Options.ProtocolVersion, BuildChecksum = host.Session.Options.ContentHash };
        thief.Send(NetIds.Host, NetChannel.Immediate, Codec.Encode(join));
        Pump(peers);
        Assert.Equal(holder, host.Session.Description.Slots[slot].PlayerId);
        Assert.Equal("c1", host.Session.Description.Slots[slot].Name);
    }

    [Fact]
    public void TheSenderTableNamesEverySessionEvent()
    {
        foreach (var field in typeof(NetEventIds).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral))
            Assert.True(NetSession.SenderOf((uint)field.GetRawConstantValue()!) is not null, $"{field.Name} has no sender in the table");
    }
}

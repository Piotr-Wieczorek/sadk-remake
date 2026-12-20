using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Assets;
using Sadk.Session;
using Sadk.Session.Net;
using Sadk.Tests.Mods;

namespace Sadk.Tests.Session;

/// <summary>
/// A mod's session messages (docs/remake/multiplayer.md §5 "Session messages", <see cref="SessionMessages"/>): typed records on
/// the immediate channel, each with who may send it; the sender's slot comes from the link, never from the peer's bytes; a
/// message the sender may not send, or of a name the peer does not know, is dropped with a notice. The test mod
/// <c>tests/TestMods/SessionMod</c> registers its own through the context and unloads clean.
/// </summary>
public sealed class SessionMessageTests : IDisposable
{
    public sealed record Ping(int Number, string Text = "");
    public sealed record Verdict(int Value);

    static readonly CommandRegistry NoCommands = new();

    readonly RegistrySet scope = new("test");
    readonly ModTestKit kit = new();

    public void Dispose()
    {
        scope.Dispose();
        kit.Dispose();
    }

    IReadOnlyList<RegistryEntry<SessionMessageType>> Types()
    {
        scope.Register(SessionMessages.Registry, "test.ping", SessionMessageType.Of<Ping>(EventSender.SlotOwner), "test");
        scope.Register(SessionMessages.Registry, "test.verdict", SessionMessageType.Of<Verdict>(EventSender.Host), "test");
        return scope.Get(SessionMessages.Registry).Entries;
    }

    static void PumpUntil(Func<bool> condition, params NetSession[] sessions)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            foreach (var s in sessions) s.Pump();
            if (DateTime.UtcNow >= deadline) throw new TimeoutException("the sessions did not get there");
            Thread.Sleep(2);
        }
        foreach (var s in sessions) s.Pump();
    }

    static (NetSession Host, NetSession A, NetSession B) Room(LoopbackHub hub, IReadOnlyList<RegistryEntry<SessionMessageType>> types)
    {
        var host = NetSession.HostRoom(hub.Host(), NoCommands, new NetSessionOptions { Name = "Host", PingSeconds = null, Messages = types }, "map", NetGuid.Empty, 3);
        var a = NetSession.Join(hub.Join(), NoCommands, new NetSessionOptions { Name = "Ada", PingSeconds = null, Messages = types });
        var b = NetSession.Join(hub.Join(), NoCommands, new NetSessionOptions { Name = "Bea", PingSeconds = null, Messages = types });
        PumpUntil(() => a.LocalSlot >= 0 && b.LocalSlot >= 0 && b.Description.Slots[a.LocalSlot].Name == "Ada", host, a, b);
        return (host, a, b);
    }

    [Fact]
    public void AMessageReachesEveryPlayerWithTheSendersSlotAndOnePlayerWhenSentToItsSlot()
    {
        var hub = new LoopbackHub();
        var (host, a, b) = Room(hub, Types());
        using var _ = host;
        using var __ = a;
        using var ___ = b;
        var got = new List<(string Who, int Number, string Text, int From)>();
        using var h1 = host.Messages.On<Ping>((p, from) => got.Add(("host", p.Number, p.Text, from)));
        using var h2 = a.Messages.On<Ping>((p, from) => got.Add(("a", p.Number, p.Text, from)));
        using var h3 = b.Messages.On<Ping>((p, from) => got.Add(("b", p.Number, p.Text, from)));

        Assert.True(a.Messages.Send(new Ping(7, "łódź")));
        PumpUntil(() => got.Count == 3, host, a, b);
        Assert.Equal(new[] { ("a", 7, "łódź", a.LocalSlot), ("b", 7, "łódź", a.LocalSlot), ("host", 7, "łódź", a.LocalSlot) },
            got.OrderBy(g => g.Who).ToArray());

        got.Clear();
        Assert.True(host.Messages.Send(new Ping(8), b.LocalSlot));
        PumpUntil(() => got.Count == 1, host, a, b);
        Assert.Equal(("b", 8, "", host.LocalSlot), got[0]);

        // a record no registered type has goes nowhere
        Assert.False(a.Messages.Send("not a message"));
    }

    [Fact]
    public void TheSendersSlotIsTheLinksAndAMessageItsSenderMayNotSendIsDropped()
    {
        var hub = new LoopbackHub();
        var types = Types();
        var (host, a, b) = Room(hub, types);
        using var _ = host;
        using var __ = a;
        using var ___ = b;
        var pings = new List<int>();
        var verdicts = new List<int>();
        using var h1 = host.Messages.On<Ping>((p, from) => pings.Add(from));
        using var h2 = b.Messages.On<Verdict>((v, from) => verdicts.Add(v.Value));

        // a forged sender slot: the message names b's slot, the host takes a's from the link
        var codec = new NetCodec(NoCommands, new SessionMessageTable(types));
        var forged = codec.Encode(new SessionMessageEvent("test.ping", new Ping(1)) { SenderId = 0x77, SenderSlot = b.LocalSlot });
        a.Link.Send(NetIds.Host, NetChannel.Immediate, forged);
        PumpUntil(() => pings.Count == 1, host, a, b);
        Assert.Equal(a.LocalSlot, pings[0]);

        // a host-only message from a client is refused, on the host and on the other client it was relayed to
        Assert.True(a.Messages.Send(new Verdict(3)));
        host.Messages.Send(new Verdict(4));
        PumpUntil(() => verdicts.Count == 1, host, a, b);
        Assert.Equal(new[] { 4 }, verdicts);
        Assert.Contains(host.Notices, n => n.Kind == SessionNoticeKind.Error && n.Text.Contains("only the host sends it"));
    }

    [Fact]
    public void AMessageOfANameThePeerDoesNotKnowIsDroppedWithANotice()
    {
        var hub = new LoopbackHub();
        var types = Types();
        var host = NetSession.HostRoom(hub.Host(), NoCommands, new NetSessionOptions { Name = "Host", PingSeconds = null, Messages = Array.Empty<RegistryEntry<SessionMessageType>>() }, "map", NetGuid.Empty, 2);
        var a = NetSession.Join(hub.Join(), NoCommands, new NetSessionOptions { Name = "Ada", PingSeconds = null, Messages = types });
        using var _ = host;
        using var __ = a;
        PumpUntil(() => a.LocalSlot >= 0, host, a);
        Assert.True(a.Messages.Send(new Ping(1)));
        PumpUntil(() => host.Notices.Any(n => n.Kind == SessionNoticeKind.Error && n.Text.Contains("no session message")), host, a);
    }

    [Fact]
    public void TheWireFormOfAMessageIsItsNamesHashAndItsFieldsAsABlock()
    {
        var codec = new NetCodec(NoCommands, new SessionMessageTable(Types()));
        var bytes = codec.Encode(new SessionMessageEvent("test.ping", new Ping(5, "a")) { SenderId = 0x1234, SenderSlot = 2 });
        var r = new SimBinaryReader(bytes);
        Assert.Equal(NetClassTags.RemakeSessionMessage, r.UInt32());
        Assert.Equal(SessionMessages.WireId("test.ping"), r.UInt32());
        Assert.Equal(0x1234u, r.UInt32());
        Assert.Equal(2, r.Int32());
        var back = (SessionMessageEvent)codec.Decode(bytes);
        Assert.Equal(new Ping(5, "a"), back.Message);
        Assert.Equal("test.ping", back.Name);
        Assert.Equal(EventSender.SlotOwner, back.Sender);
    }

    [Fact]
    public void TwoNamesOfOneRecordAreRefusedByTheTable()
    {
        scope.Register(SessionMessages.Registry, "test.one", SessionMessageType.Of<Ping>(), "test");
        scope.Register(SessionMessages.Registry, "test.two", SessionMessageType.Of<Ping>(), "test");
        var table = new SessionMessageTable(scope.Get(SessionMessages.Registry).Entries);
        Assert.Single(table.Names);
        Assert.Single(table.Problems);
    }

    const string ModId = "sessionmod";

    [Fact]
    public void AModsMessagesTravelWhileItIsLoadedAndGoWithIt()
    {
        kit.CodeMod(ModId, "SessionMod");
        var set = LoadAndTalk();
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
        Assert.Empty(scope.Get(SessionMessages.Registry).Entries);
        Assert.Empty(scope.Get(NetLinks.Registry).Entries);
        Assert.Empty(scope.Get(CommandTransports.Registry).Entries);
    }

    // the mod's objects stay in here, so nothing on the test's stack keeps its code loaded
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    ModSet LoadAndTalk()
    {
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { ModId });
        Assert.Empty(errors);
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        var set = ModSet.Load(new ModHost { Vfs = new VirtualFileSystem(), AssetLoaders = loaders, Log = kit.Log.Add, Registries = scope }, order);
        Assert.DoesNotContain(kit.Log, l => l.Contains("error", StringComparison.OrdinalIgnoreCase));
        var types = scope.Get(SessionMessages.Registry);
        Assert.Equal(new[] { "sessionmod.outcome", "sessionmod.vote" }, types.Names);
        Assert.Equal(ModId, types.Find("sessionmod.vote")!.Owner);

        // the room on the mod's link, opened by name as the headless runner's --transport=<name> does
        using var registries = RegistrySet.Use(scope);
        Assert.Contains("sessionmod.loop", NetLinks.Names);
        var loop = NetLinks.For("sessionmod.loop")!;
        var any = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0);
        var host = NetSession.HostRoom(loop.Listen(new NetLinkListen(System.Net.IPAddress.Loopback, 0)), NoCommands,
            new NetSessionOptions { Name = "Host", PingSeconds = null }, "map", NetGuid.Empty, 3);
        var a = NetSession.Join(loop.Connect(new NetLinkConnect(any)), NoCommands, new NetSessionOptions { Name = "Ada", PingSeconds = null });
        var b = NetSession.Join(loop.Connect(new NetLinkConnect(any)), NoCommands, new NetSessionOptions { Name = "Bea", PingSeconds = null });
        var arrived = new List<(string Name, string Text, int From)>();
        using (host)
        using (a)
        using (b)
        using (host.Messages.OnAny(m => arrived.Add((m.Name, m.Message.ToString()!, m.SenderSlot))))
        {
            PumpUntil(() => a.LocalSlot >= 0 && b.LocalSlot >= 0 && b.Description.Slots[a.LocalSlot].Name == "Ada", host, a, b);
            var voteType = types.Find("sessionmod.vote")!.Value.Record;
            Assert.True(b.Messages.Send(Activator.CreateInstance(voteType, 2, "yes")!));
            PumpUntil(() => arrived.Count == 1, host, a, b);
        }
        Assert.Equal(("sessionmod.vote", "Vote { Choice = 2, Note = yes }", 2), arrived[0]);

        // the mod's transport wraps a match's and sees its commands
        var transport = CommandTransports.Apply(new OfflineTransport(Sadk.Tests.Simulation.SimKit.Catalog(Sadk.Tests.Simulation.SimKit.CoreGame, Sadk.Tests.Simulation.SimKit.Test).Commands), new MatchSetup(), 0);
        Assert.Equal("SessionMod.Counting", transport.GetType().FullName);
        transport.Submit(0, new SimTestTypes.Note(1));
        Assert.Equal(1, (int)transport.GetType().GetProperty("Count")!.GetValue(transport)!);
        Assert.Same(NetLinks.BuiltIn(NetLinks.Udp), NetLinks.For(NetLinks.Udp));
        return set;
    }
}

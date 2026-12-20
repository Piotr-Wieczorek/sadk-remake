using Core.Game;
using Core.Game.Transport;
using Core.Game.Transport.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Tests.Simulation.Kernels;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The player's transport settings commands (game-commands.md §3.4 "Goods"): the priority list <c>0x20021</c> of
/// <c>{good, rank}</c> entries, its reset <c>0x20022</c>, the distribution weight <c>0x2001F</c> and its reset <c>0x20020</c>; their
/// codecs (the remake's form, on the wire too), what they change and where the original would not survive them.
/// </summary>
public sealed class TransportSettingsCommandTests
{
    static readonly SimulationCatalog Catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
    static CommandRegistry Commands => Catalog.Commands;

    static SetTransportPriorities List(params (int Good, int Rank)[] entries) =>
        new(entries.Select(e => new GoodRank(e.Good, e.Rank)).ToArray());

    static byte[] OnTheWire(IGameCommand command, uint netId = 0xEFFFFFCC, int slot = 1) =>
        new Sadk.Session.Net.NetCodec(Commands).Encode(new Sadk.Session.Net.CommandEvent(command) { SenderId = netId, SenderSlot = slot });

    static IGameCommand FromTheWire(byte[] bytes) => ((Sadk.Session.Net.CommandEvent)new Sadk.Session.Net.NetCodec(Commands).Decode(bytes)).Command;

    // ── codec ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheFourCommandsTakeTheOriginalsIds()
    {
        var set = Commands.Of(typeof(SetTransportPriorities));
        Assert.Equal(0x20021u, set.WireId);
        Assert.Equal("Entries:[{Good:i32,Rank:i32}]", set.Shape.Signature);
        Assert.Equal(0x20022u, Commands.Of(typeof(ResetTransportPriorities)).WireId);
        var weight = Commands.Of(typeof(SetDistributionWeight));
        Assert.Equal(0x2001Fu, weight.WireId);
        Assert.Equal("Good:i32,Entry:i32,Weight:f32", weight.Shape.Signature);
        Assert.Equal(0x20020u, Commands.Of(typeof(ResetDistribution)).WireId);
        foreach (uint id in new uint[] { 0x2001F, 0x20020, 0x20021, 0x20022 }) Assert.True(Commands.TryGetByOriginal(id, out _));
    }

    [Fact]
    public void ThePriorityListRoundTripsInTheRemakesForm()
    {
        var list = List((7, 3), (-1, 0));
        var bytes = Commands.Encode(list);
        // wire id 0x20021 as a varint, the block's length, the count as a varint, then each entry's two i32
        Assert.Equal(new byte[] { 0xA1, 0x80, 0x08, 17, 2, 7, 0, 0, 0, 3, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 0, 0 }, bytes);
        Assert.Equal(list, Commands.Decode(bytes));
        Assert.Equal(bytes, Commands.Encode(Commands.Decode(bytes)));
        var empty = List();
        Assert.Equal(new byte[] { 0xA1, 0x80, 0x08, 1, 0 }, Commands.Encode(empty));
        Assert.Equal(empty, Commands.Decode(Commands.Encode(empty)));
        Assert.NotEqual(list, List((7, 3)));
        Assert.Equal(list.GetHashCode(), List((7, 3), (-1, 0)).GetHashCode());
        foreach (IGameCommand c in new IGameCommand[] { new ResetTransportPriorities(), new SetDistributionWeight(0x1234, 2, 0.6f), new ResetDistribution(-9) })
            Assert.Equal(c, Commands.Decode(Commands.Encode(c)));
    }

    /// <summary>
    /// The priority list on the wire: the remake's header with the original's id, then the list in the remake's form (a count,
    /// then each entry's two values), so a ragged list cannot come in (the original's <c>EventData</c> could, and its
    /// executor S 007844b0 then copied past its vector's end).
    /// </summary>
    [Fact]
    public void ThePriorityListTravelsInTheRemakesForm()
    {
        var list = List((0x55e952d3, 4), (0x0c5c945a, 18));
        var bytes = OnTheWire(list);
        var expected = new byte[]
        {
            0x01, 0x01, 0xDC, 0x5A,     // the remake's command
            0x21, 0x00, 0x02, 0x00,     // 0x20021
            0xCC, 0xFF, 0xFF, 0xEF,     // sender net id
            0x01, 0x00, 0x00, 0x00,     // sender slot
            0x15,                       // the block: 21 bytes
            0xA1, 0x80, 0x08,           // wire id as a varint
            0x11, 0x02,                 // the fields' block: 17 bytes, two entries
            0xD3, 0x52, 0xE9, 0x55, 0x04, 0x00, 0x00, 0x00,
            0x5A, 0x94, 0x5C, 0x0C, 0x12, 0x00, 0x00, 0x00,
        };
        Assert.Equal(expected, bytes);
        Assert.Equal(list, FromTheWire(bytes));
        Assert.Equal(List(), FromTheWire(OnTheWire(List())));
        // a list cut short is refused
        Assert.Throws<InvalidDataException>(() => FromTheWire(bytes[..^8]));
    }

    [Fact]
    public void TheDistributionCommandsAndTheResetsRoundTripOnTheWire()
    {
        foreach (var c in new IGameCommand[]
                 {
                     new SetDistributionWeight(unchecked((int)0xff351463), 1, 0.75f), new ResetDistribution(unchecked((int)0xff351463)),
                     new ResetTransportPriorities(), new SetDistributionWeight(5, 0, float.NaN),
                 })
        {
            var bytes = OnTheWire(c, 7, 2);
            Assert.Equal(Commands.Of(c).WireId, BitConverter.ToUInt32(bytes, 4));
            Assert.Equal(Commands.Encode(c), Commands.Encode(FromTheWire(bytes)));
        }
    }

    /// <summary>
    /// A log written before lists had an original layout (the remake's form of a list did not change): its header,
    /// <c>core.game.defensefactor</c> and <c>test.wide</c> with its two lists.
    /// </summary>
    const string OlderLog =
        "5341444B434C4F4702008D01027200E0AC3254020200020000040000000000000800010001000A3C696E76616C69643E00010201000A3C696E76616C69643E00010401000A3C696E76616C69643E00010601000A3C696E76616C69643E00010801000A3C696E76616C69643E00010A01000A3C696E76616C69643E00010C01000A3C696E76616C69643E00010E01000A3C696E76616C69643E0601040302010218636F72652E67616D652E646566656E7365666163746F72020B466163746F723A6633320A746573742E7769646502A801423A622C49383A69382C55383A75382C4931363A6931362C5531363A7531362C4933323A6933322C5533323A7533322C4936343A6936342C5536343A7536342C4633323A6633322C4636343A6636342C533A7374722C42797465733A62797465732C436F6C6F75723A75382C41743A7B583A6933322C593A6933327D2C4D617962653A3F6933322C506174683A5B7B583A6933322C593A6933327D5D2C546167733A5B7374725D0202000000040000403F040002015901FBFAD08A60EA00000080FFFFFFFF0000000000000080FFFFFFFFFFFFFFFF0000C03F355800662DEB41FE084772C3BCC39F65030001FF02FDFFFFFF070000000002010000000200000003000000040000000302610103C3BC010001DDCCBBAA";

    [Fact]
    public void ACommandLogKeepsTheListsAndAnOlderLogStillReads()
    {
        var log = new CommandLog(new MatchSetup { Players = new[] { 0, 1 } }) { Identity = new MatchIdentity { RegistryChecksum = "r" } };
        var commands = new IGameCommand[]
        {
            List((1, 2), (3, 4)), List(), new ResetTransportPriorities(), new SetDistributionWeight(9, 1, 0.25f), new ResetDistribution(9),
        };
        for (int i = 0; i < commands.Length; i++) log.Commands.Add(new LoggedCommand(i, CommandPhase.BetweenTicks, 0, commands[i]));
        var ms = new MemoryStream();
        log.Write(ms, Commands);
        var back = CommandLog.Read(ms.ToArray(), Commands);
        Assert.Equal(commands, back.Commands.Select(c => c.Command));

        var older = CommandLog.Read(global::System.Convert.FromHexString(OlderLog), Commands);
        // its end is the original's checksum, which this build does not read (CommandLog.Checked)
        Assert.Equal((3, (uint?)null, false), (older.EndTick, older.EndStateHash, older.Checked));
        Assert.Equal(new SetDefenseFactor(0.75f), older.Commands[0].Command);
        var wide = (Wide)older.Commands[1].Command;
        Assert.Equal(new[] { new Cell(1, 2), new Cell(3, 4) }, wide.Path);
        Assert.Equal(new[] { "a", "", "ü" }, wide.Tags);
        Assert.Equal(("Grüße", Colour.Blue, new Cell(-3, 7)), (wide.S, wide.Colour, wide.At));
    }

    // ── the priority list ───────────────────────────────────────────────────────────────────────────────────────────

    sealed class Pkg(RegistryEntry good, string waypoint) : IFlagPackage
    {
        public RegistryEntry Good { get; } = good;
        public string Waypoint { get; } = waypoint;
        public int Ticket { get; set; }
        public int BlockedCount { get; set; }
    }

    sealed class Routing : IPackageRouting<Pkg, string>
    {
        public bool IsRouted(Pkg p) => true;
        public bool HasNextWaypoint(Pkg p) => true;
        public string NextWaypoint(Pkg p) => p.Waypoint;
        public string FollowingHop(Pkg p) => "";
    }

    sealed class Node(string name)
    {
        public string Name { get; } = name;
        public FlagStacks<Pkg> Stacks { get; } = new(2);
    }

    [Fact]
    public void ThePriorityListIsReplacedAsSentAndDecidesWhichPackageTheCarrierTakes()
    {
        var content = new KernelContent();
        var world = new World(Catalog, new MatchSetup { Players = new[] { 0, 1 } });
        var player = world.System<PlayerTable>()[0];
        var transport = world.System<TransportSystem>();
        // a street carrier at S chooses between corn and bread waiting for E, by the flag owner's ranks (S 0064d7e0)
        var s = new Node("S");
        var e = new Node("E");
        var corn = new Pkg(content.Corn, "E");
        var bread = new Pkg(content.Bread, "E");
        s.Stacks.AddPackage(corn, new Routing());
        s.Stacks.AddPackage(bread, new Routing());
        var choice = new PackageChoice<Node, Pkg>(n => n.Stacks, (p, n) => p.Waypoint == n.Name, (_, g) => transport.RankOf(0, g));
        int breadId = content.Bread.OriginalId!.Value, cornId = content.Corn.OriginalId!.Value;
        uint before = world.ComputeStateHash();

        Assert.True(world.Execute(List((breadId, 5), (cornId, 6)), 0).Accepted);
        Assert.Equal(new[] { (breadId, 5), (cornId, 6) }, player.Priorities.Entries);
        Assert.True(player.Priorities.Initialized);
        Assert.NotEqual(before, world.ComputeStateHash());
        Assert.Same(bread, choice.FindBestPackageToCarry(s, e));

        // unchecked: a duplicate and an unknown good stay, the first entry of a good gives its rank
        Assert.True(world.Execute(List((cornId, 2), (breadId, 7), (cornId, 9), (0x0BADF00D, -3)), 0).Accepted);
        Assert.Equal(4, player.Priorities.Entries.Count);
        Assert.Equal(2, transport.RankOf(0, content.Corn));
        Assert.Same(corn, choice.FindBestPackageToCarry(s, e));
        Assert.Empty(world.System<PlayerTable>()[1].Priorities.Entries);

        // the original does not survive an empty list (S 007844b0) or a sender outside the table: refused, nothing changes
        uint set = world.ComputeStateHash();
        Assert.Equal(CommandResult.Refused("empty-priorities"), world.Execute(List(), 0));
        Assert.Equal(CommandResult.Refused("no-such-player"), world.Execute(List((breadId, 1)), 8));
        Assert.Equal(CommandResult.Refused("no-such-player"), world.Execute(new ResetTransportPriorities(), -1));
        Assert.Equal(set, world.ComputeStateHash());

        // the reset: a player without a tribe gets an empty, initialised list; every rank is 0, the first package found wins
        Assert.True(world.Execute(new ResetTransportPriorities(), 0).Accepted);
        Assert.Empty(player.Priorities.Entries);
        Assert.True(player.Priorities.Initialized);
        Assert.Equal(before, world.ComputeStateHash());
        Assert.Same(corn, choice.FindBestPackageToCarry(s, e));
    }

    [Fact]
    public void TheResetRestoresTheTribesDefaultList()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map);
        var player = world.System<PlayerTable>()[0];
        var defaults = player.Priorities.Entries.ToArray();
        Assert.NotEmpty(defaults);
        uint before = world.ComputeStateHash();
        Assert.True(world.Execute(List(defaults.Reverse().Select(d => (d.Good, 18 - d.Rank)).ToArray()), 0).Accepted);
        Assert.NotEqual(before, world.ComputeStateHash());
        Assert.True(world.Execute(new ResetTransportPriorities(), 0).Accepted);
        Assert.Equal(defaults, player.Priorities.Entries);
        Assert.Equal(before, world.ComputeStateHash());
    }

    // ── the goods distribution ──────────────────────────────────────────────────────────────────────────────────────

    static ArrangementGroup Copy(ArrangementGroup g)
    {
        var c = new ArrangementGroup { GroupId = g.GroupId };
        foreach (var e in g.Entries) c.Entries.Add(new ArrangementEntry { BuildingType = e.BuildingType, Weight = e.Weight, Accumulator = e.Accumulator });
        return c;
    }

    [Fact]
    public void ADistributionWeightChangesTheRotationAndTheResetRestoresTheDefaults()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map);
        var registry = world.Registry!;
        var arrangement = world.System<PlayerTable>()[0].Arrangement;
        var group = arrangement.Groups[0];
        Assert.True(group.Entries.Count >= 2);
        var goods = registry.EntriesById(BaseKinds.Good);
        // the panel sends the group's id as the good; any good of the group finds it
        int good = goods.First(e => e.Definition is GoodDef d && GoodArrangement.GroupIdOf(d) == group.GroupId).OriginalId!.Value;
        var defaults = group.Entries.Select(e => e.Weight).ToArray();

        // the entry the default weights would not pick first
        int first = Copy(group).PickNext();
        int index = group.Entries.FindIndex(e => e.BuildingType != first);
        int type = group.Entries[index].BuildingType;
        group.Entries[0].Accumulator = 0.125f;
        uint before = world.ComputeStateHash();
        Assert.True(world.Execute(new SetDistributionWeight(good, index, 1000f), 0).Accepted);
        Assert.Equal(1000f, group.Entries[index].Weight);
        Assert.Equal(0.125f, group.Entries[0].Accumulator);
        Assert.NotEqual(before, world.ComputeStateHash());
        Assert.Equal(new[] { type, type, type }, new[] { group.PickNext(), group.PickNext(), group.PickNext() });

        // at least 0.001; a NaN passes the original's compare and is kept
        Assert.True(world.Execute(new SetDistributionWeight(good, index, 0f), 0).Accepted);
        Assert.Equal(0.001f, group.Entries[index].Weight);
        Assert.True(world.Execute(new SetDistributionWeight(good, index, -5f), 0).Accepted);
        Assert.Equal(0.001f, group.Entries[index].Weight);
        Assert.True(world.Execute(new SetDistributionWeight(good, index, float.NaN), 0).Accepted);
        Assert.True(float.IsNaN(group.Entries[index].Weight));

        // the reset: every entry's default weight again, the accumulators as they are
        var accumulators = group.Entries.Select(e => e.Accumulator).ToArray();
        Assert.True(world.Execute(new ResetDistribution(good), 0).Accepted);
        Assert.Equal(defaults, group.Entries.Select(e => e.Weight));
        Assert.Equal(accumulators, group.Entries.Select(e => e.Accumulator));
        var fresh = Copy(group);
        foreach (var e in fresh.Entries) e.Accumulator = 0f;
        Assert.Equal(first, fresh.PickNext());

        // where the original would not survive: refused, nothing changes
        uint set = world.ComputeStateHash();
        int noGroup = goods.First(e => e.Definition is GoodDef d && arrangement.FindGroupForGood(d) is null).OriginalId!.Value;
        int unknown = Enumerable.Range(1, 100).First(i => !registry.TryGetById(BaseKinds.Good, i, out _));
        Assert.Equal(CommandResult.Refused("no-such-entry"), world.Execute(new SetDistributionWeight(good, group.Entries.Count, 1f), 0));
        Assert.Equal(CommandResult.Refused("no-such-entry"), world.Execute(new SetDistributionWeight(good, -1, 1f), 0));
        Assert.Equal(CommandResult.Refused("no-such-group"), world.Execute(new SetDistributionWeight(noGroup, 0, 1f), 0));
        Assert.Equal(CommandResult.Refused("no-such-group"), world.Execute(new ResetDistribution(noGroup), 0));
        Assert.Equal(CommandResult.Refused("no-such-good"), world.Execute(new ResetDistribution(unknown), 0));
        Assert.Equal(CommandResult.Refused("no-such-player"), world.Execute(new ResetDistribution(good), 8));
        Assert.Equal(set, world.ComputeStateHash());
    }
}

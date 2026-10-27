using Core.Game;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The commands' binary forms (docs/remake/sim-boundary.md §7): the remake's own (wire id, fields as a block, versioned
/// by fields with defaults at the end) and the original's event layout (game-commands.md §2.2).
/// </summary>
public sealed class CommandCodecTests
{
    static readonly SimulationCatalog Catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
    static CommandRegistry Commands => Catalog.Commands;

    public static IEnumerable<object[]> CoreGameCommands() => new[]
    {
        new object[] { new SetGameSpeed(3) },
        new object[] { new SetDefenseFactor(0.75f) },
        new object[] { new SetNearAllocationFactor(float.Epsilon) },
        new object[] { new SetMediumAllocationFactor(-0.0f) },
        new object[] { new SetFarAllocationFactor(1e30f) },
        new object[] { new ResetMilitarySettings() },
        new object[] { new SetNetTickLength(4) },
        new object[] { new Note(42) },
        new object[] { new Later(1, 2) },
    };

    [Theory]
    [MemberData(nameof(CoreGameCommands))]
    public void CommandsRoundTripInTheRemakesForm(IGameCommand command)
    {
        var bytes = Commands.Encode(command);
        Assert.Equal(command, Commands.Decode(bytes));
        // equal values give equal bytes
        Assert.Equal(bytes, Commands.Encode(Commands.Decode(bytes)));
    }

    [Fact]
    public void EveryFieldTypeRoundTrips()
    {
        var wide = new Wide(true, -5, 250, -30000, 60000, int.MinValue, uint.MaxValue, long.MinValue, ulong.MaxValue, float.NaN, -1.5e300,
                            "Grüße", new byte[] { 0, 1, 255 }, Colour.Blue, new Cell(-3, 7), null, new[] { new Cell(1, 2), new Cell(3, 4) },
                            new[] { "a", "", "ü" });
        var back = (Wide)Commands.Decode(Commands.Encode(wide));
        Assert.Equal(wide.I64, back.I64);
        Assert.Equal(wide.U64, back.U64);
        Assert.Equal(BitConverter.SingleToUInt32Bits(wide.F32), BitConverter.SingleToUInt32Bits(back.F32));
        Assert.Equal(wide.F64, back.F64);
        Assert.Equal(wide.S, back.S);
        Assert.Equal(wide.Bytes, back.Bytes);
        Assert.Equal(Colour.Blue, back.Colour);
        Assert.Equal(new Cell(-3, 7), back.At);
        Assert.Null(back.Maybe);
        Assert.Equal(wide.Path, back.Path);
        Assert.Equal(wide.Tags, back.Tags);
        Assert.Equal((wide.B, wide.I8, wide.U8, wide.I16, wide.U16, wide.I32, wide.U32), (back.B, back.I8, back.U8, back.I16, back.U16, back.I32, back.U32));
        Assert.Equal(5, ((Wide)Commands.Decode(Commands.Encode(wide with { Maybe = 5 }))).Maybe);
        Assert.Equal("B:b,I8:i8,U8:u8,I16:i16,U16:u16,I32:i32,U32:u32,I64:i64,U64:u64,F32:f32,F64:f64,S:str,Bytes:bytes,Colour:u8,At:{X:i32,Y:i32},Maybe:?i32,Path:[{X:i32,Y:i32}],Tags:[str]",
                     Commands.Of(typeof(Wide)).Shape.Signature);
    }

    [Fact]
    public void AnOlderPayloadTakesTheDefaultsOfLaterFieldsAndALongerOneIsRefused()
    {
        var type = Commands.Of(typeof(Later));
        // version 1 had only First
        var old = new SimBinaryWriter();
        old.VarUInt(type.WireId);
        var payload = new SimBinaryWriter();
        payload.Int32(5);
        old.Block(payload.Written);
        Assert.Equal(new Later(5, 7), Commands.Decode(old.ToArray()));
        var newer = new SimBinaryWriter();
        newer.VarUInt(type.WireId);
        payload.Int32(6);
        payload.Int32(99);
        newer.Block(payload.Written);
        Assert.Throws<InvalidDataException>(() => Commands.Decode(newer.ToArray()));
    }

    [Fact]
    public void WireIdsAreTheOriginalsOrAHashWithTheTopBit()
    {
        Assert.Equal(0x20023u, Commands.Of(typeof(SetGameSpeed)).WireId);
        Assert.Equal(0x3000Du, Commands.Of(typeof(SetNetTickLength)).WireId);
        var note = Commands.Of(typeof(Note));
        Assert.Null(note.Original);
        Assert.Equal(CommandType.HashWireId("test.note"), note.WireId);
        Assert.True((note.WireId & 0x80000000) != 0);
        Assert.Equal("engine", Commands.Of(typeof(SetNetTickLength)).Owner);
        Assert.True(Commands.TryGetByOriginal(0x20011, out var defense) && defense.Type == typeof(SetDefenseFactor));
    }

    [Fact]
    public void TheDefenseFactorIsAnEvent1IntegerWithTheFloatsBits()
    {
        var w = new SimBinaryWriter();
        Commands.WriteOriginal(w, new SetDefenseFactor(0.75f), 0xEFFFFFCC, 2);
        var expected = new byte[]
        {
            0x10, 0x10, 0x11, 0x11,     // Event1Integer
            0x11, 0x00, 0x02, 0x00,     // 0x20011
            0xCC, 0xFF, 0xFF, 0xEF,     // sender net id: the host
            0x02, 0x00, 0x00, 0x00,     // sender slot
            0x00, 0x00, 0x40, 0x3F,     // 0.75f
        };
        Assert.Equal(expected, w.ToArray());
        var back = Commands.ReadOriginal(new SimBinaryReader(expected));
        Assert.Equal(new SetDefenseFactor(0.75f), back.Command);
        Assert.Equal((0xEFFFFFCCu, 2), (back.SenderNetId, back.SenderSlot));
    }

    [Fact]
    public void TheOriginalLayoutsOfTheCommandsAdded()
    {
        Assert.Equal(OriginalEventClass.Event1Integer, Commands.Of(typeof(SetGameSpeed)).OriginalLayout!.EventClass);
        Assert.Equal(OriginalEventClass.Event1Integer, Commands.Of(typeof(SetNearAllocationFactor)).OriginalLayout!.EventClass);
        Assert.Equal(OriginalEventClass.Event1Integer, Commands.Of(typeof(SetNetTickLength)).OriginalLayout!.EventClass);
        Assert.Equal(OriginalEventClass.EventBase, Commands.Of(typeof(ResetMilitarySettings)).OriginalLayout!.EventClass);
        foreach (var command in new IGameCommand[]
                 {
                     new SetGameSpeed(2), new SetNearAllocationFactor(0.25f), new SetMediumAllocationFactor(0.5f), new SetFarAllocationFactor(2f),
                     new ResetMilitarySettings(), new SetNetTickLength(3),
                 })
        {
            var w = new SimBinaryWriter();
            Commands.WriteOriginal(w, command, 0x1234, 1);
            var bytes = w.ToArray();
            Assert.Equal(16 + 4 * Commands.Of(command).OriginalLayout!.Slots.Count, bytes.Length);
            Assert.Equal(command, Commands.ReadOriginal(new SimBinaryReader(bytes)).Command);
        }
        // the speed: Event1Integer 0x20023 with the value as i32
        var speed = new SimBinaryWriter();
        Commands.WriteOriginal(speed, new SetGameSpeed(3), 0, 0);
        Assert.Equal(new byte[] { 0x10, 0x10, 0x11, 0x11, 0x23, 0x00, 0x02, 0x00, 0, 0, 0, 0, 0, 0, 0, 0, 3, 0, 0, 0 }, speed.ToArray());
        // a class tag that is not the command's is refused
        var wrong = speed.ToArray();
        wrong[0] = 0x02;
        wrong[1] = 0x02;
        Assert.Throws<InvalidDataException>(() => Commands.ReadOriginal(new SimBinaryReader(wrong)));
    }


    [Fact]
    public void TheEventClassFollowsFromTheFields()
    {
        var c = SimulationCatalog.Build(new[] { SimulationSource.Of("x", typeof(Attack), typeof(Place), typeof(Rename), typeof(WrongOrder)) });
        Assert.Equal(OriginalEventClass.EventInt64_1Integer, c.Commands.Of(typeof(Attack)).OriginalLayout!.EventClass);
        Assert.Equal(OriginalEventClass.Event3Integer, c.Commands.Of(typeof(Place)).OriginalLayout!.EventClass);
        // a string fits no class; the 64-bit id must come first
        Assert.Contains(c.Diagnostics.Errors.Texts(), e => e.Contains("x.rename") && e.Contains("fit no event class"));
        Assert.Contains(c.Diagnostics.Errors.Texts(), e => e.Contains("x.wrongorder") && e.Contains("fit no event class"));
        var w = new SimBinaryWriter();
        c.Commands.WriteOriginal(w, new Attack(0x1122334455667788, 0.5f), 7, 1);
        // the id low dword first, then the fraction's bits
        Assert.Equal(new byte[] { 0x88, 0x77, 0x66, 0x55, 0x44, 0x33, 0x22, 0x11, 0x00, 0x00, 0x00, 0x3F }, w.ToArray()[16..]);
        Assert.Equal(new Attack(0x1122334455667788, 0.5f), c.Commands.ReadOriginal(new SimBinaryReader(w.ToArray())).Command);
    }
}

using Sadk.Engine.Simulation;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Session;

/// <summary>
/// The kept bytes of the session's wire (docs/remake/multiplayer.md §2 "One wire form"): what 0.3 wrote for a mod's command, a
/// session event and a command log, written by 0.4 unchanged; a base command, which 0.3 wrote in the original's
/// <c>Event1Integer</c>, now in the remake's form as a mod's. The "before" bytes were taken from the codec of master 75dea736.
/// </summary>
public sealed class WireFormTests
{
    static readonly SimulationCatalog Catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
    static readonly NetCodec Codec = new(Catalog.Commands);

    static string Hex(byte[] bytes) => System.Convert.ToHexString(bytes);

    [Fact]
    public void AModsCommandASessionEventAndALogKeepTheirBytes()
    {
        Assert.Equal("0101DC5A09C0C68634120000020000000A89809BB608042A000000",
            Hex(Codec.Encode(new CommandEvent(new Note(42)) { SenderId = 0x1234, SenderSlot = 2 })));
        Assert.Equal("0101DC5AA577E5B434120000020000000EA5EF95A70B080500000009000000",
            Hex(Codec.Encode(new CommandEvent(new Later(5, 9)) { SenderId = 0x1234, SenderSlot = 2 })));
        Assert.Equal("01014444060003003412000002000000050068656C6C6F",
            Hex(Codec.Encode(new TextEvent(NetEventIds.ChatToAll, "hello") { SenderId = 0x1234, SenderSlot = 2 })));
        Assert.Equal("1010111111000300341200000200000001000000",
            Hex(Codec.Encode(new IntEvent(NetEventIds.PlayerReady, 1) { SenderId = 0x1234, SenderSlot = 2 })));
        // a command log's form was always the remake's
        Assert.Equal("89809BB608042A000000", Hex(Catalog.Commands.Encode(new Note(42))));
        Assert.Equal("A380080403000000", Hex(Catalog.Commands.Encode(new Core.Game.SetGameSpeed(3))));
    }

    [Fact]
    public void ABaseCommandChangedFromTheOriginalsFormToTheRemakes()
    {
        const string before = "1010111123000200341200000200000003000000";
        const string after = "0101DC5A23000200341200000200000008A380080403000000";
        var speed = new CommandEvent(new Core.Game.SetGameSpeed(3)) { SenderId = 0x1234, SenderSlot = 2 };
        Assert.Equal(after, Hex(Codec.Encode(speed)));
        Assert.Equal(new Core.Game.SetGameSpeed(3), ((CommandEvent)Codec.Decode(System.Convert.FromHexString(after))).Command);
        // a peer of protocol 5 is refused at the join's first gate; its command bytes would not read either
        Assert.Throws<InvalidDataException>(() => Codec.Decode(System.Convert.FromHexString(before)));
    }
}

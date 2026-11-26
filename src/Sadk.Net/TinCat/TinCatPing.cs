using System.Buffers.Binary;

namespace Sadk.Net.TinCat;

/// <summary>
/// TinCat built-in application ping payload (<c>Send_Ping</c> T 1000a2a0, <c>Received_Ping</c> T 10009070,
/// <c>docs/sim/lan-and-transport.md</c> §3.8): module 99 (<see cref="TinCatConstants.ModulePing"/>),
/// message type <c>0x5A89</c> (<see cref="TinCatConstants.PingMessageType"/>), 12-byte body [known]:
/// <c>{u16 magic 0x5A89, u16 phase (0 request / 1 answer), u32 peerId, u32 tick}</c>.
/// </summary>
/// <param name="Magic">Always <see cref="TinCatConstants.PingMessageType"/> (<c>0x5A89</c>).</param>
/// <param name="Phase">0 = request, 1 = answer.</param>
/// <param name="PeerId">Destination id on request; answering peer's own id on answer.</param>
/// <param name="Tick">Sender's millisecond tick counter, echoed verbatim in the answer.</param>
public readonly record struct TinCatPing(ushort Magic, ushort Phase, uint PeerId, uint Tick)
{
    /// <summary>Wire size of the ping body in bytes.</summary>
    public const int BodySize = 12;

    /// <summary>Builds a ping request (phase 0) targeting <paramref name="targetId"/>.</summary>
    public static TinCatPing Request(uint targetId, uint tickMs) =>
        new(TinCatConstants.PingMessageType, 0, targetId, tickMs);

    /// <summary>Builds a ping answer (phase 1) echoing <paramref name="tickMs"/> from <paramref name="responderId"/>.</summary>
    public static TinCatPing Answer(uint responderId, uint tickMs) =>
        new(TinCatConstants.PingMessageType, 1, responderId, tickMs);

    /// <summary>Serialises the 12-byte ping body.</summary>
    public byte[] ToBody()
    {
        var buf = new byte[BodySize];
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(0, 2), Magic);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(2, 2), Phase);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), PeerId);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(8, 4), Tick);
        return buf;
    }

    /// <summary>Serialises the full module payload (4-byte module prefix + 12-byte ping body).</summary>
    public byte[] ToModulePayload() =>
        TinCatModulePayload.Wrap(TinCatConstants.ModulePing, TinCatConstants.PingMessageType, ToBody());

    /// <summary>Parses a 12-byte ping body.</summary>
    public static bool TryParse(ReadOnlySpan<byte> body, out TinCatPing ping)
    {
        if (body.Length < BodySize)
        {
            ping = default;
            return false;
        }
        ushort magic = BinaryPrimitives.ReadUInt16LittleEndian(body[0..2]);
        ushort phase = BinaryPrimitives.ReadUInt16LittleEndian(body[2..4]);
        uint peerId = BinaryPrimitives.ReadUInt32LittleEndian(body[4..8]);
        uint tick = BinaryPrimitives.ReadUInt32LittleEndian(body[8..12]);
        if (magic != TinCatConstants.PingMessageType)
        {
            ping = default;
            return false;
        }
        ping = new TinCatPing(magic, phase, peerId, tick);
        return true;
    }
}

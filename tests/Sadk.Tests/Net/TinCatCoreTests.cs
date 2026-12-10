using System.Buffers.Binary;
using System.Text;
using Sadk.Net.TinCat;

namespace Sadk.Tests.Net;

/// <summary>
/// Unit tests for TinCat CRC-32, 28-byte TCP frames, 52-byte logon handshake, module prefix and ping packets.
/// </summary>
public sealed class TinCatCoreTests
{
    [Fact]
    public void Crc32UsesInitZeroAndNoFinalXor()
    {
        // Empty input -> 0 (unlike zlib CRC-32 which is 0x00000000 after xor, single zero byte differs sharply)
        Assert.Equal(0u, TinCatCrc32.Compute(ReadOnlySpan<byte>.Empty));
        Assert.Equal(0u, TinCatCrc32.Compute(new byte[] { 0x00 }));
        // Standard "123456789" under TinCat CRC-32 (poly 0xEDB88320, init 0, no final xor):
        // verified directly against lobby/sadk_lobby/tincat.py crc32(b"123456789") = 0x2DFD2D88
        Assert.Equal(0x2DFD2D88u, TinCatCrc32.Compute(Encoding.ASCII.GetBytes("123456789")));
        // Streaming update equals one-shot compute
        var full = Encoding.ASCII.GetBytes("123456789");
        uint incremental = TinCatCrc32.Update(TinCatCrc32.Compute(full.AsSpan(..4)), full.AsSpan(4..));
        Assert.Equal(0x2DFD2D88u, incremental);
    }

    [Fact]
    public void FrameRoundTripsOverBytesAndStream()
    {
        var payload = new byte[] { 0xD9, 0x27, 0xE8, 0x03, 1, 2, 3, 4 };
        var frame = TinCatFrame.Create(TinCatConstants.ServerId, 1, TinCatFrameType.CustomData, payload);
        var wire = frame.ToBytes();

        Assert.Equal(TinCatConstants.FrameHeaderSize + payload.Length, wire.Length);
        // Magic bytes EF FB BA DA
        Assert.Equal(new byte[] { 0xEF, 0xFB, 0xBA, 0xDA }, wire[..4]);
        Assert.Equal(TinCatConstants.ServerId, BinaryPrimitives.ReadUInt32LittleEndian(wire.AsSpan(4, 4)));
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(wire.AsSpan(8, 4)));
        Assert.Equal((uint)TinCatFrameType.CustomData, BinaryPrimitives.ReadUInt32LittleEndian(wire.AsSpan(12, 4)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(wire.AsSpan(16, 4)));
        Assert.Equal((uint)payload.Length, BinaryPrimitives.ReadUInt32LittleEndian(wire.AsSpan(20, 4)));
        Assert.Equal(TinCatCrc32.Compute(payload), BinaryPrimitives.ReadUInt32LittleEndian(wire.AsSpan(24, 4)));

        var parsed = TinCatFrame.Parse(wire);
        Assert.Equal(frame.Header, parsed.Header);
        Assert.Equal(payload, parsed.Payload);

        using var ms = new MemoryStream();
        TinCatFrame.WriteToStream(ms, TinCatConstants.ServerId, 1, TinCatFrameType.CustomData, payload);
        ms.Position = 0;
        var streamed = TinCatFrame.ReadFromStream(ms);
        Assert.NotNull(streamed);
        Assert.Equal(frame.Header, streamed!.Value.Header);
        Assert.Equal(payload, streamed.Value.Payload);
        Assert.Null(TinCatFrame.ReadFromStream(ms));
    }

    [Fact]
    public void FrameRejectsBadMagicBadCrcAndOversizePayload()
    {
        var wire = TinCatFrame.Create(1, TinCatConstants.ServerId, TinCatFrameType.CustomData, new byte[] { 10, 20, 30 }).ToBytes();

        var badCrc = (byte[])wire.Clone();
        badCrc[^1] ^= 0xFF;
        Assert.Throws<InvalidDataException>(() => TinCatFrame.Parse(badCrc));

        var badMagic = (byte[])wire.Clone();
        badMagic[0] ^= 0x01;
        Assert.Throws<InvalidDataException>(() => TinCatFrame.Parse(badMagic));

        Assert.Throws<InvalidDataException>(() => TinCatFrame.Parse(wire, maxPayloadSize: 2));
    }

    [Fact]
    public void HandshakeHasExactOriginalGeometry()
    {
        var req = TinCatHandshake.ClientRequest();
        var bytes = req.ToBytes();
        Assert.Equal(0x34, bytes.Length);
        Assert.Equal(TinCatConstants.FrameMagic, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(0, 4)));
        Assert.Equal(TinCatConstants.NoId, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4, 4)));

        var back = TinCatHandshake.Parse(bytes);
        Assert.Equal(TinCatConstants.DefaultLogonName, back.Name);
        Assert.Equal(TinCatConstants.DefaultLogonPassword, back.Password);
        Assert.Equal(1u, back.Flags);

        var acc = TinCatHandshake.ServerAccept(7, "user");
        var accBack = TinCatHandshake.Parse(acc.ToBytes());
        Assert.Equal(7u, accBack.UserId);
        Assert.Equal("-", accBack.Password);
    }

    [Fact]
    public void ModulePayloadAndPingEncodeAndDecode()
    {
        var body = new byte[] { 0xAA, 0xBB, 0xCC };
        var wrapped = TinCatModulePayload.Wrap(TinCatConstants.ModuleMatch, TinCatConstants.MatchImmediate, body);
        Assert.Equal(new byte[] { 0xD9, 0x27, 0xE8, 0x03, 0xAA, 0xBB, 0xCC }, wrapped);
        Assert.True(TinCatModulePayload.TryUnwrap(wrapped, out ushort mod, out ushort type, out var unwrapped));
        Assert.Equal(TinCatConstants.ModuleMatch, mod);
        Assert.Equal(TinCatConstants.MatchImmediate, type);
        Assert.Equal(body, unwrapped.ToArray());

        var ping = TinCatPing.Request(TinCatConstants.ServerId, 0x12345678);
        var pingPayload = ping.ToModulePayload();
        Assert.True(TinCatModulePayload.TryUnwrap(pingPayload, out ushort pMod, out ushort pType, out var pBody));
        Assert.Equal(TinCatConstants.ModulePing, pMod);
        Assert.Equal(TinCatConstants.PingMessageType, pType);
        Assert.True(TinCatPing.TryParse(pBody, out var parsedPing));
        Assert.Equal(ping, parsedPing);
    }
}

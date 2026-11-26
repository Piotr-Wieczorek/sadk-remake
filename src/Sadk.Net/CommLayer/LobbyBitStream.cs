using System.Buffers.Binary;
using System.Text;
using Sadk.Net.TinCat;

namespace Sadk.Net.CommLayer;

/// <summary>
/// Helpers for the <c>LobbyMessage</c> envelope (<c>SendGameData (74)</c>) and type word used by the
/// 3D village and referee connections (<c>InitFromWire</c> S 0048fa50, <c>docs/message-catalog.md</c> "LobbyMessage bodies")
/// [known][PROVEN].
/// </summary>
public static class LobbyMessageEnvelope
{
    /// <summary>NETMSG id of <c>SendGameData</c> (74).</summary>
    public const ushort SendGameDataId = 74;

    /// <summary>NETMSG id of <c>SendGameDataBundle</c> (73, server to client).</summary>
    public const ushort SendGameDataBundleId = 73;

    /// <summary>Packs a LobbyMessage type word: bit 15 = names mode, bits 12..14 = category (0..7), bits 0..11 = id.</summary>
    public static uint PackTypeWord(ushort messageId, byte category = 0, bool namesMode = false) =>
        (uint)((namesMode ? 0x8000 : 0) | ((category & 0x7) << 12) | (messageId & 0xFFF));

    /// <summary>Unpacks a LobbyMessage type word into <c>(MessageId, Category, NamesMode)</c>.</summary>
    public static (ushort MessageId, byte Category, bool NamesMode) UnpackTypeWord(uint typeWord) =>
        ((ushort)(typeWord & 0xFFF), (byte)((typeWord >> 12) & 0x7), (typeWord & 0x8000) != 0);

    /// <summary>
    /// Encodes a <c>SendGameData (74)</c> PropertySet (<c>{u16 74, u32 msgType, u32 dataLen, data}</c>) ready for
    /// <see cref="Transport.TinCatPeer.SendData"/> with <c>moduleId = 0x26B6, messageType = 74</c> [known][PROVEN].
    /// </summary>
    public static byte[] EncodeSendGameData(uint lobbyMsgTypeWord, ReadOnlySpan<byte> bitStreamData)
    {
        var buf = new byte[2 + 4 + 4 + bitStreamData.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(0, 2), SendGameDataId);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(2, 4), lobbyMsgTypeWord);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(6, 4), (uint)bitStreamData.Length);
        bitStreamData.CopyTo(buf.AsSpan(10));
        return buf;
    }

    /// <summary>
    /// Decodes a <c>SendGameData (74)</c> PropertySet (<c>{u16 74, u32 msgType, MEMBLOCK data}</c>).
    /// </summary>
    public static (uint LobbyMsgTypeWord, byte[] Data) DecodeSendGameData(ReadOnlySpan<byte> propertySet)
    {
        if (propertySet.Length < 10)
            throw new InvalidDataException("SendGameData PropertySet truncated.");
        ushort type = BinaryPrimitives.ReadUInt16LittleEndian(propertySet[0..2]);
        if (type != SendGameDataId)
            throw new InvalidDataException($"Expected SendGameData (74), got NETMSG {type}.");
        uint msgType = BinaryPrimitives.ReadUInt32LittleEndian(propertySet[2..6]);
        int pos = 6;
        var data = NetMsgCodec.ReadMemBlock(propertySet, ref pos, "data") ?? Array.Empty<byte>();
        return (msgType, data);
    }
}

/// <summary>
/// MSB-first bit-packed writer for SAdK <c>LobbyMessage</c> bodies (village &amp; referee connections;
/// <c>WriteBits</c> S 0048ef70, <c>WriteString</c> S 0048fe20, <c>WritePackedUInt</c> S 0048fb90,
/// <c>WriteLocationBlock</c> S 0048f7e0; <c>docs/message-catalog.md</c> "LobbyMessage bodies") [known][PROVEN].
/// </summary>
public sealed class LobbyBitWriter
{
    readonly List<byte> bytes = new();
    int bitOffset; // 0..7 in current trailing byte

    /// <summary>Total number of bits written so far.</summary>
    public int BitLength => bytes.Count == 0 ? 0 : (bytes.Count - 1) * 8 + (bitOffset == 0 ? 8 : bitOffset);

    /// <summary>Writes the lowest <paramref name="bitCount"/> bits (1..64) of <paramref name="value"/>, MSB first.</summary>
    public LobbyBitWriter WriteBits(ulong value, int bitCount)
    {
        if (bitCount < 0 || bitCount > 64)
            throw new ArgumentOutOfRangeException(nameof(bitCount), "bitCount must be 0..64.");
        for (int i = bitCount - 1; i >= 0; i--)
            WriteBit(((value >> i) & 1UL) != 0);
        return this;
    }

    /// <summary>Writes a single 1-bit boolean (vtbl +0x28, S 0048f3c0).</summary>
    public LobbyBitWriter WriteBool(bool value)
    {
        WriteBit(value);
        return this;
    }

    /// <summary>Writes an 8-bit unsigned integer.</summary>
    public LobbyBitWriter WriteByte(byte value) => WriteBits(value, 8);

    /// <summary>Writes a 16-bit unsigned integer (MSB first).</summary>
    public LobbyBitWriter WriteUInt16(ushort value) => WriteBits(value, 16);

    /// <summary>Writes a 32-bit unsigned integer (MSB first; big-endian when byte-aligned).</summary>
    public LobbyBitWriter WriteUInt32(uint value) => WriteBits(value, 32);

    /// <summary>Writes a 32-bit value byte-reversed (little-endian inside the MSB-first stream; S 0048ff50).</summary>
    public LobbyBitWriter WriteRawUInt32LE(uint value) =>
        WriteUInt32(BinaryPrimitives.ReverseEndianness(value));

    /// <summary>Writes a 64-bit unsigned integer (MSB first).</summary>
    public LobbyBitWriter WriteUInt64(ulong value) => WriteBits(value, 64);

    /// <summary>
    /// Writes a UTF-8 string as an 8-bit byte length followed by raw bytes, no NUL terminator
    /// (<c>WriteString</c> S 0048fe20; UTF-8 [PROVEN]). Truncates to 255 UTF-8 bytes if longer.
    /// </summary>
    public LobbyBitWriter WriteString(string? value)
    {
        var raw = string.IsNullOrEmpty(value) ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(value);
        int len = Math.Min(raw.Length, 255);
        WriteBits((uint)len, 8);
        for (int i = 0; i < len; i++)
            WriteBits(raw[i], 8);
        return this;
    }

    /// <summary>Writes raw bytes without a length prefix (S 0048f440).</summary>
    public LobbyBitWriter WriteBytes(ReadOnlySpan<byte> data)
    {
        foreach (byte b in data) WriteBits(b, 8);
        return this;
    }

    /// <summary>
    /// Writes a packed unsigned integer (<c>WritePackedUInt</c> S 0048fb90) [known]:
    /// <c>0</c> = 1 bit (<c>0</c>); non-zero = <c>1</c> bit, then 3-bit <c>(nibbles - 1)</c>, then <c>nibbles * 4</c> value bits.
    /// </summary>
    public LobbyBitWriter WritePackedUInt(uint value)
    {
        if (value == 0)
        {
            WriteBit(false);
            return this;
        }
        int nibbles = 1;
        uint tmp = value >> 4;
        while (tmp != 0)
        {
            nibbles++;
            tmp >>= 4;
        }
        WriteBit(true);
        WriteBits((uint)(nibbles - 1), 3);
        WriteBits(value, nibbles * 4);
        return this;
    }

    /// <summary>
    /// Returns the packed bytes, zero-padding any final partial byte (<c>S 0048ef70</c>).
    /// </summary>
    public byte[] ToArray() => bytes.ToArray();

    void WriteBit(bool one)
    {
        if (bitOffset == 0) bytes.Add(0);
        if (one) bytes[^1] |= (byte)(1 << (7 - bitOffset));
        bitOffset = (bitOffset + 1) & 7;
    }
}

/// <summary>
/// MSB-first bit-packed reader for SAdK <c>LobbyMessage</c> bodies (<c>ReadBits</c> S 0048f0d0,
/// <c>ReadBool</c> S 0048f3c0, <c>ReadString</c> S 004900a0, <c>ReadPackedUInt</c> S 0048fcb0,
/// <c>ReadRaw32</c> S 0048ff50) [known][PROVEN].
/// </summary>
public sealed class LobbyBitReader
{
    readonly byte[] data;
    int bitPos;

    public LobbyBitReader(byte[] data) => this.data = data;

    public LobbyBitReader(ReadOnlySpan<byte> data) => this.data = data.ToArray();

    /// <summary>Current bit cursor.</summary>
    public int BitPosition => bitPos;

    /// <summary>Remaining unread bits in the buffer.</summary>
    public int RemainingBits => data.Length * 8 - bitPos;

    /// <summary>Reads <paramref name="bitCount"/> bits (0..64) MSB first.</summary>
    public ulong ReadBits(int bitCount)
    {
        if (bitCount < 0 || bitCount > 64)
            throw new ArgumentOutOfRangeException(nameof(bitCount), "bitCount must be 0..64.");
        if (bitPos + bitCount > data.Length * 8)
            throw new InvalidDataException($"LobbyBitReader exhausted: need {bitCount} bits at bit {bitPos} of {data.Length * 8}.");

        ulong value = 0;
        for (int i = 0; i < bitCount; i++)
        {
            int byteIndex = bitPos >> 3;
            int bitIndex = 7 - (bitPos & 7);
            value = (value << 1) | (uint)((data[byteIndex] >> bitIndex) & 1);
            bitPos++;
        }
        return value;
    }

    /// <summary>Reads a 1-bit boolean (S 0048f3c0).</summary>
    public bool ReadBool() => ReadBits(1) != 0;

    /// <summary>Reads an 8-bit unsigned integer.</summary>
    public byte ReadByte() => (byte)ReadBits(8);

    /// <summary>Reads a 16-bit unsigned integer (MSB first).</summary>
    public ushort ReadUInt16() => (ushort)ReadBits(16);

    /// <summary>Reads a 32-bit unsigned integer (MSB first).</summary>
    public uint ReadUInt32() => (uint)ReadBits(32);

    /// <summary>Reads a 32-bit little-endian value encoded inside the MSB-first stream (S 0048ff50).</summary>
    public uint ReadRawUInt32LE() => BinaryPrimitives.ReverseEndianness(ReadUInt32());

    /// <summary>Reads a 64-bit unsigned integer (MSB first).</summary>
    public ulong ReadUInt64() => ReadBits(64);

    /// <summary>Reads an 8-bit length-prefixed UTF-8 string (S 004900a0) [known][PROVEN].</summary>
    public string ReadString()
    {
        int len = ReadByte();
        if (len == 0) return "";
        var raw = ReadBytes(len);
        return Encoding.UTF8.GetString(raw);
    }

    /// <summary>Reads <paramref name="count"/> raw bytes (S 0048f440).</summary>
    public byte[] ReadBytes(int count)
    {
        var result = new byte[count];
        for (int i = 0; i < count; i++) result[i] = ReadByte();
        return result;
    }

    /// <summary>Reads a packed unsigned integer (<c>ReadPackedUInt</c> S 0048fcb0) [known].</summary>
    public uint ReadPackedUInt()
    {
        if (!ReadBool()) return 0;
        int nibbles = (int)ReadBits(3) + 1;
        return (uint)ReadBits(nibbles * 4);
    }
}

/// <summary>
/// Quantisation helpers for 3D village avatar coordinates (<c>LobbyMessage_ReadLocationBlock</c> S 0048f670,
/// <c>WriteLocationBlock</c> S 0048f7e0; world bounds S 0087b700..0087b714) [known][PROVEN].
/// </summary>
public static class LobbyWorldQuantisation
{
    public const float MinX = -150f, MaxX = 150f;
    public const float MinY = -10f, MaxY = 30f;
    public const float MinZ = -150f, MaxZ = 150f;
    public const int PositionSteps = 2048; // 11 bits
    public const int RotationSteps = 128;  // 7 bits

    public static ushort QuantiseAxis(float value, float min, float max)
    {
        float frac = max == min ? 0f : (value - min) / (max - min);
        return (ushort)Math.Clamp((int)MathF.Round(frac * PositionSteps), 0, PositionSteps - 1);
    }

    public static float DequantiseAxis(int raw, float min, float max) =>
        raw / (float)PositionSteps * (max - min) + min;

    public static byte QuantiseRotationDegrees(float degrees)
    {
        float wrapped = ((degrees % 360f) + 360f) % 360f;
        return (byte)((int)MathF.Round(wrapped * RotationSteps / 360f) & (RotationSteps - 1));
    }

    public static float DequantiseRotationDegrees(int raw) =>
        raw * 360f / RotationSteps;
}

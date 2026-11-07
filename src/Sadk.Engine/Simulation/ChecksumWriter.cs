using System.Buffers.Binary;
using System.Text;

namespace Sadk.Engine.Simulation;

/// <summary>
/// The stream a world's state is hashed into for the desync checksum (docs/remake/sim-boundary.md §4.1; logic-core.md
/// §3.6): values in little-endian memory order into a zlib CRC-32, as the original's <c>NCore::CRCStream</c> (S 007e9ccc)
/// does with its save writers. What is hashed and in which order is the writers' business; a remake that talks only to
/// itself may hash any canonical form (logic-core.md §9). Unlike the original's stream, a string is hashed whole
/// (UTF-8 bytes after their length), not its first four bytes.
/// </summary>
[ModApi]
public sealed class ChecksumWriter
{
    static readonly uint[] Table = BuildTable();

    uint crc = 0xFFFFFFFF;

    /// <summary>
    /// Bytes hashed so far.
    /// </summary>
    public long Count { get; private set; }

    /// <summary>
    /// The CRC-32 of everything written.
    /// </summary>
    public uint Value => crc ^ 0xFFFFFFFF;

    static uint[] BuildTable()
    {
        var t = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            t[i] = c;
        }
        return t;
    }

    public void Bytes(ReadOnlySpan<byte> data)
    {
        uint c = crc;
        foreach (byte b in data) c = Table[(c ^ b) & 0xFF] ^ (c >> 8);
        crc = c;
        Count += data.Length;
    }

    public void Byte(byte v) => Bytes(stackalloc byte[] { v });

    /// <summary>
    /// A bool as one byte, as the original's checksum stream feeds it (S 0057d300).
    /// </summary>
    public void Bool(bool v) => Byte(v ? (byte)1 : (byte)0);

    public void Int16(short v)
    {
        Span<byte> b = stackalloc byte[2];
        BinaryPrimitives.WriteInt16LittleEndian(b, v);
        Bytes(b);
    }

    public void Int32(int v)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(b, v);
        Bytes(b);
    }

    public void UInt32(uint v)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, v);
        Bytes(b);
    }

    public void Int64(long v)
    {
        Span<byte> b = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(b, v);
        Bytes(b);
    }

    public void UInt64(ulong v)
    {
        Span<byte> b = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(b, v);
        Bytes(b);
    }

    /// <summary>
    /// A float as its raw 4 bytes (the original hashes float state that way, logic-core.md §8).
    /// </summary>
    public void Single(float v) => UInt32(BitConverter.SingleToUInt32Bits(v));

    /// <summary>
    /// Every value of a span, each as <see cref="Int32"/> would write it.
    /// </summary>
    public void Int32s(ReadOnlySpan<int> values)
    {
        if (BitConverter.IsLittleEndian) Bytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes(values));
        else foreach (var v in values) Int32(v);
    }

    /// <summary>
    /// Every value of a span, each as <see cref="UInt32"/> would write it.
    /// </summary>
    public void UInt32s(ReadOnlySpan<uint> values)
    {
        if (BitConverter.IsLittleEndian) Bytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes(values));
        else foreach (var v in values) UInt32(v);
    }

    public void String(string? s)
    {
        if (s is null) { Int32(-1); return; }
        var bytes = Encoding.UTF8.GetBytes(s);
        Int32(bytes.Length);
        Bytes(bytes);
    }

    SaveWriter? record;
    bool inRecord;

    /// <summary>
    /// A record hashed as the original hashes it: written by its own save writer into the checksum's form of the stream
    /// (<see cref="Sadk.Formats.Binary.TaggedWriter.Untagged"/>: no section tags, a bool one byte), then hashed. The original's
    /// <c>StoreUntagged</c> functions are their class's <c>Store</c> without the tag, calling the members' own <c>Store</c> on
    /// the checksum stream (logic-core.md §3.6), so a part hashed this way follows its save record field for field.
    /// </summary>
    public void Record<T>(T state, Action<SaveWriter, T> write)
    {
        if (inRecord) throw new InvalidOperationException("a checksum record inside a record");
        var r = record ??= new SaveWriter(0x400) { Untagged = true };
        inRecord = true;
        try
        {
            write(r, state);
            Bytes(r.Written);
        }
        finally
        {
            r.Clear();
            inRecord = false;
        }
    }
}

using System.Buffers.Binary;
using System.Text;

namespace Sadk.Engine.Simulation;

/// <summary>
/// The stream a world's state is hashed into: the state hash and its parts, which the lockstep's check of a net tick carries
/// (<see cref="World.ComputeNetTickCheck"/>, docs/remake/multiplayer.md §6; logic-core.md §3.6): values in little-endian memory
/// order into a zlib CRC-32, as the original's <c>NCore::CRCStream</c> (S 007e9ccc) does with its save writers. What is hashed
/// and in which order is the writers' business; a remake that talks only to itself may hash any canonical form (logic-core.md
/// §9). Unlike the original's stream, a string is hashed whole (UTF-8 bytes after their length), not its first four bytes.
/// </summary>
[ModApi]
public sealed class ChecksumWriter
{
    // zlib's CRC-32 (IEEE 802.3), incremental; the small values are gathered in a buffer and hashed a block at a time (a call of
    // the CRC per value of four bytes cost more than the hash itself: the settlers' state hash took 1.6 ms on a late save)
    readonly System.IO.Hashing.Crc32 crc = new();
    readonly byte[] buffer = new byte[BufferBytes];
    int used;

    const int BufferBytes = 1024;

    /// <summary>
    /// Bytes hashed so far.
    /// </summary>
    public long Count { get; private set; }

    /// <summary>
    /// The CRC-32 of everything written.
    /// </summary>
    public uint Value
    {
        get
        {
            Flush();
            return crc.GetCurrentHashAsUInt32();
        }
    }

    internal void Reset()
    {
        crc.Reset();
        used = 0;
        Count = 0;
    }

    void Flush()
    {
        if (used == 0) return;
        crc.Append(buffer.AsSpan(0, used));
        used = 0;
    }

    // room for n more bytes in the buffer, the next free span of it
    Span<byte> Take(int n)
    {
        if (BufferBytes - used < n) Flush();
        var span = buffer.AsSpan(used, n);
        used += n;
        Count += n;
        return span;
    }

    public void Bytes(ReadOnlySpan<byte> data)
    {
        if (data.Length > BufferBytes - used)
        {
            Flush();
            if (data.Length >= BufferBytes)
            {
                crc.Append(data);
                Count += data.Length;
                return;
            }
        }
        data.CopyTo(buffer.AsSpan(used));
        used += data.Length;
        Count += data.Length;
    }

    public void Byte(byte v) => Take(1)[0] = v;

    /// <summary>
    /// A bool as one byte, as the original's checksum stream feeds it (S 0057d300).
    /// </summary>
    public void Bool(bool v) => Byte(v ? (byte)1 : (byte)0);

    public void Int16(short v) => BinaryPrimitives.WriteInt16LittleEndian(Take(2), v);

    public void Int32(int v) => BinaryPrimitives.WriteInt32LittleEndian(Take(4), v);

    public void UInt32(uint v) => BinaryPrimitives.WriteUInt32LittleEndian(Take(4), v);

    public void Int64(long v) => BinaryPrimitives.WriteInt64LittleEndian(Take(8), v);

    public void UInt64(ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(Take(8), v);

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
        // encoded on the stack when short, on the heap when longer: no limit on the length
        int max = Encoding.UTF8.GetMaxByteCount(s.Length);
        Span<byte> bytes = max <= 256 ? stackalloc byte[256] : new byte[max];
        int n = Encoding.UTF8.GetBytes(s, bytes);
        Int32(n);
        Bytes(bytes[..n]);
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

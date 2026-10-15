using System.Buffers.Binary;
using System.Text;

namespace Sadk.Engine.Simulation;

/// <summary>
/// The remake's own binary form of simulation data (commands, command logs, tick packages later): little endian,
/// fixed widths, floats as their raw bits, counts and lengths as unsigned LEB128 varints, strings as UTF-8. Nothing
/// depends on the culture, the platform or the order of a hash table, so equal values give equal bytes on every machine.
/// </summary>
public sealed class SimBinaryWriter
{
    byte[] buffer;

    public SimBinaryWriter(int capacity = 64) => buffer = new byte[Math.Max(16, capacity)];

    /// <summary>
    /// Bytes written so far.
    /// </summary>
    public int Length { get; private set; }

    public ReadOnlySpan<byte> Written => buffer.AsSpan(0, Length);

    public byte[] ToArray() => buffer.AsSpan(0, Length).ToArray();

    public void Clear() => Length = 0;

    Span<byte> Grow(int n)
    {
        if (Length + n > buffer.Length) Array.Resize(ref buffer, Math.Max(buffer.Length * 2, Length + n));
        var span = buffer.AsSpan(Length, n);
        Length += n;
        return span;
    }

    public void Byte(byte v) => Grow(1)[0] = v;
    public void SByte(sbyte v) => Grow(1)[0] = (byte)v;
    public void Bool(bool v) => Grow(1)[0] = v ? (byte)1 : (byte)0;
    public void Int16(short v) => BinaryPrimitives.WriteInt16LittleEndian(Grow(2), v);
    public void UInt16(ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(Grow(2), v);
    public void Int32(int v) => BinaryPrimitives.WriteInt32LittleEndian(Grow(4), v);
    public void UInt32(uint v) => BinaryPrimitives.WriteUInt32LittleEndian(Grow(4), v);
    public void Int64(long v) => BinaryPrimitives.WriteInt64LittleEndian(Grow(8), v);
    public void UInt64(ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(Grow(8), v);

    /// <summary>
    /// A float as its raw 32 bits, so the value arrives bit for bit (game-commands.md §8).
    /// </summary>
    public void Single(float v) => UInt32(BitConverter.SingleToUInt32Bits(v));

    public void Double(double v) => UInt64(BitConverter.DoubleToUInt64Bits(v));

    /// <summary>
    /// An unsigned LEB128 varint.
    /// </summary>
    public void VarUInt(ulong v)
    {
        while (v >= 0x80)
        {
            Byte((byte)(v | 0x80));
            v >>= 7;
        }
        Byte((byte)v);
    }

    /// <summary>
    /// A signed varint (zig-zag, then LEB128).
    /// </summary>
    public void VarInt(long v) => VarUInt((ulong)((v << 1) ^ (v >> 63)));

    /// <summary>
    /// A string: its UTF-8 length plus one as a varint (0 for null), then the bytes.
    /// </summary>
    public void String(string? s)
    {
        if (s is null) { VarUInt(0); return; }
        int n = Encoding.UTF8.GetByteCount(s);
        VarUInt((ulong)n + 1);
        Encoding.UTF8.GetBytes(s, Grow(n));
    }

    public void Bytes(ReadOnlySpan<byte> bytes) => bytes.CopyTo(Grow(bytes.Length));

    /// <summary>
    /// A block: its length as a varint, then the bytes.
    /// </summary>
    public void Block(ReadOnlySpan<byte> bytes)
    {
        VarUInt((ulong)bytes.Length);
        Bytes(bytes);
    }
}

/// <summary>
/// Reads what <see cref="SimBinaryWriter"/> wrote; a read past the end or a malformed varint is an
/// <c>InvalidDataException</c>.
/// </summary>
public sealed class SimBinaryReader
{
    readonly byte[] data;
    readonly int end;

    public SimBinaryReader(byte[] data) : this(data, 0, data.Length) { }

    public SimBinaryReader(byte[] data, int offset, int count)
    {
        this.data = data;
        Position = offset;
        end = offset + count;
    }

    public int Position { get; private set; }
    public int Remaining => end - Position;
    public bool AtEnd => Position >= end;

    ReadOnlySpan<byte> Take(int n)
    {
        if (n < 0 || Remaining < n) throw new InvalidDataException($"the data ends {n - Remaining} bytes too early (at {Position})");
        var span = data.AsSpan(Position, n);
        Position += n;
        return span;
    }

    public byte Byte() => Take(1)[0];
    public sbyte SByte() => (sbyte)Take(1)[0];

    public bool Bool() => Take(1)[0] switch
    {
        0 => false,
        1 => true,
        var b => throw new InvalidDataException($"a bool is 0 or 1, not {b} (at {Position - 1})"),
    };

    public short Int16() => BinaryPrimitives.ReadInt16LittleEndian(Take(2));
    public ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
    public int Int32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
    public uint UInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
    public long Int64() => BinaryPrimitives.ReadInt64LittleEndian(Take(8));
    public ulong UInt64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));
    public float Single() => BitConverter.UInt32BitsToSingle(UInt32());
    public double Double() => BitConverter.UInt64BitsToDouble(UInt64());

    public ulong VarUInt()
    {
        ulong v = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            byte b = Byte();
            v |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) return v;
        }
        throw new InvalidDataException($"a varint longer than 64 bits (at {Position})");
    }

    public long VarInt()
    {
        ulong v = VarUInt();
        return (long)(v >> 1) ^ -(long)(v & 1);
    }

    /// <summary>
    /// A count or length that must fit what is left of the data (each element at least <c>minBytesEach</c> bytes), so a
    /// damaged count cannot make the reader allocate without bound.
    /// </summary>
    public int Count(int minBytesEach = 1)
    {
        ulong n = VarUInt();
        if (n > (ulong)Remaining / (ulong)Math.Max(1, minBytesEach) && n > 0)
            throw new InvalidDataException($"a count of {n} does not fit the {Remaining} bytes left (at {Position})");
        return (int)n;
    }

    public string? String()
    {
        ulong n = VarUInt();
        if (n == 0) return null;
        if (n - 1 > (ulong)Remaining) throw new InvalidDataException($"a string of {n - 1} bytes does not fit the {Remaining} bytes left");
        return Encoding.UTF8.GetString(Take((int)(n - 1)));
    }

    public byte[] Bytes(int n) => Take(n).ToArray();

    /// <summary>
    /// A block written by <see cref="SimBinaryWriter.Block"/>, as a reader of its own.
    /// </summary>
    public SimBinaryReader Block()
    {
        int n = Count();
        var r = new SimBinaryReader(data, Position, n);
        Position += n;
        return r;
    }
}

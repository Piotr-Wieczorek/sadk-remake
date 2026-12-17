using System.Text;
using Sadk.Formats.Binary;

namespace Sadk.Engine.Simulation;

/// <summary>
/// The remake's own binary form of simulation data (commands, command logs, tick packages later): little endian
/// (<see cref="LittleEndianWriter"/>), fixed widths, floats as their raw bits, a bool as one byte, counts and lengths as
/// unsigned LEB128 varints, strings as UTF-8. Nothing depends on the culture, the platform or the order of a hash table, so
/// equal values give equal bytes on every machine.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class SimBinaryWriter : LittleEndianWriter
{
    public SimBinaryWriter(int capacity = 64) : base(capacity) { }

    /// <summary>
    /// A bool as one byte, 0 or 1.
    /// </summary>
    public void Bool(bool v) => Byte(v ? (byte)1 : (byte)0);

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
[ModApi(Since = "0.3")]
public sealed class SimBinaryReader : LittleEndianReader
{
    public SimBinaryReader(byte[] data) : this(data, 0, data.Length) { }

    public SimBinaryReader(byte[] data, int offset, int count) : base(data, offset, count) { }

    public override InvalidDataException Fail(string what) => new($"{what} (at {Position})");

    /// <summary>
    /// A bool of one byte, 0 or 1; any other value is refused.
    /// </summary>
    public bool Bool() => Byte() switch
    {
        0 => false,
        1 => true,
        var b => throw new InvalidDataException($"a bool is 0 or 1, not {b} (at {Position - 1})"),
    };

    public ulong VarUInt()
    {
        ulong v = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            byte b = Byte();
            v |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) return v;
        }
        throw Fail("a varint longer than 64 bits");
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
            throw Fail($"a count of {n} does not fit the {Remaining} bytes left");
        return (int)n;
    }

    public string? String()
    {
        ulong n = VarUInt();
        if (n == 0) return null;
        if (n - 1 > (ulong)Remaining) throw Fail($"a string of {n - 1} bytes does not fit the {Remaining} bytes left");
        return Encoding.UTF8.GetString(Take((int)(n - 1)));
    }

    /// <summary>
    /// A block written by <see cref="SimBinaryWriter.Block"/>, as a reader of its own.
    /// </summary>
    public SimBinaryReader Block()
    {
        int n = Count();
        var r = new SimBinaryReader(Data, Position, n);
        Skip(n);
        return r;
    }
}

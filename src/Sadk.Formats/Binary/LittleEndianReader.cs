using System.Buffers.Binary;

namespace Sadk.Formats.Binary;

/// <summary>
/// Reads little-endian values from a window of a byte array, strictly in order: the core of the binary forms' readers
/// (<see cref="TaggedReader"/>, <c>SimBinaryReader</c>). A read past the window's end is refused with <see cref="Fail"/>.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.3")]
public abstract class LittleEndianReader
{
    readonly byte[] data;
    readonly int end;

    protected LittleEndianReader(byte[] data, int offset, int count)
    {
        if (offset < 0 || count < 0 || offset + count > data.Length) throw new ArgumentOutOfRangeException(nameof(count));
        this.data = data;
        Position = offset;
        end = offset + count;
    }

    /// <summary>
    /// The whole array the window lies in (for a reader over a part of it).
    /// </summary>
    protected byte[] Data => data;

    /// <summary>
    /// The offset of the next byte in the array.
    /// </summary>
    public int Position { get; protected set; }

    public int Remaining => end - Position;

    public bool AtEnd => Position >= end;

    /// <summary>
    /// The exception for data that cannot be read, naming where; a form throws its own type or wording.
    /// </summary>
    public virtual Exception Fail(string what) => new InvalidDataException($"@0x{Position:x}: {what}");

    /// <summary>
    /// The next <paramref name="n"/> bytes; the reader moves past them.
    /// </summary>
    protected ReadOnlySpan<byte> Take(int n)
    {
        var span = Peek(n);
        Position += n;
        return span;
    }

    /// <summary>
    /// The next <paramref name="n"/> bytes; the reader does not move.
    /// </summary>
    public ReadOnlySpan<byte> Peek(int n)
    {
        if (n < 0 || n > Remaining) throw Fail($"needs {n} bytes, {Remaining} left");
        return data.AsSpan(Position, n);
    }

    public void Skip(int n) => Take(n);

    public byte Byte() => Take(1)[0];
    public sbyte SByte() => (sbyte)Take(1)[0];
    public short Int16() => BinaryPrimitives.ReadInt16LittleEndian(Take(2));
    public ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
    public int Int32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
    public uint UInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
    public long Int64() => BinaryPrimitives.ReadInt64LittleEndian(Take(8));
    public ulong UInt64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));
    public float Single() => BitConverter.UInt32BitsToSingle(UInt32());
    public double Double() => BitConverter.UInt64BitsToDouble(UInt64());
    public byte[] Bytes(int n) => Take(n).ToArray();

    /// <summary>
    /// <paramref name="n"/> values one after the other, without a count.
    /// </summary>
    public int[] Int32s(int n)
    {
        if (n < 0 || 4L * n > Remaining) throw Fail($"needs {4L * n} bytes, {Remaining} left");
        var span = Take(4 * n);
        var values = new int[n];
        for (int i = 0; i < n; i++) values[i] = BinaryPrimitives.ReadInt32LittleEndian(span[(4 * i)..]);
        return values;
    }
}

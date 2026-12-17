using System.Buffers.Binary;

namespace Sadk.Formats.Binary;

/// <summary>
/// A growable buffer of little-endian values, unaligned and unpadded: the core of the binary forms (the original's tagged
/// sections, <see cref="TaggedWriter"/>; the remake's simulation form, <c>SimBinaryWriter</c>). Floats are their raw bits, so a
/// value arrives bit for bit (save-format.md §8, game-commands.md §8). Bools, counts and strings are each form's own.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.3")]
public abstract class LittleEndianWriter
{
    byte[] buffer;

    protected LittleEndianWriter(int capacity) => buffer = new byte[Math.Max(16, capacity)];

    /// <summary>
    /// Bytes written so far.
    /// </summary>
    public int Length { get; private set; }

    /// <summary>
    /// What was written.
    /// </summary>
    public ReadOnlySpan<byte> Written => buffer.AsSpan(0, Length);

    public byte[] ToArray() => Written.ToArray();

    /// <summary>
    /// Starts over; the buffer is kept.
    /// </summary>
    public void Clear() => Length = 0;

    /// <summary>
    /// The next <paramref name="n"/> bytes, appended to what was written.
    /// </summary>
    protected Span<byte> Grow(int n)
    {
        if (Length + n > buffer.Length) Array.Resize(ref buffer, Math.Max(buffer.Length * 2, Length + n));
        var span = buffer.AsSpan(Length, n);
        Length += n;
        return span;
    }

    /// <summary>
    /// <paramref name="n"/> bytes already written at <paramref name="offset"/>, to fill in afterwards (a length before its block).
    /// </summary>
    protected Span<byte> Rewrite(int offset, int n)
    {
        if (offset < 0 || n < 0 || offset + n > Length) throw new ArgumentOutOfRangeException(nameof(offset));
        return buffer.AsSpan(offset, n);
    }

    public void Byte(byte v) => Grow(1)[0] = v;
    public void SByte(sbyte v) => Grow(1)[0] = (byte)v;
    public void Int16(short v) => BinaryPrimitives.WriteInt16LittleEndian(Grow(2), v);
    public void UInt16(ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(Grow(2), v);
    public void Int32(int v) => BinaryPrimitives.WriteInt32LittleEndian(Grow(4), v);
    public void UInt32(uint v) => BinaryPrimitives.WriteUInt32LittleEndian(Grow(4), v);
    public void Int64(long v) => BinaryPrimitives.WriteInt64LittleEndian(Grow(8), v);
    public void UInt64(ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(Grow(8), v);

    /// <summary>
    /// A float as its raw 32 bits.
    /// </summary>
    public void Single(float v) => UInt32(BitConverter.SingleToUInt32Bits(v));

    /// <summary>
    /// A double as its raw 64 bits.
    /// </summary>
    public void Double(double v) => UInt64(BitConverter.DoubleToUInt64Bits(v));

    public void Bytes(ReadOnlySpan<byte> bytes) => bytes.CopyTo(Grow(bytes.Length));

    /// <summary>
    /// The values one after the other, without a count.
    /// </summary>
    public void Int32s(ReadOnlySpan<int> values)
    {
        var span = Grow(4 * values.Length);
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteInt32LittleEndian(span[(4 * i)..], values[i]);
    }
}

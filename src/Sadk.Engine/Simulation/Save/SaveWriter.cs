using System.Buffers.Binary;
using System.Text;
using Sadk.Engine.Registry;
using Sadk.Formats.Container;

namespace Sadk.Engine.Simulation;

/// <summary>
/// The stream a save is written into, with the encoding of the original's file streams (<c>NCore::FileStream</c> and
/// <c>NCore::FileStreamCrypt</c> share every typed slot; save-format.md §2.2): little endian, unaligned, unpadded; a bool is
/// <b>4 bytes</b> (<c>WriteBool</c> S 00780520); a string is its u32 length and its bytes without terminator
/// (<c>WriteString</c> S 00780580); a section tag is 12 bytes (<see cref="Section"/>). There are no lengths and no end marks:
/// the file is the plain concatenation of every write in call order, so one field too many or too few shifts everything
/// after it (save-format.md §2.1).
/// <para>
/// The small records every subsystem shares are here too, in the original's form (map-format.md §2.3): a unique id
/// (<see cref="Unique(EntityId)"/>), a cell (<see cref="Cell"/>), a vertex (<see cref="Fine"/>) and a property id
/// (<see cref="Entry"/>).
/// </para>
/// </summary>
public sealed class SaveWriter
{
    byte[] buffer;

    public SaveWriter(int capacity = 0x10000) => buffer = new byte[Math.Max(0x400, capacity)];

    /// <summary>
    /// Bytes written so far.
    /// </summary>
    public int Length { get; private set; }

    /// <summary>
    /// What was written.
    /// </summary>
    public ReadOnlySpan<byte> Written => buffer.AsSpan(0, Length);

    public byte[] ToArray() => buffer.AsSpan(0, Length).ToArray();

    Span<byte> Grow(int n)
    {
        if (Length + n > buffer.Length) Array.Resize(ref buffer, Math.Max(buffer.Length * 2, Length + n));
        var s = buffer.AsSpan(Length, n);
        Length += n;
        return s;
    }

    /// <summary>
    /// <c>BeginWriteSection</c> S 0057cfc0: the 12-byte tag of a section (save-format.md §2.4): i32 version, the zlib CRC-32 of
    /// the name, the name's length in bytes. The name is exact, spelling mistakes included (save-format.md Appendix A).
    /// </summary>
    public void Section(string name, int version)
    {
        var bytes = Encoding.ASCII.GetBytes(name);
        Int32(version);
        UInt32(Crc32.Compute(bytes));
        UInt32((uint)bytes.Length);
    }

    /// <summary>
    /// A bool as 4 bytes, 0 or 1 (<c>WriteBool</c> S 00780520). The checksum feeds one byte; a file four.
    /// </summary>
    public void Bool(bool v) => Int32(v ? 1 : 0);

    public void Byte(byte v) => Grow(1)[0] = v;
    public void UInt16(ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(Grow(2), v);
    public void Int16(short v) => BinaryPrimitives.WriteInt16LittleEndian(Grow(2), v);
    public void Int32(int v) => BinaryPrimitives.WriteInt32LittleEndian(Grow(4), v);
    public void UInt32(uint v) => BinaryPrimitives.WriteUInt32LittleEndian(Grow(4), v);
    public void Int64(long v) => BinaryPrimitives.WriteInt64LittleEndian(Grow(8), v);
    public void UInt64(ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(Grow(8), v);

    /// <summary>
    /// A float as its raw 4 bytes: no text conversion, so no rounding on a save and load (save-format.md §8).
    /// </summary>
    public void Single(float v) => UInt32(BitConverter.SingleToUInt32Bits(v));

    /// <summary>
    /// A double as its raw 8 bytes: the remake's own state only (the original stores no doubles).
    /// </summary>
    public void Double(double v) => UInt64(BitConverter.DoubleToUInt64Bits(v));

    public void Bytes(ReadOnlySpan<byte> data) => data.CopyTo(Grow(data.Length));

    /// <summary>
    /// A count as the original writes it before a list (u32).
    /// </summary>
    public void Count(int n)
    {
        if (n < 0) throw new ArgumentOutOfRangeException(nameof(n), n, "a negative count");
        UInt32((uint)n);
    }

    /// <summary>
    /// <c>WriteString</c> S 00780580: the u32 length, then the bytes, no terminator. The original's strings are 8-bit (the
    /// reader decodes Latin-1 as <c>S2mReader</c> does); a character above U+00FF is written as <c>?</c>, and null as the
    /// empty string (the original's <c>std::string</c> has no null). Its reader refuses 0x800 bytes or more
    /// (<c>ReadString</c> S 007808d0 copies into a 0x800-byte stack buffer), so a longer string is refused here.
    /// </summary>
    public void String(string? s)
    {
        s ??= "";
        if (s.Length >= 0x800) throw new ArgumentException($"a string of {s.Length} characters: the original's reader takes at most 0x7ff bytes", nameof(s));
        var span = Grow(4 + s.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span, (uint)s.Length);
        for (int i = 0; i < s.Length; i++) span[4 + i] = s[i] <= 'ÿ' ? (byte)s[i] : (byte)'?';
    }

    /// <summary>
    /// <c>NLogic::Unique::Store</c> S 005386e0: the tag <c>logic UniqueId</c> v0, then the 64-bit id; none is
    /// <c>ff ff ff ff ff ff ff ff</c> (map-format.md §2.3). A <c>Reference*</c> member stores the same record (S 00538db0).
    /// </summary>
    public void Unique(EntityId id)
    {
        Section("logic UniqueId", 0);
        Int64(id.Value);
    }

    /// <summary>
    /// The same for a raw id (-1 none).
    /// </summary>
    public void Unique(long id) => Unique(new EntityId(id));

    /// <summary>
    /// A cell (<c>ai::map::PatternCursor</c>): the tag <c>PatternCursor</c> v0, then x and y as i32.
    /// </summary>
    public void Cell(MapPos c)
    {
        Section("PatternCursor", 0);
        Int32(c.X);
        Int32(c.Y);
    }

    /// <summary>
    /// A vertex of the height grid (<c>ai::map::ElevationCursor</c>): the tag <c>ElevationCursor</c> v0, then x and y as i32.
    /// </summary>
    public void Fine(FinePos f)
    {
        Section("ElevationCursor", 0);
        Int32(f.X);
        Int32(f.Y);
    }

    /// <summary>
    /// A cell vector: u32 count, then each cell (<see cref="Cell"/>).
    /// </summary>
    public void Cells(IReadOnlyCollection<MapPos> cells)
    {
        Count(cells.Count);
        foreach (var c in cells) Cell(c);
    }

    /// <summary>
    /// The sentinel before a registry key: an entry a mod defined without an original id cannot be written as the original's
    /// i32 property id, so the remake writes this value and the entry's key after it. No shipped property id has this value
    /// (<see cref="Entry"/> refuses an entry whose original id equals it).
    /// </summary>
    public const int KeyedEntry = 0x7FFFFFFE;

    /// <summary>
    /// A registry entry as the original writes a definition: its i32 property id (the hex id the property script gave it,
    /// save-format.md §6), -1 for none. An entry without an original id (a mod's own) is written as <see cref="KeyedEntry"/>
    /// followed by its key: a remake save, which the original cannot read anyway.
    /// </summary>
    public void Entry(RegistryEntry? entry)
    {
        if (entry is null) { Int32(-1); return; }
        if (entry.OriginalId is { } id)
        {
            if (id == KeyedEntry) throw new InvalidOperationException($"{entry}: its original id is the save's key sentinel");
            Int32(id);
            return;
        }
        Int32(KeyedEntry);
        String(entry.Key);
    }

    /// <summary>
    /// A block of the remake's own, which a reader can skip: u32 length, then what <paramref name="write"/> wrote. Only for the
    /// remake's extension part (<see cref="SavePart.Extension"/>), never inside a section of the original's layout.
    /// </summary>
    public void Block(Action<SaveWriter> write)
    {
        int at = Length;
        Grow(4);
        write(this);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(at), (uint)(Length - at - 4));
    }
}

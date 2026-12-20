using System.Buffers.Binary;
using System.Text;
using Sadk.Formats.Container;
using Sadk.Formats.Map;

namespace Sadk.Formats.Binary;

/// <summary>
/// The original's tagged-section form, as its file streams write it (<c>NCore::FileStream</c> and <c>NCore::FileStreamCrypt</c>
/// share every typed slot; save-format.md §2.2, map-format.md §2): little endian, unaligned, unpadded; a bool is <b>4 bytes</b>
/// (<c>WriteBool</c> S 00780520); a count is a u32; a string is its u32 length and its bytes without terminator
/// (<c>WriteString</c> S 00780580); a section tag is 12 bytes (<see cref="Section"/>). There are no lengths and no end marks: the
/// data is the plain concatenation of every write in call order, so one field too many or too few shifts everything after it
/// (save-format.md §2.1). The map files and the saves are written in it (<c>S2mWriter</c>, <c>SaveWriter</c>).
/// <para>
/// The small records the original's sections share are here too, in its form (map-format.md §2.3): a unique id
/// (<see cref="UniqueId"/>), a cell (<see cref="PatternCursor"/>) and a vertex (<see cref="ElevationCursor"/>).
/// </para>
/// </summary>
[Sadk.Engine.ModApi(Since = "0.3")]
public class TaggedWriter : LittleEndianWriter
{
    public TaggedWriter(int capacity = 0x10000) : base(capacity) { }

    /// <summary>
    /// The checksum's form of the stream instead of a file's: the records as the original's desync checksum takes them
    /// (<c>NCore::CRCStream</c>, vtable S 007e9ccc; logic-core.md §3.6). The original hashes a record by calling the record's
    /// own <c>Store</c> on that stream, whose section slot (+0x40) writes nothing and whose bool slot (+0x58) writes one byte;
    /// every other slot writes what a file gets. So here a <see cref="Section"/> writes nothing and a <see cref="Bool"/> one
    /// byte, and the bytes written are what the checksum hashes. A string is written as in a file (the original's stream
    /// hashes the first 4 bytes of its buffer; no record the checksum reaches writes one, logic-core.md §8).
    /// </summary>
    public bool Untagged { get; init; }

    /// <summary>
    /// <c>BeginWriteSection</c> S 0057cfc0: the 12-byte tag of a section (save-format.md §2.4, map-format.md §2.2): i32 version,
    /// the zlib CRC-32 of the name, the name's length in bytes. The name is exact, spelling mistakes included (save-format.md
    /// Appendix A). Nothing in the <see cref="Untagged"/> form.
    /// </summary>
    public void Section(string name, int version)
    {
        // The untagged test stays a method of its own, small enough to inline: the checksum's writers call this per element,
        // and a method with a stackalloc is never inlined.
        if (Untagged) return;
        WriteTag(name, version);
    }

    void WriteTag(string name, int version)
    {
        // the name's bytes on the stack (a save writes millions of tags); a long name on the heap
        int max = Encoding.ASCII.GetMaxByteCount(name.Length);
        Span<byte> bytes = max <= 256 ? stackalloc byte[256] : new byte[max];
        int n = Encoding.ASCII.GetBytes(name, bytes);
        Int32(version);
        UInt32(Crc32.Compute(bytes[..n]));
        UInt32((uint)n);
    }

    /// <summary>
    /// A bool as 4 bytes, 0 or 1 (<c>WriteBool</c> S 00780520); one byte in the <see cref="Untagged"/> form, as the checksum
    /// feeds it (S 0057d300).
    /// </summary>
    public void Bool(bool v)
    {
        if (Untagged) Byte(v ? (byte)1 : (byte)0);
        else Int32(v ? 1 : 0);
    }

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
    /// reader decodes Latin-1); a character above U+00FF is written as <c>?</c>, and null as the empty string (the original's
    /// <c>std::string</c> has no null). Its reader refuses 0x800 bytes or more (<c>ReadString</c> S 007808d0 copies into a
    /// 0x800-byte stack buffer), so a longer string is refused here.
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
    /// <c>NLogic::Unique::Store</c> S 005386e0: the tag <c>logic UniqueId</c> v0, then the 64-bit id; none is -1,
    /// <c>ff ff ff ff ff ff ff ff</c> (map-format.md §2.3). A <c>Reference*</c> member stores the same record (S 00538db0).
    /// </summary>
    public void UniqueId(long id)
    {
        Section("logic UniqueId", 0);
        Int64(id);
    }

    /// <summary>
    /// A cell (<c>ai::map::PatternCursor</c>): the tag <c>PatternCursor</c> v0, then x and y as i32.
    /// </summary>
    public void PatternCursor(Cell c)
    {
        Section("PatternCursor", 0);
        Int32(c.X);
        Int32(c.Y);
    }

    /// <summary>
    /// A vertex of the height grid (<c>ai::map::ElevationCursor</c>): the tag <c>ElevationCursor</c> v0, then x and y as i32.
    /// </summary>
    public void ElevationCursor(Cell c)
    {
        Section("ElevationCursor", 0);
        Int32(c.X);
        Int32(c.Y);
    }

    /// <summary>
    /// A cell vector: u32 count, then each cell (<see cref="PatternCursor"/>).
    /// </summary>
    public void PatternCursors(IReadOnlyCollection<Cell> cells)
    {
        Count(cells.Count);
        foreach (var c in cells) PatternCursor(c);
    }
}

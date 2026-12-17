using System.Buffers.Binary;
using System.Text;
using Sadk.Formats.Container;
using Sadk.Formats.Map;

namespace Sadk.Formats.Binary;

/// <summary>
/// Reads the original's tagged-section form (<see cref="TaggedWriter"/>) strictly in order. Unlike the original's reader (which
/// uses only the version of a tag and never compares its name, <c>ReadSection</c> S 0057cf80) it checks the name's CRC and
/// length of every tag and refuses a version it does not know, so data written by another layout fails at the first section
/// that differs instead of desynchronising silently (save-format.md §9); a count that cannot fit in what is left is refused
/// (the original allocates what the file says). The map files and the saves are read with it (<c>S2mReader</c>,
/// <c>SaveReader</c>).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.3")]
public class TaggedReader : LittleEndianReader
{
    public TaggedReader(byte[] data) : this(data, 0, data.Length) { }

    public TaggedReader(byte[] data, int offset, int count) : base(data, offset, count) { }

    /// <summary>
    /// A diagnostic hook of the current thread: every <see cref="Section"/> call of any reader on it is reported with the reader,
    /// the tag's offset in the reader's data and the expected name (the save comparison names the sections that differ by it).
    /// Null, the default, costs nothing.
    /// </summary>
    [ThreadStatic] public static Action<TaggedReader, int, string>? Trace;

    /// <summary>
    /// A section tag (<c>ReadSection</c> S 0057cf80; map-format.md §2.2): returns the stored version. The name must be
    /// <paramref name="name"/> and the version one of <paramref name="versions"/> (any version when none are given).
    /// </summary>
    public int Section(string name, params int[] versions)
    {
        int at = Position;
        Trace?.Invoke(this, at, name);
        int v = Int32();
        uint crc = UInt32(), len = UInt32();
        var bytes = Encoding.ASCII.GetBytes(name);
        if (crc != Crc32.Compute(bytes) || len != bytes.Length)
        {
            Position = at;
            throw Fail($"expected the section \"{name}\" (a tag with crc {crc:x8}, length {len})");
        }
        if (versions.Length > 0 && Array.IndexOf(versions, v) < 0)
        {
            Position = at;
            throw Fail($"\"{name}\" version {v} is not one this reader knows ({string.Join(", ", versions)})");
        }
        return v;
    }

    /// <summary>
    /// Whether the next bytes are the tag of <paramref name="name"/> (the reader does not move).
    /// </summary>
    public bool AtSection(string name)
    {
        if (Remaining < 12) return false;
        var bytes = Encoding.ASCII.GetBytes(name);
        var tag = Peek(12);
        return BinaryPrimitives.ReadUInt32LittleEndian(tag[4..]) == Crc32.Compute(bytes)
               && BinaryPrimitives.ReadUInt32LittleEndian(tag[8..]) == bytes.Length;
    }

    /// <summary>
    /// A bool of 4 bytes, any value other than 0 is true (<c>ReadBool</c> S 00780490).
    /// </summary>
    public bool Bool() => UInt32() != 0;

    /// <summary>
    /// A u32 count, refused when that many records of at least <paramref name="minBytesEach"/> bytes cannot fit in what is
    /// left.
    /// </summary>
    public int Count(int minBytesEach = 1)
    {
        uint n = UInt32();
        if ((long)n * Math.Max(1, minBytesEach) > Remaining) throw Fail($"a count of {n} cannot fit in {Remaining} bytes");
        return (int)n;
    }

    /// <summary>
    /// The cell count of a grid read as its width and height (a map layer): the grid must have the map's size and its cells of
    /// <paramref name="bytesEach"/> bytes must fit what is left, else the grid is refused before anything is allocated for it.
    /// </summary>
    public int Cells(int width, int height, int bytesEach, int mapWidth, int mapHeight)
    {
        if (width != mapWidth || height != mapHeight) throw Fail($"a grid of {width} x {height} on a map of {mapWidth} x {mapHeight}");
        long n = (long)width * height;
        if (n * Math.Max(1, bytesEach) > Remaining) throw Fail($"a grid of {n} cells cannot fit in {Remaining} bytes");
        return (int)n;
    }

    /// <summary>
    /// <c>ReadString</c> S 007808d0 bounded: a length of 0x800 or more is refused (the original overflows its stack buffer);
    /// the bytes are Latin-1; like the original's, the result ends at the first zero byte.
    /// </summary>
    public string String()
    {
        uint n = UInt32();
        if (n >= 0x800) throw Fail($"a string of {n} bytes");
        var bytes = Take((int)n);
        int zero = bytes.IndexOf((byte)0);
        return Encoding.Latin1.GetString(zero >= 0 ? bytes[..zero] : bytes);
    }

    /// <summary>
    /// <c>NLogic::Unique::Load</c> S 00538710: the tag <c>logic UniqueId</c> and the 64-bit id (-1 none).
    /// </summary>
    public long UniqueId()
    {
        Section("logic UniqueId", 0);
        return Int64();
    }

    /// <summary>
    /// A cell (<c>ai::map::PatternCursor</c>): the tag <c>PatternCursor</c> v0, then x and y.
    /// </summary>
    public Cell PatternCursor()
    {
        Section("PatternCursor", 0);
        return new Cell(Int32(), Int32());
    }

    /// <summary>
    /// A vertex of the height grid (<c>ai::map::ElevationCursor</c>): the tag <c>ElevationCursor</c> v0, then x and y.
    /// </summary>
    public Cell ElevationCursor()
    {
        Section("ElevationCursor", 0);
        return new Cell(Int32(), Int32());
    }

    /// <summary>
    /// A cell vector: u32 count, then each cell (<see cref="PatternCursor"/>).
    /// </summary>
    public List<Cell> PatternCursors()
    {
        int n = Count(20);
        var cells = new List<Cell>(n);
        for (int i = 0; i < n; i++) cells.Add(PatternCursor());
        return cells;
    }
}

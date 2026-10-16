using System.Buffers.Binary;
using System.Text;
using Sadk.Engine.Registry;
using Sadk.Formats.Container;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A save that cannot be read: a section other than the one expected, a version the reader does not know, a count that
/// cannot fit, a property id the registry lacks, the end of the data. The message names the offset.
/// </summary>
public sealed class SaveFormatException : Exception
{
    public SaveFormatException(string message) : base(message) { }
}

/// <summary>
/// Reads what <see cref="SaveWriter"/> wrote, in the same order (the original's <c>Load</c> slots, save-format.md §2.2). Unlike
/// the original's reader (which uses only the version of a tag and never compares its name, S 0057cf80) it checks the name's
/// CRC and length of every tag and refuses a version it does not know, so a save written by another layout fails at the first
/// section that differs instead of desynchronising silently (save-format.md §9).
/// </summary>
public sealed class SaveReader
{
    readonly byte[] data;
    readonly int end;

    public SaveReader(byte[] data, int offset, int count, Registry.Registry? registry)
    {
        if (offset < 0 || count < 0 || offset + count > data.Length) throw new ArgumentOutOfRangeException(nameof(count));
        this.data = data;
        Position = offset;
        end = offset + count;
        Registry = registry;
    }

    public SaveReader(byte[] data, Registry.Registry? registry) : this(data, 0, data.Length, registry) { }

    /// <summary>
    /// The registry property ids resolve against.
    /// </summary>
    public Registry.Registry? Registry { get; }

    public int Position { get; private set; }
    public int Remaining => end - Position;

    public SaveFormatException Fail(string what) => new($"save @0x{Position:x}: {what}");

    ReadOnlySpan<byte> Take(int n)
    {
        if (n < 0 || n > end - Position) throw Fail($"needs {n} bytes, {end - Position} left");
        var s = data.AsSpan(Position, n);
        Position += n;
        return s;
    }

    /// <summary>
    /// A section tag (<c>ReadSection</c> S 0057cf80): returns the stored version. The name must be <paramref name="name"/> and
    /// the version one of <paramref name="versions"/> (any version when none are given).
    /// </summary>
    public int Section(string name, params int[] versions)
    {
        int at = Position;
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
    /// Whether the next bytes are the tag of <paramref name="name"/> (the stream does not move).
    /// </summary>
    public bool AtSection(string name)
    {
        if (Remaining < 12) return false;
        var bytes = Encoding.ASCII.GetBytes(name);
        return BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(Position + 4)) == Crc32.Compute(bytes)
               && BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(Position + 8)) == bytes.Length;
    }

    /// <summary>
    /// A bool of 4 bytes, any value other than 0 is true (<c>ReadBool</c> S 00780490).
    /// </summary>
    public bool Bool() => UInt32() != 0;

    public byte Byte() => Take(1)[0];
    public ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
    public short Int16() => BinaryPrimitives.ReadInt16LittleEndian(Take(2));
    public int Int32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
    public uint UInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
    public long Int64() => BinaryPrimitives.ReadInt64LittleEndian(Take(8));
    public ulong UInt64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));
    public float Single() => BitConverter.UInt32BitsToSingle(UInt32());
    public double Double() => BitConverter.UInt64BitsToDouble(UInt64());
    public byte[] Bytes(int n) => Take(n).ToArray();

    /// <summary>
    /// A u32 count, refused when that many records of at least <paramref name="minBytesEach"/> bytes cannot fit in what is
    /// left (the original has no such check and allocates what the file says).
    /// </summary>
    public int Count(int minBytesEach = 1)
    {
        uint n = UInt32();
        if ((long)n * Math.Max(1, minBytesEach) > Remaining) throw Fail($"a count of {n} cannot fit in {Remaining} bytes");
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
    /// <c>NLogic::Unique::Load</c> S 00538710: the tag <c>logic UniqueId</c> and the id.
    /// </summary>
    public EntityId Unique()
    {
        Section("logic UniqueId", 0);
        return new EntityId(Int64());
    }

    public MapPos Cell()
    {
        Section("PatternCursor", 0);
        return new MapPos(Int32(), Int32());
    }

    public FinePos Fine()
    {
        Section("ElevationCursor", 0);
        return new FinePos(Int32(), Int32());
    }

    public List<MapPos> Cells()
    {
        int n = Count(20);
        var list = new List<MapPos>(n);
        for (int i = 0; i < n; i++) list.Add(Cell());
        return list;
    }

    /// <summary>
    /// A property id (<see cref="SaveWriter.Entry"/>) resolved in <paramref name="kind"/>; null for -1. An id the registry lacks
    /// is refused: a save refers to every definition by its id, and the same data must be loaded for it to resolve
    /// (save-format.md §6).
    /// </summary>
    public RegistryEntry? Entry(string kind)
    {
        int id = Int32();
        if (id == -1) return null;
        var registry = Registry ?? throw Fail("a property id, but the reader has no registry");
        if (id == SaveWriter.KeyedEntry)
        {
            string key = String();
            return registry.TryGet(kind, key, out var keyed) ? keyed : throw Fail($"the {kind} '{key}' is not in the registry");
        }
        return registry.TryGetByOriginalId(kind, id, out var e) ? e : throw Fail($"the {kind} with the property id {id:x8} is not in the registry");
    }

    /// <summary>
    /// The raw property id of <see cref="Entry"/> (a key after the sentinel is skipped and returned as null).
    /// </summary>
    public int EntryId(out string? key)
    {
        int id = Int32();
        key = id == SaveWriter.KeyedEntry ? String() : null;
        return id;
    }

    /// <summary>
    /// A block of <see cref="SaveWriter.Block"/>: a reader over its bytes; the stream moves past it.
    /// </summary>
    public SaveReader Block()
    {
        int n = Count();
        var inner = new SaveReader(data, Position, n, Registry);
        Position += n;
        return inner;
    }

    /// <summary>
    /// Refuses unread bytes (the end of a block or a part).
    /// </summary>
    public void ExpectEnd(string what)
    {
        if (Remaining != 0) throw Fail($"{Remaining} bytes of {what} were not read");
    }
}

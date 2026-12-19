using Sadk.Engine.Registry;
using Sadk.Formats.Binary;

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
/// Reads what <see cref="SaveWriter"/> wrote, in the same order (the original's <c>Load</c> slots, save-format.md §2.2), in the
/// original's tagged-section form with its checks (<see cref="TaggedReader"/>); what cannot be read is a
/// <see cref="SaveFormatException"/>.
/// </summary>
[ModApi]
public sealed class SaveReader : TaggedReader
{
    public SaveReader(byte[] data, int offset, int count, Registry.Registry? registry) : base(data, offset, count) => Registry = registry;

    public SaveReader(byte[] data, Registry.Registry? registry) : this(data, 0, data.Length, registry) { }

    /// <summary>
    /// Whether this is the logic part of one of the original's saves (no remake part): it has no record tails
    /// (<see cref="Tail"/>).
    /// </summary>
    public bool OriginalSave { get; init; }

    /// <summary>
    /// The version of the save's remake part (<see cref="SaveGame.RemakeVersion"/>; 0 for one of the original's saves and a
    /// reader of no save's logic part): a record whose remake fields changed tells an older save's form by it.
    /// </summary>
    public int RemakeVersion { get; init; }

    /// <summary>
    /// The tails of the save's records (<see cref="RecordTails"/>, remake part v5); null where they are inline (a remake save
    /// before v5, a reader of an extension section).
    /// </summary>
    public RecordTails? Tails { get; init; }

    /// <summary>
    /// The reader of a record's tail (<see cref="SaveWriter.Tail"/>): null for one of the original's saves and when the save keeps
    /// none for the record; this reader itself where the tails are inline (<see cref="Tails"/> null).
    /// </summary>
    public SaveReader? Tail(string kind, long key) => OriginalSave ? null : Tails is null ? this : Tails.Reader(kind, key, Registry);

    /// <summary>
    /// The registry property ids resolve against.
    /// </summary>
    public Registry.Registry? Registry { get; }

    public override SaveFormatException Fail(string what) => new($"save @0x{Position:x}: {what}");

    /// <summary>
    /// <c>NLogic::Unique::Load</c> S 00538710 (<see cref="TaggedReader.UniqueId"/>).
    /// </summary>
    public EntityId Unique() => new(UniqueId());

    public MapPos Cell()
    {
        var c = PatternCursor();
        return new MapPos(c.X, c.Y);
    }

    public FinePos Fine()
    {
        var c = ElevationCursor();
        return new FinePos(c.X, c.Y);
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
        return registry.TryGetById(kind, id, out var e) ? e : throw Fail($"the {kind} with the property id {id:x8} is not in the registry");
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
        var inner = new SaveReader(Data, Position, n, Registry);
        Skip(n);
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

using System.Buffers.Binary;
using Sadk.Engine.Registry;
using Sadk.Formats.Binary;
using Sadk.Formats.Map;

namespace Sadk.Engine.Simulation;

/// <summary>
/// The stream a save is written into: the original's tagged-section form (<see cref="TaggedWriter"/>; save-format.md §2.2), in
/// which a bool is 4 bytes and a string Latin-1, with the records of the remake's simulation types in the original's form
/// (map-format.md §2.3): a unique id (<see cref="Unique(EntityId)"/>), a cell (<see cref="Cell"/>), a vertex
/// (<see cref="Fine"/>) and a property id (<see cref="Entry"/>).
/// </summary>
[ModApi]
public sealed class SaveWriter : TaggedWriter
{
    public SaveWriter(int capacity = 0x10000) : base(capacity) { }

    /// <summary>
    /// Where the records' tails go (<see cref="RecordTails"/>): set on the logic part's writer of a save; null keeps them inline.
    /// </summary>
    public RecordTails? Tails { get; init; }

    /// <summary>
    /// The version of the remake part the save is written for (<see cref="SaveGame.RemakeVersion"/>, 4 for the inline form of
    /// <c>World.SaveInlineForm</c>); 0 for a writer of no save (the state hash's records, the extension sections). A record whose
    /// remake fields changed writes an older save's form by it.
    /// </summary>
    public int RemakeVersion { get; init; }

    /// <summary>
    /// The writer of a record's tail: the remake's own fields of a record in the original's layout, under a kind and a key
    /// (<see cref="RecordTails"/>); this writer itself when it keeps no tails apart (the state hash, the extension sections).
    /// </summary>
    public SaveWriter Tail(string kind, long key) => Tails?.Writer(kind, key) ?? this;

    /// <summary>
    /// <c>NLogic::Unique::Store</c> S 005386e0 (<see cref="TaggedWriter.UniqueId"/>); none is <see cref="EntityId.None"/>.
    /// </summary>
    public void Unique(EntityId id) => UniqueId(id.Value);

    /// <summary>
    /// The same for a raw id (-1 none).
    /// </summary>
    public void Unique(long id) => UniqueId(id);

    /// <summary>
    /// A cell (<see cref="TaggedWriter.PatternCursor"/>).
    /// </summary>
    public void Cell(MapPos c) => PatternCursor(new Cell(c.X, c.Y));

    /// <summary>
    /// A vertex of the height grid (<see cref="TaggedWriter.ElevationCursor"/>).
    /// </summary>
    public void Fine(FinePos f) => ElevationCursor(new Cell(f.X, f.Y));

    /// <summary>
    /// A cell vector: u32 count, then each cell (<see cref="Cell"/>).
    /// </summary>
    public void Cells(IReadOnlyCollection<MapPos> cells)
    {
        Count(cells.Count);
        if (cells is IReadOnlyList<MapPos> list)                 // by index: an interface's enumerator is an allocation
            for (int i = 0; i < list.Count; i++) Cell(list[i]);
        else
            foreach (var c in cells) Cell(c);
    }

    /// <summary>
    /// The sentinel before a registry key in saves written before a mod's entries had ids (mods.md §6.4): such a save wrote
    /// this value and the entry's key after it; <see cref="SaveReader"/> still reads it, nothing writes it any more. No id has
    /// this value (<see cref="Entry"/> refuses one that does).
    /// </summary>
    public const int KeyedEntry = 0x7FFFFFFE;

    /// <summary>
    /// A registry entry as the original writes a definition: its i32 property id (the hex id the property script gave it,
    /// save-format.md §6), -1 for none. A mod's own entry is written the same way, with the id the registry gave it from its
    /// key (<see cref="RegistryEntry.Id"/>, mods.md §6.4; its top bit is set, so it is never <see cref="KeyedEntry"/>). Saves
    /// written before those ids existed carry <see cref="KeyedEntry"/> and the key instead, which <see cref="SaveReader"/>
    /// still reads.
    /// </summary>
    public void Entry(RegistryEntry? entry)
    {
        if (entry is null) { Int32(-1); return; }
        if (entry.Id == KeyedEntry) throw new InvalidOperationException($"{entry}: its id is the save's key sentinel");
        Int32(entry.Id);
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
        BinaryPrimitives.WriteUInt32LittleEndian(Rewrite(at, 4), (uint)(Length - at - 4));
    }
}

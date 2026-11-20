namespace Sadk.Engine.Simulation;

/// <summary>
/// The remake's own fields of records in the original's layout ("tails"), kept apart from those records so that the logic part
/// is the original's byte for byte (save-format.md §2.5; remake part v5). A record that keeps more than the original's
/// <c>Store</c> writes asks its writer for its tail (<see cref="SaveWriter.Tail"/>) under a kind and a key (the record's unique
/// id, a player's index) and writes the extra fields there; its load asks the reader (<see cref="SaveReader.Tail"/>) for the
/// same tail and reads them back in the same order. Repeated calls for one kind and key continue the same tail.
/// <para>
/// A writer without tails (the state hash's records, the extension sections) and a reader of a remake save from before v5 keep
/// the fields inline, where the remake wrote them before: <see cref="SaveWriter.Tail"/> and <see cref="SaveReader.Tail"/>
/// return the writer or reader itself. One of the original's saves has none (<see cref="SaveReader.Tail"/> returns null and
/// the record keeps the values its load constructor gives).
/// </para>
/// <para>
/// In the remake part the tails follow the extension sections: the count of kinds, per kind its name, the count of tails and
/// per tail the i64 key, the u32 length and the bytes, in the order they were first written.
/// </para>
/// <para>
/// A mod's record in the logic part (a component inside a building's record) uses the same calls for what the original's
/// record has not; the type itself is the save's bookkeeping.
/// </para>
/// </summary>
public sealed class RecordTails
{
    readonly List<(string Kind, List<(long Key, SaveWriter Writer)> Tails, Dictionary<long, SaveWriter> ByKey)> written = new();
    readonly Dictionary<(string, long), (byte[] Data, int Offset, int Length)> stored;
    readonly Dictionary<(string, long), SaveReader> taken = new();

    /// <summary>
    /// Empty tails for a save to write.
    /// </summary>
    public RecordTails() => stored = new();

    RecordTails(Dictionary<(string, long), (byte[] Data, int Offset, int Length)> stored) => this.stored = stored;

    /// <summary>
    /// The stored tails for one load, none of them read yet (a save can be loaded more than once).
    /// </summary>
    internal RecordTails ForLoad() => new(stored);

    /// <summary>
    /// The tail of a record to write into.
    /// </summary>
    internal SaveWriter Writer(string kind, long key)
    {
        var group = written.Find(g => g.Kind == kind);
        if (group.Kind is null)
        {
            group = (kind, new List<(long, SaveWriter)>(), new Dictionary<long, SaveWriter>());
            written.Add(group);
        }
        if (!group.ByKey.TryGetValue(key, out var w))
        {
            w = new SaveWriter(64);
            group.ByKey.Add(key, w);
            group.Tails.Add((key, w));
        }
        return w;
    }

    /// <summary>
    /// The tail of a record to read from, null when the save has none for it.
    /// </summary>
    internal SaveReader? Reader(string kind, long key, Registry.Registry? registry)
    {
        if (taken.TryGetValue((kind, key), out var r)) return r;
        if (!stored.TryGetValue((kind, key), out var at)) return null;
        r = new SaveReader(at.Data, at.Offset, at.Length, registry);
        taken.Add((kind, key), r);
        return r;
    }

    /// <summary>
    /// The number of tails written or stored.
    /// </summary>
    public int Count => written.Count > 0 ? written.Sum(g => g.Tails.Count) : stored.Count;

    /// <summary>
    /// Writes the tails in the remake part's form.
    /// </summary>
    internal void Write(SaveWriter w)
    {
        w.Count(written.Count);
        foreach (var (kind, tails, _) in written)
        {
            w.String(kind);
            w.Count(tails.Count);
            foreach (var (key, tail) in tails)
            {
                var bytes = tail.ToArray();
                w.Int64(key);
                w.Count(bytes.Length);
                w.Bytes(bytes);
            }
        }
    }

    /// <summary>
    /// Reads the tails of a remake part (<see cref="Write"/>'s form).
    /// </summary>
    internal static RecordTails Read(SaveReader r, byte[] data)
    {
        var tails = new RecordTails();
        for (int kinds = r.Count(8); kinds > 0; kinds--)
        {
            string kind = r.String();
            for (int n = r.Count(12); n > 0; n--)
            {
                long key = r.Int64();
                int length = r.Count();
                int at = r.Position;
                r.Bytes(length);
                if (!tails.stored.TryAdd((kind, key), (data, at, length))) throw r.Fail($"the tail {kind} {key} twice");
            }
        }
        return tails;
    }

    /// <summary>
    /// Refuses a load that left a stored tail unread or read one only in part (a record whose load does not match its save).
    /// </summary>
    internal void ExpectAllRead()
    {
        foreach (var key in stored.Keys)
        {
            if (!taken.TryGetValue(key, out var r)) throw new SaveFormatException($"the tail {key.Item1} {key.Item2} of the save was not read");
            r.ExpectEnd($"the tail {key.Item1} {key.Item2}");
        }
    }
}

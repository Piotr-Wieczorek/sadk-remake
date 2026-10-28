using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Sadk.Engine.Registry;

/// <summary>
/// The one registry of the game's content (architecture §3, mods.md §6.3-§6.5): entries by kind and key, filled in
/// the data stage, frozen afterwards and checksummed for multiplayer. It knows no content: kinds and entries come from
/// the mods, <c>base</c> first. A new mod set builds a new registry (mods.md §9.3).
/// </summary>
[ModApi]
public sealed partial class Registry
{
    readonly List<RegistryKind> kinds = new();
    readonly Dictionary<string, RegistryKind> kindByName = new(StringComparer.Ordinal);
    readonly DefWalker walker = new();
    readonly List<Diagnostic> warnings = new();

    public bool IsFrozen { get; private set; }

    /// <summary>
    /// The registry's walker of definitions (members, copies), for the engine's readers of definitions (the XML definitions).
    /// </summary>
    internal DefWalker Walker => walker;

    /// <summary>
    /// Hash over every simulation-relevant field of every entry (mods.md §6.5), lower-case hex SHA-256; valid after
    /// <c>Freeze</c>.
    /// </summary>
    public string Checksum { get; private set; } = "";

    /// <summary>
    /// Validation warnings of the freeze, one line per problem.
    /// </summary>
    public IReadOnlyList<Diagnostic> Warnings => warnings;

    /// <summary>
    /// The kinds in registration order.
    /// </summary>
    public IReadOnlyList<RegistryKind> Kinds => kinds;

    void ThrowIfFrozen(string what)
    {
        if (IsFrozen) throw new RegistryFrozenException(what);
    }

    // ---- kinds ----

    /// <summary>
    /// Registers a kind; its name must be new. <c>orderedByOriginalId</c>: the original iterates the table in signed id
    /// order, so the freeze keeps that order (mods.md §6.5 step 2).
    /// </summary>
    public RegistryKind DefineKind(string name, Type definitionType, string owner, bool orderedByOriginalId = false)
    {
        ThrowIfFrozen($"kind {name}");
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("a kind needs a name");
        if (!typeof(Def).IsAssignableFrom(definitionType)) throw new ArgumentException($"{definitionType.Name} is not a Def");
        if (kindByName.TryGetValue(name, out var existing))
            throw new RegistryException($"{owner}: kind '{name}' is already registered by {existing.Owner}");
        var kind = new RegistryKind(name, definitionType, owner, orderedByOriginalId);
        kinds.Add(kind);
        kindByName[name] = kind;
        return kind;
    }

    public RegistryKind DefineKind<T>(string name, string owner, bool orderedByOriginalId = false) where T : Def =>
        DefineKind(name, typeof(T), owner, orderedByOriginalId);

    public RegistryKind Kind(string name) =>
        kindByName.TryGetValue(name, out var k) ? k : throw new KeyNotFoundException($"no registry kind '{name}'");

    public bool TryGetKind(string name, out RegistryKind kind) => kindByName.TryGetValue(name, out kind!);

    /// <summary>
    /// The kinds whose definitions are <c>T</c>s, in registration order: where a typed reference made from a key looks.
    /// </summary>
    public IEnumerable<RegistryKind> KindsOf(Type definitionType) =>
        kinds.Where(k => definitionType.IsAssignableFrom(k.DefinitionType));

    // ---- entries ----

    /// <summary>
    /// Defines an entry. The key must be new in its kind, and so must the original id; <c>definition</c> must not belong to
    /// another entry. Entries keep the order they were defined in.
    /// </summary>
    public RegistryEntry Define(string kind, string key, Def definition, string owner, int? originalId = null)
    {
        ThrowIfFrozen($"{kind} '{key}'");
        var k = Kind(kind);
        if (string.IsNullOrEmpty(key)) throw new RegistryException($"{owner}: {kind}: an entry needs a key");
        if (!k.DefinitionType.IsInstanceOfType(definition))
            throw new RegistryException($"{owner}: {kind} '{key}': a {definition.GetType().Name} is not a {k.DefinitionType.Name}");
        if (definition.Entry is not null)
            throw new RegistryException($"{owner}: {kind} '{key}': the definition already belongs to {definition.Entry}");
        if (k.byKey.TryGetValue(key, out var clash))
            throw new RegistryException($"{owner}: {kind} '{key}' is already defined by {clash.Owner}");
        if (originalId is int id && k.byId.TryGetValue(id, out var idClash))
            throw new RegistryException($"{owner}: {kind} '{key}': id {(uint)id:x8} is already {idClash} of {idClash.Owner}");
        var entry = new RegistryEntry(k, key, originalId, owner, definition);
        definition.Entry = entry;
        k.entries.Add(entry);
        k.byKey[key] = entry;
        if (originalId is int i) k.byId[i] = entry;
        return entry;
    }

    public RegistryEntry Get(string kind, string key) =>
        TryGet(kind, key, out var e) ? e : throw new KeyNotFoundException($"no {kind} '{key}'");

    public T Get<T>(string kind, string key) where T : Def => Get(kind, key).As<T>();

    /// <summary>
    /// The definition of <paramref name="key"/> in the kinds whose definitions are <typeparamref name="T"/>s, looked up as a
    /// typed reference resolves a key (<see cref="KindsOf"/>, in registration order, the first kind holding the key):
    /// <c>registry.Get&lt;BuildingDef&gt;("woodcutter")</c>, <c>registry.Get&lt;TraitDef&gt;("mymod.brave")</c> for a mod's own
    /// kind. A <c>KeyNotFoundException</c> names the type and the key when none holds it.
    /// </summary>
    public T Get<T>(string key) where T : Def =>
        TryGet<T>(key, out var definition) ? definition : throw new KeyNotFoundException($"no {typeof(T).Name} '{key}'");

    /// <summary>
    /// <see cref="Get{T}(string)"/> without the exception: false when no kind of <typeparamref name="T"/>s holds the key.
    /// </summary>
    public bool TryGet<T>(string key, out T definition) where T : Def
    {
        foreach (var k in KindsOf(typeof(T)))
            if (k.byKey.TryGetValue(key, out var entry) && entry.Definition is T t)
            {
                definition = t;
                return true;
            }
        definition = null!;
        return false;
    }

    public bool TryGet(string kind, string key, out RegistryEntry entry)
    {
        entry = null!;
        return kindByName.TryGetValue(kind, out var k) && k.byKey.TryGetValue(key, out entry!);
    }

    /// <summary>
    /// The entry with this <see cref="RegistryEntry.Id"/>. Before the freeze only the entries defined with an original id
    /// are found.
    /// </summary>
    public bool TryGetById(string kind, int id, out RegistryEntry entry)
    {
        entry = null!;
        return kindByName.TryGetValue(kind, out var k) && k.byId.TryGetValue(id, out entry!);
    }

    public RegistryEntry GetById(string kind, int id) =>
        TryGetById(kind, id, out var e) ? e : throw new KeyNotFoundException($"no {kind} with id {(uint)id:x8}");

    /// <summary>
    /// The entries of a kind in definition order.
    /// </summary>
    public IReadOnlyList<RegistryEntry> Entries(string kind) => Kind(kind).entries;

    /// <summary>
    /// The entries of a kind in ascending <b>signed</b> <see cref="RegistryEntry.Id"/> order, as the original's
    /// <c>std::map&lt;int, T&gt;</c> iterates (properties-data.md §2.2, §8); a mod's entries take their place by the id the
    /// freeze gave them. Fixed at the freeze; before it, computed from the entries defined with an id.
    /// </summary>
    public IReadOnlyList<RegistryEntry> EntriesById(string kind)
    {
        var k = Kind(kind);
        return k.byIdOrder ?? k.byId.Values.OrderBy(e => e.Id).ToArray();
    }

    /// <summary>
    /// Gives an entry another key (the global naming of <c>base</c>'s entries, lua.md §3.3). References hold the entry, so
    /// they follow.
    /// </summary>
    public void Rename(RegistryEntry entry, string key)
    {
        ThrowIfFrozen($"{entry}");
        if (entry.Key == key) return;
        var k = entry.Kind;
        if (string.IsNullOrEmpty(key)) throw new RegistryException($"{entry.Owner}: {entry}: an entry needs a key");
        if (k.byKey.TryGetValue(key, out var clash))
            throw new RegistryException($"{entry.Owner}: {k.Name} '{key}' is already defined by {clash.Owner}");
        k.byKey.Remove(entry.Key);
        entry.Key = key;
        k.byKey[key] = entry;
    }

    /// <summary>
    /// Puts a new definition into an existing entry; the entry keeps its key, id and position (<c>pa_create</c> over an
    /// existing id, properties-data.md §3.1 item 2). References to the entry now see the new definition.
    /// </summary>
    public void Replace(RegistryEntry entry, Def definition)
    {
        ThrowIfFrozen($"{entry}");
        if (!entry.Kind.DefinitionType.IsInstanceOfType(definition))
            throw new RegistryException($"{entry.Owner}: {entry}: a {definition.GetType().Name} is not a {entry.Kind.DefinitionType.Name}");
        if (definition.Entry is not null && definition.Entry != entry)
            throw new RegistryException($"{entry.Owner}: {entry}: the definition already belongs to {definition.Entry}");
        entry.Definition.Entry = null;
        entry.Definition = definition;
        definition.Entry = entry;
    }

    // ---- freeze ----

    /// <summary>
    /// Ends the data stage (mods.md §6.5): gives the entries a mod defined without an original id their id (mods.md
    /// §6.4), resolves every pending reference, assigns the dense indices and the signed-id order, validates every definition, makes everything read-only and computes the checksum. Errors of a
    /// step are collected and thrown together as a <c>RegistryException</c>; the registry then stays unfrozen.
    /// </summary>
    public void Freeze()
    {
        ThrowIfFrozen("the registry");
        AssignIds();
        ResolveReferences();
        AssignIndices();
        Validate();
        foreach (var k in kinds)
            foreach (var e in k.entries) walker.Freeze(e.Definition);
        Checksum = ComputeChecksum();
        IsFrozen = true;
    }

    /// <summary>
    /// An entry without an original id gets the id its key hashes to (<see cref="IdFromKey"/>). The id is taken in its kind
    /// like an original one; a clash with another entry's id, or the original's "none" (−1), is an error naming both
    /// entries. Nothing is assigned unless every entry gets its id.
    /// </summary>
    void AssignIds()
    {
        var errors = new Diagnostics();
        var assigned = new List<(RegistryEntry Entry, int Id)>();
        foreach (var k in kinds)
        {
            var taken = new Dictionary<int, RegistryEntry>(k.byId);
            foreach (var e in k.entries)
            {
                if (e.OriginalId is not null) continue;
                int id = IdFromKey(e.Key);
                if (id == -1)
                    errors.Error(e.Owner, "its key hashes to the id ffffffff, the original's \"none\"; rename it", e.ToString());
                else if (taken.TryGetValue(id, out var clash))
                    errors.Error(e.Owner, $"its key hashes to the id {(uint)id:x8}, which is already {clash} of {clash.Owner}; rename one", e.ToString());
                else
                {
                    taken[id] = e;
                    assigned.Add((e, id));
                }
            }
        }
        if (errors.HasErrors) throw new RegistryException(errors);
        foreach (var (e, id) in assigned)
        {
            e.Id = id;
            e.Kind.byId[id] = e;
        }
    }

    /// <summary>
    /// The id of an entry a mod defines without an original id: its key hashed like a mod command's wire id
    /// (<see cref="Sadk.Engine.Simulation.CommandType.HashWireId"/>: FNV-1a over the UTF-8 bytes, top bit set), read as
    /// signed 32 bit (mods.md §6.4).
    /// </summary>
    public static int IdFromKey(string key) => unchecked((int)Sadk.Engine.Simulation.CommandType.HashWireId(key));

    void ResolveReferences()
    {
        var errors = new Diagnostics();
        foreach (var k in kinds)
            foreach (var e in k.entries)
                walker.ForEachRef(e.Definition, (r, path) =>
                {
                    if (r.IsResolved) return;
                    if (TryResolve(r, out var target)) r.Resolve(target);
                    else if (!r.AllowUnresolved)
                        errors.Error(e.Owner, $"unknown {DescribeTarget(r)}", $"{e} ({path})");
                });
        if (errors.HasErrors) throw new RegistryException(errors);
    }

    static string DescribeTarget(Ref r)
    {
        var what = r.Kinds.Count > 0 ? string.Join(" or ", r.Kinds) : r.TargetType?.Name ?? "entry";
        return r.Key is not null ? $"{what} '{r.Key}'" : $"{what} with id {(uint)(r.OriginalId ?? 0):x8}";
    }

    bool TryResolve(Ref r, out RegistryEntry entry)
    {
        var candidates = r.Kinds.Count > 0
            ? r.Kinds.Where(kindByName.ContainsKey).Select(n => kindByName[n])
            : r.TargetType is { } t ? KindsOf(t) : Enumerable.Empty<RegistryKind>();
        foreach (var k in candidates)
        {
            RegistryEntry? hit = null;
            if (r.Key is not null) k.byKey.TryGetValue(r.Key, out hit);
            else if (r.OriginalId is int id) k.byId.TryGetValue(id, out hit);
            if (hit is not null && (r.TargetType is null || r.TargetType.IsInstanceOfType(hit.Definition)))
            {
                entry = hit;
                return true;
            }
        }
        entry = null!;
        return false;
    }

    void AssignIndices()
    {
        foreach (var k in kinds)
        {
            for (int i = 0; i < k.entries.Count; i++) k.entries[i].Index = i;
            if (!k.OrderedByOriginalId) continue;
            k.byIdOrder = k.entries.OrderBy(e => e.Id).ToArray();
            for (int i = 0; i < k.byIdOrder.Length; i++) k.byIdOrder[i].IdIndex = i;
        }
    }

    void Validate()
    {
        warnings.Clear();
        var ctx = new ValidationContext(this);
        foreach (var k in kinds)
            foreach (var e in k.entries)
            {
                ctx.Entry = e;
                e.Definition.Validate(ctx);
            }
        warnings.AddRange(ctx.Reported.Warnings);
        if (ctx.Reported.HasErrors) throw new RegistryException(ctx.Reported.Errors.ToList());
    }

    /// <summary>
    /// Per entry: SHA-256 over kind, key, original id and the definition's canonical form. An id the freeze assigned is
    /// left out: it is a function of the key, which is in. In total: SHA-256 over the
    /// simulation kinds in ordinal name order, each with its entry count and its entries' hashes in definition order
    /// (definition order is the runtime index order, which the simulation sees).
    /// </summary>
    string ComputeChecksum()
    {
        using var total = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var k in kinds.Where(k => !k.IsPresentation).OrderBy(k => k.Name, StringComparer.Ordinal))
        {
            AppendString(total, k.Name);
            AppendInt(total, k.entries.Count);
            foreach (var e in k.entries)
            {
                using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                AppendString(h, k.Name);
                AppendString(h, e.Key);
                h.AppendData(new[] { e.OriginalId is null ? (byte)0 : (byte)1 });
                AppendInt(h, e.OriginalId ?? 0);
                walker.WriteCanonical(e.Definition, h);
                var bytes = h.GetHashAndReset();
                e.Checksum = Convert.ToHexString(bytes).ToLowerInvariant();
                total.AppendData(bytes);
            }
        }
        return Convert.ToHexString(total.GetHashAndReset()).ToLowerInvariant();
    }

    static void AppendInt(IncrementalHash h, int v)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(b, v);
        h.AppendData(b);
    }

    static void AppendString(IncrementalHash h, string s)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(s);
        AppendInt(h, bytes.Length);
        h.AppendData(bytes);
    }
}

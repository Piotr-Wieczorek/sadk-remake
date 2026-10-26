namespace Sadk.Engine.Registry;

/// <summary>
/// A reference from one definition to a registry entry (mods.md §6.5). It points at the entry itself when the entry
/// exists where the reference is made (a <c>properties.*</c> setter naming an earlier record); otherwise it is pending, by
/// key (a mod naming an entry) or by original id (a property script naming a record not created yet), and the freeze
/// resolves it. An unknown key or id stops the freeze with the mod and entry that named it, except for references
/// made with <c>AllowUnresolved</c> (raw values the definition interprets itself).
/// <para>
/// The original keeps plain ids and resolves them at use, with no not-found path (properties-data.md §2.2); "no record"
/// is -1 there and <c>null</c> here.
/// </para>
/// </summary>
[ModApi]
public class Ref
{
    readonly string[] kinds;

    protected Ref(string[] kinds, string? key, int? originalId, RegistryEntry? entry, bool allowUnresolved)
    {
        this.kinds = kinds;
        Key = key;
        OriginalId = originalId;
        Entry = entry;
        AllowUnresolved = allowUnresolved;
    }

    /// <summary>
    /// The kinds the target may be in, tried in this order; empty for a typed reference made from a key, whose kinds
    /// are those of its definition type.
    /// </summary>
    public IReadOnlyList<string> Kinds => kinds;

    /// <summary>
    /// The key a pending reference names.
    /// </summary>
    public string? Key { get; }

    /// <summary>
    /// The original id a pending reference names.
    /// </summary>
    public int? OriginalId { get; }

    /// <summary>
    /// The target; null while pending.
    /// </summary>
    public RegistryEntry? Entry { get; private set; }

    /// <summary>
    /// A reference whose value may name no entry: it stays pending and keeps its raw id (a type-0 spawn point's
    /// resource type, properties-data.md §2.6).
    /// </summary>
    public bool AllowUnresolved { get; }

    public bool IsResolved => Entry is not null;

    /// <summary>
    /// The target's definition; a pending reference has none.
    /// </summary>
    public Def Definition => Entry?.Definition ?? throw new InvalidOperationException($"unresolved reference {this}");

    /// <summary>
    /// The definition type a typed reference requires; null for an untyped one.
    /// </summary>
    public virtual Type? TargetType => null;

    internal void Resolve(RegistryEntry entry) => Entry = entry;

    public static Ref To(RegistryEntry entry) => new(new[] { entry.Kind.Name }, null, null, entry, false);

    public static Ref ByKey(string kind, string key) => new(new[] { kind }, key, null, null, false);

    /// <summary>
    /// A reference by original id to the first of <c>kinds</c> that has the id (a tagged reference: <c>producedSettler</c> is a
    /// good or an animal, properties-data.md §9).
    /// </summary>
    public static Ref ById(int originalId, params string[] kinds) => new(kinds, null, originalId, null, false);

    /// <summary>
    /// A reference by original id that may stay unresolved (<c>AllowUnresolved</c>).
    /// </summary>
    public static Ref Raw(int originalId, params string[] kinds) => new(kinds, null, originalId, null, true);

    /// <summary>
    /// The kind of the target as far as it is known: the entry's, else the only candidate kind.
    /// </summary>
    public string? TargetKind => Entry?.Kind.Name ?? (kinds.Length == 1 ? kinds[0] : null);

    /// <summary>
    /// Whether two references name the same target: the same entry, or (while pending) the same original id or key in
    /// a common kind. This is what the original's id comparison is (<c>GoodAmountList_AddAmount</c>, map keys); <c>Equals</c>
    /// stays reference identity, so a reference never changes its hash when it is resolved.
    /// </summary>
    public bool SameTarget(Ref? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (Entry is not null && other.Entry is not null) return ReferenceEquals(Entry, other.Entry);
        if (!KindsOverlap(other)) return false;
        int? a = Entry?.IdIfAssigned ?? OriginalId, b = other.Entry?.IdIfAssigned ?? other.OriginalId;
        if (a is not null && b is not null) return a == b;
        string? x = Entry?.Key ?? Key, y = other.Entry?.Key ?? other.Key;
        return x is not null && x == y;
    }

    bool KindsOverlap(Ref other)
    {
        var mine = Entry is not null ? new[] { Entry.Kind.Name } : kinds;
        var theirs = other.Entry is not null ? new[] { other.Entry.Kind.Name } : other.kinds;
        if (mine.Length == 0 || theirs.Length == 0)
        {
            var t = TargetType ?? other.TargetType;
            var e = Entry ?? other.Entry;
            return t is null || e is null || t.IsInstanceOfType(e.Definition);
        }
        return mine.Intersect(theirs).Any();
    }

    public override string ToString() =>
        Entry?.ToString()
        ?? $"{(kinds.Length == 0 ? TargetType?.Name ?? "?" : string.Join("|", kinds))}:{Key ?? (OriginalId is int id ? $"#{(uint)id:x8}" : "?")}";
}

/// <summary>
/// A reference to an entry whose definition is a <c>T</c>. A string converts to a pending reference by key, so mods can
/// write <c>building.Production.Worker = "good_brewerBav"</c>; the freeze looks the key up in the kinds whose definition
/// type is a <c>T</c>.
/// </summary>
[ModApi]
public sealed class Ref<T> : Ref where T : Def
{
    Ref(string[] kinds, string? key, int? originalId, RegistryEntry? entry) : base(kinds, key, originalId, entry, false) { }

    public override Type TargetType => typeof(T);

    public new T Definition => (T)base.Definition;

    public static new Ref<T> To(RegistryEntry entry)
    {
        if (entry.Definition is not T)
            throw new ArgumentException($"{entry} is not a {typeof(T).Name}");
        return new(new[] { entry.Kind.Name }, null, null, entry);
    }

    public static Ref<T> To(T definition) =>
        To(definition.Entry ?? throw new ArgumentException($"{definition.GetType().Name} is not in the registry"));

    public static Ref<T> ByKey(string key) => new(Array.Empty<string>(), key, null, null);

    public static new Ref<T> ByKey(string kind, string key) => new(new[] { kind }, key, null, null);

    public static Ref<T> ById(string kind, int originalId) => new(new[] { kind }, null, originalId, null);

    public static implicit operator Ref<T>(string key) => ByKey(key);
}

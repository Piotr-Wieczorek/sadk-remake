using System.Diagnostics.CodeAnalysis;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <summary>
/// Entities by id, for looking them up. The world's ids come from one counter that goes up by one
/// (<c>NLogic::Unique::AssignNew</c> S 005386c0, <see cref="UniqueIds"/>), so an id's value finds its entity in pages of an
/// array, <see cref="PageSize"/> slots each: a page is made when the first entity of its ids is put in and dropped when its
/// last one leaves. An id beyond the pages' range (the map editor's set-up ids from 2^62, <see cref="UniqueIds.ForSetUp{T}"/>)
/// goes to a hash table beside them, so every id works. It answers what a <c>Dictionary&lt;EntityId, T&gt;</c> answers
/// (no null entity is held), without hashing an id or comparing keys, and allocates nothing for a lookup.
/// <para>
/// Nothing that reaches a result walks it: <see cref="Values"/> goes through the pages by ascending id, then the table, for a
/// caller that sorts what it gets.
/// </para>
/// </summary>
public sealed class IdIndex<T> where T : class
{
    /// <summary>
    /// The slots of a page (8 KB of references).
    /// </summary>
    public const int PageSize = 1 << PageBits;

    const int PageBits = 10, PageMask = PageSize - 1;

    // the ids the pages cover, 0 up to here: a range of the index, not a bound of the ids (the others go to the table)
    const long PagedEnd = 1L << 31;

    T?[]?[] pages = Array.Empty<T?[]?>();
    int[] filled = Array.Empty<int>();
    readonly Dictionary<EntityId, T> beyond = new();

    /// <summary>
    /// The entities held.
    /// </summary>
    public int Count { get; private set; }

    /// <summary>
    /// The entity of the id, if one is held.
    /// </summary>
    public bool TryGetValue(EntityId id, [MaybeNullWhen(false)] out T entity)
    {
        long v = id.Value;
        if ((ulong)v < PagedEnd)
        {
            int p = (int)(v >> PageBits);
            var all = pages;
            if ((uint)p < (uint)all.Length && all[p] is { } page && page[(int)v & PageMask] is { } held)
            {
                entity = held;
                return true;
            }
            entity = null;
            return false;
        }
        return beyond.TryGetValue(id, out entity);
    }

    /// <summary>
    /// The entity of the id, or null.
    /// </summary>
    public T? GetValueOrDefault(EntityId id) => TryGetValue(id, out var entity) ? entity : null;

    /// <summary>
    /// Whether an entity of the id is held.
    /// </summary>
    public bool ContainsKey(EntityId id) => TryGetValue(id, out _);

    /// <summary>
    /// Puts an entity in under an id, in place of the one that had it.
    /// </summary>
    public T this[EntityId id]
    {
        set => Put(id, value, replace: true);
    }

    /// <summary>
    /// Puts an entity in under an id that has none; false when the id has one.
    /// </summary>
    public bool TryAdd(EntityId id, T entity) => Put(id, entity, replace: false);

    bool Put(EntityId id, T entity, bool replace)
    {
        ArgumentNullException.ThrowIfNull(entity);
        long v = id.Value;
        if ((ulong)v >= PagedEnd)
        {
            if (beyond.TryAdd(id, entity))
            {
                Count++;
                return true;
            }
            if (!replace) return false;
            beyond[id] = entity;
            return true;
        }
        int p = (int)(v >> PageBits);
        if (p >= pages.Length)
        {
            int length = Math.Max(p + 1, pages.Length * 2);
            Array.Resize(ref pages, length);
            Array.Resize(ref filled, length);
        }
        var page = pages[p] ??= new T?[PageSize];
        ref var slot = ref page[(int)v & PageMask];
        if (slot is not null)
        {
            if (!replace) return false;
            slot = entity;
            return true;
        }
        slot = entity;
        filled[p]++;
        Count++;
        return true;
    }

    /// <summary>
    /// Takes the id's entity out; false when none is held.
    /// </summary>
    public bool Remove(EntityId id) => Remove(id, out _);

    /// <summary>
    /// Takes the id's entity out and gives it; false when none is held.
    /// </summary>
    public bool Remove(EntityId id, [MaybeNullWhen(false)] out T entity)
    {
        long v = id.Value;
        if ((ulong)v >= PagedEnd)
        {
            if (!beyond.Remove(id, out entity)) return false;
            Count--;
            return true;
        }
        int p = (int)(v >> PageBits);
        if ((uint)p >= (uint)pages.Length || pages[p] is not { } page || page[(int)v & PageMask] is not { } held)
        {
            entity = null;
            return false;
        }
        page[(int)v & PageMask] = null;
        entity = held;
        Count--;
        if (--filled[p] == 0) pages[p] = null;
        return true;
    }

    /// <summary>
    /// Takes every entity out.
    /// </summary>
    public void Clear()
    {
        pages = Array.Empty<T?[]?>();
        filled = Array.Empty<int>();
        beyond.Clear();
        Count = 0;
    }

    /// <summary>
    /// The entities: the pages' by ascending id, then the others; for a caller that sorts them (no order of it reaches a result).
    /// </summary>
    public IEnumerable<T> Values
    {
        get
        {
            foreach (var page in pages)
            {
                if (page is null) continue;
                foreach (var entity in page)
                    if (entity is not null) yield return entity;
            }
            foreach (var entity in beyond.Values) yield return entity;
        }
    }
}

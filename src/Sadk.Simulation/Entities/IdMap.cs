using System.Diagnostics.CodeAnalysis;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <summary>
/// Entities by id, as the original's id maps hold them: walked by ascending id, and looked up through an index beside the
/// tree (<see cref="IdIndex{T}"/>: the id's value finds the entity), because a tick looks ids up far more often than it adds,
/// removes or walks them. The index is never walked, so no order depends on it.
/// </summary>
public sealed class IdMap<T> where T : class
{
    // the ids ascending and their entities at the same index: walked without an enumerator object (a sorted tree's enumerator
    // allocates its stack at every walk), added at the end as ids grow, inserted by a binary search otherwise
    readonly List<EntityId> ids = new();
    readonly List<T> values = new();
    readonly IdIndex<T> table = new();

    public int Count => table.Count;

    /// <summary>
    /// The ids, ascending.
    /// </summary>
    public Ordered<EntityId> Keys => new(ids);

    /// <summary>
    /// The entities by ascending id.
    /// </summary>
    public Ordered<T> Values => new(values);

    /// <summary>
    /// Puts an entity in under an id, in place of the one that had it.
    /// </summary>
    public T this[EntityId id]
    {
        set
        {
            table[id] = value;
            int i = ids.BinarySearch(id);
            if (i >= 0) values[i] = value;
            else Insert(~i, id, value);
        }
    }

    public bool ContainsKey(EntityId id) => table.ContainsKey(id);

    public bool TryGetValue(EntityId id, [MaybeNullWhen(false)] out T entity) => table.TryGetValue(id, out entity);

    public T? GetValueOrDefault(EntityId id) => table.GetValueOrDefault(id);

    public bool TryAdd(EntityId id, T entity)
    {
        if (!table.TryAdd(id, entity)) return false;
        Insert(ids.Count > 0 && ids[^1].CompareTo(id) < 0 ? ids.Count : ~ids.BinarySearch(id), id, entity);
        return true;
    }

    public bool Remove(EntityId id) => Remove(id, out _);

    public bool Remove(EntityId id, [MaybeNullWhen(false)] out T entity)
    {
        if (!table.Remove(id, out entity)) return false;
        int i = ids.BinarySearch(id);
        ids.RemoveAt(i);
        values.RemoveAt(i);
        return true;
    }

    public void Clear()
    {
        ids.Clear();
        values.Clear();
        table.Clear();
    }

    void Insert(int at, EntityId id, T entity)
    {
        ids.Insert(at, id);
        values.Insert(at, entity);
    }

    /// <summary>
    /// The ids or entities in ascending id order: <c>foreach</c> takes the list's struct enumerator (no garbage); changing the map
    /// while walking it throws, as a sorted dictionary's walk does.
    /// </summary>
    public readonly struct Ordered<TItem>(List<TItem> list) : IReadOnlyList<TItem>
    {
        public int Count => list.Count;

        public TItem this[int index] => list[index];

        public List<TItem>.Enumerator GetEnumerator() => list.GetEnumerator();

        IEnumerator<TItem> IEnumerable<TItem>.GetEnumerator() => list.GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => list.GetEnumerator();
    }
}

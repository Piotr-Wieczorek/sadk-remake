using System.Diagnostics.CodeAnalysis;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <summary>
/// Entities by id, as the original's id maps hold them: walked by ascending id, and looked up through a hash table beside the
/// tree, because a tick looks ids up far more often than it adds, removes or walks them. The table is never walked, so no order
/// depends on it.
/// </summary>
public sealed class IdMap<T> where T : class
{
    readonly SortedDictionary<EntityId, T> sorted = new();
    readonly Dictionary<EntityId, T> table = new();

    public int Count => table.Count;

    /// <summary>
    /// The ids, ascending.
    /// </summary>
    public SortedDictionary<EntityId, T>.KeyCollection Keys => sorted.Keys;

    /// <summary>
    /// The entities by ascending id.
    /// </summary>
    public SortedDictionary<EntityId, T>.ValueCollection Values => sorted.Values;

    /// <summary>
    /// Puts an entity in under an id, in place of the one that had it.
    /// </summary>
    public T this[EntityId id]
    {
        set => sorted[id] = table[id] = value;
    }

    public bool ContainsKey(EntityId id) => table.ContainsKey(id);

    public bool TryGetValue(EntityId id, [MaybeNullWhen(false)] out T entity) => table.TryGetValue(id, out entity);

    public T? GetValueOrDefault(EntityId id) => table.GetValueOrDefault(id);

    public bool TryAdd(EntityId id, T entity)
    {
        if (!table.TryAdd(id, entity)) return false;
        sorted.Add(id, entity);
        return true;
    }

    public bool Remove(EntityId id) => Remove(id, out _);

    public bool Remove(EntityId id, [MaybeNullWhen(false)] out T entity)
    {
        if (!table.Remove(id, out entity)) return false;
        sorted.Remove(id);
        return true;
    }

    public void Clear()
    {
        sorted.Clear();
        table.Clear();
    }
}

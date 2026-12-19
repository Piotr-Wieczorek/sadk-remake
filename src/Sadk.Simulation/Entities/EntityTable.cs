using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <summary>
/// The entities of a kind by ascending id, as the original's id maps hold them, found by their cell too: an
/// <see cref="IEntityProvider.Query"/> over a few cells looks at those cells alone, not at every entity of the map (the map
/// editor asks around every object it puts down, so on a large map the walk over all of them grew with the square of their
/// number). The cells are only looked up, never walked, so no order depends on them. An entity's cell changes through
/// <see cref="Move"/> alone while the table holds it.
/// </summary>
sealed class EntityTable<T> where T : MapEntity
{
    readonly IdMap<T> byId = new();
    // a cell's list is kept when it empties: animals come back to the cells they walk over
    readonly Dictionary<MapPos, List<T>> byCell = new();

    public int Count => byId.Count;

    /// <summary>
    /// The ids, ascending.
    /// </summary>
    public IdMap<T>.Ordered<EntityId> Keys => byId.Keys;

    /// <summary>
    /// The entities by ascending id.
    /// </summary>
    public IdMap<T>.Ordered<T> Values => byId.Values;

    public bool ContainsKey(EntityId id) => byId.ContainsKey(id);

    public bool TryGetValue(EntityId id, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T entity) => byId.TryGetValue(id, out entity);

    public T? GetValueOrDefault(EntityId id) => byId.GetValueOrDefault(id);

    /// <summary>
    /// Puts an entity in under its id, in place of the one that had it.
    /// </summary>
    public void Put(T entity)
    {
        Remove(entity.Id);
        byId[entity.Id] = entity;
        At(entity.Cell).Add(entity);
    }

    public bool Remove(EntityId id)
    {
        if (!byId.Remove(id, out var entity)) return false;
        byCell[entity.Cell].Remove(entity);
        return true;
    }

    /// <summary>
    /// An entity's cell changed; also for one the table does not hold (yet).
    /// </summary>
    public void Move(T entity, MapPos to)
    {
        if (entity.Cell == to) return;
        bool held = byId.TryGetValue(entity.Id, out var e) && ReferenceEquals(e, entity);
        if (held) byCell[entity.Cell].Remove(entity);
        entity.Cell = to;
        if (held) At(to).Add(entity);
    }

    /// <summary>
    /// The entities whose cell lies in a rectangle, in no order (<c>World.Query</c> sorts).
    /// </summary>
    public void Query(GridRect cells, ICollection<EntityId> into)
    {
        // the rectangle's size in 64 bits: GridRect.Width overflows for a rectangle over every cell (the read model's and the tests'
        // whole-world queries), which walked 2^64 cells
        if (cells.IsEmpty) return;
        long width = (long)cells.X1 - cells.X0 + 1, height = (long)cells.Y1 - cells.Y0 + 1;
        if (width >= byId.Count || height >= byId.Count || width * height >= byId.Count)
        {
            foreach (var e in byId.Values)
                if (cells.Contains(e.Cell)) into.Add(e.Id);
            return;
        }
        for (int y = cells.Y0; y <= cells.Y1; y++)
            for (int x = cells.X0; x <= cells.X1; x++)
                if (byCell.TryGetValue(new MapPos(x, y), out var here))
                    foreach (var e in here) into.Add(e.Id);
    }

    List<T> At(MapPos cell)
    {
        if (!byCell.TryGetValue(cell, out var list)) byCell[cell] = list = new();
        return list;
    }
}

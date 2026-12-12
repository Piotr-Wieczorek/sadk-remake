using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Entities;

/// <summary>
/// How the map's stored objects enter the world: their ids as stored, their types from the registry, and the original's
/// behaviour where a map is inconsistent, with a warning of the build each.
/// <list type="bullet">
/// <item><description>An id stored twice in one class: the later object replaces the earlier one, as the original's id-keyed
/// containers do on load (<c>map[id] = object</c>, S 00540fd0, S 00544ef0). The original keeps both deposits in its deposit
/// vector and both spawn points in its spawn vector; the remake keeps one entity per id, the later in the earlier's
/// place.</description></item>
/// <item><description>A stored id not below the unique id counter (user maps with random spawn ids, map-format.md §7 X5):
/// kept; a later new object may take the same number.</description></item>
/// <item><description>A type the registry lacks: the object is left out ([deviation: crash] S 00540fd0, S 00544ef0: the original
/// would dereference a missing property).</description></item>
/// </list>
/// </summary>
static class StoredIds
{
    public static EntityId Of(long? stored) => stored is { } id ? new EntityId(id) : EntityId.None;

    public static MapPos Of(Cell c) => new(c.X, c.Y);

    public static FinePos Fine(Cell c) => new(c.X, c.Y);

    /// <summary>
    /// The registry entry of a stored type id, or null with a warning.
    /// </summary>
    public static RegistryEntry? Type(WorldBuild build, string kind, int id, string what)
    {
        if (build.Registry.TryGetById(kind, id, out var e)) return e;
        build.Warn($"{what}: the type {(uint)id:x8} is not in the registry ({kind}); left out");
        return null;
    }

    /// <summary>
    /// Puts an entity into an id-keyed table; a duplicate replaces the earlier one with a warning and returns it.
    /// </summary>
    public static T? Put<T>(WorldBuild build, SortedDictionary<EntityId, T> table, T entity, string what) where T : MapEntity
    {
        var earlier = Replaced(build, table.GetValueOrDefault(entity.Id), entity, what);
        table[entity.Id] = entity;
        return earlier;
    }

    /// <inheritdoc cref="Put{T}(WorldBuild, SortedDictionary{EntityId, T}, T, string)"/>
    public static T? Put<T>(WorldBuild build, EntityTable<T> table, T entity, string what) where T : MapEntity
    {
        var earlier = Replaced(build, table.GetValueOrDefault(entity.Id), entity, what);
        table.Put(entity);
        return earlier;
    }

    static T? Replaced<T>(WorldBuild build, T? earlier, T entity, string what) where T : MapEntity
    {
        if (!entity.Id.IsValid) build.Warn($"{what} {entity} has no valid id");
        if (earlier is not null)
            build.Warn($"{what}: the id {entity.Id} is stored twice; the later object replaces the earlier ({earlier})");
        return earlier;
    }

    /// <summary>
    /// Warns once for the stored ids of a class that the unique id counter has not passed.
    /// </summary>
    public static void CheckCounter(WorldBuild build, IEnumerable<EntityId> ids, string what)
    {
        ulong next = build.World.Ids.Next;
        var ahead = ids.Where(id => id.IsValid && (ulong)id.Value >= next).ToList();
        if (ahead.Count == 0) return;
        build.Warn($"{ahead.Count} stored {what} ids are not below the unique id counter {next} (the highest is {ahead.Max()}): " +
                   "a new object may take the same number");
    }
}

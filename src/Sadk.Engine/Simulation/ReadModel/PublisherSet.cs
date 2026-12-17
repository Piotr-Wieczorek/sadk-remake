using System.Collections.Concurrent;

namespace Sadk.Engine.Simulation.ReadModel;

/// <summary>
/// The publishers of one world (docs/remake/sim-boundary.md §4.4): one instance of each publisher type of the catalog
/// (<see cref="SimulationCatalog.Publishers"/>), split into system and entity views, and the entity kinds they publish. Made per
/// world, dropped with it.
/// </summary>
[ModApi]
public sealed class PublisherSet
{
    readonly ConcurrentDictionary<Type, int[]> entityIndexes = new();

    public PublisherSet(IEnumerable<ViewPublisher> publishers)
    {
        var all = publishers.ToList();
        Systems = all.Where(p => p.Kinds.Count == 0).ToArray();
        Entities = all.Where(p => p.Kinds.Count > 0).ToArray();
        Kinds = Entities.SelectMany(p => p.Kinds).Distinct().ToArray();
        foreach (var group in Systems.GroupBy(p => p.View).Where(g => g.Count() > 1))
            throw new ArgumentException($"two publishers of the system view {group.Key.Name}: {string.Join(", ", group)}", nameof(publishers));
    }

    /// <summary>
    /// The publishers of a catalog's types, one instance each.
    /// </summary>
    public static PublisherSet Of(SimulationCatalog catalog) =>
        new(catalog.Publishers.Select(t => (ViewPublisher)Activator.CreateInstance(t)!));

    /// <summary>
    /// The system views' publishers.
    /// </summary>
    public IReadOnlyList<ViewPublisher> Systems { get; }

    /// <summary>
    /// The entity views' publishers.
    /// </summary>
    public IReadOnlyList<ViewPublisher> Entities { get; }

    /// <summary>
    /// The entity kinds some entity publisher names.
    /// </summary>
    public IReadOnlyList<EntityKind> Kinds { get; }

    /// <summary>
    /// The indexes into <see cref="Entities"/> of the publishers whose snapshots are a <paramref name="view"/>.
    /// </summary>
    internal int[] EntityIndexesOf(Type view) => entityIndexes.GetOrAdd(view, static (v, all) =>
        Enumerable.Range(0, all.Count).Where(i => v.IsAssignableFrom(all[i].Snapshot)).ToArray(), Entities);
}

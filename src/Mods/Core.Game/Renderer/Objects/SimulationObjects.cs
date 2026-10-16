using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Objects;

/// <summary>
/// Where the map objects layer takes its objects from (<see cref="MapData.Objects"/>): the requests that exist now, in the
/// order they appeared, and the changes as they happen. Without a source the layer reads the map's own lists (the map
/// view).
/// </summary>
public interface IMapObjectSource
{
    /// <summary>
    /// The objects in the order they appeared (the order of their draws).
    /// </summary>
    IEnumerable<PlacementRequest> Current { get; }

    /// <summary>
    /// An object appeared.
    /// </summary>
    event Action<PlacementRequest>? Added;

    /// <summary>
    /// An object went away.
    /// </summary>
    event Action<ObjectId>? Removed;
}

/// <summary>
/// The map objects of a running world, from its events (docs/remake/sim-boundary.md §5; renderer.md §4.1): every
/// <see cref="EntityAdded"/> of a kind the map objects layer draws becomes a placement request keyed by the entity's id (a
/// sea route two, one buoy at each end of a route with both harbours), every <see cref="EntityRemoved"/> takes them away.
/// The world's build publishes its objects in the original's post-load order, so the draws are the map view's. Which kinds
/// are map objects is the table <see cref="Kinds"/>; animals are characters and come with the GPU skinning.
/// </summary>
public sealed class SimulationObjects : IMapObjectSource
{
    readonly LinkedList<PlacementRequest> order = new();
    readonly Dictionary<EntityId, List<LinkedListNode<PlacementRequest>>> byEntity = new();
    int added;

    /// <summary>
    /// The entity kinds drawn as map objects, with the map list that decides how their element is found.
    /// </summary>
    public static IReadOnlyDictionary<EntityKind, MapObjectList> Kinds { get; } = new Dictionary<EntityKind, MapObjectList>
    {
        [EntityKind.ShipRoute] = MapObjectList.Route,
        [EntityKind.Harbour] = MapObjectList.Harbor,
        [EntityKind.Deposit] = MapObjectList.Deposit,
        [EntityKind.Doodad] = MapObjectList.Doodad,
        [EntityKind.SpawnPoint] = MapObjectList.Spawn,
        [EntityKind.Flag] = MapObjectList.Flag,
    };

    public IEnumerable<PlacementRequest> Current => order;

    public int Count => order.Count;

    public event Action<PlacementRequest>? Added;
    public event Action<ObjectId>? Removed;

    /// <summary>
    /// Applies one event of a published tick record; other events are left alone.
    /// </summary>
    public void Apply(SimEvent e)
    {
        if (e is EntityAdded a) Add(a);
        else if (e is EntityRemoved r) Remove(r.Id);
    }

    void Add(EntityAdded e)
    {
        if (!Kinds.TryGetValue(e.Kind, out var list)) return;
        Remove(e.Id);
        var nodes = new List<LinkedListNode<PlacementRequest>>();
        int index = added++;
        int type = e.Type?.OriginalId ?? -1;
        string what = $"{e.Kind} {e.Id}";
        if (e is ShipRouteAdded route)
        {
            if (route.Path.Count == 0) return;
            nodes.Add(order.AddLast(Request(new ObjectId(e.Id.Value), list, index, type, route.Path[0].SampleVertex, what)));
            if (route.Linked) nodes.Add(order.AddLast(Request(new ObjectId(e.Id.Value, 1), list, index, type, route.Path[^1].SampleVertex, what)));
        }
        else nodes.Add(order.AddLast(Request(new ObjectId(e.Id.Value), list, index, type, e.FinePos, what)));
        byEntity[e.Id] = nodes;
        foreach (var n in nodes) Added?.Invoke(n.Value);
    }

    static PlacementRequest Request(ObjectId id, MapObjectList list, int index, int type, FinePos at, string what) =>
        new(id, list, index, type, at.X, at.Y, what);

    void Remove(EntityId id)
    {
        if (!byEntity.Remove(id, out var nodes)) return;
        foreach (var n in nodes)
        {
            order.Remove(n);
            Removed?.Invoke(n.Value.Id);
        }
    }
}

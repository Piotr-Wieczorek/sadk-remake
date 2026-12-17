using Core.Game.Map;
using Core.Game.Navy;
using Godot;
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

    /// <summary>
    /// The map gave an object another direction (<see cref="PlacementRequest.Direction"/>), or none any more. A source whose objects
    /// never turn needs no event.
    /// </summary>
    event Action<ObjectId, int?>? Turned { add { } remove { } }

    /// <summary>
    /// The colour of an owner (<see cref="PlacementRequest.Owner"/>): the player's colour; white without players.
    /// </summary>
    Color ColourOf(int owner) => Colors.White;
}

/// <summary>
/// The map objects of a running world, from its events (docs/remake/sim-boundary.md §5; renderer.md §4.1): every
/// <see cref="EntityAdded"/> of a kind the map objects layer draws becomes a placement request keyed by the entity's id (a
/// sea route two, one buoy at each end of a route with both harbours), every <see cref="EntityRemoved"/> takes them away.
/// The world's build publishes its objects in the original's post-load order, so the draws are the map view's. Which kinds
/// are map objects is the table <see cref="Kinds"/>; animals are characters and come with the GPU skinning. A flag carries its
/// owner, tinted with the player's colour (<see cref="Colours"/>), and is drawn as the harbour flag while it serves a harbour:
/// from the <see cref="HarbourLinked"/> that names it, in the record that adds it (a flag gets its harbour in the tick that
/// places it, <see cref="Note"/>) or an earlier one, until the harbour's next <see cref="HarbourLinked"/>; a loaded world
/// announces its linked harbours again. Nothing here reads the world.
/// </summary>
public sealed class SimulationObjects : IMapObjectSource
{
    readonly LinkedList<PlacementRequest> order = new();
    readonly Dictionary<EntityId, List<LinkedListNode<PlacementRequest>>> byEntity = new();
    int added;

    /// <summary>
    /// The players' colours (white for an owner while none are known).
    /// </summary>
    public PlayerColours? Colours { get; set; }

    // the flags the records said serve a harbour (HarbourLinked), and each linked harbour's flag: a flag stays one while its
    // harbour's link stands, also when it is taken away and announced again (an edit undone, a look that changed)
    readonly HashSet<EntityId> harbourFlags = new();
    readonly Dictionary<EntityId, EntityId> flagOfHarbour = new();

    /// <summary>
    /// Before a record's events are applied: the flags its <see cref="HarbourLinked"/> events name serve a harbour, so a flag
    /// the same record adds is made as the harbour flag at once, by one placement request as the original makes it (a flag is
    /// linked after its "added" event, in the same tick).
    /// </summary>
    public void Note(ReadOnlySpan<SimEvent> events)
    {
        foreach (var e in events)
            if (e is HarbourLinked { Flag.IsValid: true } linked) harbourFlags.Add(linked.Flag);
    }

    public Color ColourOf(int owner) => Colours?.Of(owner) ?? Colors.White;

    /// <summary>
    /// The entity kinds drawn as map objects, with the map list that decides how their element is found. A chest's type is
    /// the doodad it shows (the closed or the open chest of the game config, as the original's <c>OnChestCreated</c> S 006819e0
    /// and <c>OnChestOpened</c> S 00680c80 pick it); its opening re-adds it with the open one.
    /// </summary>
    public static IReadOnlyDictionary<EntityKind, MapObjectList> Kinds { get; } = new Dictionary<EntityKind, MapObjectList>
    {
        [EntityKind.ShipRoute] = MapObjectList.Route,
        [EntityKind.Harbour] = MapObjectList.Harbor,
        [EntityKind.Deposit] = MapObjectList.Deposit,
        [EntityKind.Doodad] = MapObjectList.Doodad,
        [EntityKind.SpawnPoint] = MapObjectList.Spawn,
        [EntityKind.Flag] = MapObjectList.Flag,
        [EntityKind.Chest] = MapObjectList.Doodad,
    };

    public IEnumerable<PlacementRequest> Current => order;

    public int Count => order.Count;

    public event Action<PlacementRequest>? Added;
    public event Action<ObjectId>? Removed;
    public event Action<ObjectId, int?>? Turned;

    /// <summary>
    /// Applies one event of a published tick record; other events are left alone.
    /// </summary>
    public void Apply(SimEvent e)
    {
        if (e is EntityAdded a) Add(a);
        else if (e is EntityRemoved r) Remove(r.Id);
        else if (e is HarbourLinked linked) Link(linked);
        else if (e is EntityTurned t) Turn(t);
        else if (e is PlayerAdded p) Colours?.Apply(p);
    }

    // a harbour got its flag (known since Note) or lost it: the flag it had serves no harbour any more
    void Link(HarbourLinked e)
    {
        if (flagOfHarbour.Remove(e.Harbour, out var before) && before != e.Flag) harbourFlags.Remove(before);
        if (!e.Flag.IsValid) return;
        flagOfHarbour[e.Harbour] = e.Flag;
        harbourFlags.Add(e.Flag);
    }

    void Turn(EntityTurned e)
    {
        if (!byEntity.TryGetValue(e.Id, out var nodes)) return;
        foreach (var n in nodes)
        {
            n.Value = n.Value with { Direction = e.Direction };
            Turned?.Invoke(n.Value.Id, e.Direction);
        }
    }

    void Add(EntityAdded e)
    {
        if (!Kinds.TryGetValue(e.Kind, out var list)) return;
        Remove(e.Id);
        if (list == MapObjectList.Flag && harbourFlags.Contains(e.Id)) list = MapObjectList.HarborFlag;
        var nodes = new List<LinkedListNode<PlacementRequest>>();
        int index = added++;
        int type = e.Type?.Id ?? -1;
        string what = $"{e.Kind} {e.Id}";
        if (e is ShipRouteAdded route)
        {
            if (route.Path.Count == 0) return;
            nodes.Add(order.AddLast(Request(new ObjectId(e.Id.Value), list, index, type, route.Path[0].SampleVertex, what)));
            if (route.Linked) nodes.Add(order.AddLast(Request(new ObjectId(e.Id.Value, 1), list, index, type, route.Path[^1].SampleVertex, what)));
        }
        // only the flag handler passes the owner's colour to its object (S 00682ca0); the other handlers pass none
        else nodes.Add(order.AddLast(Request(new ObjectId(e.Id.Value), list, index, type, e.FinePos, what)
            with { Owner = list is MapObjectList.Flag or MapObjectList.HarborFlag ? e.Owner : -1, Direction = e.Direction }));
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

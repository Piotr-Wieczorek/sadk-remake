using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Streets;

/// <summary>
/// The street layer's source in a match: the world's street events of the published tick records, in order
/// (<see cref="StreetAdded"/>, <see cref="EntityRemoved"/> of a street, <see cref="StreetUpgraded"/>, <see cref="MapChanged"/>
/// of the heights), and the buildings' door paths (<see cref="BuildingAdded"/>, <see cref="EntityRemoved"/> of a building,
/// and the building's entrance flag read from the world once it has one, <see cref="Settle"/>), and the sea routes
/// (<see cref="ShipRouteAdded"/>, <see cref="EntityRemoved"/> of a ship route). It keeps the streets, door paths and sea
/// routes it has seen, so a layer that connects later gets them all.
/// </summary>
public sealed class SimulationStreets : IStreetSource
{
    readonly Dictionary<long, StreetSpawn> current = new();
    readonly List<long> order = new();
    // the buildings still without a door path (their anchor and owner) and the door paths made, in order
    readonly Dictionary<long, (int Owner, MapPos Anchor)> pendingDoors = new();
    readonly Dictionary<long, DoorPathSpawn> doors = new();
    readonly List<long> doorOrder = new();
    readonly Dictionary<long, SeaRouteSpawn> seaRoutes = new();
    readonly List<long> seaRouteOrder = new();
    IStreetSink? sink;

    public int Count => current.Count;

    /// <summary>
    /// The door paths known now.
    /// </summary>
    public int DoorPathCount => doors.Count;

    /// <summary>
    /// The sea routes known now.
    /// </summary>
    public int SeaRouteCount => seaRoutes.Count;

    /// <summary>
    /// Applies one event of a published tick record; other events are left alone.
    /// </summary>
    public void Apply(SimEvent e)
    {
        switch (e)
        {
            case StreetAdded a:
            {
                var spawn = new StreetSpawn(a.Id.Value, a.Owner, a.Path, a.StreetType);
                if (!current.ContainsKey(a.Id.Value)) order.Add(a.Id.Value);
                current[a.Id.Value] = spawn;
                sink?.Add(spawn);
                break;
            }
            case EntityRemoved r when r.Kind == EntityKind.Street:
                if (current.Remove(r.Id.Value)) order.Remove(r.Id.Value);
                sink?.Remove(r.Id.Value);
                break;
            case StreetUpgraded u when current.TryGetValue(u.Street.Value, out var s):
                current[u.Street.Value] = s with { Type = StreetType.Upgraded };
                sink?.Upgrade(u.Street.Value);
                break;
            case ShipRouteAdded sr:
            {
                var spawn = new SeaRouteSpawn(sr.Id.Value, sr.Path);
                if (!seaRoutes.ContainsKey(sr.Id.Value)) seaRouteOrder.Add(sr.Id.Value);
                seaRoutes[sr.Id.Value] = spawn;
                sink?.AddSeaRoute(spawn);
                break;
            }
            case EntityRemoved r when r.Kind == EntityKind.ShipRoute:
                if (seaRoutes.Remove(r.Id.Value)) seaRouteOrder.Remove(r.Id.Value);
                sink?.RemoveSeaRoute(r.Id.Value);
                break;
            case MapChanged m when m.Layer == MapLayer.Heights:
                sink?.HeightsChanged(m.Rect);
                break;
            // a render building is made for every building, sites included (BuildingRenderer::AddBuilding S 006a2bf0); its
            // door path waits for the entrance flag (Building::ctor S 006ac810, Building::Update S 006abcf0)
            case BuildingAdded b:
                // a building added again under its id (an ownership change) is a new render building with a path of its own
                if (doors.Remove(b.Id.Value))
                {
                    doorOrder.Remove(b.Id.Value);
                    sink?.RemoveDoorPath(b.Id.Value, false);
                }
                pendingDoors[b.Id.Value] = (b.Owner, b.Cell);
                break;
            case EntityRemoved r when r.Kind == EntityKind.Building:
                pendingDoors.Remove(r.Id.Value);
                if (doors.Remove(r.Id.Value))
                {
                    doorOrder.Remove(r.Id.Value);
                    // remains: the render building sinks first (Building::StartDemolition S 006ab840 keeps the path); an
                    // upgrade's type change or a removal without remains deletes it at once (Building::dtor S 006ab040)
                    sink?.RemoveDoorPath(r.Id.Value, r.LeavesRemains);
                }
                break;
        }
    }

    /// <summary>
    /// After a record's events: a building without its door path gets it once the world shows its entrance flag
    /// (<c>Building::CreateEntranceStreet</c> S 006aa7b0: <c>entranceFlagRef</c> +0xa0 valid, the path from that flag's cell to
    /// the building's anchor). The original tests on every render update; the world here is the latest tick's.
    /// </summary>
    public void Settle(IWorldView? world)
    {
        if (world is null || pendingDoors.Count == 0) return;
        List<long>? made = null;
        foreach (var (id, (owner, anchor)) in pendingDoors)
        {
            if (!world.TryGet<IBuildingView>(new EntityId(id), out var b) || !b.EntranceFlag.IsValid
                || !world.TryGet<IFlagView>(b.EntranceFlag, out var flag)) continue;
            var spawn = new DoorPathSpawn(id, owner, flag.Cell, anchor);
            doors[id] = spawn;
            doorOrder.Add(id);
            (made ??= new()).Add(id);
            sink?.AddDoorPath(spawn);
        }
        if (made is not null)
            foreach (var id in made) pendingDoors.Remove(id);
    }

    public IDisposable Connect(IStreetSink sink)
    {
        foreach (var id in order) sink.Add(current[id]);
        foreach (var id in doorOrder) sink.AddDoorPath(doors[id]);
        foreach (var id in seaRouteOrder) sink.AddSeaRoute(seaRoutes[id]);
        this.sink = sink;
        return new Connection(this, sink);
    }

    sealed class Connection(SimulationStreets source, IStreetSink sink) : IDisposable
    {
        public void Dispose()
        {
            if (source.sink == sink) source.sink = null;
        }
    }
}

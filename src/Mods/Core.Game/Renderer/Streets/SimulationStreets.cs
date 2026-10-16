using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Streets;

/// <summary>
/// The street layer's source in a match: the world's street events of the published tick records, in order
/// (<see cref="StreetAdded"/>, <see cref="EntityRemoved"/> of a street, <see cref="StreetUpgraded"/>, <see cref="MapChanged"/>
/// of the heights). It keeps the streets it has seen, so a layer that connects later gets them all.
/// </summary>
public sealed class SimulationStreets : IStreetSource
{
    readonly Dictionary<long, StreetSpawn> current = new();
    readonly List<long> order = new();
    IStreetSink? sink;

    public int Count => current.Count;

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
            case MapChanged m when m.Layer == MapLayer.Heights:
                sink?.HeightsChanged(m.Rect);
                break;
        }
    }

    public IDisposable Connect(IStreetSink sink)
    {
        foreach (var id in order) sink.Add(current[id]);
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

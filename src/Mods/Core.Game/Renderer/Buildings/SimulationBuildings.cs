using Godot;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// The building layer's source in a match (docs/remake/renderer.md §13.1): the world's building events of the published
/// tick records, in order (<see cref="BuildingAdded"/>, <see cref="EntityRemoved"/> of a building,
/// <see cref="ConstructionChanged"/>, <see cref="BuildingCompleted"/>), with the owners' colour indices from
/// <see cref="PlayerAdded"/>. It keeps the buildings it has seen, so a layer that connects later gets them all.
/// </summary>
public sealed class SimulationBuildings : IBuildingSource
{
    readonly Dictionary<long, (BuildingSpawn Spawn, BuildingState State)> current = new();
    readonly List<long> order = new();
    readonly int[] colourIndex = Enumerable.Range(0, 8).ToArray();
    readonly Func<int, Color> palette;
    IBuildingSink? sink;

    /// <param name="palette">the player colour of a colour index (the original's <c>g_PlayerColors</c> after <c>menu.cfg</c>)</param>
    public SimulationBuildings(Func<int, Color> palette) => this.palette = palette;

    /// <summary>
    /// The buildings known now.
    /// </summary>
    public int Count => current.Count;

    /// <summary>
    /// Applies one event of a published tick record; other events are left alone.
    /// </summary>
    public void Apply(SimEvent e)
    {
        switch (e)
        {
            case PlayerAdded p when p.Index is >= 0 and < 8:
                colourIndex[p.Index] = p.Colour;
                break;
            case BuildingAdded a:
            {
                var colour = a.Owner is >= 0 and < 8 ? palette(colourIndex[a.Owner]) : Colors.White;
                var state = BuildingState.FromRemaining(a.RemainingA, a.RemainingB);
                var spawn = new BuildingSpawn(a.Id.Value, a.Type?.Key ?? "", a.Tribe?.Key ?? "", a.Owner, colour, new Cell(a.Cell.X, a.Cell.Y), state);
                if (!current.ContainsKey(a.Id.Value)) order.Add(a.Id.Value);
                current[a.Id.Value] = (spawn, state);
                sink?.Add(spawn);
                break;
            }
            case EntityRemoved r when r.Kind == EntityKind.Building:
                if (current.Remove(r.Id.Value)) order.Remove(r.Id.Value);
                sink?.Remove(r.Id.Value, r.LeavesRemains ? BuildingExit.Demolish : BuildingExit.Vanish);
                break;
            case ConstructionChanged c when current.TryGetValue(c.Id.Value, out var b):
            {
                var state = BuildingState.FromRemaining(c.RemainingA, c.RemainingB);
                current[c.Id.Value] = (b.Spawn, state);
                sink?.Update(c.Id.Value, state);
                break;
            }
            case BuildingCompleted c when current.TryGetValue(c.Id.Value, out var b):
                current[c.Id.Value] = (b.Spawn, BuildingState.Finished);
                sink?.Update(c.Id.Value, BuildingState.Finished);
                break;
        }
    }

    public IDisposable Connect(IBuildingSink sink)
    {
        foreach (var id in order)
        {
            var (spawn, state) = current[id];
            sink.Add(spawn with { State = state });
        }
        this.sink = sink;
        return new Connection(this, sink);
    }

    sealed class Connection : IDisposable
    {
        readonly SimulationBuildings owner;
        readonly IBuildingSink sink;

        public Connection(SimulationBuildings owner, IBuildingSink sink)
        {
            this.owner = owner;
            this.sink = sink;
        }

        public void Dispose()
        {
            if (owner.sink == sink) owner.sink = null;
        }
    }
}

using Godot;
using Sadk.Engine.Simulation;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Session;

namespace Core.Game.Rendering;

/// <summary>
/// The debug commands of a run's parameters (<see cref="MatchParams.Settlers"/>, <see cref="MatchParams.Place"/>), each once,
/// after the first tick (commands before tick 0 are dropped).
/// </summary>
public sealed class MatchDebugCommands
{
    readonly Sadk.Engine.Registry.Registry? registry;
    readonly int local;
    int settlers;
    string? place;

    /// <param name="registry">the registry the world's types come from (none: no debug command goes out)</param>
    /// <param name="local">the local player</param>
    /// <param name="p">the run's parameters</param>
    public MatchDebugCommands(Sadk.Engine.Registry.Registry? registry, int local, MatchParams p)
    {
        this.registry = registry;
        this.local = local;
        settlers = p.Settlers;
        place = p.Place;
    }

    /// <summary>
    /// A tick record: the commands still due go out after the first tick.
    /// </summary>
    public void Apply(TickRecord record, ISimHost host)
    {
        if (record.Tick < 0) return;
        if (settlers > 0) SpawnSettlers(host);
        if (place is not null) Place(host);
    }

    // the settlers parameter: NPCs of the first NPC profession of the data sent from the start position to the cells around a
    // point eight cells east, and half as many workers without a workplace out of a building
    void SpawnSettlers(ISimHost h)
    {
        int count = settlers;
        settlers = 0;
        if (registry is not { } types || MatchView.StartOf(h.World, local) is not { } start) return;
        int? Good(Sadk.Engine.Content.SettlerType type) => types.EntriesById(Sadk.Engine.Content.BaseKinds.Good)
            .FirstOrDefault(e => e.Definition is Sadk.Engine.Content.GoodDef g && g.SettlerType == type)?.Id;
        if (Good(Sadk.Engine.Content.SettlerType.Npc) is { } npc)
            h.Submit(new DebugSpawnSettlers(local, npc, start.X, start.Y, count, start.X + 8, start.Y));
        if (Good(Sadk.Engine.Content.SettlerType.Worker) is { } worker && count / 2 > 0)
            h.Submit(new DebugSpawnSettlers(local, worker, start.X, start.Y, count / 2, LeaveBuilding: true));
    }

    // the place parameter (place=<building key>[@x,y]): a construction site of that type for the local player at the cell, or at
    // the placeable cell nearest to its start position
    void Place(ISimHost h)
    {
        var spec = place!;
        place = null;
        var world = h.World;
        if (registry is not { } types || world.Map is not { } m || world.View<IBuildingPlacementQueries>() is not { } placement) return;
        var parts = spec.Split('@');
        if (!types.TryGet(Sadk.Engine.Content.BaseKinds.Building, parts[0], out var entry) || entry.Definition is not Sadk.Engine.Content.BuildingDef def)
        {
            GD.PrintErr($"place: no building {parts[0]}");
            return;
        }
        MapPos? cell = null;
        if (parts.Length > 1 && parts[1].Split(',') is [var xs, var ys] && int.TryParse(xs, out int x) && int.TryParse(ys, out int y)) cell = new MapPos(x, y);
        else if (MatchView.StartOf(world, local) is { } start)
            foreach (var c in HexGrid.Spiral(start, 20))
                if (m.InMap(c) && placement.CanPlaceBuildingTypeAt(local, def, c)) { cell = c; break; }
        if (cell is not { } at) { GD.PrintErr($"place: no cell for {parts[0]}"); return; }
        var result = h.Submit(new PlaceBuilding(entry.Id, at.X, at.Y));
        GD.Print($"place: {parts[0]} ({entry.Id:x}) at {at}: {result}");
    }
}

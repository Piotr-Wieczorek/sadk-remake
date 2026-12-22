using Core.Game.ReadModel.Queries;
using Godot;
using Sadk.Engine.Simulation;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Session;

namespace Core.Game.Rendering;

/// <summary>
/// The debug commands of a run's parameters (<see cref="MatchParams.Settlers"/>, <see cref="MatchParams.Place"/>), each once,
/// after the first tick (commands before tick 0 are dropped). The cell a building is placed at without a cell given is a
/// question to the simulation's thread (<see cref="NearestPlaceableCell"/>): its command goes out with the answer.
/// </summary>
public sealed class MatchDebugCommands
{
    readonly Sadk.Engine.Registry.Registry? registry;
    readonly int local;
    readonly MapPos? start;
    readonly Questions questions;
    int settlers;
    string? place;

    /// <param name="registry">the registry the world's types come from (none: no debug command goes out)</param>
    /// <param name="local">the local player</param>
    /// <param name="p">the run's parameters</param>
    /// <param name="start">where the local player's game starts, null for none</param>
    /// <param name="questions">the match's one-shot questions</param>
    public MatchDebugCommands(Sadk.Engine.Registry.Registry? registry, int local, MatchParams p, MapPos? start, Questions questions)
    {
        this.registry = registry;
        this.local = local;
        this.start = start;
        this.questions = questions;
        settlers = p.Settlers;
        place = p.Place;
    }

    /// <summary>
    /// A tick record: the commands still due go out after the first tick.
    /// </summary>
    public void Apply(TickRecord record, IMatchHost host)
    {
        if (record.Tick < 0) return;
        if (settlers > 0) SpawnSettlers(host);
        if (place is not null) Place(host);
    }

    // the settlers parameter: NPCs of the first NPC profession of the data sent from the start position to the cells around a
    // point eight cells east, and half as many workers without a workplace out of a building
    void SpawnSettlers(IMatchHost h)
    {
        int count = settlers;
        settlers = 0;
        if (registry is not { } types || start is not { } from) return;
        int? Good(Sadk.Engine.Content.SettlerType type) => types.EntriesById(Sadk.Engine.Content.BaseKinds.Good)
            .FirstOrDefault(e => e.Definition is Sadk.Engine.Content.GoodDef g && g.SettlerType == type)?.Id;
        if (Good(Sadk.Engine.Content.SettlerType.Npc) is { } npc)
            h.Submit(new DebugSpawnSettlers(local, npc, from.X, from.Y, count, from.X + 8, from.Y));
        if (Good(Sadk.Engine.Content.SettlerType.Worker) is { } worker && count / 2 > 0)
            h.Submit(new DebugSpawnSettlers(local, worker, from.X, from.Y, count / 2, LeaveBuilding: true));
    }

    // the place parameter (place=<building key>[@x,y]): a construction site of that type for the local player at the cell, or at
    // the placeable cell nearest to its start position
    void Place(IMatchHost h)
    {
        var spec = place!;
        place = null;
        if (registry is not { } types) return;
        var parts = spec.Split('@');
        if (!types.TryGet(Sadk.Engine.Content.BaseKinds.Building, parts[0], out var entry) || entry.Definition is not Sadk.Engine.Content.BuildingDef def)
        {
            GD.PrintErr($"place: no building {parts[0]}");
            return;
        }
        void PlaceAt(MapPos? cell)
        {
            if (cell is not { } at) { GD.PrintErr($"place: no cell for {parts[0]}"); return; }
            var result = h.Submit(new PlaceBuilding(entry.Id, at.X, at.Y));
            GD.Print($"place: {parts[0]} ({entry.Id:x}) at {at}: {result}");
        }
        if (parts.Length > 1 && parts[1].Split(',') is [var xs, var ys] && int.TryParse(xs, out int x) && int.TryParse(ys, out int y))
            PlaceAt(new MapPos(x, y));
        else if (start is { } from) questions.Ask(new NearestPlaceableCell(local, def, from, 20), PlaceAt);
        else PlaceAt(null);
    }
}

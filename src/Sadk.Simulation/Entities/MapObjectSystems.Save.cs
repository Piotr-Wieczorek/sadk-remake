using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Entities;

public sealed partial class SpawnPointSystem : IMapPartSource
{
    /// <summary>
    /// The map part's sections this system writes.
    /// </summary>
    public IReadOnlyList<string> MapSections => new[] { MapPartSections.Spawns };

    /// <summary>
    /// <c>LogicSpawnSystem::Save</c> S 0052cb70: per spawn point in vector order the type id, then its id and cell.
    /// </summary>
    public void ExportMap(S2mMap m)
    {
        m.Spawns.Clear();
        foreach (var s in spawns) m.Spawns.Add(new Spawn(s.TypeId, MapPartValues.Id(s.Id), MapPartValues.Cell(s.Cell)));
    }
}

public sealed partial class AmbientSystem : IMapPartSource
{
    /// <summary>
    /// The map part's sections this system writes.
    /// </summary>
    public IReadOnlyList<string> MapSections => new[] { MapPartSections.Ambients };

    /// <summary>
    /// <c>NLogic::Ambients::Store</c> S 00536600: per ambient sound its id and cell.
    /// </summary>
    public void ExportMap(S2mMap m)
    {
        m.Ambients.Clear();
        foreach (var a in ambients) m.Ambients.Add(new Sadk.Formats.Map.Ambient(a.Sound, MapPartValues.Cell(a.Cell)));
    }
}

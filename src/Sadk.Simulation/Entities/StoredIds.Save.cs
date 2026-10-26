using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Entities;

/// <summary>
/// The way back from the simulation's values to the map record's (<see cref="StoredIds"/>'s inverse), for the map part of a
/// save (<see cref="IMapPartSource"/>).
/// </summary>
static class MapPartValues
{
    public static long? Id(EntityId id) => id.IsValid ? id.Value : null;
    public static Cell Cell(MapPos c) => new(c.X, c.Y);
    public static Cell Cell(FinePos v) => new(v.X, v.Y);
}

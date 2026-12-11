using Godot;

namespace Core.Game.Rendering.Audio;

/// <summary>
/// The map's ambient sounds as the engine's match audio takes them (<see cref="Sadk.Presentation.Audio.MatchAudio.PlaceEmitters"/>;
/// audio.md §3.10).
/// </summary>
public static class MapAmbients
{
    /// <summary>
    /// The emitters of the map's <c>Logic Ambients</c> records: <c>Sound_AddEmitterAtCell</c> S 0078c320 places each record's
    /// sound at the cell's centre (<c>TerrainGrid::CellToWorldPos</c>) with <c>y = 0</c>, in record order. The remake keeps no
    /// ambient list of its own in the simulation or its saves: a match and a loaded save both take the map's records
    /// [inferred: the original saves the list, but nothing in a match changes it; <c>Ambients::Add</c> S 00536f40 is called by
    /// the map editor and a debug tool only].
    /// </summary>
    /// <param name="ambients">the records <c>{sound property id, cell}</c></param>
    /// <param name="cellCentre">a cell's centre in the world (its height is dropped)</param>
    public static IEnumerable<(int Sound, Vector3 At)> Emitters(IEnumerable<Sadk.Formats.Map.Ambient> ambients,
        Func<Sadk.Formats.Map.Cell, Vector3> cellCentre) =>
        ambients.Select(a => (a.Type, EmitterAt(cellCentre(a.Cell))));

    /// <summary>
    /// The place of a cell's ambient emitter: the cell's centre at <c>y = 0</c> (<c>Sound_AddEmitterAtCell</c> S 0078c320; its
    /// removal, <c>Sound_RemoveEmitterAtCell</c> S 0078c370, looks there too).
    /// </summary>
    /// <param name="cellCentre">the cell's centre in the world</param>
    public static Vector3 EmitterAt(Vector3 cellCentre) => cellCentre with { Y = 0f };
}

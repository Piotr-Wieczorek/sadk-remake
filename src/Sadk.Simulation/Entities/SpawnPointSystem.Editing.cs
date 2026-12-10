using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <remarks>
/// <para>
/// The original editor's spawn-point tool (map-editor-devtools.md §2.3 mode 17, §3.4): <c>LogicSpawnSystem::AddSpawn</c>
/// S 0052cf50, <c>FindSpawnAt</c> S 0052ca70 and <c>RemoveSpawnAt</c> S 0052ce80, which only the editor calls, and the map
/// editor's undo (docs/remake/map-editor.md §5): a spawn point taken off the map and put back as the same object.
/// </para>
/// </remarks>
public sealed partial class SpawnPointSystem
{
    /// <summary>
    /// <c>LogicSpawnSystem::FindSpawnAt</c> S 0052ca70: the first spawn point on the cell in vector order, or null.
    /// </summary>
    [ModApi(Since = "0.3")]
    public SpawnPoint? FindSpawnAt(MapPos cell)
    {
        foreach (var s in spawns)
            if (s.Cell == cell) return s;
        return null;
    }

    /// <summary>
    /// <c>LogicSpawnSystem::AddSpawn</c> S 0052cf50: a spawn point of a type made (<c>LogicSpawn_CreateFromProperty</c>
    /// S 0052c990), put on the cell (<c>Spawn::PlaceAt</c> S 00538e10: the cell, grid bit 0x400 set, the construction flags
    /// around invalidated, a new unique id), appended to the vector and announced (<c>NotifySpawnAdded</c>). Whether it may stand
    /// there is the caller's rule (<c>Map_IsCellFreeForSpawn</c> S 0052e4e0). [deviation: crash] S 0052c990: the original makes
    /// no object for a type that spawns nothing (neither resource nor animal) and then places the null pointer; the remake
    /// returns null and changes nothing.
    /// </summary>
    [ModApi(Since = "0.3")]
    public SpawnPoint? AddSpawn(RegistryEntry type, MapPos cell)
    {
        if (type.Definition is not SpawnPointTypeDef def || def.Type is not (SpawnType.Resource or SpawnType.Animal)) return null;
        var s = new SpawnPoint { Type = type, TypeId = type.Id, Cell = cell, FinePos = cell.SampleVertex };
        PutOnMap(s);
        s.Id = World.Ids.NewId();
        spawns.Add(s);
        byId[s.Id] = s;
        World.Emit(s.Added(AddReason.Placed));
        return s;
    }

    /// <summary>
    /// Takes a spawn point off the map as <c>LogicSpawnSystem::RemoveSpawnAt</c> S 0052ce80 does: announced
    /// (<c>NotifySpawnRemoved</c>), off its cell (<c>Spawn::RemoveFromMap</c> S 00538e60: grid bit 0x400 cleared, the
    /// construction flags around invalidated), and out of the vector by the original's unordered erase (the last spawn point
    /// moves into its slot). Returns its slot, which <see cref="ReattachSpawn"/> puts it back at.
    /// </summary>
    [ModApi(Since = "0.3")]
    public int DetachSpawn(SpawnPoint s)
    {
        int index = spawns.IndexOf(s);
        if (index < 0) throw new ArgumentException($"{s} is not on the map", nameof(s));
        World.Emit(s.Removed(RemoveReason.Removed));
        var map = World.System<MapSystem>();
        if (map.InMap(s.Cell)) map.ClearBits(s.Cell, GridBits.LogicObject);
        World.MapBatch.InvalidateConstructionAround(s.Cell, map.Width, map.Height);
        spawns[index] = spawns[^1];
        spawns.RemoveAt(spawns.Count - 1);
        byId.Remove(s.Id);
        return index;
    }

    /// <summary>
    /// Puts a spawn point that <see cref="DetachSpawn"/> took off back: the same object and id, its cell's bit set again, at its
    /// slot (the spawn point the unordered erase moved there goes back to the end), announced again.
    /// </summary>
    [ModApi(Since = "0.3")]
    public void ReattachSpawn(SpawnPoint s, int index)
    {
        if (byId.ContainsKey(s.Id)) throw new ArgumentException($"{s} is on the map already", nameof(s));
        PutOnMap(s);
        if (index >= 0 && index < spawns.Count)
        {
            spawns.Add(spawns[index]);
            spawns[index] = s;
        }
        else spawns.Add(s);
        byId[s.Id] = s;
        World.Emit(s.Added(AddReason.Placed));
    }

    // Spawn::PlaceAt S 00538e10 without the new id: grid bit 0x400 on the cell, the construction flags around invalidated
    void PutOnMap(SpawnPoint s)
    {
        var map = World.System<MapSystem>();
        if (map.InMap(s.Cell)) map.SetBits(s.Cell, GridBits.LogicObject);
        World.MapBatch.InvalidateConstructionAround(s.Cell, map.Width, map.Height);
    }
}

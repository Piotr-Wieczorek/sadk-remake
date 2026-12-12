using Core.Game.Entities;
using Core.Game.Map;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Chests;

/// <remarks>
/// The chests of the map editor's world (docs/remake/map-editor.md §5, §6): the game's own, taken off and put back for its undo;
/// remake additions.
/// </remarks>
public sealed partial class ChestSystem
{
    /// <summary>
    /// The map's chests placed in the map editor's world when it is made.
    /// </summary>
    internal void PlaceMapChestsForEditing() => World.Ids.ForSetUp(() =>
    {
        PlaceMapChests(null);
        return 0;
    });

    /// <summary>
    /// A chest with goods placed in the map editor's world; its id is of the range the map does not count
    /// (<see cref="UniqueIds.ForSetUp"/>).
    /// </summary>
    internal Chest PlaceForEditing(RegistryEntry good, int amount, MapPos cell) => World.Ids.ForSetUp(() =>
    {
        var c = AddChest(Chest.GoodsContent, cell);
        c.SetContentGood(good.Id, amount);
        return c;
    });

    /// <summary>
    /// Takes a chest off the map editor's world; the original never removes one. Its cell's logic-object bit (0x400) goes unless
    /// something else on the cell holds it.
    /// </summary>
    internal void DetachChest(Chest c)
    {
        var map = World.System<MapSystem>();
        chests.Remove(c);
        byId.Remove(c.Id);
        World.Emit(c.Removed(RemoveReason.Removed));
        if (map.InMap(c.Cell) && !IsHeldByAnother(c.Cell)) map.ClearBits(c.Cell, GridBits.LogicObject);
        World.MapBatch.InvalidateConstructionAround(c.Cell, map.Width, map.Height);
    }

    /// <summary>
    /// Puts a chest back that <see cref="DetachChest"/> took off: the same object, id and place in the order.
    /// </summary>
    internal void ReattachChest(Chest c, int index)
    {
        var map = World.System<MapSystem>();
        chests.Insert(Math.Clamp(index, 0, chests.Count), c);
        byId[c.Id] = c;
        if (map.InMap(c.Cell)) map.SetBits(c.Cell, GridBits.LogicObject);
        World.Emit(c.Added(AddReason.Placed));
        World.MapBatch.InvalidateConstructionAround(c.Cell, map.Width, map.Height);
    }

    // a spawn point or a blocking doodad on the cell sets the same bit (S 00538e10, S 00544e00)
    bool IsHeldByAnother(MapPos cell)
    {
        if (World.TryGetSystem<SpawnPointSystem>(out var spawns) && spawns.FindSpawnAt(cell) is not null) return true;
        return World.TryGetSystem<DoodadSystem>(out var doodads) && doodads.FindAt(cell.SampleVertex) is { Class: DoodadClass.Blocking };
    }

    /// <summary>
    /// The grid bits without the chests' logic-object bit: what the map part the editor saves holds
    /// (<see cref="Editing.EditorWorlds.ExportMap"/>), and what its continents are computed from. Returns the cells cleared.
    /// </summary>
    internal List<int> ClearMarks(uint[] gridStates, MapSystem map)
    {
        var cleared = new List<int>();
        foreach (var c in chests)
        {
            if (!map.InMap(c.Cell) || IsHeldByAnother(c.Cell)) continue;
            int i = c.Cell.Y * map.Width + c.Cell.X;
            if ((gridStates[i] & GridBits.LogicObject) == 0) continue;
            gridStates[i] &= ~GridBits.LogicObject;
            cleared.Add(i);
        }
        return cleared;
    }
}

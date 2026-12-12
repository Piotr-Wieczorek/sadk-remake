using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Editing;

/// <summary>
/// The world the map editor edits (docs/remake/map-editor.md §1): built from a map as a match's is, but no new game (no
/// headquarters at the start positions, no <c>onStarted</c>), without the map's script, and never ticked (the world stands still
/// in the editor; the maintainer, 2026-12-10). Its map part, exported with <see cref="ExportMap"/>, is the map the editor saves.
/// </summary>
[ModApi(Since = "0.3")]
public static class EditorWorlds
{
    /// <summary>
    /// The setup of an edited map: the map's own slots, which its map info keeps and the export writes back, and the map type
    /// <see cref="MapTypes.UserMap"/>, the original's type of a map in the player's own folder, which is not a new-game type
    /// (<see cref="MatchSetup.IsNewGameType"/>), so the build makes no headquarters and runs no <c>onStarted</c>.
    /// </summary>
    public static MatchSetup Setup(LoadedMap map) => new()
    {
        Map = map.Ref,
        MapType = MapTypes.UserMap,
        Slots = MatchSetups.MapSlots(map.Map),
    };

    /// <summary>
    /// The world of an edited map, from the mod set's simulation and registry.
    /// </summary>
    public static World Build(SimulationCatalog catalog, Sadk.Engine.Registry.Registry registry, LoadedMap map) =>
        new(catalog, Setup(map), new WorldInputs(registry, map.Map));

    /// <summary>
    /// The map part of an edited world as a map file holds it (<c>GameFile_SaveMap</c> S 005a9fa0 after the original editor's
    /// save, map-editor-devtools.md §3.9): the world's export (<see cref="World.ExportMapPart"/>) with the timing the map was
    /// read with, and the fields of the map info that the editor's setup set for the build taken back from the map that was
    /// opened (<paramref name="opened"/>): its map type and its save-generation number; and the map's sections beside it
    /// (<see cref="World.ExportSections"/>). The editor recomputes the derived bits
    /// before (<see cref="MapEditing.RefreshForSave"/>).
    /// </summary>
    public static S2mMap ExportMap(World world, S2mMap opened)
    {
        var m = world.ExportMapPart(world.StartClock);
        m.Info.MapType = opened.Info.MapType;
        m.Info.SaveGeneration = opened.Info.SaveGeneration;
        world.ExportSections(m);
        return m;
    }
}

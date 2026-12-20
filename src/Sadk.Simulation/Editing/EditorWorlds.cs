using Core.Game.Chests;
using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Village;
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
    /// The world of an edited map, from the mod set's simulation and registry: its players seated but not active
    /// (<see cref="PlayerTable.SeatForEditing"/>), so nothing of a match comes with them, and the objects of the map's sections
    /// placed as the map has them by every system with the capability <see cref="IEditorSetUp"/>, in tick order (core.game's
    /// <see cref="MapBuildings"/>, <see cref="MapShips"/>, <see cref="MapChests"/>), with ids of the range the map does not
    /// count (<see cref="UniqueIds.ForSetUp"/>).
    /// </summary>
    public static World Build(SimulationCatalog catalog, Sadk.Engine.Registry.Registry registry, LoadedMap map)
    {
        var world = new World(catalog, Setup(map), new WorldInputs(registry, map.Map));
        SetUp(world);
        return world;
    }

    // the owners of the map's objects, which nobody plays, and the objects of the sections (map-editor.md §6); the village opens a
    // map-update bracket for each building, not one for all: its close checks the doodads of the rectangle around every place it
    // was told of, and between two buildings that would take off doodads the map has
    static void SetUp(World world)
    {
        world.System<MapSystem>().BeginSetUp();
        world.System<PlayerTable>().SeatForEditing();
        foreach (var s in world.Capabilities<IEditorSetUp>())
            world.Ids.ForSetUp(() =>
            {
                s.PlaceForEditing();
                return 0;
            });
    }

    /// <summary>
    /// The map part of an edited world as a map file holds it (<c>GameFile_SaveMap</c> S 005a9fa0 after the original editor's
    /// save, map-editor-devtools.md §3.9): the world's export (<see cref="World.ExportMapPart"/>) with the timing the map was
    /// read with, and the fields of the map info that the editor's setup set for the build taken back from the map that was
    /// opened (<paramref name="opened"/>): its map type and its save-generation number; and the map's sections beside it
    /// (<see cref="World.ExportSections"/>). Nothing the sections' objects mark on the map is in it, as the original's save leaves
    /// none of its buildings' (<c>GameFile_ResetWorldForMapExport</c> S 005aa150); the world keeps them. The editor recomputes the
    /// derived bits before (<see cref="MapEditing.RefreshForSave"/>).
    /// </summary>
    public static S2mMap ExportMap(World world, S2mMap opened)
    {
        var m = world.ExportMapPart(world.StartClock);
        m.Info.MapType = opened.Info.MapType;
        m.Info.SaveGeneration = opened.Info.SaveGeneration;
        TakeOffMarks(world, m);
        world.ExportSections(m);
        return m;
    }

    /// <summary>
    /// <c>GameFile_ResetWorldForMapExport</c> S 005aa150 on the exported copy instead of the world: the players' land and sight,
    /// their grid bits (<see cref="MapSystem.PlayedBits"/>), then what the sections' objects mark on the grids
    /// (<see cref="IEditorSetUp.TakeOffMarks"/>, in tick order); the ground a building levelled stays.
    /// [decision: closed — a step of ExportMap; a system's own marks are IEditorSetUp.TakeOffMarks]
    /// </summary>
    static void TakeOffMarks(World world, S2mMap m)
    {
        var map = world.System<MapSystem>();
        if (!map.IsSetUp) return;
        // a save's ships are in its map part (navy.md §7); a map's are its section's
        m.Ships.Clear();
        Array.Fill(m.Territory, -1);
        foreach (var sight in m.Exploration) Array.Clear(sight);
        for (int i = 0; i < m.GridStates.Length; i++) m.GridStates[i] &= ~MapSystem.PlayedBits;
        foreach (var s in world.Capabilities<IEditorSetUp>()) s.TakeOffMarks(m.GridStates, map);
    }
}

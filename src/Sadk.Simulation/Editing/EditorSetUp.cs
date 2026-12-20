using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

/// <summary>
/// A system whose objects the map editor's world shows from a section of the map (docs/remake/map-editor.md §6; the capability
/// of <see cref="EditorWorlds"/>): when the editor's world is made, every system of it that implements this places its map
/// objects as the map has them, in tick order, with ids of the range the map does not count (<see cref="UniqueIds.ForSetUp"/>,
/// which the build opens around each); when the editor exports the map, each takes off what its objects mark on the exported
/// grid bits. core.game's are the buildings (<c>VillageSystem</c>), the ships (<c>NavySystem</c>) and the chests
/// (<c>ChestSystem</c>); a mod's system with objects of its own section implements it too.
/// </summary>
[ModApi(Since = "0.4")]
[Capability]
public interface IEditorSetUp
{
    /// <summary>
    /// The system's map objects placed in the editor's world as the map has them, after the players are seated
    /// (<see cref="PlayerTable.SeatForEditing"/>) and the map is in set-up (<see cref="MapSystem.BeginSetUp"/>).
    /// </summary>
    void PlaceForEditing();

    /// <summary>
    /// What the system's objects mark on the exported map's grid bits taken off (<c>GameFile_ResetWorldForMapExport</c>
    /// S 005aa150 on the exported copy, <see cref="EditorWorlds.ExportMap"/>), after the players' bits
    /// (<see cref="MapSystem.PlayedBits"/>) are cleared; nothing by default.
    /// </summary>
    void TakeOffMarks(uint[] gridStates, MapSystem map) { }
}

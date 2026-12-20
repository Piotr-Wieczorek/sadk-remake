using Core.Game.Editing;
using Core.Game.Map;

namespace Core.Game.Village;

public sealed partial class VillageSystem : IEditorSetUp
{
    /// <summary>
    /// The map's buildings in the editor's world (<see cref="PlaceMapBuildingsForEditing"/>).
    /// </summary>
    void IEditorSetUp.PlaceForEditing() => PlaceMapBuildingsForEditing();

    /// <summary>
    /// The buildings' blocked anchors taken off the export (<see cref="ClearMarks"/>).
    /// </summary>
    void IEditorSetUp.TakeOffMarks(uint[] gridStates, MapSystem map) => ClearMarks(gridStates, map);
}

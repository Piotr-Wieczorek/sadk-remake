using Core.Game.Editing;
using Core.Game.Map;

namespace Core.Game.Chests;

public sealed partial class ChestSystem : IEditorSetUp
{
    /// <summary>
    /// The map's chests in the editor's world (<see cref="PlaceMapChestsForEditing"/>).
    /// </summary>
    void IEditorSetUp.PlaceForEditing() => PlaceMapChestsForEditing();

    /// <summary>
    /// The chests' logic-object bits taken off the export (<see cref="ClearMarks"/>).
    /// </summary>
    void IEditorSetUp.TakeOffMarks(uint[] gridStates, MapSystem map) => ClearMarks(gridStates, map);
}

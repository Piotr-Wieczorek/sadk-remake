using Core.Game.Editing;

namespace Core.Game.Navy;

public sealed partial class NavySystem : IEditorSetUp
{
    /// <summary>
    /// The map's ships in the editor's world (<see cref="PlaceMapShipsForEditing"/>). The export marks nothing of them: a map's
    /// ships are its section's, and the export clears the map part's ship list (<see cref="EditorWorlds.ExportMap"/>).
    /// </summary>
    void IEditorSetUp.PlaceForEditing() => PlaceMapShipsForEditing();
}

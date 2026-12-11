using Core.MapEditor.Shaping;

namespace Core.MapEditor;

public sealed partial class EditorSession
{
    CliffMarks? cliffs;

    /// <summary>
    /// The cliffs drawn on the map (map-editor.md §4.3, Cliff mode): the session's, so an edit's undo finds them after the view
    /// was built again (test play, a resize).
    /// </summary>
    public CliffMarks Cliffs => cliffs ??= new CliffMarks(Edit.Map.Width, Edit.Map.Height);
}

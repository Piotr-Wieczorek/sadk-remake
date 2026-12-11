using Core.MapEditor.Shaping;

namespace Core.MapEditor;

public sealed partial class EditorContext
{
    ShapingState? shaping;

    /// <summary>
    /// The cliffs drawn on the map, which stop the tools (map-editor.md §4.3, Cliff mode; <see cref="Reach"/>): the session's
    /// (<see cref="EditorSession.Cliffs"/>).
    /// </summary>
    public CliffMarks Cliffs => Session.Cliffs;

    /// <summary>
    /// What the shaping modes keep while the editor is open and another mode is chosen: the copy (Copy), the kept copies, the
    /// routes' waypoints (Routes).
    /// </summary>
    public ShapingState Shaping => shaping ??= new ShapingState();
}

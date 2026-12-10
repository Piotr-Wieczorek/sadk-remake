using Core.MapEditor.Shaping;

namespace Core.MapEditor;

public sealed partial class EditorContext
{
    CliffMarks? cliffs;
    ShapingState? shaping;

    /// <summary>
    /// The map's cliff marks (map-editor.md §4.3, Cliff mode), which stop the tools (<see cref="Reach"/>).
    /// </summary>
    public CliffMarks Cliffs => cliffs ??= new CliffMarks(Map.Width, Map.Height);

    /// <summary>
    /// What the shaping modes keep while the editor is open and another mode is chosen: the copy (Copy), the kept copies, the
    /// routes' waypoints (Routes).
    /// </summary>
    public ShapingState Shaping => shaping ??= new ShapingState();
}

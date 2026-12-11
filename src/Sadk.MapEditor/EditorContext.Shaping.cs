using Core.MapEditor.Shaping;

namespace Core.MapEditor;

public sealed partial class EditorContext
{
    CliffEdges? cliffs;
    ShapingState? shaping;

    /// <summary>
    /// The map's cliffs as the game sees them and the switches that let them stop the tools (map-editor.md §4.3, Cliff mode;
    /// <see cref="Reach"/>).
    /// </summary>
    public CliffEdges Cliffs => cliffs ??= new CliffEdges(Map);

    /// <summary>
    /// What the shaping modes keep while the editor is open and another mode is chosen: the copy (Copy), the kept copies, the
    /// routes' waypoints (Routes).
    /// </summary>
    public ShapingState Shaping => shaping ??= new ShapingState();
}

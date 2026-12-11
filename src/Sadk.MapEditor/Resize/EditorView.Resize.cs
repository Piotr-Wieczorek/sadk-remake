using System.Xml.Linq;
using Core.MapEditor.Objects;
using Core.MapEditor.Resize;
using Godot;
using Sadk.Engine.Intents;

namespace Core.MapEditor;

/// <summary>
/// Resize map's change of world (docs/remake/map-editor.md §3.5, §5): the editor opens on the other session as File, New opens a
/// new map (the session put aside and taken up again), with the mode, the overlays, the sidecar parts' state and the camera, which
/// follows the map to the same place on it.
/// </summary>
public sealed partial class EditorView
{
    /// <summary>
    /// Shows a session of a resize (<see cref="ResizeStep"/>): the map after it (<paramref name="resized"/>) or before it, with its
    /// editor's file, the camera over the same place of the map.
    /// </summary>
    internal void ShowResized(EditorSession session, XElement? sidecar, ResizePlan plan, bool resized)
    {
        if (Context is not { } c) return;
        var g = c.Geometry;
        // the camera's focus as a lattice position of this map, moved onto the other map, as a Godot position there
        double vx = (camera.Focus.X - g.OriginX) / g.StepX, vy = (-camera.Focus.Z - g.OriginZ) / g.StepZ;
        var (nx, ny) = resized ? plan.ToNew(vx, vy) : plan.ToOld(vx, vy);
        var other = session.Edit.Map;
        float ox = -(other.VertexWidth - 1) * g.StepX / 2, oz = -(other.VertexHeight - 1) * g.StepZ / 2;
        var focus = new Vector3((float)(nx * g.StepX + ox), camera.Focus.Y, -(float)(ny * g.StepZ + oz));
        mod.Stash(new EditorStash(session, c.ModeId, OverlaysShown.ToList(), sidecar, back, (focus, camera.Yaw, camera.Pitch, camera.Distance)));
        intents.Emit(Intent.Parse("core.mapeditor.open?resume=true"));
    }

    /// <summary>
    /// The editor's file of the open map, and the one of the map after a resize: the same parts with the named points and the
    /// drawn cliffs of the new session (moved with the map).
    /// </summary>
    internal (XElement? Before, XElement? After) ResizeSidecars(EditorSession after)
    {
        if (Context is not { } c) return (null, null);
        var before = MapPackages.EditorXml(c);
        var result = before is null ? new XElement("Editor", new XAttribute("version", 1)) : new XElement(before);
        result.Elements("Part").Where(e => (string?)e.Attribute("id") is NamedPoints.PartId or Shaping.CliffMarks.SidecarId).Remove();
        if (after.NamedPoints.Save() is { } points) result.Add(new XElement("Part", new XAttribute("id", NamedPoints.PartId), points));
        if (after.Cliffs.ToXml() is { } cliffs) result.Add(new XElement("Part", new XAttribute("id", Shaping.CliffMarks.SidecarId), cliffs));
        return (before, result.HasElements ? result : null);
    }
}

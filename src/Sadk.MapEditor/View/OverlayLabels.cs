using Godot;
using Sadk.Engine;

namespace Core.MapEditor;

/// <summary>
/// The overlays' labels kept apart on the screen (docs/remake/map-editor.md §3, View; the maintainer's tester, 2026-12-11: the
/// names of ambient sounds close together piled up into a block nobody could read). A label of constant screen size
/// (<see cref="OverlayMesh.Label"/>) belongs to the group <see cref="Group"/>; whenever the view or the labels change, those
/// whose box on the screen would overlap one already shown are hidden, the larger labels (start positions) first, then the
/// others in their order. Zooming in shows them again as they move apart.
/// </summary>
[ModApi(Since = "0.3")]
public static class OverlayLabels
{
    /// <summary>
    /// The group of the labels kept apart.
    /// </summary>
    public const string Group = "core.mapeditor.overlay_label";

    /// <summary>
    /// The gap kept between two labels' boxes, in pixels.
    /// </summary>
    public const float Gap = 2;

    /// <summary>
    /// Shows the labels that do not overlap one shown before them and hides the rest (a perspective camera only; with another,
    /// every label is shown). A label whose overlay is hidden, or which stands behind the camera, takes no room.
    /// </summary>
    public static void Layout(Camera3D camera, IReadOnlyList<Label3D> labels)
    {
        bool perspective = camera.Projection == Camera3D.ProjectionType.Perspective;
        float height = camera.GetViewport().GetVisibleRect().Size.Y;
        // a label of constant size is font pixels × pixel size tall at a depth of 1, so on the screen that times the
        // viewport's height over the view's height at a depth of 1
        float perUnit = height / (2 * MathF.Tan(Mathf.DegToRad(camera.Fov) / 2));
        var shown = new List<Rect2>();
        foreach (var label in labels.OrderByDescending(l => l.FontSize))
        {
            if (label.GetParent() is Node3D { } parent && !parent.IsVisibleInTree()) continue;
            if (!perspective || !label.FixedSize)
            {
                label.Visible = true;
                continue;
            }
            var at = label.GlobalPosition;
            if (camera.IsPositionBehind(at))
            {
                label.Visible = false;
                continue;
            }
            var font = label.Font ?? ThemeDB.FallbackFont;
            var text = font.GetStringSize(label.Text, HorizontalAlignment.Left, -1, label.FontSize);
            float scale = label.PixelSize * perUnit;
            var size = new Vector2(text.X + 2 * label.OutlineSize, text.Y + label.OutlineSize) * scale;
            var box = new Rect2(camera.UnprojectPosition(at) - size / 2, size).Grow(Gap / 2);
            bool free = true;
            foreach (var other in shown)
                if (other.Intersects(box))
                {
                    free = false;
                    break;
                }
            label.Visible = free;
            if (free) shown.Add(box);
        }
    }
}

/// <summary>
/// The node that lays the overlays' labels out (<see cref="OverlayLabels.Layout"/>) after the overlays have drawn, whenever the
/// camera, the window or the labels change.
/// </summary>
public sealed partial class OverlayLabelLayout : Node
{
    readonly Func<Camera3D?> camera;
    Transform3D lastView;
    Vector2 lastSize;
    float lastFov;
    static readonly StringName GroupName = OverlayLabels.Group;
    readonly List<Label3D> labels = new();
    readonly List<Label3D> visible = new();
    bool treeChanged = true;

    public override void _EnterTree()
    {
        treeChanged = true;
        GetTree().TreeChanged += Invalidate;
    }

    public override void _ExitTree()
    {
        GetTree().TreeChanged -= Invalidate;
        labels.Clear();
        visible.Clear();
    }

    void Invalidate() => treeChanged = true;

    // A mod can change group membership without changing the scene hierarchy.
    bool MembershipChanged(SceneTree tree)
    {
        if (treeChanged || tree.GetNodeCountInGroup(GroupName) != labels.Count) return true;
        foreach (var label in labels)
            if (!IsInstanceValid(label) || !label.IsInGroup(GroupName)) return true;
        return false;
    }

    public OverlayLabelLayout(Func<Camera3D?> camera)
    {
        this.camera = camera;
        Name = "OverlayLabels";
        // after the overlays' nodes, which make their labels in their own process step
        ProcessPriority = 1000;
        ProcessMode = ProcessModeEnum.Always;
    }

    public override void _Process(double delta)
    {
        if (camera() is not { } cam || !IsInstanceValid(cam)) return;
        var tree = GetTree();
        if (MembershipChanged(tree))
        {
            treeChanged = false;
            labels.Clear();
            var nodes = tree.GetNodesInGroup(GroupName);
            foreach (var n in nodes)
                if (n is Label3D label) labels.Add(label);
        }

        // A hidden parent can become visible without changing the tree.
        int count = 0;
        bool changed = false;
        foreach (var label in labels)
        {
            if (!label.IsInsideTree() || label.GetParent() is Node3D p && !p.IsVisibleInTree()) continue;
            if (count == visible.Count) { visible.Add(label); changed = true; }
            else if (visible[count] != label) { visible[count] = label; changed = true; }
            count++;
        }
        if (count < visible.Count)
        {
            visible.RemoveRange(count, visible.Count - count);
            changed = true;
        }
        var view = cam.GlobalTransform;
        var size = cam.GetViewport().GetVisibleRect().Size;
        if (!changed && view.IsEqualApprox(lastView) && size == lastSize && cam.Fov == lastFov) return;
        (lastView, lastSize, lastFov) = (view, size, cam.Fov);
        if (visible.Count > 0) OverlayLabels.Layout(cam, visible);
    }
}

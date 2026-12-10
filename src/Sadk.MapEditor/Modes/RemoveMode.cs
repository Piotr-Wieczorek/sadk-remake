using Core.MapEditor.Objects;
using Godot;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Modes;

/// <summary>
/// Remove (R; docs/remake/map-editor.md §4.3): option radius; left click removes the objects in the radius (every section's
/// objects: deposits, doodads, caves and spawn points, animals, ambient sounds, named points; a texture cannot be removed, only
/// replaced, and ground resources are taken with Add's right click). A held button removes along the cursor's way. The cursor
/// is a red hexagon of the disc's cells.
/// <para>
/// The original's removing tools are the right button of each Add mode (<c>HandleToolClick</c> S 00604dd0 button 1,
/// map-editor-devtools.md §3.4: <c>RemoveResourceAt</c>, the doodad at the vertex, <c>RemoveFirstAnimalAt</c>,
/// <c>Ambients::RemoveAt</c>, <c>RemoveSpawnAt</c>), each on the cursor cell; the remake's mode takes them all over the disc,
/// each through its section (<see cref="ObjectSection.Take"/>).
/// </para>
/// </summary>
public sealed class RemoveMode : EditorMode
{
    /// <summary>
    /// The mode's id.
    /// </summary>
    public const string Id = "core.mapeditor.remove";

    static readonly Color Red = new(1f, 0.3f, 0.25f);

    bool held;
    FinePos? last;

    public RemoveMode(EditorContext context) : base(context) { }

    public override bool HasRadius => true;

    public override string Help => "!core.mapeditor.remove.help";

    protected override Color CursorColour => Red;

    protected override MeshInstance3D? MakeCursor(EditorPoint at) => ObjectTools.Cursor(Context, at, Context.Tools.Radius, false, Red);

    public override Control? Options()
    {
        var box = new VBoxContainer();
        box.AddChild(OptionRows.Slider("!core.mapeditor.option.radius", 0, ToolOptions.MaxRadius,
            () => Context.Tools.Radius, v => Context.Tools.Radius = v, Context.Tools));
        return box;
    }

    public override bool Input(InputEvent e, EditorPoint? at)
    {
        if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left } b) return false;
        if (!b.Pressed)
        {
            if (!held) return false;
            held = false;
            EndStroke();
            return true;
        }
        if (at is not { } p) return false;
        held = true;
        BeginStroke("!core.mapeditor.mode.remove");
        Apply(p);
        return true;
    }

    public override void Process(double delta, EditorPoint? at)
    {
        base.Process(delta, at);
        if (held && at is { } p && p.Cell.SampleVertex != last) Apply(p);
    }

    void Apply(EditorPoint at)
    {
        last = at.Cell.SampleVertex;
        ObjectTools.TakeObjects(Context, ObjectTools.Area(Context, at, Context.Tools.Radius));
        Context.Edit.Show();
    }
}

using Godot;
using Sadk.Engine;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// An editing mode of an open editor (docs/remake/map-editor.md §4), made by its <see cref="EditorModeType"/> when it is chosen
/// and disposed when another is. It gets the input over the map that the interface and the camera left, with the point under
/// the cursor; it shows its options in the current tool's panel and says what the mouse buttons do.
/// </summary>
[ModApi(Since = "0.3")]
public interface IEditorMode : IDisposable
{
    /// <summary>
    /// The mode's options for the current tool's panel (map-editor.md §2: bottom right), made once when the mode is chosen; null
    /// for none.
    /// </summary>
    Control? Options() => null;

    /// <summary>
    /// What the mouse buttons and keys do, for the status bar (map-editor.md §4.1); a text key or plain text.
    /// </summary>
    string Help => "";

    /// <summary>
    /// Whether the mode works within a radius (map-editor.md §4.1: Ctrl + scroll changes it, the cursor is as large).
    /// </summary>
    bool HasRadius => false;

    /// <summary>
    /// The radius the mode works within when it has one (<see cref="HasRadius"/>), in steps of the detailed grid: the tools' shared
    /// one (<see cref="ToolOptions.Radius"/>) unless the mode keeps its own (Cliff mode's eraser, which takes one edge at 0).
    /// Ctrl + scroll, the cursor and the status bar use it.
    /// </summary>
    int Radius { get => 0; set { } }

    /// <summary>
    /// Whether the mode uses Shift + scroll (Add turns the object under the cursor): the camera leaves it to the mode then.
    /// </summary>
    bool TakesShiftScroll => false;

    /// <summary>
    /// An input event over the map that the interface did not take; true when the mode used it.
    /// </summary>
    bool Input(InputEvent e, EditorPoint? at) => false;

    /// <summary>
    /// Every frame: the point under the cursor (null off the map), the real time since the last frame in seconds. A held button's
    /// work goes here.
    /// </summary>
    void Process(double delta, EditorPoint? at) { }
}

/// <summary>
/// The common part of the editor's modes: the context, a cursor drawn under <see cref="EditorContext.Marks"/>, and a stroke
/// (map-editor.md §4.1: from pressing a button to releasing it, one undoable step) opened on the first change and closed on the
/// release or when the mode goes.
/// </summary>
[ModApi(Since = "0.3")]
public abstract class EditorMode : IEditorMode
{
    MeshInstance3D? cursor;
    (EditorPoint? At, int Radius, int Version) drawn = (null, -1, -1);
    int cursorVersion;

    protected EditorMode(EditorContext context)
    {
        Context = context;
        Context.Tools.Changed += RedrawCursor;
    }

    protected EditorContext Context { get; }

    /// <summary>
    /// Whether a stroke is open.
    /// </summary>
    protected bool InStroke => Context.Edit.Open is not null;

    public virtual Control? Options() => null;
    public virtual string Help => "";
    public virtual bool HasRadius => false;
    public virtual int Radius { get => Context.Tools.Radius; set => Context.Tools.Radius = value; }
    public virtual bool TakesShiftScroll => false;
    public virtual bool Input(InputEvent e, EditorPoint? at) => false;

    public virtual void Process(double delta, EditorPoint? at) => DrawCursor(at);

    /// <summary>
    /// Opens a stroke when none is open.
    /// </summary>
    protected void BeginStroke(string name)
    {
        if (!InStroke) Context.BeginEdit(name);
    }

    /// <summary>
    /// Closes the open stroke, if any, into the history.
    /// </summary>
    protected void EndStroke()
    {
        if (InStroke) Context.EndEdit();
    }

    /// <summary>
    /// Makes a change of one go as one stroke (a tool's Apply): <paramref name="change"/> between <see cref="BeginStroke"/> and
    /// <see cref="EndStroke"/>. A change that fails takes back what it did and keeps nothing, and the status bar says so, as
    /// <see cref="Dialogs.EditDialog.ApplyNow"/> does; false then.
    /// </summary>
    protected bool Stroke(string name, Action change)
    {
        BeginStroke(name);
        if (!Guarded(name, change)) return false;
        EndStroke();
        return true;
    }

    /// <summary>
    /// Runs one application of a held tool (its Apply, once per place the pointer reaches) inside the stroke that is open. An
    /// application that fails takes back the whole stroke, closes it, and the status bar says so, as <see cref="Stroke"/> does;
    /// false then, and the mode drops its held button so the next press opens a stroke of its own.
    /// </summary>
    protected bool Guarded(string name, Action apply)
    {
        try { apply(); }
        catch (Exception e)
        {
            if (Context.Edit.Open is not null) Context.Edit.Undo(Context.Edit.End());
            GD.PushError($"core.mapeditor: {name}: {e}");
            Context.Say(string.Format(Locale.Fetch("!core.mapeditor.dialog.failed"), e.Message));
            return false;
        }
        return true;
    }

    /// <summary>
    /// The cursor's colour (map-editor.md §4: the mode's), partly transparent inside, opaque at its border.
    /// </summary>
    protected virtual Color CursorColour => new(1, 1, 1);

    /// <summary>
    /// The cursor at a point (none off the map): by default the hexagon of the radius on the detailed grid, following the ground,
    /// as far as the tools reach (<see cref="EditorContext.Reach"/>).
    /// </summary>
    protected virtual MeshInstance3D? MakeCursor(EditorPoint at) =>
        GroundMarks.VertexHexagon(Context, at.Vertex, HasRadius ? Radius : 0, CursorColour, reach: Context.Reach);

    /// <summary>
    /// The cursor drawn again on the next frame (an option it shows changed).
    /// </summary>
    protected void RedrawCursor() => cursorVersion++;

    void DrawCursor(EditorPoint? at)
    {
        int radius = HasRadius ? Radius : 0;
        if (drawn.At?.Vertex == at?.Vertex && drawn.Radius == radius && drawn.Version == cursorVersion) return;
        drawn = (at, radius, cursorVersion);
        cursor?.QueueFree();
        cursor = at is { } p ? MakeCursor(p) : null;
        if (cursor is not null) Context.Marks.AddChild(cursor);
    }

    public virtual void Dispose()
    {
        EndStroke();
        Context.Tools.Changed -= RedrawCursor;
        cursor?.QueueFree();
        cursor = null;
        GC.SuppressFinalize(this);
    }
}

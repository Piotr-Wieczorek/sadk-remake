using Core.Game.Editing;
using Core.Game.Map;
using Core.Game.Rendering;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Presentation.Rendering;

namespace Core.MapEditor;

/// <summary>
/// A point of the map under the cursor: its Godot position on the ground or the water, the cell nearest to it (the logical
/// grid) and the vertex nearest to it (the detailed grid; map-editor.md §2, Coordinates).
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct EditorPoint(Vector3 Position, MapPos Cell, FinePos Vertex);

/// <summary>
/// What every part of an open editor shares (docs/remake/map-editor.md): the map's session (its world in set-up mode, history and
/// selection), the map view (renderer, shown map, camera, the node the cursors and overlays go under), the tools' common options,
/// the entry chosen in the object list, the active mode, and the status message. Modes, tabs, regions, status fields and
/// overlays get it when they are made.
/// </summary>
[ModApi(Since = "0.3")]
public sealed partial class EditorContext
{
    readonly Func<string, bool> setMode;

    internal EditorContext(ModContext mod, RenderContext render, IntentEmitter intents, EditorSession session, MapRenderer renderer,
        MapData shown, OrbitCamera camera, Node3D marks, Func<string, bool> setMode)
    {
        Mod = mod;
        Render = render;
        Intents = intents;
        Session = session;
        session.Edit.DepositsOnAnyLand = EditorSettings.Flag(mod.Settings, EditorSettings.DepositsOnAnyLand, true);
        session.Edit.EndlessLifetimes = true;
        session.Edit.PaintKeepsResources = true;
        Renderer = renderer;
        Shown = shown;
        Camera = camera;
        Marks = marks;
        this.setMode = setMode;
        Memory = new ToolMemory(mod.Settings);
        EditorSettings.KeepTools(this);
    }

    public ModContext Mod { get; }

    /// <summary>
    /// The open editor's scope of registries (docs/remake/mods.md §14.5): everything the mod set registered, and over it what
    /// is registered for this editor alone, which goes when it closes. The editor's lists read it while the editor is open.
    /// <code><![CDATA[
    /// c.Registries.Register(MapEditorParts.StatusFields, field.Id, field, owner: "mymod", order: field.Order);
    /// ]]></code>
    /// </summary>
    [ModApi(Since = "0.4")]
    public Sadk.Engine.Mods.RegistrySet Registries { get; init; } = Sadk.Engine.Mods.RegistrySet.Current;

    public RenderContext Render { get; }
    public IntentEmitter Intents { get; }
    public EditorSession Session { get; }

    /// <summary>
    /// The world in set-up mode: every edit of the map goes through it, between <see cref="BeginEdit"/> and <see cref="EndEdit"/>.
    /// </summary>
    public MapEditing Edit => Session.Edit;

    /// <summary>
    /// The edited world's map. Read it freely; change it only through <see cref="Edit"/>.
    /// </summary>
    public MapSystem Map => Session.Edit.Map;

    public Registry Registry => Render.Registry;
    public MapRenderer Renderer { get; }

    /// <summary>
    /// The map as the renderer shows it (its grids follow the world's after every edit).
    /// </summary>
    public MapData Shown { get; }

    public MapGeometry Geometry => Shown.Geometry;
    public OrbitCamera Camera { get; }

    /// <summary>
    /// The node the modes' cursors and the overlays go under (drawn over the map, never saved).
    /// </summary>
    public Node3D Marks { get; }

    /// <summary>
    /// The screen (its regions, bars and panels), once it is built.
    /// </summary>
    public EditorScreen? Screen { get; internal set; }

    /// <summary>
    /// The options the modes share (map-editor.md §4.1: the radius that Ctrl + scroll changes in every mode).
    /// </summary>
    public ToolOptions Tools { get; } = new();

    /// <summary>
    /// The entry chosen in the object list (map-editor.md §4.2) and the brush chosen in the brush list.
    /// </summary>
    public EditorPick Pick { get; } = new();

    /// <summary>
    /// The choices kept between editor sessions and runs (map-editor.md §2, "The user's choices"): the View menu's overlays and
    /// regions and every mode's options, each named once with a getter and a setter (<see cref="ToolMemory.Keep(string, Func{string?}, Action{string})"/>).
    /// </summary>
    public ToolMemory Memory { get; }

    /// <summary>
    /// Which part of a tool's disc the tools reach (map-editor.md §4.3, Cliff mode): the whole disc unless a part replaced it
    /// (<see cref="MapEditorParts.Hooks"/>). Every mode with a radius walks its disc through it.
    /// </summary>
    public IEditorReach Reach { get; set; } = WholeDisc.Instance;

    /// <summary>
    /// The active mode's id, or null before the first.
    /// </summary>
    public string? ModeId { get; internal set; }

    /// <summary>
    /// The active mode, or null.
    /// </summary>
    public IEditorMode? Mode { get; internal set; }

    /// <summary>
    /// The point under the cursor, or null when the cursor is not over the map.
    /// </summary>
    public EditorPoint? Hover { get; internal set; }

    /// <summary>
    /// The last operation's result or warning, shown in the status bar's Messages field (map-editor.md §2).
    /// </summary>
    public string Message { get; private set; } = "";

    /// <summary>
    /// The mode changed (<see cref="ModeId"/>).
    /// </summary>
    public event Action? ModeChanged;

    /// <summary>
    /// An edit was closed, undone or redone: the cells it may have changed (the overlays and lists that show the map follow it).
    /// </summary>
    public event Action<GridRect>? MapEdited;

    /// <summary>
    /// The message changed.
    /// </summary>
    public event Action? MessageChanged;

    /// <summary>
    /// Switches to a registered mode (<see cref="MapEditorParts.Modes"/>); false when none has the id or the map's format does not
    /// offer it.
    /// </summary>
    public bool SetMode(string id) => setMode(id);

    internal void RaiseModeChanged() => ModeChanged?.Invoke();

    /// <summary>
    /// Shows a message in the status bar (a text key or plain text).
    /// </summary>
    public void Say(string message)
    {
        Message = message.StartsWith('!') ? Locale.Fetch(message) : message;
        MessageChanged?.Invoke();
    }

    // what EndEdit says instead of how many places changed
    string? editMessage;

    /// <summary>
    /// A message about what the open edit does, shown when it closes in place of how many places it changed: a warning of a
    /// placement that stands.
    /// </summary>
    internal void SayWithEdit(string message) => editMessage = message;

    /// <summary>
    /// Opens an edit (one undo step; map-editor.md §4.1: a stroke from press to release).
    /// </summary>
    /// <param name="name">what the edit is: a text key or a plain name</param>
    public void BeginEdit(string name)
    {
        editMessage = null;
        Edit.Begin(name);
    }

    /// <summary>
    /// Closes the open edit, keeps it in the history and says how many places it changed; returns its record.
    /// </summary>
    public EditRecord EndEdit()
    {
        var record = Edit.End();
        Session.History.Add(record);
        if (!record.IsEmpty)
        {
            Say(editMessage ?? string.Format(Locale.Fetch("!core.mapeditor.message.changed"), record.Changed));
            MapEdited?.Invoke(record.Cells.Union(CellsOf(record.Vertices)));
        }
        return record;
    }

    /// <summary>
    /// Undoes the last edit; false when there is none, or while an edit is open (a tool's button is held).
    /// </summary>
    public bool Undo()
    {
        if (Edit.Open is not null) return false;
        if (Session.History.UndoEntry() is not { } e) return false;
        Say(string.Format(Locale.Fetch("!core.mapeditor.message.undone"), Locale.Fetch(e.Name)));
        if (e.Record is { } r) MapEdited?.Invoke(r.Cells.Union(CellsOf(r.Vertices)));
        return true;
    }

    /// <summary>
    /// Makes the last undone edit again; false when there is none, or while an edit is open.
    /// </summary>
    public bool Redo()
    {
        if (Edit.Open is not null) return false;
        if (Session.History.RedoEntry() is not { } e) return false;
        Say(string.Format(Locale.Fetch("!core.mapeditor.message.redone"), Locale.Fetch(e.Name)));
        if (e.Record is { } r) MapEdited?.Invoke(r.Cells.Union(CellsOf(r.Vertices)));
        return true;
    }

    // the cells whose sample vertices lie in a vertex rectangle, one cell wider
    GridRect CellsOf(GridRect vertices) => vertices.IsEmpty ? vertices
        : new GridRect(vertices.X0 / 4 - 1, vertices.Y0 / 4 - 1, vertices.X1 / 4 + 1, vertices.Y1 / 4 + 1).Clamp(Map.Width, Map.Height);

    /// <summary>
    /// The point of the map at a Godot position, or null outside the map.
    /// </summary>
    public EditorPoint? PointAt(Vector3 at)
    {
        var g = Geometry;
        int vy = Mathf.RoundToInt((-at.Z - g.OriginZ) / g.StepZ);
        int vx = Mathf.RoundToInt((at.X - g.OriginX - ((vy & 1) != 0 ? g.StepX / 2 : 0)) / g.StepX);
        var vertex = new FinePos(vx, vy);
        if (!Map.InVertexGrid(vertex)) return null;
        var cell = HexGrid.NearestCell(vertex, Map.Width, Map.Height);
        return new EditorPoint(at, cell, vertex);
    }
}

/// <summary>
/// The options the editing modes share (map-editor.md §4.1, §4.3); a mode shows those it uses in the current tool's panel.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class ToolOptions
{
    int radius = 4, strength = 3, probability = 100;

    /// <summary>
    /// The radius, in steps of the detailed grid (vertices), 0..<see cref="MaxRadius"/>; Ctrl + scroll changes it.
    /// </summary>
    public int Radius { get => radius; set { value = Math.Clamp(value, 0, MaxRadius); if (value != radius) { radius = value; Changed?.Invoke(); } } }

    /// <summary>
    /// The largest radius the cursor offers.
    /// </summary>
    public const int MaxRadius = 64;

    /// <summary>
    /// The strength of raising, lowering and smoothing, 1..10.
    /// </summary>
    public int Strength { get => strength; set { value = Math.Clamp(value, 1, 10); if (value != strength) { strength = value; Changed?.Invoke(); } } }

    /// <summary>
    /// The chance that each place in the radius gets the entry, in % (1..100).
    /// </summary>
    public int Probability { get => probability; set { value = Math.Clamp(value, 1, 100); if (value != probability) { probability = value; Changed?.Invoke(); } } }

    /// <summary>
    /// An option changed (the tool panel and the cursor follow it).
    /// </summary>
    public event Action? Changed;
}

/// <summary>
/// What is chosen in the left panel (map-editor.md §4.2): the object list's entry, which Add and Fill place, and the brush list's
/// brush, which Brushes paints. The object list and the brush list set them; Add's Shift + press takes the entry under the cursor.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class EditorPick
{
    RegistryEntry? entry;
    string? brush;

    /// <summary>
    /// The chosen entry of the object list (a pattern, a deposit, a doodad, an animal, …), or null.
    /// </summary>
    public RegistryEntry? Entry { get => entry; set { if (value != entry) { entry = value; Changed?.Invoke(); } } }

    /// <summary>
    /// The id of the chosen brush, or null.
    /// </summary>
    public string? Brush { get => brush; set { if (value != brush) { brush = value; Changed?.Invoke(); } } }

    public event Action? Changed;
}

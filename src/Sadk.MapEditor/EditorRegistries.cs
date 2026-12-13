using Godot;
using Sadk.Engine.Simulation;
using Sadk.Engine;

namespace Core.MapEditor;

/// <summary>
/// A registry of the map editor's parts (docs/remake/map-editor.md §1: "its parts are open registries"): entries by id, the
/// latest registration of an id covering the earlier ones until it is disposed, listed by their order and then as registered.
/// core.mapeditor registers its own parts when it loads; a mod registers its own the same way and hands the registration to
/// <c>ctx.Own</c>, so it goes when the mod unloads.
/// </summary>
/// <typeparam name="T">the entry type</typeparam>
[ModApi(Since = "0.3")]
public sealed class EditorRegistry<T> where T : class, IEditorEntry
{
    readonly object gate = new();
    readonly List<T> entries = new();

    /// <summary>
    /// The registrations changed; an open editor builds the affected part again.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// Registers an entry; disposing the result takes it away again.
    /// </summary>
    public IDisposable Register(T entry)
    {
        lock (gate) entries.Add(entry);
        Changed?.Invoke();
        return new Registration(this, entry);
    }

    /// <summary>
    /// The entries, the latest of each id, by <see cref="IEditorEntry.Order"/> and then in the order their ids were first
    /// registered.
    /// </summary>
    public IReadOnlyList<T> All
    {
        get
        {
            lock (gate)
            {
                var latest = new List<T>();
                foreach (var e in entries)
                {
                    int at = latest.FindIndex(l => l.Id == e.Id);
                    if (at >= 0) latest[at] = e;
                    else latest.Add(e);
                }
                return latest.Select((e, i) => (e, i)).OrderBy(x => x.e.Order).ThenBy(x => x.i).Select(x => x.e).ToList();
            }
        }
    }

    /// <summary>
    /// The latest entry of an id, or null.
    /// </summary>
    public T? Get(string id)
    {
        lock (gate)
            for (int i = entries.Count - 1; i >= 0; i--)
                if (entries[i].Id == id) return entries[i];
        return null;
    }

    sealed class Registration(EditorRegistry<T> owner, T entry) : IDisposable
    {
        bool disposed;

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            lock (owner.gate) owner.entries.Remove(entry);
            owner.Changed?.Invoke();
        }
    }
}

/// <summary>
/// What every entry of an <see cref="EditorRegistry{T}"/> has: an id (a mod's own prefixed with its id) and an order.
/// </summary>
[ModApi(Since = "0.3")]
public interface IEditorEntry
{
    string Id { get; }
    int Order { get; }
}

/// <summary>
/// The map editor's registries (docs/remake/map-editor.md §2, §4): its editing modes, the tabs of its left panel, the regions of
/// its screen, the fields of its status bar and the overlays of its View menu. Its menus and its icon bar are data, declared with
/// the intents <c>core.mapeditor.addmenuitem</c> and <c>core.mapeditor.addicon</c> (<see cref="MenuItem"/>, <see cref="IconItem"/>).
/// <code><![CDATA[
/// ctx.Own(MapEditorParts.Modes.Register(new EditorModeType("mymod.paint", "!mymod.paint", 900, c => new PaintMode(c))
///     { Key = Key.U, Icon = "mapeditor/icons/mymod_paint.svg" }));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.3")]
public static class MapEditorParts
{
    /// <summary>
    /// The editing modes (§4): the editor is always in one of them.
    /// </summary>
    public static EditorRegistry<EditorModeType> Modes { get; } = new();

    /// <summary>
    /// The tabs of the left panel (§4.2: Objects, Brushes).
    /// </summary>
    public static EditorRegistry<EditorTab> Tabs { get; } = new();

    /// <summary>
    /// The regions of the screen (§2): what builds each region that <c>mapeditor/screen.xml</c> places.
    /// </summary>
    public static EditorRegistry<EditorRegion> Regions { get; } = new();

    /// <summary>
    /// The fields of the status bar (§2).
    /// </summary>
    public static EditorRegistry<StatusField> StatusFields { get; } = new();

    /// <summary>
    /// The overlays the View menu switches (§3, View): drawn over the map view.
    /// </summary>
    public static EditorRegistry<EditorOverlay> Overlays { get; } = new();

    /// <summary>
    /// What the editor keeps beside the map and the game never reads (map-editor.md §6: drawn cliffs), each part an
    /// element of the map package's editor file, written when the map is saved and read when it is opened.
    /// </summary>
    public static EditorRegistry<SidecarPart> Sidecar { get; } = new();

    /// <summary>
    /// The dialogs of the Edit and Generate menus (§3, §3.2–§3.7; <see cref="Dialogs.EditDialog"/>), opened by
    /// <c>core.mapeditor.dialog {id}</c>; a menu entry or icon that opens one is disabled while none is registered for its id.
    /// </summary>
    public static EditorRegistry<EditorDialogType> Dialogs { get; } = new();

    /// <summary>
    /// An editor was opened: its context is complete (the screen built, the first mode set). A part that works in every mode
    /// (the cliffs' reach, <see cref="EditorContext.Reach"/>) sets itself up here.
    /// </summary>
    public static event Action<EditorContext>? Opened;

    /// <summary>
    /// An editor is closing; its context is still whole.
    /// </summary>
    public static event Action<EditorContext>? Closing;

    internal static void RaiseOpened(EditorContext c) => Opened?.Invoke(c);
    internal static void RaiseClosing(EditorContext c) => Closing?.Invoke(c);
}

/// <summary>
/// A part of the editor's file beside the map (<see cref="MapEditorParts.Sidecar"/>): its id (the element's name is
/// <c>Part</c> with this id), what it writes for an open editor (null: nothing to keep) and what it reads back when the map is
/// opened (only when the file has the part).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record SidecarPart(string Id, Func<EditorContext, System.Xml.Linq.XElement?> Save, Action<EditorContext, System.Xml.Linq.XElement> Load)
    : IEditorEntry
{
    public int Order => 0;
}

/// <summary>
/// Which vertices and cells a tool's disc reaches from its centre (map-editor.md §4.3, Cliff mode: the marked cliffs stop the
/// tools). <see cref="EditorContext.Reach"/> holds the open editor's; without marks it is the whole disc.
/// </summary>
[ModApi(Since = "0.3")]
public interface IEditorReach
{
    /// <summary>
    /// The vertices of the disc of <paramref name="radius"/> around <paramref name="centre"/> that a tool reaches, in the hex
    /// walk's order (<see cref="HexGrid.Spiral(FinePos, int)"/>), the centre first; vertices outside the grid included (the
    /// caller skips them, as the original's brushes walk them).
    /// </summary>
    IEnumerable<FinePos> Vertices(FinePos centre, int radius);

    /// <summary>
    /// The cells of the disc around <paramref name="centre"/> that a tool reaches, in the hex walk's order, the centre first.
    /// </summary>
    IEnumerable<MapPos> Cells(MapPos centre, int radius);

    /// <summary>
    /// Whether a tool's effect passes between two neighbouring vertices (no cliff stops it there): a brush that reads its
    /// neighbours, as smoothing does, reads only the ones it joins, so a cliff stays a step. True by default.
    /// </summary>
    bool Joins(FinePos a, FinePos b) => true;
}

/// <summary>
/// The whole disc: every vertex and cell of the hex walk (<see cref="HexGrid.Spiral(FinePos, int)"/>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class WholeDisc : IEditorReach
{
    public static WholeDisc Instance { get; } = new();

    public IEnumerable<FinePos> Vertices(FinePos centre, int radius) => HexGrid.Spiral(centre, radius);

    public IEnumerable<MapPos> Cells(MapPos centre, int radius) => HexGrid.Spiral(centre, radius);
}

/// <summary>
/// An editing mode (map-editor.md §4): its id, its name (a text key), its order in lists, the key that chooses it, its icon (an
/// SVG of the virtual file system, <c>mapeditor/icons/…</c>), whether only the Remake format has it (§6.4), and what makes it
/// for an open editor.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record EditorModeType(string Id, string Text, int Order, Func<EditorContext, IEditorMode> Create) : IEditorEntry
{
    /// <summary>
    /// The key that chooses the mode (no modifier), or <see cref="Godot.Key.None"/>.
    /// </summary>
    public Key Key { get; init; }

    /// <summary>
    /// The icon's path in the virtual file system, or null.
    /// </summary>
    public string? Icon { get; init; }

    /// <summary>
    /// Whether only the Remake format offers the mode (map-editor.md §6.4).
    /// </summary>
    public bool RemakeOnly { get; init; }
}

/// <summary>
/// A dialog of the Edit or Generate menu (map-editor.md §3; <see cref="Dialogs.EditDialog"/>): its id (what
/// <c>core.mapeditor.dialog</c> names), its name (a text key), its order, what makes it for an open editor, and whether only the
/// Remake format offers it (§6.4).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record EditorDialogType(string Id, string Text, int Order, Func<EditorContext, Dialogs.EditDialog> Create) : IEditorEntry
{
    /// <summary>
    /// Whether only the Remake format offers the dialog (map-editor.md §6.4).
    /// </summary>
    public bool RemakeOnly { get; init; }
}

/// <summary>
/// A tab of the left panel (map-editor.md §4.2): its id, its title (a text key), its order, and what builds its content for an
/// open editor.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record EditorTab(string Id, string Text, int Order, Func<EditorContext, Control> Create) : IEditorEntry;

/// <summary>
/// A region of the screen (map-editor.md §2): what builds the control that <c>mapeditor/screen.xml</c> places under the region's
/// id. Order has no meaning here (the screen file places the regions).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record EditorRegion(string Id, Func<EditorContext, Control> Create) : IEditorEntry
{
    public int Order => 0;
}

/// <summary>
/// A field of the status bar (map-editor.md §2): its id, its name in the list of fields (a text key), its order, whether it is
/// shown before the user chose, and its text for the point under the cursor (null when it has nothing to say). The value is
/// asked every time the cursor or the map changes, so it is cheap.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record StatusField(string Id, string Text, int Order, bool OnAtFirst, Func<EditorContext, EditorPoint?, string?> Value)
    : IEditorEntry;

/// <summary>
/// An overlay of the View menu (map-editor.md §3, View): its id, its name (a text key), its order, whether it shows at first, and
/// what draws it for an open editor (a node added over the map, rebuilt when the map changes; <see cref="IEditorOverlay"/>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record EditorOverlay(string Id, string Text, int Order, bool OnAtFirst, Func<EditorContext, IEditorOverlay> Create)
    : IEditorEntry;

/// <summary>
/// A drawn overlay (<see cref="EditorOverlay"/>): its node, added under the map view while the overlay is switched on, and told of
/// the map's changes.
/// </summary>
[ModApi(Since = "0.3")]
public interface IEditorOverlay : IDisposable
{
    Node3D Node { get; }

    /// <summary>
    /// The edited map changed in these cells (an edit, an undo); the overlay draws them again.
    /// </summary>
    void MapChanged(Sadk.Engine.Simulation.GridRect cells) { }
}

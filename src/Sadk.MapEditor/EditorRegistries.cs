using Godot;
using Sadk.Engine.Simulation;
using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Core.MapEditor;

/// <summary>
/// What every entry of one of the map editor's registries has: an id (a mod's own prefixed with its id), which is the entry's
/// name in its registry, and an order.
/// </summary>
[ModApi(Since = "0.3")]
public interface IEditorEntry
{
    string Id { get; }
    int Order { get; }
}

/// <summary>
/// The map editor's registries as their entries are used (docs/remake/map-editor.md §1: "its parts are open registries";
/// docs/remake/mods.md §14.5): an entry is registered under its id with its order, the latest registration of an id covering
/// the earlier ones while it stands, and listed by its order and then as the ids were first registered. core.mapeditor
/// registers its own parts when it loads; a mod registers its own the same way, and they go with the mod.
/// <code><![CDATA[
/// ctx.Register(MapEditorParts.Modes, new EditorModeType("mymod.paint", "!mymod.paint", 900, c => new PaintMode(c))
///     { Key = Key.U, Icon = "mapeditor/icons/mymod_paint.svg" });
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class EditorEntries
{
    /// <summary>
    /// A key of one of the editor's registries: entries of the same order in the order their ids were first registered.
    /// </summary>
    public static RegistryKey<T> Key<T>(string name) where T : class, IEditorEntry => new(name, RegistryTie.Registration);

    /// <summary>
    /// Registers an entry for the mod, under its id and with its order.
    /// </summary>
    public static IDisposable Register<T>(this ModContext ctx, RegistryKey<T> key, T entry) where T : class, IEditorEntry =>
        ctx.Register(key, entry.Id, entry, entry.Order);

    /// <summary>
    /// Registers an entry for the registrar's owner, under its id and with its order.
    /// </summary>
    public static IDisposable Register<T>(this Registrar to, RegistryKey<T> key, T entry) where T : class, IEditorEntry =>
        to.Register(key, entry.Id, entry, entry.Order);

    /// <summary>
    /// The entries of the current scope, the latest of each id, by <see cref="IEditorEntry.Order"/> and then in the order their
    /// ids were first registered.
    /// </summary>
    public static IReadOnlyList<T> All<T>(this RegistryKey<T> key) where T : class, IEditorEntry
    {
        var entries = key.Current.Entries;
        var all = new T[entries.Count];
        for (int i = 0; i < all.Length; i++) all[i] = entries[i].Value;
        return all;
    }

    /// <summary>
    /// The latest entry of an id in the current scope, or null.
    /// </summary>
    public static T? Get<T>(this RegistryKey<T> key, string id) where T : class, IEditorEntry => key.Current.Find(id)?.Value;
}

/// <summary>
/// What a part does when an editor opens and closes (<see cref="MapEditorParts.Hooks"/>).
/// </summary>
/// <param name="Opened">an editor was opened: its context is complete (the screen built, the first mode set). A part that works
/// in every mode (the cliffs' reach, <see cref="EditorContext.Reach"/>) sets itself up here</param>
/// <param name="Closing">an editor is closing; its context is still whole</param>
[ModApi(Since = "0.4")]
public sealed record EditorHook(Action<EditorContext>? Opened = null, Action<EditorContext>? Closing = null);

/// <summary>
/// The map editor's registries (docs/remake/map-editor.md §2, §4): its editing modes, the tabs of its left panel, the regions of
/// its screen, the fields of its status bar and the overlays of its View menu. Its menus and its icon bar are data, declared with
/// the intents <c>core.mapeditor.addmenuitem</c> and <c>core.mapeditor.addicon</c> (<see cref="MenuItem"/>, <see cref="IconItem"/>).
/// <code><![CDATA[
/// ctx.Register(MapEditorParts.Modes, new EditorModeType("mymod.paint", "!mymod.paint", 900, c => new PaintMode(c))
///     { Key = Key.U, Icon = "mapeditor/icons/mymod_paint.svg" });
/// ]]></code>
/// </summary>
[ModApi(Since = "0.3")]
public static class MapEditorParts
{
    /// <summary>
    /// The editing modes (§4): the editor is always in one of them.
    /// </summary>
    public static readonly RegistryKey<EditorModeType> Modes = EditorEntries.Key<EditorModeType>("core.mapeditor.modes");

    /// <summary>
    /// The tabs of the left panel (§4.2: Objects, Brushes).
    /// </summary>
    public static readonly RegistryKey<EditorTab> Tabs = EditorEntries.Key<EditorTab>("core.mapeditor.tabs");

    /// <summary>
    /// The regions of the screen (§2): what builds each region that <c>mapeditor/screen.xml</c> places.
    /// </summary>
    public static readonly RegistryKey<EditorRegion> Regions = EditorEntries.Key<EditorRegion>("core.mapeditor.regions");

    /// <summary>
    /// The fields of the status bar (§2).
    /// </summary>
    public static readonly RegistryKey<StatusField> StatusFields = EditorEntries.Key<StatusField>("core.mapeditor.statusFields");

    /// <summary>
    /// The overlays the View menu switches (§3, View): drawn over the map view.
    /// </summary>
    public static readonly RegistryKey<EditorOverlay> Overlays = EditorEntries.Key<EditorOverlay>("core.mapeditor.overlays");

    /// <summary>
    /// What the editor keeps beside the map and the game never reads (map-editor.md §6: drawn cliffs), each part an
    /// element of the map package's editor file, written when the map is saved and read when it is opened.
    /// </summary>
    public static readonly RegistryKey<SidecarPart> Sidecar = EditorEntries.Key<SidecarPart>("core.mapeditor.sidecar");

    /// <summary>
    /// The dialogs of the Edit and Generate menus (§3, §3.2–§3.7; <see cref="Dialogs.EditDialog"/>), opened by
    /// <c>core.mapeditor.dialog {id}</c>; a menu entry or icon that opens one is disabled while none is registered for its id.
    /// </summary>
    public static readonly RegistryKey<EditorDialogType> Dialogs = EditorEntries.Key<EditorDialogType>("core.mapeditor.dialogs");

    /// <summary>
    /// What the parts do when an editor opens and closes, by a name of the mod's, called in the order registered
    /// (<see cref="EditorHook"/>).
    /// <code><![CDATA[
    /// ctx.Register(MapEditorParts.Hooks, "mymod.beacons", new EditorHook(Opened: c => c.Memory.Keep("mymod.beacons.height", () => Height, v => Height = v)));
    /// ]]></code>
    /// </summary>
    public static readonly RegistryKey<EditorHook> Hooks = new("core.mapeditor.hooks", RegistryTie.Registration);

    /// <summary>
    /// What a menu entry's check mark asks (the layout's <c>check="&lt;kind&gt;:&lt;id&gt;"</c>, a bare id an overlay's), by the
    /// kind (<see cref="MenuCheck"/>): core.mapeditor's <c>overlay</c>, <c>region</c>, <c>setting</c> and <c>interface</c>, a mod's.
    /// <code><![CDATA[
    /// ctx.Register(MapEditorParts.MenuChecks, new MenuCheck("mymod.beacons", 1000, (c, id) => Beacons.Shown(c, id)));
    /// ]]></code>
    /// </summary>
    [ModApi(Since = "0.4")]
    public static readonly RegistryKey<MenuCheck> MenuChecks = EditorEntries.Key<MenuCheck>("core.mapeditor.menuChecks");

    internal static void RaiseOpened(EditorContext c)
    {
        foreach (var hook in Hooks.Current.Entries) hook.Value.Opened?.Invoke(c);
    }

    internal static void RaiseClosing(EditorContext c)
    {
        foreach (var hook in Hooks.Current.Entries) hook.Value.Closing?.Invoke(c);
    }
}

/// <summary>
/// A part of the editor's file beside the map (<see cref="MapEditorParts.Sidecar"/>): its id (the element's name is
/// <c>Part</c> with this id), what it writes for an open editor (null: nothing to keep) and what it reads back when the map is
/// opened (only when the file has the part); and how what it keeps moves when the map is resized (<see cref="Move"/>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record SidecarPart(string Id, Func<EditorContext, System.Xml.Linq.XElement?> Save, Action<EditorContext, System.Xml.Linq.XElement> Load)
    : IEditorEntry
{
    public int Order => 0;

    /// <summary>
    /// What Resize map does with the part (<see cref="Resize.MapResize.Run"/>): given the old session, the plan and the new session
    /// (with the old one's history), puts what the old one keeps into the new one, moved or scaled with the map; null: the part
    /// starts empty on the new map.
    /// <code><![CDATA[
    /// new SidecarPart("mymod.marks", Save, Load) { Move = (from, plan, into) => Marks(into).MoveFrom(Marks(from), plan.CellToNew) };
    /// ]]></code>
    /// </summary>
    [ModApi(Since = "0.4")]
    public Action<EditorSession, Resize.ResizePlan, EditorSession>? Move { get; init; }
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

    /// <summary>
    /// What the mode keeps of its options between sessions (map-editor.md §2, "The user's choices"), called once for every open
    /// editor before any of its modes is made (<see cref="EditorContext.Memory"/>); null: nothing.
    /// <code><![CDATA[
    /// Keep = c => c.Memory.Keep("mymod.beacons.height", () => Height, v => Height = v),
    /// ]]></code>
    /// </summary>
    [ModApi(Since = "0.4")]
    public Action<EditorContext>? Keep { get; init; }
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

/// <summary>
/// A kind of menu check mark (<see cref="MapEditorParts.MenuChecks"/>): its id (the part of the layout's <c>check</c> before the
/// colon), its order, and whether an entry of an id is checked in an open editor.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record MenuCheck(string Id, int Order, Func<EditorContext, string, bool> IsChecked) : IEditorEntry
{
    /// <summary>The kind of a check without a colon: an overlay shown.</summary>
    public const string Overlay = "overlay";
}

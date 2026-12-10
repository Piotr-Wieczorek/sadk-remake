using Core.MapEditor.Modes;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;

namespace Core.MapEditor;

/// <summary>
/// core.mapeditor (docs/remake/map-editor.md): the map editor, a built-in mod beside core.game and core.mainmenu, built on
/// core.game's simulation (its set-up mode, <see cref="Core.Game.Editing.MapEditing"/>) and renderer. Its mode is
/// <c>core.mapeditor.open</c> (<see cref="MapEditorMode"/>); its menus and its icon bar are the entries the mods declare with
/// <c>core.mapeditor.addmenu</c>, <c>core.mapeditor.addmenuitem</c> and <c>core.mapeditor.addicon</c> (its own in its
/// <c>intents.xml</c>), its editing modes, tabs, regions, status fields and overlays the registrations of
/// <see cref="MapEditorParts"/>. The intents below act on the open editor; without one they do nothing.
/// </summary>
public sealed partial class MapEditorMod : IClientMod
{
    readonly List<MenuDef> menus = new();
    readonly List<MenuItem> items = new();
    readonly List<IconItem> icons = new();
    readonly List<IDisposable> own = new();

    /// <summary>
    /// The menus of the toolbar, in their order.
    /// </summary>
    public IReadOnlyList<MenuDef> Menus => menus.Select((m, i) => (m, i)).OrderBy(x => x.m.Order).ThenBy(x => x.i).Select(x => x.m).ToList();

    /// <summary>
    /// The entries of a menu, in their order.
    /// </summary>
    public IReadOnlyList<MenuItem> ItemsOf(string menu) =>
        items.Where(i => i.Menu == menu).Select((m, i) => (m, i)).OrderBy(x => x.m.Order).ThenBy(x => x.i).Select(x => x.m).ToList();

    /// <summary>
    /// The entries of the icon bar, in their order.
    /// </summary>
    public IReadOnlyList<IconItem> Icons => icons.Select((m, i) => (m, i)).OrderBy(x => x.m.Order).ThenBy(x => x.i).Select(x => x.m).ToList();

    /// <summary>
    /// The menus, entries or icons changed; an open editor builds its bars again.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// The open editor, while <c>core.mapeditor.open</c> is the mode.
    /// </summary>
    internal EditorView? View { get; set; }

    public void OnLoad(ModContext ctx)
    {
        own.Add(MapEditorParts.Modes.Register(new EditorModeType(HeightsMode.Id, "!core.mapeditor.mode.heights", 300, c => new HeightsMode(c))
        {
            Key = Key.H, Icon = "mapeditor/icons/heights.svg",
        }));
        own.Add(EditorScreen.RegisterRegions());
        own.Add(EditorStatus.RegisterFields());
        LoadObjects(own);
        LoadShaping(own);
        LoadTools(own);
        ToolsLoaded(ctx);
    }

    // the editor's parts, each in a file of its own (MapEditorMod.Objects.cs, .Shaping.cs, .Tools.cs): their registrations go
    // into the list, which OnUnload disposes
    partial void LoadObjects(List<IDisposable> registrations);
    partial void LoadShaping(List<IDisposable> registrations);
    partial void LoadTools(List<IDisposable> registrations);

    public void OnUnload(ModContext ctx)
    {
        ToolsUnloaded(ctx);
        foreach (var r in own) r.Dispose();
        own.Clear();
    }

    /// <summary>
    /// Declares a menu of the toolbar, or replaces the one of the same id.
    /// </summary>
    [Handler("core.mapeditor.addmenu")]
    void AddMenu(MenuDef menu)
    {
        menus.RemoveAll(m => m.Id == menu.Id);
        menus.Add(menu);
        Changed?.Invoke();
    }

    /// <summary>
    /// Adds a menu entry, or replaces the entry of the same id.
    /// </summary>
    [Handler("core.mapeditor.addmenuitem")]
    void AddMenuItem(MenuItem item)
    {
        items.RemoveAll(i => i.Id == item.Id);
        items.Add(item);
        Changed?.Invoke();
    }

    /// <summary>
    /// Takes the menu entry of the id away.
    /// </summary>
    [Handler("core.mapeditor.removemenuitem")]
    void RemoveMenuItem(EntryId item)
    {
        if (items.RemoveAll(i => i.Id == item.Id) > 0) Changed?.Invoke();
    }

    /// <summary>
    /// Adds an entry of the icon bar, or replaces the one of the same id.
    /// </summary>
    [Handler("core.mapeditor.addicon")]
    void AddIcon(IconItem icon)
    {
        icons.RemoveAll(i => i.Id == icon.Id);
        icons.Add(icon);
        Changed?.Invoke();
    }

    /// <summary>
    /// Takes the icon bar's entry of the id away.
    /// </summary>
    [Handler("core.mapeditor.removeicon")]
    void RemoveIcon(EntryId icon)
    {
        if (icons.RemoveAll(i => i.Id == icon.Id) > 0) Changed?.Invoke();
    }

    /// <summary>
    /// <c>core.mapeditor.mode {id}</c>: the open editor switches to the mode.
    /// </summary>
    [Handler("core.mapeditor.mode")]
    void Mode(EntryId mode) => View?.Context?.SetMode(mode.Id);

    /// <summary>
    /// Edit, Undo (map-editor.md §5).
    /// </summary>
    [Handler("core.mapeditor.undo")]
    void Undo() => View?.Context?.Undo();

    /// <summary>
    /// Edit, Delete selected objects (Delete): every object in the selection taken away, one undo step (map-editor.md §4.3,
    /// Select).
    /// </summary>
    [Handler("core.mapeditor.selection.delete")]
    void DeleteSelection() => View?.Context?.DeleteSelection();

    /// <summary>
    /// Edit, Redo (map-editor.md §5).
    /// </summary>
    [Handler("core.mapeditor.redo")]
    void Redo() => View?.Context?.Redo();

    /// <summary>
    /// <c>core.mapeditor.overlay {id}</c>: a View menu entry switches the overlay of the id on or off.
    /// </summary>
    [Handler("core.mapeditor.overlay")]
    void Overlay(EntryId overlay) => View?.ToggleOverlay(overlay.Id);

    /// <summary>
    /// <c>core.mapeditor.region {id}</c>: a View menu entry shows or hides a region of the screen (the toolbar, the status bar,
    /// the object list, the minimap).
    /// </summary>
    [Handler("core.mapeditor.region")]
    void Region(EntryId region) => View?.Screen?.ToggleRegion(region.Id);

    /// <summary>
    /// File, Exit editor: back to where the editor was opened from (the main menu).
    /// </summary>
    [Handler("core.mapeditor.exit")]
    void Exit() => View?.Exit();
}

/// <summary>
/// A menu of the editor's toolbar (<c>core.mapeditor.addmenu</c>): its id, its title (a text key) and its order.
/// </summary>
public sealed record MenuDef(string Id, string Text, int Order = 0);

/// <summary>
/// An entry of a menu (<c>core.mapeditor.addmenuitem</c>): its id, the menu it stands in, its text (a text key), the intent it
/// emits with its parameters (none: the entry is shown disabled, a part not built yet), its order, its shortcut (<c>Ctrl+Z</c>),
/// the overlay or region whose state it shows as a check box (View), a separator before it, and whether only the Remake format
/// offers it (map-editor.md §6.4).
/// </summary>
public sealed record MenuItem(string Id, string Menu, string Text, string? Emit = null, string? Params = null, int Order = 0,
    string? Shortcut = null, string? Check = null, bool Separator = false, bool RemakeOnly = false);

/// <summary>
/// An entry of the icon bar (<c>core.mapeditor.addicon</c>): its id, its icon (an SVG of the virtual file system), its tooltip
/// (a text key), the intent it emits with its parameters, its order, the mode it stays pressed for while that mode is active,
/// and a separator before it (map-editor.md §2, the icon bar).
/// </summary>
public sealed record IconItem(string Id, string? Icon = null, string Text = "", string? Emit = null, string? Params = null, int Order = 0,
    string? Mode = null, bool Separator = false);

/// <summary>
/// The parameters of an intent that names one thing by its id.
/// </summary>
public sealed record EntryId(string Id);

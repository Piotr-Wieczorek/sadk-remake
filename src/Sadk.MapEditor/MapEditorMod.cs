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
        RegisterEntries(ctx.Registrar);
        ToolsLoaded(ctx);
    }

    /// <summary>
    /// core.mapeditor's entries of the open registries (docs/remake/mods.md §14.5), as <see cref="OnLoad"/> registers them
    /// when the mod set loads: the modes, tabs, regions, status fields, overlays, dialogs, checks, generators and the other
    /// parts of the editor. A tool or a test that loads no client mod set registers them so, for an owner of its choice.
    /// </summary>
    [ModApi(Since = "0.4")]
    public void RegisterEntries(Registrar to)
    {
        to.Register(MapEditorParts.Modes, new EditorModeType(HeightsMode.Id, "!core.mapeditor.mode.heights", 300, c => new HeightsMode(c))
        {
            Key = Key.H, Icon = "mapeditor/icons/heights.svg",
        });
        EditorScreen.RegisterRegions(to);
        EditorStatus.RegisterFields(to);
        foreach (var check in EditorScreen.OwnChecks) to.Register(MapEditorParts.MenuChecks, check);
        LoadObjects(to, own);
        LoadShaping(to, own);
        LoadTools(to, own);
        LoadFormat(to, own);
        LoadImport(to, own);
        LoadLogic(to, own);
        LoadGenerate(to, own);
        LoadMirror(to, own);
        LoadResize(to, own);
        LoadEnvironment(to, own);
        LoadTribes(to, own);
        LoadPlaced(to, own);
        LoadMods(to, own);
        LoadScripts(to, own);
        LoadContent(to, own);
        LoadLooks(to, own);
    }

    // the editor's parts, each in a file of its own (MapEditorMod.Objects.cs, .Shaping.cs, .Tools.cs): their registrations go
    // into the list, which OnUnload disposes
    partial void LoadObjects(Registrar to, List<IDisposable> registrations);
    partial void LoadShaping(Registrar to, List<IDisposable> registrations);
    partial void LoadTools(Registrar to, List<IDisposable> registrations);
    // version 2 (map-editor.md §9): the Original format (MapEditorMod.Format.cs), Swap objects and the logical editor
    // (MapEditorMod.Logic.cs), the Generate menu (MapEditorMod.Generate.cs)
    partial void LoadFormat(Registrar to, List<IDisposable> registrations);
    // File, Import (MapEditorMod.Import.cs)
    partial void LoadImport(Registrar to, List<IDisposable> registrations);
    partial void LoadLogic(Registrar to, List<IDisposable> registrations);
    partial void LoadGenerate(Registrar to, List<IDisposable> registrations);
    // version 2, round 2: the Mirror mode (MapEditorMod.Mirror.cs), Resize map (MapEditorMod.Resize.cs), Environment and the
    // Water shader (MapEditorMod.Environment.cs)
    partial void LoadMirror(Registrar to, List<IDisposable> registrations);
    partial void LoadResize(Registrar to, List<IDisposable> registrations);
    partial void LoadEnvironment(Registrar to, List<IDisposable> registrations);
    // Sacrifices and starting goods (MapEditorMod.Tribes.cs)
    partial void LoadTribes(Registrar to, List<IDisposable> registrations);
    // version 3, round 1: buildings, ships and chests (MapEditorMod.Placed.cs)
    partial void LoadPlaced(Registrar to, List<IDisposable> registrations);
    // version 3, round 2: the mods of a map (MapEditorMod.Mods.cs)
    partial void LoadMods(Registrar to, List<IDisposable> registrations);
    // version 3, round 2: a map's C# script (MapEditorMod.Scripts.cs)
    partial void LoadScripts(Registrar to, List<IDisposable> registrations);
    // version 3, round 3: the map's own textures and sounds (MapEditorMod.Content.cs)
    partial void LoadContent(Registrar to, List<IDisposable> registrations);
    // the map's own ground looks (MapEditorMod.Looks.cs)
    partial void LoadLooks(Registrar to, List<IDisposable> registrations);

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
    [Handler(DeleteSelectionIntent)]
    void DeleteSelection() => View?.Context?.DeleteSelection();

    /// <summary>
    /// Edit, Redo (map-editor.md §5).
    /// </summary>
    [Handler("core.mapeditor.redo")]
    void Redo() => View?.Context?.Redo();

    /// <summary>
    /// The intent that opens an Edit or Generate dialog: <c>core.mapeditor.dialog {id}</c> (<see cref="MapEditorParts.Dialogs"/>).
    /// </summary>
    public const string DialogIntent = "core.mapeditor.dialog";

    /// <summary>
    /// Edit, Delete selected objects: <c>core.mapeditor.selection.delete</c> (its shortcut Delete acts only while something is
    /// selected; otherwise Delete turns the camera).
    /// </summary>
    public const string DeleteSelectionIntent = "core.mapeditor.selection.delete";

    /// <summary>
    /// <c>core.mapeditor.dialog {id}</c>: opens the dialog of the id (map-editor.md §3), or brings the open one to the front.
    /// </summary>
    [Handler(DialogIntent)]
    void Dialog(EntryId dialog) => View?.OpenDialog(dialog.Id);

    /// <summary>
    /// <c>core.mapeditor.dialog.collect {id}</c>: the open dialog's Collect, as its button (for script flows).
    /// </summary>
    [Handler("core.mapeditor.dialog.collect")]
    void DialogCollect(EntryId dialog) => View?.Dialog(dialog.Id)?.CollectNow();

    /// <summary>
    /// <c>core.mapeditor.dialog.apply {id}</c>: the open dialog's Apply, as its button (for script flows).
    /// </summary>
    [Handler("core.mapeditor.dialog.apply")]
    void DialogApply(EntryId dialog) => View?.Dialog(dialog.Id)?.ApplyNow();

    /// <summary>
    /// <c>core.mapeditor.dialog.close {id}</c>: closes the open dialog.
    /// </summary>
    [Handler("core.mapeditor.dialog.close")]
    void DialogClose(EntryId dialog) => View?.Dialog(dialog.Id)?.Close();

    /// <summary>
    /// <c>core.mapeditor.dialog.preset {id, preset}</c>: the open dialog loads the preset of its kind, as its presets row does.
    /// </summary>
    [Handler("core.mapeditor.dialog.preset")]
    void DialogPreset(DialogPresetParams p) => View?.Dialog(p.Id)?.ChoosePreset(p.Preset);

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
    /// <c>core.mapeditor.toolbar {place}</c>: View, Toolbar: where the icon bar stands, <c>horizontal</c>, <c>off</c>,
    /// <c>before</c> or <c>after</c> the object list (<see cref="EditorSettings.Toolbar"/>); kept for the next session.
    /// </summary>
    [Handler("core.mapeditor.toolbar")]
    void ToolbarPlace(ToolbarParams p)
    {
        string[] places = [EditorSettings.ToolbarHorizontal, EditorSettings.ToolbarOff, EditorSettings.ToolbarBefore, EditorSettings.ToolbarAfter];
        if (!places.Contains(p.Place) || View?.Context?.Mod.Settings is not { } settings) return;
        EditorSettings.Put(settings, EditorSettings.Toolbar, p.Place);
        View.Screen?.Rebuild();
    }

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
/// the overlay or region whose state it shows as a check box (View; <c>setting:name=value</c> a radio entry checked while the
/// editor's setting has the value), a separator before it, whether only the Remake format offers it (map-editor.md §6.4), and
/// a submenu: the menu id whose entries open beside it (View, Toolbar; its entries name that id as their menu).
/// </summary>
public sealed record MenuItem(string Id, string Menu, string Text, string? Emit = null, string? Params = null, int Order = 0,
    string? Shortcut = null, string? Check = null, bool Separator = false, bool RemakeOnly = false, string? Submenu = null);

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

/// <summary>
/// The parameters of <c>core.mapeditor.toolbar</c>.
/// </summary>
public sealed record ToolbarParams(string Place);

/// <summary>
/// The parameters of <c>core.mapeditor.dialog.preset</c>: the dialog's id and the preset's.
/// </summary>
public sealed record DialogPresetParams(string Id, string Preset);

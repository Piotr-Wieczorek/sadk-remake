using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// The parts around the modes (docs/remake/map-editor.md §2, §3, §6, §8): the File menu (new, open, save, save as, render, the maps
/// opened last, test play), the View menu's overlays (the map's data, the grids) and the minimap, the Tools (check map,
/// game speed, hardware cursor, statistics), Move to, Help and the status bar's fields. Their menu entries and icons are
/// declared in core.mapeditor's <c>intents.xml</c>; the handlers below act on the open editor.
/// </summary>
public sealed partial class MapEditorMod
{
    EditorStash? stash;

    partial void LoadTools(Registrar to, List<IDisposable> registrations)
    {
        EditorOverlays.Register(to);
        MapDataLayers.Register(to);
        MapChecks.RegisterOwn(to);
        to.Register(MapEditorParts.Regions, new EditorRegion(MinimapId, EditorMinimap.Create));
    }

    /// <summary>
    /// The minimap's region (map-editor.md §2), placed by <c>mapeditor/screen.xml</c>.
    /// </summary>
    public const string MinimapId = "core.mapeditor.minimap";

    // with the mod's context: the settings stage, the saved maps' layer of the file system, the intents of a handler that runs
    // without an open editor
    partial void ToolsLoaded(ModContext ctx);
    partial void ToolsUnloaded(ModContext ctx);

    partial void ToolsLoaded(ModContext ctx)
    {
        intents = ctx.Intents;
        EditorMaps.Mount(ctx.Vfs);
        vfs = ctx.Vfs;
        if (Godot.Engine.GetMainLoop() is SceneTree tree) tree.Root.FocusEntered += RefreshMaps;
    }

    VirtualFileSystem? vfs;

    // back in the game's window (from the file browser of File, Open user maps folder): maps copied in or out are listed
    void RefreshMaps()
    {
        if (vfs is not null) EditorMaps.Refresh(vfs);
    }

    partial void ToolsUnloaded(ModContext ctx)
    {
        if (Godot.Engine.GetMainLoop() is SceneTree tree) tree.Root.FocusEntered -= RefreshMaps;
        vfs = null;
        var forgotten = stash;
        stash = null;
        if (forgotten is not null) Worlds.Forget(forgotten.Session);
        TestPlayMaps.Unmount(ctx.Vfs);
        EditorMaps.Unmount(ctx.Vfs);
    }

    /// <summary>
    /// Puts a session aside for <c>core.mapeditor.open?resume=true</c> (File, New; test play).
    /// </summary>
    internal void Stash(EditorStash s) => stash = s;

    /// <summary>
    /// Who lets the editor's worlds go (docs/remake/mod-api.md M4): the sessions the views show and the one put aside keep theirs.
    /// </summary>
    internal EditorWorldDrops Worlds => worlds ??= new(() => stash?.Session);

    EditorWorldDrops? worlds;

    /// <summary>
    /// The package of the session put aside; null when none is, or when its map was never saved.
    /// </summary>
    internal string? StashedMap => stash?.Session.PackagePath;

    /// <summary>
    /// The session put aside, taken (null when there is none).
    /// </summary>
    internal EditorStash? TakeStash()
    {
        var s = stash;
        stash = null;
        return s;
    }

    /// <summary>
    /// Forgets a session put aside, and the test play's map with it (the editor opened another map).
    /// </summary>
    internal void DropStash(VirtualFileSystem vfs)
    {
        var forgotten = stash;
        stash = null;
        if (forgotten is not null) Worlds.Forget(forgotten.Session);
        TestPlayMaps.Unmount(vfs);
    }

    // ── File (§3) ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// File, New: <c>core.mapeditor.new {width?, height?, ground?, name?, elevation?}</c> makes the empty map at once when the size is
    /// given (<c>ground</c> a pattern's registry key, the original's meadow when absent); without it the dialog asks.
    /// </summary>
    [Handler("core.mapeditor.new")]
    void New(NewMapParams p) => View?.New(p);

    /// <summary>
    /// File, Open: <c>core.mapeditor.openmap {map?}</c> opens the package at once, or lists them in a dialog.
    /// </summary>
    [Handler("core.mapeditor.openmap")]
    void OpenMap(OpenMapParams p) => View?.OpenMap(p.Map);

    /// <summary>
    /// File, Open user maps folder: the folder the editor saves into (<c>&lt;user data&gt;/maps</c>, made when missing) shown in
    /// the system's file browser, to copy maps in and out (the maintainer, 2026-12-11); back in the game, the map lists show
    /// what changed (<see cref="EditorMaps.Refresh"/>).
    /// </summary>
    [Handler("core.mapeditor.mapsfolder")]
    void MapsFolder()
    {
        Directory.CreateDirectory(EditorMaps.Folder);
        var error = OS.ShellShowInFileManager(EditorMaps.Folder, true);
        if (error != Error.Ok) GD.PushWarning($"core.mapeditor: the maps folder {EditorMaps.Folder} did not open: {error}");
        View?.Context?.Say(string.Format(Locale.Fetch("!core.mapeditor.file.folderopened"), EditorMaps.Folder));
    }

    /// <summary>
    /// File, Save (Ctrl + S).
    /// </summary>
    [Handler("core.mapeditor.save")]
    void Save() => View?.Save(null);

    /// <summary>
    /// File, Save as (Ctrl + Shift + S): <c>core.mapeditor.saveas {name?}</c> saves under the name at once, or asks for one.
    /// </summary>
    [Handler("core.mapeditor.saveas")]
    void SaveAs(SaveAsParams p) => View?.SaveAs(p.Name);

    /// <summary>
    /// File, one of the maps opened last: <c>core.mapeditor.recent {index}</c>.
    /// </summary>
    [Handler("core.mapeditor.recent")]
    void Recent(RecentParams p) => View?.OpenRecent(p.Index);

    /// <summary>
    /// File, Render map (§3.1): <c>core.mapeditor.render {width?, height?, file?, overlays?}</c> renders at once when a file is
    /// given, or opens the dialog.
    /// </summary>
    [Handler("core.mapeditor.render")]
    void Render(RenderParams p) => View?.RenderMap(p);

    /// <summary>
    /// Test play (§8): the map started as a free game without saving it, and back into the editor where it was left.
    /// </summary>
    [Handler("core.mapeditor.testplay")]
    void Play() => View?.TestPlay();

    /// <summary>
    /// Test play with setup (§8; Shift + F5): the free game's setup over the editor, on the map as it stands.
    /// </summary>
    [Handler("core.mapeditor.testplay.setup")]
    void PlayWithSetup() => View?.TestPlayWithSetup();

    /// <summary>
    /// The setup's Start for a test play (<see cref="TestPlayMaps.StartIntent"/>, with <c>core.game.match</c>'s parameters): the
    /// session put aside, then the match.
    /// </summary>
    [Handler(TestPlayMaps.StartIntent)]
    void StartSetupPlay(Intent match) => View?.StartSetupPlay(match);

    /// <summary>
    /// Back from a test play: the session put aside taken up again.
    /// </summary>
    [Handler("core.mapeditor.resume")]
    void Resume() => intents?.Emit(Intent.Parse("core.mapeditor.open?resume=true"));

    // ── View (§3) ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// View, Map data: the window of every overlay of the map's data with their legend.
    /// </summary>
    [Handler("core.mapeditor.mapdata")]
    void ShowMapData() => View?.ShowMapData();

    // ── Tools (§3) ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Tools, Check map.
    /// </summary>
    [Handler("core.mapeditor.check")]
    void Check() => View?.CheckMap();

    /// <summary>
    /// Tools, Game speed: <c>core.mapeditor.speed {value?}</c> sets the presentation's speed, or lists the speeds.
    /// </summary>
    [Handler("core.mapeditor.speed")]
    void Speed(SpeedParams p) => View?.GameSpeed(p.Value);

    /// <summary>
    /// Tools, Hardware cursor: the system's mouse pointer instead of the game's drawn one, and back.
    /// </summary>
    [Handler("core.mapeditor.cursor")]
    void Cursor() => EditorView.ToggleHardwareCursor();

    /// <summary>
    /// Tools, Statistics.
    /// </summary>
    [Handler("core.mapeditor.statistics")]
    void Statistics() => View?.ShowStatistics();

    // ── Move to, Help (§3) ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Move to: <c>core.mapeditor.moveto {player?, point?}</c> moves the view to a named point (1, 2, … in the points' order), to
    /// that player's start position (1, 2, …), or to the map's centre without either.
    /// </summary>
    [Handler("core.mapeditor.moveto")]
    void MoveTo(MoveToParams p) => View?.MoveTo(p.Player, p.Point);

    /// <summary>
    /// Help (F1): the handbook, opened beside the editor with the system's default program.
    /// </summary>
    [Handler("core.mapeditor.help")]
    void Help() => View?.ShowHandbook();

    /// <summary>
    /// Help, Keys and mouse buttons: the list of what is bound, in a window.
    /// </summary>
    [Handler("core.mapeditor.help.keys")]
    void HelpKeys() => View?.ShowHelp();

    IntentEmitter? intents;

    /// <summary>
    /// Replaces the menu entries whose ids start with a prefix by others (the maps opened last, Move to's players), with one
    /// rebuild of the bars and none when nothing changed.
    /// </summary>
    internal void ReplaceMenuItems(string prefix, IReadOnlyList<MenuItem> with)
    {
        var have = items.Where(i => i.Id.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        if (have.SequenceEqual(with)) return;
        items.RemoveAll(i => i.Id.StartsWith(prefix, StringComparison.Ordinal));
        items.AddRange(with);
        Changed?.Invoke();
    }
}

/// <summary>
/// The parameters of <c>core.mapeditor.new</c>.
/// </summary>
public sealed record NewMapParams(int Width = 0, int Height = 0, string? Ground = null, string? Name = null, int Elevation = 0);

/// <summary>
/// The parameters of <c>core.mapeditor.openmap</c>.
/// </summary>
public sealed record OpenMapParams(string? Map = null);

/// <summary>
/// The parameters of <c>core.mapeditor.saveas</c>.
/// </summary>
public sealed record SaveAsParams(string? Name = null);

/// <summary>
/// The parameters of <c>core.mapeditor.recent</c>.
/// </summary>
public sealed record RecentParams(int Index = 0);

/// <summary>
/// The parameters of <c>core.mapeditor.render</c>: the picture's size in pixels (the setting's when 0), its file (the dialog asks
/// without one), whether the overlays shown are drawn into it.
/// </summary>
public sealed record RenderParams(int Width = 0, int Height = 0, string? File = null, bool Overlays = false);

/// <summary>
/// The parameters of <c>core.mapeditor.speed</c>: the speed (0: the list).
/// </summary>
public sealed record SpeedParams(float Value = 0);

/// <summary>
/// The parameters of <c>core.mapeditor.moveto</c>: the player (1, 2, …; 0 the map's centre) or the named point (1, 2, …).
/// </summary>
public sealed record MoveToParams(int Player = 0, int Point = 0);

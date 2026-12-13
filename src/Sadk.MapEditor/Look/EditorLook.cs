using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Presentation.Ui;

namespace Core.MapEditor;

/// <summary>
/// The type variations of the editor's screen (docs/remake/map-editor.md §2, the look), declared on the game theme's in
/// core.mapeditor's <c>ui/theme.tres</c> (the plain look) and styled anew in its <c>ui/mapeditor.tres</c> (the game's look,
/// <see cref="EditorLook"/>); a mod restyles them in either file of its own.
/// </summary>
[ModApi(Since = "0.3")]
public static class EditorVariations
{
    /// <summary>
    /// <c>PanelContainer</c>: a bar of the screen (the menu bar, the icon bar, the status bar).
    /// </summary>
    public const string Bar = "MapEditorBar";

    /// <summary>
    /// <c>PanelContainer</c>: a panel of the screen (the left panel, the current tool's panel).
    /// </summary>
    public const string Panel = "MapEditorPanel";

    /// <summary>
    /// <c>PanelContainer</c>: the minimap's region, under its frame.
    /// </summary>
    public const string Minimap = "MapEditorMinimap";

    /// <summary>
    /// <c>Button</c>: an icon of the icon bar; its icon <see cref="MarkedIcon"/> is drawn over it while its mode is active. Drawn flat
    /// in the plain look.
    /// </summary>
    public const string IconButton = "MapEditorIconButton";

    /// <summary>
    /// The icon of <see cref="IconButton"/> drawn over an icon whose mode is active, centred at its own size (the round buttons'
    /// highlight ring).
    /// </summary>
    public const string MarkedIcon = "marked";
}

/// <summary>
/// The editor's look (docs/remake/map-editor.md §2, the look): the theme on the editor's screen, which every control of the editor
/// (its regions, a mod's regions and tabs, the dialogs, windows, menus and tooltips) takes and nothing else does, so the main menu
/// and the in-match interface keep the game's theme. It is the game's theme (<see cref="UiTheme.Current"/>, the editor's
/// variations included: <see cref="EditorVariations"/>) with, in the game's look (View, Look, at first;
/// <see cref="EditorSettings.LookGame"/>), every layer's <see cref="File"/> laid over it, bottom to top
/// (<see cref="UiTheme.Layered"/>), so a mod's file holds only what it changes. core.mapeditor's file styles Godot's controls
/// with regions of the converted installation's interface atlases, named by their <c>vfs://</c> paths (the in-match layouts'
/// bars, buttons, drop-downs, scroll bars, sliders, tabs, frames and tooltips), and the engine's fonts; no picture of the
/// original is in the repository. The plain look (<see cref="EditorSettings.LookPlain"/>) leaves the file out: Godot's controls
/// as the game's theme draws them. The minimap's round frame and its mask are the in-match minimap's (<c>menuingame.xml</c>
/// <c>miniMap</c>, <c>miniMapBorder</c>; <see cref="MinimapFrame"/>), drawn by the minimap itself in the game's look.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class EditorLook
{
    /// <summary>
    /// The editor's theme file of the game's look in each layer.
    /// </summary>
    public const string File = "ui/mapeditor.tres";

    readonly ModSettings settings;
    readonly List<string> problems = new();

    public EditorLook(ModSettings settings)
    {
        this.settings = settings;
        Refresh();
    }

    /// <summary>
    /// The theme on the editor's screen: one object for the editor's life, refilled when the look changes.
    /// </summary>
    public Theme Theme { get; } = new();

    /// <summary>
    /// Whether the game's look is shown (else plain).
    /// </summary>
    public bool Game { get; private set; }

    /// <summary>
    /// The files of the last <see cref="Refresh"/> that were left out, and why.
    /// </summary>
    public IReadOnlyList<string> Problems => problems;

    /// <summary>
    /// Whether the editor's settings choose the game's look.
    /// </summary>
    public static bool IsGame(ModSettings? s) =>
        s is null || EditorSettings.Text(s, EditorSettings.Look, EditorSettings.LookGame) != EditorSettings.LookPlain;

    /// <summary>
    /// Fills <see cref="Theme"/> again for the look the settings choose; every control under the screen follows at once.
    /// </summary>
    public void Refresh()
    {
        problems.Clear();
        Game = IsGame(settings);
        var made = new Theme();
        made.MergeWith(UiTheme.Current);
        if (Game) made.MergeWith(UiTheme.Layered(File, problems));
        foreach (var p in problems) GD.PushWarning($"core.mapeditor: {p}");
        UiTheme.Clear(Theme);
        Theme.MergeWith(made);
    }
}

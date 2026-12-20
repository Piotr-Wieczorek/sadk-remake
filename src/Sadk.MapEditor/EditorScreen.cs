using System.Xml.Linq;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Intents;
using Sadk.Engine.Settings;
using Sadk.Engine.Text;
using Sadk.Presentation.Settings;
using Sadk.Presentation.Ui;

namespace Core.MapEditor;

/// <summary>
/// The editor's screen (docs/remake/map-editor.md §2): the regions that <c>mapeditor/screen.xml</c> places around the map view,
/// each built by what registered its id (<see cref="MapEditorParts.Regions"/>). core.mapeditor's own: the menu bar and the icon
/// bar (the entries the mods declare), the left panel (the registered tabs), the current tool's panel and the status bar; a mod
/// moves, sizes or drops a region by overlaying the screen file, and adds one by registering a builder and naming it there. The
/// controls take the editor's look (<see cref="EditorLook"/>, View, Look: the game's or Godot's plain one), which the screen's root
/// lays over the game's theme; the regions take its variations. The left panel's edge is dragged to widen it, its width kept in the
/// editor's settings (<see cref="EditorSettings.LeftPanelWidth"/>; the screen file's width at first).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class EditorScreen : IDisposable
{
    /// <summary>
    /// The screen file in the virtual file system.
    /// </summary>
    public const string File = "mapeditor/screen.xml";

    public const string MenuBarId = "core.mapeditor.menubar";
    public const string IconBarId = "core.mapeditor.iconbar";
    public const string LeftPanelId = "core.mapeditor.leftpanel";
    public const string ToolPanelId = "core.mapeditor.toolpanel";
    public const string StatusBarId = "core.mapeditor.statusbar";

    readonly MapEditorMod mod;
    readonly EditorContext context;
    readonly Dictionary<string, Control> regions = new(StringComparer.Ordinal);
    readonly Control root;
    readonly List<(MenuItem Item, InputEventKey Key)> shortcuts = new();
    readonly List<(Button Button, IconItem Item)> iconButtons = new();
    readonly List<(PopupMenu Menu, int Index, MenuItem Item)> checks = new();
    // the corner regions that fit their content (a bottom corner's `top`): the region, its least height, the line it grows up to
    readonly List<(Control Region, int Height, int Top)> growing = new();
    Control? view;
    bool dirty = true;

    internal EditorScreen(MapEditorMod mod, EditorContext context, Control ui)
    {
        this.mod = mod;
        this.context = context;
        context.Screen = this;
        // the editor's look on its root alone: the screen, its dialogs and windows take it, the rest of the game keeps its theme
        Look = new EditorLook(context.Mod.Settings);
        ui.Theme = Look.Theme;
        root = new Control { Name = "Screen", MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        ui.AddChild(root);
        Build();
        mod.Changed += Rebuild;
        MapEditorParts.Regions.Current.Changed += Rebuild;
        MapEditorParts.Tabs.Current.Changed += Rebuild;
        MapEditorParts.Modes.Current.Changed += Rebuild;
        MapEditorParts.Dialogs.Current.Changed += Rebuild;
        context.Session.FormatChanged += Rebuild;
        context.ModeChanged += Refresh;
        context.MessageChanged += Refresh;
        context.Session.History.Changed += Refresh;
        context.MapEdited += _ => Refresh();
    }

    /// <summary>
    /// The control of a region, or null when the screen file does not place it or no builder is registered for it.
    /// </summary>
    public Control? Region(string id) => regions.GetValueOrDefault(id);

    /// <summary>
    /// The editor's look on the screen's root.
    /// </summary>
    public EditorLook Look { get; }

    /// <summary>
    /// The look the settings choose is shown (View, Look): the theme is filled again and the regions built again with its variations.
    /// </summary>
    public void ShowLook()
    {
        Look.Refresh();
        Rebuild();
    }

    /// <summary>
    /// The narrowest the left panel is dragged, in pixels (the remake's own).
    /// </summary>
    public static int LeftPanelLeast { get; set; } = 160;

    /// <summary>
    /// Shows or hides a region (the View menu).
    /// </summary>
    public void ToggleRegion(string id)
    {
        if (regions.TryGetValue(id, out var r)) r.Visible = !r.Visible;
        FitHeader();
        Refresh();
    }

    /// <summary>
    /// Something the bars show changed (the mode, the history, a message, an overlay): they show it on the next frame.
    /// </summary>
    public void Refresh() => dirty = true;

    /// <summary>
    /// Builds the regions again (a place changed: View, Toolbar).
    /// </summary>
    public void Rebuild()
    {
        foreach (var c in root.GetChildren()) c.QueueFree();
        regions.Clear();
        shortcuts.Clear();
        iconButtons.Clear();
        checks.Clear();
        Build();
    }

    // ── The regions ──────────────────────────────────────────────────────────────────────────────────────────────────

    void Build()
    {
        var main = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        main.AddThemeConstantOverride("separation", 0);
        main.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(main);
        // the top rows, ending beside a region in the window's top corner
        var header = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        foreach (var side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) header.AddThemeConstantOverride(side, 0);
        var tops = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        tops.AddThemeConstantOverride("separation", 0);
        header.AddChild(tops);
        main.AddChild(header);
        var windowCorners = new List<(Control Control, bool Right, int Width)>();
        string toolbar = EditorSettings.Text(context.Mod.Settings, EditorSettings.Toolbar, EditorSettings.ToolbarHorizontal);
        Control? iconBar = null;
        var middle = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        var centre = view = new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        growing.Clear();
        var lefts = new List<Control>();
        var rights = new List<Control>();
        var bottoms = new List<Control>();
        foreach (var e in Places())
        {
            string id = (string?)e.Attribute("id") ?? "";
            if (MapEditorParts.Regions.Get(id) is not { } builder)
            {
                GD.PushWarning($"core.mapeditor: {File}: no builder for the region '{id}'");
                continue;
            }
            var control = builder.Create(context);
            control.Name = id.Replace('.', '_');
            regions[id] = control;
            int width = (int?)e.Attribute("width") ?? (int?)e.Attribute("size") ?? 0;
            int height = (int?)e.Attribute("height") ?? 0;
            string dock = (string?)e.Attribute("dock") ?? "top";
            // View, Toolbar: the icon bar off, or upright beside the object list (EditorSettings.Toolbar)
            if (id == IconBarId)
            {
                if (toolbar == EditorSettings.ToolbarOff) control.Visible = false;
                else if (toolbar is EditorSettings.ToolbarBefore or EditorSettings.ToolbarAfter)
                {
                    iconBar = control;
                    continue;
                }
            }
            switch (dock)
            {
                case "top": tops.AddChild(control); break;
                case "windowtopleft" or "windowtopright":
                    bool right = dock.EndsWith("right", StringComparison.Ordinal);
                    control.AnchorLeft = control.AnchorRight = right ? 1 : 0;
                    control.AnchorTop = control.AnchorBottom = 0;
                    control.OffsetLeft = right ? -width : 0;
                    control.OffsetRight = right ? 0 : width;
                    control.OffsetTop = 0;
                    control.OffsetBottom = height;
                    windowCorners.Add((control, right, width));
                    break;
                case "bottom": bottoms.Add(control); break;
                case "left":
                    control.CustomMinimumSize = new Vector2(width, control.CustomMinimumSize.Y);
                    lefts.Add(control);
                    break;
                case "right":
                    control.CustomMinimumSize = new Vector2(width, control.CustomMinimumSize.Y);
                    rights.Add(control);
                    break;
                case var corner:
                    Float(centre, control, corner, width, height);
                    if (corner.StartsWith("bottom", StringComparison.Ordinal) && (int?)e.Attribute("top") is int top)
                        growing.Add((control, height, top));
                    break;
            }
        }
        if (iconBar is not null)
        {
            int panel = regions.TryGetValue(LeftPanelId, out var leftPanel) ? lefts.IndexOf(leftPanel) : -1;
            int at = toolbar == EditorSettings.ToolbarBefore ? Math.Max(panel, 0) : panel < 0 ? lefts.Count : panel + 1;
            lefts.Insert(at, iconBar);
        }
        main.AddChild(middle);
        if (regions.GetValueOrDefault(LeftPanelId) is { } objectList && lefts.Contains(objectList)) Split(middle, lefts, objectList, centre);
        else
        {
            foreach (var c in lefts) middle.AddChild(c);
            middle.AddChild(centre);
        }
        foreach (var c in rights) (centre.GetParent() ?? middle).AddChild(c);
        foreach (var c in bottoms) main.AddChild(c);
        // over the top rows and the map view's corner, flush with the window's
        foreach (var c in windowCorners) root.AddChild(c.Control);
        cornersShown = windowCorners;
        this.header = header;
        FitHeader();
        dirty = true;
    }

    List<(Control Control, bool Right, int Width)> cornersShown = new();
    MarginContainer? header;

    // the top rows end beside the regions shown in the window's top corners
    void FitHeader()
    {
        if (header is null) return;
        int Room(bool right) => cornersShown.Where(c => c.Right == right && c.Control.Visible).Select(c => c.Width).DefaultIfEmpty(0).Max();
        header.AddThemeConstantOverride("margin_left", Room(false));
        header.AddThemeConstantOverride("margin_right", Room(true));
    }

    // the regions on the left in the first part of a split whose edge widens the left panel (the maintainer's tester, 2026-12-13: the
    // object list's names were cut), the map view and the regions on the right in the second; the panel's width is kept in the
    // settings, the screen file's width at first
    void Split(HBoxContainer middle, List<Control> lefts, Control leftPanel, Control centre)
    {
        var split = new HSplitContainer
        {
            Name = "LeftSplit", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        var first = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        first.AddThemeConstantOverride("separation", 0);
        var second = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        second.AddThemeConstantOverride("separation", 0);
        int width = (int)leftPanel.CustomMinimumSize.X;
        int kept = EditorSettings.Number(context.Mod.Settings, EditorSettings.LeftPanelWidth, 0);
        if (kept > 0) width = kept;
        leftPanel.CustomMinimumSize = new Vector2(Math.Min(LeftPanelLeast, width), leftPanel.CustomMinimumSize.Y);
        leftPanel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        int others = 0;
        foreach (var c in lefts)
        {
            first.AddChild(c);
            if (c != leftPanel && c.Visible) others += (int)c.GetCombinedMinimumSize().X;
        }
        second.AddChild(centre);
        split.AddChild(first);
        split.AddChild(second);
        split.SplitOffsets = [width + others];
        split.DragEnded += () => EditorSettings.Put(context.Mod.Settings, EditorSettings.LeftPanelWidth, (int)leftPanel.Size.X);
        middle.AddChild(split);
    }

    // the screen file's regions in their order
    List<XElement> Places()
    {
        try
        {
            if (context.Render.Vfs.Find(File) is { } entry)
            {
                using var s = context.Render.Vfs.Open(entry);
                return XDocument.Load(s).Root?.Elements("Region").ToList() ?? [];
            }
            GD.PushError($"core.mapeditor: no {File}");
        }
        catch (Exception e) when (e is IOException or System.Xml.XmlException) { GD.PushError($"core.mapeditor: {File}: {e.Message}"); }
        return [];
    }

    // the bottom corner regions with a `top` as high as their content wants, at least their height, at most up to their top line
    // (over the map view's top); past it their scroll areas scroll
    void Fit()
    {
        if (view is null) return;
        foreach (var (region, height, top) in growing)
        {
            // never over a region in the window's corner on the same side
            int limit = top;
            bool right = region.AnchorLeft > 0.5f;
            foreach (var (c, cornerRight, _) in cornersShown)
                if (c.Visible && c.IsInsideTree() && cornerRight == right)
                    limit = Math.Max(limit, (int)(c.GlobalPosition.Y + c.Size.Y - view.GlobalPosition.Y) + 8);
            float room = Math.Max(height, view.Size.Y - limit - 8);
            float h = Math.Clamp(Wanted(region), height, room);
            if (Math.Abs(region.OffsetTop + h + 8) > 0.5f) region.OffsetTop = -h - 8;
        }
    }

    // a region's height with its scroll areas shown whole: its least height and what its scroll areas hide
    static float Wanted(Control region)
    {
        float hidden = 0;
        void Walk(Node n)
        {
            foreach (var child in n.GetChildren())
            {
                if (child is ScrollContainer s && s.VerticalScrollMode != ScrollContainer.ScrollMode.Disabled)
                {
                    foreach (var inner in s.GetChildren())
                        if (inner is Control { Visible: true } c && !c.IsQueuedForDeletion())
                            hidden += Math.Max(0, c.GetCombinedMinimumSize().Y - s.GetCombinedMinimumSize().Y);
                    continue;
                }
                Walk(child);
            }
        }
        Walk(region);
        return region.GetCombinedMinimumSize().Y + hidden;
    }

    // a region floating over the map view at a corner
    static void Float(Control centre, Control control, string corner, int width, int height)
    {
        bool right = corner.Contains("right"), bottom = corner.Contains("bottom");
        control.AnchorLeft = control.AnchorRight = right ? 1 : 0;
        control.AnchorTop = control.AnchorBottom = bottom ? 1 : 0;
        control.OffsetLeft = right ? -width - 8 : 8;
        control.OffsetRight = right ? -8 : width + 8;
        control.OffsetTop = bottom ? -height - 8 : 8;
        control.OffsetBottom = bottom ? -8 : height + 8;
        centre.AddChild(control);
    }

    /// <summary>
    /// core.mapeditor's own regions.
    /// </summary>
    internal static void RegisterRegions(Sadk.Engine.Mods.Registrar to)
    {
        to.Register(MapEditorParts.Regions, new EditorRegion(MenuBarId, c => c.Screen!.MenuBar()));
        to.Register(MapEditorParts.Regions, new EditorRegion(IconBarId, c => c.Screen!.IconBar()));
        to.Register(MapEditorParts.Regions, new EditorRegion(LeftPanelId, c => c.Screen!.LeftPanel()));
        to.Register(MapEditorParts.Regions, new EditorRegion(ToolPanelId, c => c.Screen!.ToolPanel()));
        to.Register(MapEditorParts.Regions, new EditorRegion(StatusBarId, c => c.Screen!.StatusBar()));
    }

    // ── Menu bar (§3) ────────────────────────────────────────────────────────────────────────────────────────────────

    PanelContainer MenuBar()
    {
        var panel = new PanelContainer { ThemeTypeVariation = EditorVariations.Bar };
        // the game's look lights a menu's title as the match lights its MENU button (the theme's styles); plain draws it flat
        var bar = new MenuBar { Flat = !Look.Game };
        panel.AddChild(bar);
        int index = 0;
        foreach (var menu in mod.Menus)
        {
            bar.AddChild(Popup(menu.Id, 0));
            bar.SetMenuTitle(index++, menu.Text);
        }
        return panel;
    }

    // a menu's popup with its entries; an entry with a submenu opens the entries of that menu beside it (View, Toolbar), a check
    // on a setting's value is a radio entry
    PopupMenu Popup(string menuId, int depth)
    {
        var popup = new PopupMenu { Name = menuId.Replace('.', '_') };
        var entries = mod.ItemsOf(menuId);
        for (int i = 0; i < entries.Count; i++)
        {
            var item = entries[i];
            if (item.Separator && popup.ItemCount > 0) popup.AddSeparator();
            int at = popup.ItemCount;
            if (item.Submenu is { } sub && depth < 4)
            {
                popup.AddSubmenuNodeItem(item.Text, Popup(sub, depth + 1), i);
                continue;
            }
            if (item.Check is not null)
            {
                if (item.Check.StartsWith(SettingCheck, StringComparison.Ordinal)) popup.AddRadioCheckItem(item.Text, i);
                else popup.AddCheckItem(item.Text, i);
                checks.Add((popup, at, item));
            }
            else popup.AddItem(item.Text, i);
            bool offered = Offered(item.Emit, item.Params);
            bool remakeOnly = RemakeOnly(item);
            popup.SetItemDisabled(at, !offered || remakeOnly);
            if (!offered) popup.SetItemTooltip(at, "!core.mapeditor.later");
            else if (remakeOnly) popup.SetItemTooltip(at, "!core.mapeditor.remakeonly");
            if (item.Shortcut is { } text && ParseShortcut(text) is { } key)
            {
                popup.SetItemShortcut(at, new Shortcut { Events = [key] }, global: false);
                shortcuts.Add((item, key));
            }
        }
        popup.IdPressed += id =>
        {
            if (id >= 0 && id < entries.Count && entries[(int)id].Submenu is null) Activate(entries[(int)id]);
        };
        return popup;
    }

    // a check on a setting's value: "setting:name=value" (a radio entry, checked while the editor's setting has the value);
    // "interface:attribute=value" checks one of the game's interface settings (InterfaceValue)
    const string SettingCheck = "setting:";

    // whether an entry does something: it emits an intent, and one that opens a dialog (core.mapeditor.dialog) names a registered
    // dialog (an entry of a part not built yet is shown disabled)
    static bool Offered([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? emit, string? query)
    {
        if (emit is null) return false;
        if (emit != MapEditorMod.DialogIntent) return true;
        var id = Intent.Parse(query is { Length: > 0 } ? $"{emit}?{query}" : emit).String("id");
        return id is not null && MapEditorParts.Dialogs.Get(id) is not null;
    }

    // whether the open map's format leaves an entry out (map-editor.md §6.4): the entry is Remake-only, or opens a dialog or a mode
    // that is, while the map is in another format
    bool RemakeOnly(MenuItem item) => context.Session.Format != MapFormat.Remake
        && (item.RemakeOnly || RemakeOnlyTarget(item.Emit, item.Params));

    static bool RemakeOnlyTarget(string? emit, string? query)
    {
        if (emit is not (MapEditorMod.DialogIntent or "core.mapeditor.mode")) return false;
        var id = Intent.Parse(query is { Length: > 0 } ? $"{emit}?{query}" : emit).String("id");
        if (id is null) return false;
        return emit == MapEditorMod.DialogIntent ? MapEditorParts.Dialogs.Get(id)?.RemakeOnly == true : MapEditorParts.Modes.Get(id)?.RemakeOnly == true;
    }

    void Activate(MenuItem item)
    {
        if (!Offered(item.Emit, item.Params)) return;
        if (RemakeOnly(item))
        {
            context.Say("!core.mapeditor.remakeonly");
            return;
        }
        context.Intents.Emit(Intent.Parse(item.Params is { Length: > 0 } q ? $"{item.Emit}?{q}" : item.Emit));
    }

    /// <summary>
    /// A key with Ctrl pressed in a window of the editor (a dialog): a menu entry's shortcut is activated, Ctrl + Shift + Z redoes
    /// as it does over the map; true when the key was the editor's.
    /// </summary>
    internal bool HandleCtrlKey(InputEventKey k)
    {
        if (HandleShortcut(k)) return true;
        if (!k.ShiftPressed || k.Keycode != Key.Z) return false;
        context.Redo();
        return true;
    }

    /// <summary>
    /// A key that is a menu entry's shortcut: the entry is activated and true returned.
    /// </summary>
    internal bool HandleShortcut(InputEventKey k)
    {
        foreach (var (item, key) in shortcuts)
            if (key.Keycode == k.Keycode && key.CtrlPressed == k.CtrlPressed && key.ShiftPressed == k.ShiftPressed
                && key.AltPressed == k.AltPressed && Offered(item.Emit, item.Params) && Acts(item))
            {
                Activate(item);
                return true;
            }
        return false;
    }

    // Delete selected objects takes its key (Delete) only while something is selected: without a selection Delete turns the
    // camera, as the original's Delete does (CameraActions.TurnRight)
    bool Acts(MenuItem item) => item.Emit != MapEditorMod.DeleteSelectionIntent || !context.Session.Selection.IsEmpty;

    /// <summary>
    /// A shortcut's key from its text: modifiers and a key name joined by <c>+</c> (<c>Ctrl+Shift+S</c>, <c>F5</c>); null when
    /// the key is not known.
    /// </summary>
    public static InputEventKey? ParseShortcut(string text)
    {
        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var key = OS.FindKeycodeFromString(parts[^1]);
        if (key == Key.None) return null;
        var e = new InputEventKey { Keycode = key };
        foreach (var m in parts[..^1])
            switch (m.ToLowerInvariant())
            {
                case "ctrl": e.CtrlPressed = true; break;
                case "shift": e.ShiftPressed = true; break;
                case "alt": e.AltPressed = true; break;
                default: return null;
            }
        return e;
    }

    // ── Icon bar (§2) ────────────────────────────────────────────────────────────────────────────────────────────────

    PanelContainer IconBar()
    {
        var panel = new PanelContainer { ThemeTypeVariation = EditorVariations.Bar };
        // upright beside the object list (View, Toolbar), wrapping into a second column where the window is too low
        bool upright = EditorSettings.Text(context.Mod.Settings, EditorSettings.Toolbar, EditorSettings.ToolbarHorizontal)
            is EditorSettings.ToolbarBefore or EditorSettings.ToolbarAfter;
        Container bar = upright ? new VFlowContainer() : new HBoxContainer();
        panel.AddChild(bar);
        foreach (var item in mod.Icons)
        {
            if (item.Separator && bar.GetChildCount() > 0) bar.AddChild(upright ? new HSeparator() : new VSeparator());
            // the game's look draws the icons on round buttons, a mode's ringed while it is active; the plain look draws them flat
            var b = new Button
            {
                Flat = !Look.Game, ThemeTypeVariation = EditorVariations.IconButton, ToggleMode = item.Mode is not null,
                FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = Look.Game ? IconButtonSize : new Vector2(34, 34), ExpandIcon = true,
                Disabled = !Offered(item.Emit, item.Params) || (item.Mode is not null && MapEditorParts.Modes.Get(item.Mode) is null),
            };
            if (Look.Game && item.Mode is not null && Look.Theme.HasIcon(EditorVariations.MarkedIcon, EditorVariations.IconButton))
            {
                // centred on the button at its own size, as the round buttons' highlight stands (roundingamebuttonhighlight)
                var ring = Look.Theme.GetIcon(EditorVariations.MarkedIcon, EditorVariations.IconButton);
                var half = ring.GetSize() / 2;
                var marked = new TextureRect
                {
                    Name = "Marked", Texture = ring, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false,
                    AnchorLeft = 0.5f, AnchorTop = 0.5f, AnchorRight = 0.5f, AnchorBottom = 0.5f,
                    OffsetLeft = -half.X, OffsetTop = -half.Y, OffsetRight = half.X, OffsetBottom = half.Y,
                };
                b.AddChild(marked);
            }
            // an entry the open map's format leaves out (map-editor.md §6.4): disabled, and its tooltip says why
            bool remakeOnly = context.Session.Format != MapFormat.Remake && (RemakeOnlyTarget(item.Emit, item.Params)
                || (item.Mode is not null && MapEditorParts.Modes.Get(item.Mode)?.RemakeOnly == true));
            if (remakeOnly) b.Disabled = true;
            if (EditorIcons.Load(context, item.Icon) is { } texture) b.Icon = texture;
            else b.Text = item.Text;
            var key = item.Mode is not null ? MapEditorParts.Modes.Get(item.Mode)?.Key ?? Key.None : Key.None;
            b.TooltipText = key != Key.None ? $"{Locale.Fetch(item.Text)} ({OS.GetKeycodeString(key)})" : item.Text;
            if (remakeOnly) b.TooltipText = $"{Locale.Fetch(item.Text)}: {Locale.Fetch("!core.mapeditor.remakeonly")}";
            var entry = item;
            b.Pressed += () =>
            {
                if (entry.Emit is null) return;
                context.Intents.Emit(Intent.Parse(entry.Params is { Length: > 0 } q ? $"{entry.Emit}?{q}" : entry.Emit));
                Refresh();
            };
            bar.AddChild(b);
            iconButtons.Add((b, item));
        }
        return panel;
    }

    /// <summary>
    /// The size of an icon of the icon bar in the game's look (the round buttons', 44 × 45).
    /// </summary>
    public static Vector2 IconButtonSize { get; set; } = new(44, 45);

    // ── Left panel (§4.2) ────────────────────────────────────────────────────────────────────────────────────────────

    PanelContainer LeftPanel()
    {
        var panel = new PanelContainer { ThemeTypeVariation = EditorVariations.Panel };
        var tabs = new TabContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        panel.AddChild(tabs);
        foreach (var t in MapEditorParts.Tabs.All())
        {
            var content = t.Create(context);
            content.Name = t.Id.Replace('.', '_');
            tabs.AddChild(content);
            tabs.SetTabTitle(tabs.GetTabCount() - 1, t.Text);
        }
        if (tabs.GetTabCount() == 0) panel.Visible = false;
        return panel;
    }

    // ── Current tool's panel (§2) ────────────────────────────────────────────────────────────────────────────────────

    Label? toolTitle, toolHelp;
    ScrollContainer? toolOptions;
    string? toolMode;

    PanelContainer ToolPanel()
    {
        var panel = new PanelContainer { ThemeTypeVariation = EditorVariations.Panel };
        var box = new VBoxContainer();
        panel.AddChild(box);
        // the tool's name: in the game's look a subline of the game's (its Garamond role), else gold
        toolTitle = new Label();
        if (Look.Game) UiFonts.Style(toolTitle, GaramondRole.Subline);
        else toolTitle.Modulate = new Color(1, 0.85f, 0.5f);
        box.AddChild(toolTitle);
        toolOptions = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        box.AddChild(toolOptions);
        toolHelp = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color(1, 1, 1, 0.7f) };
        box.AddChild(toolHelp);
        toolMode = null;
        return panel;
    }

    void ShowTool()
    {
        if (toolOptions is null || toolTitle is null || toolHelp is null) return;
        if (toolMode != context.ModeId)
        {
            toolMode = context.ModeId;
            foreach (var c in toolOptions.GetChildren()) c.QueueFree();
            toolTitle.Text = context.ModeId is { } id ? MapEditorParts.Modes.Get(id)?.Text ?? id : "";
            if (context.Mode?.Options() is { } options)
            {
                options.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                toolOptions.AddChild(options);
            }
        }
        toolHelp.Text = context.Mode?.Help ?? "";
    }

    // ── Status bar (§2) ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The widest a status field grows before its text is cut (the whole text is in its tooltip), in pixels.
    /// </summary>
    const int StatusFieldWidth = 320;

    readonly List<(StatusField Field, Label Label)> statusLabels = new();
    EditorPoint? statusAt;
    PopupMenu? statusChooser;

    PanelContainer StatusBar()
    {
        var panel = new PanelContainer { ThemeTypeVariation = EditorVariations.Bar };
        panel.GuiInput += StatusInput;
        statusChooser = new PopupMenu { Name = "StatusFields", HideOnCheckableItemSelection = false };
        statusChooser.IdPressed += ChosenStatusField;
        panel.AddChild(statusChooser);
        FillStatusBar(panel);
        return panel;
    }

    // the bar's fields in the user's order; built again when the user changes them
    void FillStatusBar(PanelContainer panel)
    {
        foreach (var child in panel.GetChildren())
            if (child is HBoxContainer old)
            {
                panel.RemoveChild(old);
                old.QueueFree();
            }
        var bar = new HBoxContainer();
        panel.AddChild(bar);
        statusLabels.Clear();
        var shown = EditorStatus.Shown(context);
        foreach (var f in shown)
        {
            if (bar.GetChildCount() > 0) bar.AddChild(new VSeparator());
            // a field grows with its text up to StatusFieldWidth and is cut there; the messages take the rest of the bar
            bool rest = f.Id == EditorStatus.MessagesId;
            var label = new Label
            {
                MouseFilter = Control.MouseFilterEnum.Stop, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                SizeFlagsHorizontal = rest ? Control.SizeFlags.ExpandFill : Control.SizeFlags.ShrinkBegin,
            };
            // dragged onto another field, a field moves before or after it (§2: the fields are dragged into another order)
            string id = f.Id;
            label.SetDragForwarding(
                Callable.From((Vector2 _) => DragStatusField(label, id)),
                Callable.From((Vector2 _, Variant data) => data.VariantType == Variant.Type.String && data.AsString() != id),
                Callable.From((Vector2 at, Variant data) => DropStatusField(data.AsString(), id, at.X > label.Size.X / 2)));
            label.GuiInput += StatusInput;
            bar.AddChild(label);
            statusLabels.Add((f, label));
        }
        // the small button at the bar's end lists the fields (§2); a right click anywhere on the bar does the same
        if (!shown.Any(f => f.Id == EditorStatus.MessagesId))
        {
            var spacer = new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
            bar.AddChild(spacer);
        }
        var choose = new Button { Text = "⋯", Flat = true, FocusMode = Control.FocusModeEnum.None, TooltipText = "!core.mapeditor.status.choose" };
        choose.Pressed += () => ChooseStatusFields(choose.GetScreenPosition() + new Vector2(0, -4));
        bar.AddChild(choose);
        statusAt = null;
        dirty = true;
    }

    void StatusInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } m)
            ChooseStatusFields(m.GlobalPosition);
    }

    /// <summary>
    /// Lists the status fields to switch on and off above a point of the screen: every registered field, and the fields on at
    /// first again (§2).
    /// </summary>
    internal void ChooseStatusFields(Vector2 at)
    {
        if (statusChooser is null) return;
        statusChooser.Clear();
        var shown = EditorStatus.Shown(context).Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        var all = MapEditorParts.StatusFields.All();
        for (int i = 0; i < all.Count; i++)
        {
            statusChooser.AddCheckItem(Locale.Fetch(all[i].Text), i);
            statusChooser.SetItemChecked(i, shown.Contains(all[i].Id));
        }
        statusChooser.AddSeparator();
        statusChooser.AddItem(Locale.Fetch("!core.mapeditor.status.atfirst"), all.Count);
        statusChooser.ResetSize();
        var size = statusChooser.GetContentsMinimumSize();
        statusChooser.Popup(new Rect2I((Vector2I)(at - new Vector2(0, size.Y)), (Vector2I)size));
    }

    void ChosenStatusField(long index)
    {
        var all = MapEditorParts.StatusFields.All();
        if (index >= all.Count)
        {
            EditorStatus.Choose(context, []);
            statusChooser?.Hide();
        }
        else
        {
            // the list stays open to switch more fields
            EditorStatus.Toggle(context, all[(int)index].Id);
            int item = statusChooser!.GetItemIndex((int)index);
            statusChooser.SetItemChecked(item, !statusChooser.IsItemChecked(item));
        }
        RefillStatusBar();
    }

    void RefillStatusBar()
    {
        if (regions.GetValueOrDefault(StatusBarId) is PanelContainer panel) FillStatusBar(panel);
    }

    Variant DragStatusField(Label label, string id)
    {
        label.SetDragPreview(new Label { Text = label.Text, Modulate = new Color(1, 1, 1, 0.7f), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled });
        return id;
    }

    void DropStatusField(string id, string onto, bool after)
    {
        var ids = EditorStatus.Shown(context).Select(f => f.Id).ToList();
        int at = ids.IndexOf(onto) + (after ? 1 : 0);
        // the field it lands before, itself excluded
        string? before = ids.Skip(at).FirstOrDefault(x => x != id);
        EditorStatus.Move(context, id, before);
        Callable.From(RefillStatusBar).CallDeferred();
    }

    void ShowStatus()
    {
        foreach (var (field, label) in statusLabels)
        {
            string text = field.Value(context, context.Hover) ?? "";
            label.Text = text;
            label.TooltipText = text;
            if (label.SizeFlagsHorizontal == Control.SizeFlags.ExpandFill) continue;
            // grows with its text and never shrinks while the bar stands, so the fields do not jump as the cursor moves
            var font = label.GetThemeFont("font");
            float width = Math.Min(font.GetStringSize(text, HorizontalAlignment.Left, -1, label.GetThemeFontSize("font_size")).X + 2, StatusFieldWidth);
            if (width > label.CustomMinimumSize.X) label.CustomMinimumSize = new Vector2(width, 0);
        }
        statusAt = context.Hover;
    }

    // ── Every frame ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Shows what changed: the pressed icon, the menus' check boxes and disabled entries, the tool's panel, the status bar.
    /// </summary>
    internal void Frame()
    {
        Fit();
        if (!dirty && statusAt == context.Hover) return;
        bool all = dirty;
        dirty = false;
        ShowStatus();
        if (!all) return;
        foreach (var (b, item) in iconButtons)
            if (item.Mode is not null)
            {
                b.SetPressedNoSignal(context.ModeId == item.Mode);
                if (b.GetNodeOrNull<Control>("Marked") is { } ring) ring.Visible = b.ButtonPressed;
            }
        foreach (var (menu, index, item) in checks) menu.SetItemChecked(index, IsChecked(item.Check!));
        ShowTool();
    }

    // a menu entry's check mark: "<kind>:<id>" asked of the kind's provider (MapEditorParts.MenuChecks), a bare id an overlay's
    bool IsChecked(string check)
    {
        var (kind, id) = check.IndexOf(':') is int at and > 0 ? (check[..at], check[(at + 1)..]) : (MenuCheck.Overlay, check);
        return MapEditorParts.MenuChecks.Get(kind)?.IsChecked(context, id) == true;
    }

    /// <summary>
    /// Whether a region of the screen is shown (<see cref="MapEditorParts.Regions"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool RegionShown(string id) => regions.TryGetValue(id, out var r) && r.Visible;

    /// <summary>
    /// Whether an overlay is shown over the map (<see cref="MapEditorParts.Overlays"/>, the View menu).
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool OverlayShown(string id) => mod.View?.OverlaysShown.Contains(id) == true;

    /// <summary>
    /// core.mapeditor's menu checks (<see cref="MapEditorParts.MenuChecks"/>): an overlay shown, a region shown, an editor setting of
    /// a value (<c>setting:key=value</c>), a value of the game's interface settings (<c>interface:size=200</c>: View, Interface size).
    /// </summary>
    internal static IReadOnlyList<MenuCheck> OwnChecks { get; } =
    [
        new(MenuCheck.Overlay, 100, (c, id) => c.Screen?.OverlayShown(id) == true),
        new("region", 200, (c, id) => c.Screen?.RegionShown(id) == true),
        new("setting", 300, (c, id) => id.IndexOf('=') is int eq and > 0 && EditorSettings.Text(c.Mod.Settings, id[..eq]) == id[(eq + 1)..]),
        new("interface", 400, (_, id) => id.IndexOf('=') is int eq and > 0 && InterfaceValue(id[..eq]) == id[(eq + 1)..]),
    ];

    // a value of the game's interface settings by its attribute in the settings file, as the file writes it
    static string? InterfaceValue(string attribute) =>
        SettingsSchema.Of<InterfaceSettings>().Settings.FirstOrDefault(s => s.Attribute == attribute) is { } setting
            ? SettingValue.Format(setting.Get(InterfaceSettings.Current))
            : null;

    public void Dispose()
    {
        mod.Changed -= Rebuild;
        MapEditorParts.Regions.Current.Changed -= Rebuild;
        MapEditorParts.Tabs.Current.Changed -= Rebuild;
        MapEditorParts.Modes.Current.Changed -= Rebuild;
        MapEditorParts.Dialogs.Current.Changed -= Rebuild;
        context.Session.FormatChanged -= Rebuild;
        context.Session.History.Changed -= Refresh;
        root.QueueFree();
    }
}

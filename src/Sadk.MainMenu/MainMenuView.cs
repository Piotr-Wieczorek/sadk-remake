using System.Globalization;
using System.Xml.Linq;
using Core.Game.Rendering;
using Core.Game.Rendering.Hud;
using Core.Game.Rendering.Panels;
using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Audio;
using Sadk.Presentation.Campaign;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Lobby;
using Sadk.Presentation.Ui;

namespace Core.MainMenu;

/// <summary>
/// The main menu screen (<c>nMenu::Main</c>, <c>menumain.xml</c>; frontend-screens.md §3.2–§3.8), built from its layout and
/// the declared panels and entries (<see cref="MainMenuMod"/>) at every activation (<c>Activate</c> S 005deee0,
/// <c>OnInitLoadXml</c> S 005e0bb0) and again when they change: the banner with the declared panels and their entries' buttons,
/// the hover help <c>ButtonDesc</c>, the mission box <c>CampaignDesc</c>, the legal lines and the credits. A node type of the
/// mod's own (mods may define node types, decision 2026-10-15).
/// <para>
/// The layout's panels (<c>Banner</c>'s children with <c>MainMenuButton</c>s) stand only when declared; their buttons are
/// taken out and the declared entries put in (<see cref="ArrangePanels"/>), so the original's buttons are there because
/// core.mainmenu's and core.game's <c>intents.xml</c> declare them, in the original's rows.
/// </para>
/// <para>
/// The 3D village behind it (<see cref="MainMenuBackdrop"/>): the layout's <c>BG_3D</c> (<c>nMenu::Object::LoadFromXml</c>
/// S 0060cb80) sets the flag <c>nMenu::System.worldActive</c> (<c>SetWorldActive</c> S 005d98f0), and while it is set (and the
/// setting <see cref="MainMenuSettings.Backdrop"/> is on) the world is drawn under the menu; the writes of the flag the menu
/// makes are <see cref="MainMenuRules.WorldWrite"/>, and <c>SwitchPanel</c> S 005df8b0 turns the camera to the shown panel's
/// <see cref="MenuPanel.Preset"/> (<c>CLobbyCamera::SetPresetIndex</c>, S 004f54b0). With the setting off, or until the world
/// is built, a plain colour (<see cref="MainMenuTheme.Background"/>) stands there.
/// </para>
/// <para>
/// [TODO] S 004f5950 (<c>CLobby::ProcessModeTransition</c>, the online lobby's two writes) and S 005e9125 (the free-game panel's
/// <c>BindWidgets</c>, core.game's panel): no counterpart in the remake's menu, which has no online lobby; the free-game
/// panel is an overlay on the menu, so the flag stays as "free game" left it.
/// </para>
/// </summary>
public partial class MainMenuView : Control, IPreparingView
{
    /// <summary>
    /// The layout.
    /// </summary>
    public const string LayoutFile = "game/ui/layout/menumain.xml";

    readonly MainMenuMod mod = null!;
    readonly ModContext ctx = null!;
    readonly IntentEmitter intents = null!;
    string wanted = MainMenuRules.PanelMain;

    UiBuilder ui = null!;
    RenderContext rc = null!;
    string? panel;
    double loadTime;
    bool legalFading;
    float zoomInTime;
    bool worldActive;
    bool rebuildPending, everShown;
    MainMenuBackdrop? backdrop;
    Panel? back;
    bool lastSetting = true;
    int lastDetails = -1;
    int backdropFrames;

    readonly Dictionary<string, Control> panels = new(StringComparer.Ordinal);
    // the layout's parts beside the banner (Part) and the shown panels' controllers, by panel id, made at every build
    readonly Dictionary<string, Control> parts = new(StringComparer.Ordinal);
    readonly Dictionary<string, IMenuPanelController> controllers = new(StringComparer.Ordinal);
    readonly List<Entry> entries = new();
    readonly List<PanelScroll> scrolls = new();
    Control? legalLines, buttonDesc, campaignDesc, blackarea, banner;
    CreditsScroller? credits;
    Requester? requester;
    UiMessageBox? messageBox;

    /// <summary>
    /// An entry's button on its panel.
    /// </summary>
    sealed record Entry(string Panel, MenuItem Item, MainMenuButton Button);

    /// <summary>
    /// What <see cref="ArrangePanels"/> put into the layout: per panel its node's name and its entries with their buttons' names,
    /// and the rows of a panel whose entries scroll.
    /// </summary>
    sealed record Placed(string Id, string Node, List<(MenuItem Item, string Node)> Entries, PanelRows? Scroll);

    /// <summary>
    /// The scroll of a rows panel whose entries do not fit above its last one.
    /// </summary>
    sealed class PanelScroll(string id, PanelRows rows)
    {
        public string Id { get; } = id;
        public PanelRows Rows { get; } = rows;
        public List<MainMenuButton> Buttons { get; } = new();
        public Control? Content { get; set; }
        public UiSliderEx? Bar { get; set; }
        public float Step { get; set; }
        public int Top { get; set; }
    }

    public MainMenuView() { }

    public MainMenuView(MainMenuMod mod, ModContext ctx, IntentEmitter intents, string startPanel)
    {
        this.mod = mod;
        this.ctx = ctx;
        this.intents = intents;
        wanted = startPanel;
        Name = "MainMenu";
    }

    /// <summary>
    /// The id of the panel shown, or null before one is.
    /// </summary>
    public string? ShownPanel => panel;

    /// <summary>
    /// The panels built, by id.
    /// </summary>
    public IReadOnlyDictionary<string, Control> PanelNodes => panels;

    /// <summary>
    /// The profile the menu reads and writes: the set's (the host's service), the process's when the host provides none.
    /// </summary>
    UserProfile Profile => ctx.Services.Get<UserProfile>() ?? UserProfile.Current;

    /// <summary>
    /// A part of the layout the menu built beside the banner (<c>Background</c>, <c>blackarea</c>, <c>legalLines</c>,
    /// <c>CampaignDesc</c>, <c>ButtonDesc</c>, <c>Banner</c>), or null.
    /// </summary>
    public Control? Part(string name) => parts.GetValueOrDefault(name);

    /// <summary>
    /// The controller of a declared panel (<see cref="MenuPanel.Controller"/>) since the menu's last build, or null.
    /// </summary>
    public IMenuPanelController? Controller(string panelId) => controllers.GetValueOrDefault(panelId);

    /// <summary>
    /// The campaign the campaign panel shows (<see cref="CampaignPanelController.Campaign"/>), or null.
    /// </summary>
    public CampaignData? Campaign => (Controller(MainMenuRules.PanelCampaign) as CampaignPanelController)?.Campaign;

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Build(wanted, fade: true);
        mod.Changed += Rebuild;
        GetViewport().SizeChanged += Rebuild;
        // Activate S 005deee0 ends with Cursor::SelectCursor(0)
        UiCursors.Select(UiCursors.Main);
    }

    /// <summary>
    /// The mode leaves: the menu stops listening.
    /// </summary>
    public void Detach()
    {
        mod.Changed -= Rebuild;
        if (IsInsideTree()) GetViewport().SizeChanged -= Rebuild;
        // Main's destructor clears the flag; the world goes with the menu (a match starts)
        worldActive = MainMenuRules.WorldActiveAfter(MainMenuRules.WorldWrite.MenuDestroyed);
        backdrop?.QueueFree();
        backdrop = null;
    }

    /// <summary>
    /// Whether the user setting "3D menu background" is on.
    /// </summary>
    bool BackdropSetting => !ctx.Settings.Has(MainMenuSettings.Backdrop) || ctx.Settings.Get<bool>(MainMenuSettings.Backdrop);

    /// <summary>
    /// The lobby's object details (0..2, S 005006e0) from the game's own graphics settings, which the lobby shares
    /// (<see cref="LobbyGraphics.ObjectDetails(RenderSettings)"/>).
    /// </summary>
    int ObjectDetails => LobbyGraphics.ObjectDetails(rc.Settings);

    /// <summary>
    /// The 3D world behind the menu is drawn while the flag is set and the setting is on: whether the village stands there, and
    /// whether it is built (after the menu's first frames, so the menu appears at once; the plain colour stands until then).
    /// </summary>
    public bool BackdropDrawn => backdrop is { Built: true, Shown: true };

    /// <summary>
    /// The 3D village behind the menu, or null while the setting is off.
    /// </summary>
    public MainMenuBackdrop? Backdrop => backdrop;

    /// <summary>
    /// Whether the 3D village is wanted and not built yet (it is built after the menu's first frames): a loading screen over the
    /// menu (the start's) waits for it.
    /// </summary>
    public bool Preparing => backdrop is { Built: false };

    /// <summary>
    /// A write of <c>nMenu::System.worldActive</c> (<see cref="MainMenuRules.WorldWrite"/>); the picture follows it
    /// (<see cref="ApplyBackdrop"/>).
    /// </summary>
    internal void WriteWorld(MainMenuRules.WorldWrite write, string? bg3d = null)
    {
        worldActive = MainMenuRules.WorldActiveAfter(write, bg3d);
        if (IsInsideTree()) ApplyBackdrop();
    }

    /// <summary>
    /// Shows the village or the plain colour: makes the backdrop when it is wanted and absent (built a few frames later), hides
    /// the colour while the village is drawn, and frees the village when the setting is off.
    /// </summary>
    void ApplyBackdrop()
    {
        bool setting = BackdropSetting;
        lastSetting = setting;
        if (!setting)
        {
            if (backdrop is not null) { backdrop.QueueFree(); backdrop = null; }
            if (back is not null) back.Visible = true;
            return;
        }
        if (backdrop is null)
        {
            backdrop = new MainMenuBackdrop { Details = ObjectDetails };
            AddChild(backdrop);
            MoveChild(backdrop, 0);
            if (panel is not null && PresetOf(panel) is { } p) backdrop.Preset = p;
            backdropFrames = 0;
        }
        backdrop.Shown = MainMenuRules.BackdropShown(worldActive, setting);
        if (back is not null) back.Visible = !BackdropDrawn;
    }

    // The world is built when the menu has drawn two frames (the first with the plain colour); its build is one step of about half
    // a second on the main thread. The setting and the details option are read again each frame (the options panel changes them).
    void UpdateBackdrop()
    {
        if (BackdropSetting != lastSetting) ApplyBackdrop();
        if (backdrop is null) return;
        if (ObjectDetails is var d && d != lastDetails)
        {
            lastDetails = d;
            backdrop.Details = d;
        }
        if (!backdrop.Built && ++backdropFrames >= 2)
        {
            backdrop.Build(rc);
            if (back is not null) back.Visible = !BackdropDrawn;
        }
    }

    // the declared panels' controllers (MenuPanel.Controller), each made anew and given the built panel
    void BuildControllers(UiElement root)
    {
        foreach (var (id, node) in panels)
        {
            if (MenuPanelControllers.Make(mod.Panel(id)?.Controller) is not { } controller) continue;
            controllers[id] = controller;
            controller.Build(new MenuPanelContext
            {
                Id = id, View = this, Menu = this, Parts = parts, Node = node, Root = root, Element = root.Child("Banner").Child(id), Ui = ui, Render = rc,
                Intents = intents, Profile = Profile,
            });
        }
    }

    // the camera preset a panel cuts to (SwitchPanel S 005df8b0: its MenuPanel.Preset), null for none
    int? PresetOf(string id) => mod.Panel(id) is { Preset: >= 0 } p ? p.Preset : null;

    /// <summary>
    /// Builds the menu again on the panel it shows, once in the next frame however often it is asked (the entries and panels
    /// arrive one intent at a time, the window was resized).
    /// </summary>
    public void Rebuild() => rebuildPending = true;

    void Build(string show, bool fade)
    {
        rebuildPending = false;
        // the village outlives the menu's rebuilds (a resize, a mod's entry): it is made once
        foreach (var c in GetChildren())
        {
            if (c is MainMenuBackdrop) continue;
            RemoveChild(c);
            c.QueueFree();
        }
        entries.Clear();
        panels.Clear();
        scrolls.Clear();
        requester = null;
        messageBox = null;
        panel = null;
        parts.Clear();
        controllers.Clear();

        back = new Panel { Name = "Back", ThemeTypeVariation = MainMenuTheme.Background, MouseFilter = MouseFilterEnum.Ignore };
        back.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(back);

        var size = GetViewportRect().Size;
        rc = new RenderContext(ctx);
        // the N% values are fractions of the screen (the original converts them at load time)
        ui = new UiBuilder(rc.Document(UiLayout.TemplatesFile), rc.Texture) { Screen = size, Intents = intents };

        // [TODO] S 005deee0: Activate also makes the title picture (uiTitle_addon, 1024 × 768 of it, centred); whether and when the
        // main menu shows it is not read (it would cover the 3D world), so it is not built

        if (rc.Document(LayoutFile) is not { Root: { } rootXml } original)
        {
            GD.PrintErr($"core.mainmenu: {LayoutFile} missing");
            return;
        }
        // LoadFromXml S 0060cb80: the flag becomes the layout's BG_3D
        WriteWorld(MainMenuRules.WorldWrite.LayoutLoaded, (string?)rootXml.Attribute("BG_3D"));
        // a copy, as the declared panels and entries replace the layout's
        var doc = new XDocument(original);
        var placed = ArrangePanels(doc.Root!, size);
        var root = ui.Templates.Element(doc.Root!);
        // root attributes (OnInitLoadXml S 005e0bb0): zoomInTime (+0x238), campaignName (+0x20c)
        zoomInTime = MainMenuRules.ParseFloat(root.Attr("zoomInTime"), 0f);

        Control Make(string name, string? kind = null) => parts[name] = ui.Build(root.Child(name), this, size, kind);
        // read by OnInitLoadXml (visible="false" in the install's layout)
        Make("Background", "picture");
        blackarea = Make("blackarea");
        legalLines = Make("legalLines");
        campaignDesc = Make("CampaignDesc");
        buttonDesc = Make("ButtonDesc");
        banner = Make("Banner", "picture");
        var creditsElement = root.Child("creditsText");
        credits = ui.Build<CreditsScroller>(creditsElement, this, size);
        credits.Setup(creditsElement);
        credits.Visible = false;

        buildLine = new Label { Text = VersionLine(), AutoTranslateMode = AutoTranslateModeEnum.Disabled, ThemeTypeVariation = MainMenuTheme.Build, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(buildLine);
        buildLine.Position = new Vector2(16, 8);

        foreach (var p in placed)
        {
            if (banner.FindChild(p.Node, true, false) is not Control control) continue;
            panels[p.Id] = control;
            var scroll = p.Scroll is { } rows ? new PanelScroll(p.Id, rows) : null;
            foreach (var (item, node) in p.Entries)
            {
                if (control.FindChild(node, true, false) is not MainMenuButton b) continue;
                entries.Add(new Entry(p.Id, item, b));
                var it = item;
                b.Pressed += () => Activate(it);
                if (scroll is not null && scroll.Buttons.Count < scroll.Rows.Entries.Length) scroll.Buttons.Add(b);
            }
            if (scroll is not null) scrolls.Add(scroll);
        }
        foreach (var s in scrolls) BuildScroll(s, size);
        RefreshButtons(force: true);
        BuildControllers(root);

        // the requester (dialog slot 4) and the message box (slot 6) over the menu
        requester = new Requester(ui, rc.Document(Requester.LayoutFile));
        requester.Confirmed += _ => intents.Emit(Intent.Parse("engine.quit"));
        AddChild(requester);
        var box = new XElement(UiMessageBoxRules.Template, new XAttribute("template", UiMessageBoxRules.Template),
            new XAttribute("type", (int)UiMessageBoxMode.Ok));
        if (ui.Templates.Template(UiMessageBoxRules.Template) is not null)
        {
            messageBox = new UiMessageBox(ui, ui.Templates.Element(box));
            AddChild(messageBox);
        }

        loadTime = Time.GetTicksMsec() / 1000.0;
        legalFading = false;
        // OnInitLoadXml ends with the switch to panel 0 (here the panel asked for, PanelMain when it is not declared) and, when
        // zoomInTime is not 0, the banner's scale-in (nUi_AttachScaleInAnimation S 004c39b0: from scale 0 to 1 over zoomInTime;
        // 0 in the install's layout)
        var target = panels.ContainsKey(show) ? show : panels.ContainsKey(MainMenuRules.PanelMain) ? MainMenuRules.PanelMain : panels.Keys.FirstOrDefault();
        if (target is not null) Show(target, fade);
        ApplyBackdrop();
        if (fade && zoomInTime > 0 && banner is not null)
        {
            banner.PivotOffset = banner.Size / 2;
            banner.Scale = Vector2.Zero;
            CreateTween().TweenProperty(banner, "scale", Vector2.One, zoomInTime);
        }
    }

    static bool IsMenuButton(XElement e) => string.Equals((string?)e.Attribute("controltype"), "MainMenuButton", StringComparison.OrdinalIgnoreCase);

    static float Row(XElement e) => UiLayout.Numbers((string?)e.Element("deployment")?.Attribute("pos")) is { Length: 2 } p ? p[1] : 0f;

    static string F(float v) => v.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// A node name of an id: letters, digits and <c>_</c> (Godot's node names take no <c>.</c>).
    /// </summary>
    static string NodeName(string prefix, string id) => prefix + new string(id.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').ToArray());

    /// <summary>
    /// Puts the declared panels and their entries into the layout <paramref name="layout"/> (a copy of <c>menumain.xml</c>):
    /// <list type="bullet">
    /// <item>A layout panel (a child of <c>Banner</c> with <c>MainMenuButton</c>s) that no declaration names is taken out, the
    /// others lose their buttons; a declared panel the layout lacks is made as <c>PanelSinglePlayer</c> is (a picture anchored at
    /// the centre, hidden until switched to).</item>
    /// <item>Each entry (<see cref="MainMenuRules.PanelEntries"/>) gets a copy of the layout button it names, else a button made
    /// from <c>mainmenubutton</c>; its text, tip and hotkey replace the layout's when given.</item>
    /// <item>On a rows panel the entries take the rows of <see cref="MainMenuRules.Rows"/> from the panel's first layout row at its
    /// spacing (<c>PanelMain</c>'s for a panel without two rows of its own), down to the last row whose button ends above where
    /// the panel's <see cref="MenuPanel.Limit"/> starts to draw (<see cref="DrawnTop"/>); on another panel an entry keeps its
    /// layout button's place.</item>
    /// </list>
    /// </summary>
    List<Placed> ArrangePanels(XElement layout, Vector2 screen)
    {
        var placed = new List<Placed>();
        if (layout.Element("Banner") is not { } bannerXml) return placed;
        var layoutPanels = bannerXml.Elements().Where(e => e.Elements().Any(IsMenuButton)).ToList();
        // the layout's buttons and rows before anything is taken out
        var layoutButtons = new Dictionary<string, XElement>(StringComparer.Ordinal);
        foreach (var b in layoutPanels.SelectMany(p => p.Elements().Where(IsMenuButton)))
            layoutButtons.TryAdd(b.Name.LocalName, new XElement(b));
        (float First, float Spacing)? RowsOf(XElement? p) => p is null ? null : MainMenuRules.RowGeometry(p.Elements().Where(IsMenuButton).Select(Row));
        var mainRows = RowsOf(bannerXml.Element(MainMenuRules.PanelMain)) ?? (50f, 80f);
        var ownRows = new Dictionary<string, (float First, float Spacing)?>(StringComparer.Ordinal);
        foreach (var p in layoutPanels) ownRows.TryAdd(p.Name.LocalName, RowsOf(p));

        var declared = mod.Panels.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var p in layoutPanels)
        {
            if (!declared.Contains(p.Name.LocalName)) { p.Remove(); continue; }
            foreach (var b in p.Elements().Where(IsMenuButton).ToList()) b.Remove();
        }

        var bannerRect = ui.Templates.Element(bannerXml).Rect(screen, screen);
        foreach (var decl in mod.Panels)
        {
            var element = layoutPanels.FirstOrDefault(p => p.Name.LocalName == decl.Id);
            if (element is null)
            {
                element = new XElement(NodeName("Panel_", decl.Id), new XAttribute("controltype", "picture"), new XAttribute("visible", "false"),
                    new XElement("deployment", new XAttribute("anchor", "center")));
                bannerXml.Add(element);
            }
            var items = MainMenuRules.PanelEntries(mod.Added, decl.Id);
            var used = new HashSet<string>(StringComparer.Ordinal);
            var buttons = new List<(MenuItem Item, XElement Element)>();
            foreach (var item in items)
            {
                XElement e;
                if (item.Button is { Length: > 0 } name && layoutButtons.TryGetValue(name, out var source))
                {
                    e = new XElement(source);
                    // the layout's name, so the button is found by it, unless another entry of the panel has taken it
                    if (!used.Add(name)) e.Name = NodeName("Entry_", item.Id);
                }
                else if (!decl.Rows)
                {
                    GD.PrintErr($"core.mainmenu: the entry {item.Id} names no button of {LayoutFile} on the panel {decl.Id}, which has no rows; not shown");
                    continue;
                }
                else
                {
                    if (item.Button is { Length: > 0 } missing) GD.PrintErr($"core.mainmenu: the entry {item.Id} names {missing}, which {LayoutFile} lacks");
                    e = new XElement(NodeName("Entry_", item.Id), new XAttribute("template", "mainmenubutton"), new XAttribute("controltype", "MainMenuButton"),
                        new XElement("deployment", new XAttribute("pos", "0 0"), new XAttribute("alignx", "center")),
                        new XElement("text", new XAttribute("content", "")));
                }
                if (item.Text is { } text) Child(e, "text").SetAttributeValue("content", text);
                if (item.Tip is { } tip) Child(e, "tip").SetAttributeValue("description", tip);
                if (item.Hotkey is { } hotkey) e.SetAttributeValue("hotkey", hotkey);
                buttons.Add((item, e));
            }

            PanelRows? scroll = null;
            if (decl.Rows && buttons.Count > 0)
            {
                var (first, spacing) = ownRows.GetValueOrDefault(decl.Id) ?? mainRows;
                float height = ui.Templates.Element(buttons[^1].Element).Rect(bannerRect.Size, screen).Size.Y;
                float limit = bannerRect.Size.Y;
                if (decl.Limit is { Length: > 0 } limitName && bannerXml.Elements().FirstOrDefault(c => c.Name.LocalName == limitName) is { } limitElement)
                    limit = DrawnTop(ui.Templates.Element(limitElement), bannerRect.Size, screen);
                var rows = MainMenuRules.Rows(buttons.Count, first, spacing, MainMenuRules.LastRow(first, spacing, height, limit));
                for (int i = 0; i < buttons.Count; i++)
                {
                    float row = i < rows.Entries.Length ? rows.Entries[i] : rows.Last;
                    var deployment = Child(buttons[i].Element, "deployment");
                    float x = UiLayout.Numbers((string?)deployment.Attribute("pos")) is { Length: 2 } pos ? pos[0] : 0f;
                    deployment.SetAttributeValue("pos", $"{F(x)} {F(row)}");
                }
                if (rows.Scrolls) scroll = rows;
            }
            foreach (var (_, e) in buttons) element.Add(e);
            placed.Add(new Placed(decl.Id, element.Name.LocalName, buttons.Select(b => (b.Item, b.Element.Name.LocalName)).ToList(), scroll));
        }
        return placed;
    }

    Label? buildLine;

    // which game this is: a release's version and commit (its build.json, offered by the host as GameBuild), else the version of
    // a development build
    string VersionLine()
    {
        var version = Sadk.Engine.Mods.EngineInfo.Version.ToString();
        return ctx.Services.Get<Sadk.Engine.Updates.GameBuild>() is { } release
            ? Sadk.Engine.Text.Locale.Format("!core.mainmenu.release", version, release.ShortCommit is { Length: > 0 } commit ? commit : release.Tag)
            : Sadk.Engine.Text.Locale.Format("!core.mainmenu.build", version);
    }

    /// <summary>
    /// A change of the language sets the version's line again, a text made of a key and values.
    /// </summary>
    public override void _Notification(int what)
    {
        if (what == NotificationTranslationChanged && buildLine is not null) buildLine.Text = VersionLine();
    }

    readonly Dictionary<(Texture2D, Rect2I), int> transparentRows = new();

    /// <summary>
    /// The top of what an element draws in its parent of <paramref name="parent"/>: its box's top, below the fully transparent
    /// rows at the top of its picture (<see cref="MainMenuRules.TransparentRows"/>, read once per picture), scaled to the box;
    /// the box's top when the picture cannot be read (a headless run).
    /// </summary>
    float DrawnTop(UiElement e, Vector2 parent, Vector2 screen)
    {
        var rect = e.Rect(parent, screen);
        var shape = e.Child("shape");
        if (shape.Attr("texture") is not { } name || rc.Texture(UiLayout.TexturePath(name)) is not { } texture || UiLayout.Numbers(shape.Attr("mapping")) is not { Length: 4 } m || m[3] <= 0)
            return rect.Position.Y;
        var mapping = new Rect2I((int)m[0], (int)m[1], (int)m[2], (int)m[3]);
        if (!transparentRows.TryGetValue((texture, mapping), out int rows))
        {
            var image = texture.GetImage();
            if (image is null || image.IsEmpty()) return rect.Position.Y;
            if (image.IsCompressed()) image.Decompress();
            var inside = mapping.Intersection(new Rect2I(Vector2I.Zero, image.GetSize()));
            rows = MainMenuRules.TransparentRows((x, y) => image.GetPixel(x, y).A, inside) + (inside.Position.Y - mapping.Position.Y);
            transparentRows[(texture, mapping)] = rows;
        }
        return rect.Position.Y + rows * rect.Size.Y / mapping.Size.Y;
    }

    // the child of the name, made when the element has none
    static XElement Child(XElement e, string name)
    {
        if (e.Element(name) is { } c) return c;
        c = new XElement(name);
        e.Add(c);
        return c;
    }

    /// <summary>
    /// The scroll of a rows panel whose entries do not fit above its last one (<see cref="PanelRows.Scrolls"/>): the entry buttons
    /// above the last one move into a clip as tall as the rows that fit, a scroll bar of the layouts' <c>ChatScrollbar</c> stands
    /// at the clip's right inside the banner's edge, and the wheel over the clip scrolls a row a notch, as the options panel's
    /// pages do [the remake's own].
    /// </summary>
    void BuildScroll(PanelScroll s, Vector2 size)
    {
        if (!panels.TryGetValue(s.Id, out var panelNode) || s.Buttons.Count < 2) return;
        var list = s.Buttons;
        float top = list[0].Position.Y;
        s.Step = list[1].Position.Y - top;
        float left = list.Min(b => b.Position.X), right = list.Max(b => b.Position.X + b.Size.X);
        float height = (s.Rows.Visible - 1) * s.Step + list.Max(b => b.Size.Y);
        var clip = new Control
        {
            Name = "ScrollClip", ClipContents = true, MouseFilter = MouseFilterEnum.Pass,
            Position = new Vector2(left, top), Size = new Vector2(right - left, height),
        };
        panelNode.AddChild(clip);
        var content = new Control { Name = "ScrollContent", MouseFilter = MouseFilterEnum.Pass, Size = new Vector2(right - left, s.Rows.Entries.Length * s.Step) };
        clip.AddChild(content);
        s.Content = content;
        foreach (var b in list)
        {
            var at = b.Position - new Vector2(left, top);
            b.GetParent().RemoveChild(b);
            content.AddChild(b);
            b.Position = at;
        }
        clip.GuiInput += input =>
        {
            if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
            {
                clip.AcceptEvent();
                ScrollPanel(s, s.Top + (wheel.ButtonIndex == MouseButton.WheelUp ? -1 : 1));
            }
        };
        // inside the banner's right edge (the panel and its buttons are centred on the banner) [inferred]
        float barX = (left + right) / 2 + (banner?.Size.X ?? right - left) / 2 - ScrollWidth - ScrollInset;
        var e = new XElement("panelScroll", new XAttribute("controltype", "sliderex"), new XAttribute("template", "ChatScrollbar"),
            new XElement("deployment", new XAttribute("alignx", "none"), new XAttribute("aligny", "none"), new XAttribute("offset", "0 0"),
                new XAttribute("pos", $"{F(barX)} {F(top)}"), new XAttribute("size", $"{ScrollWidth} {F(height)}")));
        if (ui.Templates.Template("ChatScrollbar") is not null && ui.Build(ui.Templates.Element(e), panelNode, size) is UiSliderEx bar)
        {
            s.Bar = bar;
            bar.State.SetCount(s.Rows.Positions);
            bar.State.ValueChanged += v => ScrollPanel(s, v, fromBar: true);
        }
    }

    // the scroll bar's width (the layouts' ChatScrollbar is 19 wide) and its distance from the banner's right edge [the remake's own]
    const int ScrollWidth = 19, ScrollInset = 16;

    /// <summary>
    /// Shows a scrolling panel's entries from <paramref name="first"/> on (clamped to the scroll positions).
    /// </summary>
    void ScrollPanel(PanelScroll s, int first, bool fromBar = false)
    {
        if (s.Content is null) return;
        s.Top = Math.Clamp(first, 0, s.Rows.Positions - 1);
        s.Content.Position = new Vector2(0, -s.Top * s.Step);
        if (!fromBar) s.Bar?.State.SetValue(s.Top, notify: false);
    }

    /// <summary>
    /// The buttons' states: an entry's button is enabled when it emits an intent and its condition holds
    /// (<see cref="MainMenuConditions"/>), else disabled and grey (the original's <c>BtContinue</c> without a last save,
    /// S 005e1dfd; <c>BtLobby</c>, which core.mainmenu declares without an intent until the multiplayer lobby exists:
    /// [TODO] milestone 4, the original sets the lobby request, <c>System +0xb4</c>, S 005e27c0). Asked every frame, changed only
    /// when a state changes.
    /// </summary>
    void RefreshButtons(bool force = false)
    {
        foreach (var e in entries)
        {
            bool enabled = e.Item.Intent is not null && MainMenuConditions.Enables(e.Item.Enabled);
            if (force || e.Button.Disabled == enabled) e.Button.SetEnabled(enabled);
        }
    }

    // an entry's click: its intent
    void Activate(MenuItem item)
    {
        if (item.Intent is { } intent) Emit(intent);
    }

    // an entry's intent: the credits close first (as the original's options and free game close them)
    void Emit(Intent intent)
    {
        CloseCredits();
        intents.Emit(intent);
    }

    /// <summary>
    /// <c>BtExitGame</c> (S 005e27c0 key 4): all dialogs closed, the requester "exit to desktop" opened.
    /// </summary>
    public void OpenExitRequester()
    {
        messageBox?.Close();
        // S 005e27c0 key 4: the requester's load (an Overlapped dialog, S 0062e11f) clears the flag, the menu sets it again (S 005e2853)
        WriteWorld(MainMenuRules.WorldWrite.LayoutLoaded);
        WriteWorld(MainMenuRules.WorldWrite.ExitRequesterOpened);
        requester?.Open(Requester.ExitToDesktop);
    }

    /// <summary>
    /// <c>ContinueLastSavegame</c> S 005dfef0: the profile's last save loaded (<c>.aav</c>, else <c>.aavx</c>, in the save folder),
    /// or the message box <c>!FILENOTFOUND</c> when neither exists. [TODO] S 005dfef0: the test <c>MapInfo +0x1f0 &lt; 2</c>
    /// (<c>!INVALID_SAVEGAME</c>) is left to the load, which refuses a file that is no save of the remake's.
    /// </summary>
    public void ContinueLastSavegame()
    {
        var name = Profile.LastSaveName;
        var path = name.Length == 0 ? null
            : SaveGame.FileExtensions.Select(x => Path.Combine(CurrentMatch.SaveFolder, name + x)).FirstOrDefault(File.Exists);
        if (path is null)
        {
            if (messageBox is not null)
            {
                messageBox.Title = "!FILENOTFOUND_TITLE";
                messageBox.Text = "!FILENOTFOUND";
                messageBox.Open();
            }
            return;
        }
        // S 005e2bab: HandleButtonClicks clears the flag before ContinueLastSavegame, also when the file is missing, so the
        // village is gone behind the message box and stays gone; the remake clears it only when the save loads (a UI bug of the
        // original, fixed outright)
        WriteWorld(MainMenuRules.WorldWrite.ContinueClicked);
        Emit(LoadSavePanel.LoadIntent(path, "core.mainmenu.main"));
    }

    /// <summary>
    /// <c>GoBackPanel</c> S 005dfc00: the shown panel's <see cref="MenuPanel.Back"/> (core.mainmenu declares the original's:
    /// <c>PanelCampaign</c> to <c>PanelSinglePlayer</c>, any other to <c>PanelMain</c>).
    /// </summary>
    public void GoBack()
    {
        if (panel is null) return;
        SwitchPanel(mod.Panel(panel)?.Back is { Length: > 0 } to ? to : MainMenuRules.PanelMain);
    }

    /// <summary>
    /// <c>SwitchPanel</c> S 005df8b0 to the declared panel <paramref name="to"/> (<see cref="Show"/>); the menu shows it again
    /// after a rebuild.
    /// </summary>
    public void SwitchPanel(string to)
    {
        if (!panels.ContainsKey(to))
        {
            GD.PrintErr($"core.mainmenu: no panel {to} is declared (core.mainmenu.addmenupanel)");
            return;
        }
        wanted = to;
        Show(to, fade: true);
    }

    /// <summary>
    /// <c>SwitchPanel</c> S 005df8b0: the old panel faded out (0.4 s), the legal lines faded out (1.0 s) for a panel other than
    /// <c>PanelMain</c>, the hover help hidden; leaving the campaign panel forgets the hovered tile, hides <c>CampaignDesc</c>,
    /// snaps the scroller and fades <c>blackarea</c> out (0.2 s), entering it fades <c>blackarea</c> in (0.2 s); the credits
    /// close; the new panel fades in (0.4 s); the lobby camera cuts to its preset.
    /// </summary>
    void Show(string to, bool fade)
    {
        float t(float s) => fade ? s : 0f;
        if (panel is not null && to != panel && panels.TryGetValue(panel, out var old)) UiFader.Of(old).Out(t(0.4f));
        if (to != MainMenuRules.PanelMain) FadeLegalLines(1.0f);
        if (buttonDesc is not null) buttonDesc.Visible = false;
        if (panel is not null && to != panel && Controller(panel) is { } leaving) leaving.Leave(t(0.2f));
        if (to != panel && Controller(to) is { } entering) entering.Enter(t(0.2f));
        CloseCredits(t(0.2f));
        if (panels.TryGetValue(to, out var shown)) UiFader.Of(shown).In(t(0.4f), from: fade ? 0f : 1f);
        panel = to;
        everShown = true;
        // slot +8 of the lobby object (CLobby +0x80 → CLobbyCamera::SetPresetIndex S 004f54b0): a cut
        if (PresetOf(to) is { } preset && backdrop is not null) backdrop.Preset = preset;
    }

    void FadeLegalLines(float seconds)
    {
        if (legalLines is not { Visible: true } || legalFading) return;
        legalFading = true;
        UiFader.Of(legalLines).Out(seconds);
    }

    /// <summary>
    /// <c>BtCredits</c> (S 005e27c0 key 3): the credits filled anew (<c>FillCreditsText</c> S 005e2550), faded in (0.2 s) in front,
    /// the credits music (menu track 4).
    /// </summary>
    public void OpenCredits()
    {
        if (credits is null) return;
        credits.Fill(ctx.Text);
        UiFader.Of(credits).In(0.2f, from: 0f);
        MoveChild(credits, -1);
        AudioService.Current?.MenuMusic.Play("credits");
    }

    // the credits faded out (0.2 s) with the main theme again (SwitchPanel step 6)
    internal void CloseCredits(float seconds = 0.2f)
    {
        if (credits is not { Visible: true }) return;
        AudioService.Current?.MenuMusic.Play("main");
        UiFader.Of(credits).Out(seconds);
    }

    /// <summary>
    /// <c>Update</c> S 005e3810, while no requester is open: the legal lines fade out (5.0 s) 8 s after the load, then the campaign
    /// hover and the hover help (the clicks come as the buttons' signals); the buttons' states follow their conditions.
    /// </summary>
    public override void _Process(double delta)
    {
        // the panel asked for (the one shown, unless the menu fell back while it was not declared yet); the fade-in of the first
        // panel when the entries arrived after the menu's first build
        if (rebuildPending && IsInsideTree()) Build(wanted, fade: !everShown);
        UpdateBackdrop();
        RefreshButtons();
        if (requester is { Visible: true } || messageBox is { Visible: true }) return;
        if (Time.GetTicksMsec() / 1000.0 - loadTime >= 8.0) FadeLegalLines(5.0f);
        if (panel is not null && Controller(panel) is { } shownController) shownController.Update();
        UpdateButtonDescription();
    }

    /// <summary>
    /// <c>UpdateButtonDescription</c> S 005dfc40: the first hovered button of the shown panel in its entries' order, on the
    /// campaign panel first the highest hovered difficulty button; with both its caption and its tip description,
    /// <c>ButtonHeadline</c> shows the caption and <c>ButtonDesc</c> the description, the legal lines fade out (1.0 s); else
    /// <c>ButtonDesc</c> is hidden.
    /// </summary>
    void UpdateButtonDescription()
    {
        if (buttonDesc is null) return;
        (string Caption, string Description)? help = panel is not null && Controller(panel) is { } controller ? controller.Help() : null;
        if (help is null)
            foreach (var e in entries)
                if (e.Panel == panel && e.Button.IsVisibleInTree() && e.Button.IsHovered()) { help = (e.Button.Caption, e.Button.Description); break; }
        if (help is { Caption.Length: > 0, Description.Length: > 0 } h)
        {
            if (buttonDesc.FindChild("ButtonHeadline", true, false) is UiNode { Label: { } headline }) headline.Text = h.Caption;
            if (buttonDesc is UiNode { Label: { } text }) text.Text = h.Description;
            FadeLegalLines(1.0f);
            buttonDesc.Visible = true;
        }
        else buttonDesc.Visible = false;
    }

    /// <summary>
    /// A key the focused widgets left (<c>WM_CHAR</c>, <c>nUi::Root::HandleInputEvent</c> S 004913f0): the first enabled, shown
    /// button whose <c>hotkey</c> is the character is clicked (<c>nUi::Object::HandleHotkey</c> S 0049ffc0: the click latch and
    /// <c>OnClicked</c>, so <c>uiClick0</c> sounds).
    /// </summary>
    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (requester is { Visible: true } || messageBox is { Visible: true }) return;
        int code = MainMenuRules.CharCode(k.Unicode, k.Keycode);
        if (code < 0) return;
        foreach (var b in AllButtons())
            if (b.Hotkey == code && !b.Disabled && b.IsVisibleInTree())
            {
                GetViewport().SetInputAsHandled();
                b.EmitSignal(BaseButton.SignalName.Pressed);
                return;
            }
    }

    IEnumerable<MainMenuButton> AllButtons() => entries.Select(e => e.Button).Concat(controllers.Values.SelectMany(c => c.Buttons));
}

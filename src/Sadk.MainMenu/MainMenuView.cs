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
/// The main menu screen (<c>nMenu::Main</c>, <c>menumain.xml</c>; frontend-screens.md §3.2–§3.8), built from its layout at every
/// activation (<c>Activate</c> S 005deee0, <c>OnInitLoadXml</c> S 005e0bb0): the banner with the three panels <c>PanelMain</c>,
/// <c>PanelSinglePlayer</c> and <c>PanelCampaign</c>, the hover help <c>ButtonDesc</c>, the mission box <c>CampaignDesc</c>, the
/// legal lines and the credits. A node type of the mod's own (mods may define node types, decision 2026-10-15).
/// <para>
/// The 3D village behind it (<see cref="MainMenuBackdrop"/>): the layout's <c>BG_3D</c> (<c>nMenu::Object::LoadFromXml</c>
/// S 0060cb80) sets the flag <c>nMenu::System.worldActive</c> (<c>SetWorldActive</c> S 005d98f0), and while it is set (and the
/// setting <see cref="MainMenuSettings.Backdrop"/> is on) the world is drawn under the menu; the writes of the flag the menu
/// makes are <see cref="MainMenuRules.WorldWrite"/>, and <c>SwitchPanel</c> S 005df8b0 turns the camera to preset 0 or 1
/// (<c>CLobbyCamera::SetPresetIndex</c>, S 004f54b0). With the setting off, or until the world is built, a plain colour
/// (<see cref="MainMenuTheme.Background"/>) stands there.
/// </para>
/// <para>
/// [TODO] S 004f5950 (<c>CLobby::ProcessModeTransition</c>, the online lobby's two writes) and S 005e9125 (the free-game panel's
/// <c>BindWidgets</c>, core.game's panel): no counterpart in the remake's menu, which has no online lobby; the free-game
/// panel is an overlay on the menu, so the flag stays as "free game" left it.
/// </para>
/// </summary>
public partial class MainMenuView : Control
{
    /// <summary>
    /// The layout.
    /// </summary>
    public const string LayoutFile = "game/ui/layout/menumain.xml";

    readonly MainMenuMod mod = null!;
    readonly ModContext ctx = null!;
    readonly IntentEmitter intents = null!;
    readonly int startPanel;

    UiBuilder ui = null!;
    RenderContext rc = null!;
    int panel = MainMenuRules.NoPanel;
    double loadTime;
    bool legalFading;
    float zoomInTime;
    string? campaignName;
    bool worldActive;
    MainMenuBackdrop? backdrop;
    Panel? back;
    bool lastSetting = true;
    int lastDetails = -1;
    int backdropFrames;

    readonly Control?[] panels = new Control?[5];
    readonly List<(int Panel, int Key, string Name, MainMenuButton Button)> buttons = new();
    readonly List<(MenuItem Item, MainMenuButton Button)> extras = new();
    MainMenuButton? modsButton, modsBack;
    ModsPanelLayout? modsLayout;
    Control? modsContent;
    UiSliderEx? modsScroll;
    float modsRowStep;
    int modsTop;
    Control? legalLines, buttonDesc, campaignDesc, blackarea, banner;
    CreditsScroller? credits;
    Requester? requester;
    UiMessageBox? messageBox;

    public MainMenuView() { }

    public MainMenuView(MainMenuMod mod, ModContext ctx, IntentEmitter intents, int startPanel)
    {
        this.mod = mod;
        this.ctx = ctx;
        this.intents = intents;
        this.startPanel = startPanel;
        Name = "MainMenu";
    }

    /// <summary>
    /// The panel shown (<see cref="MainMenuRules.PanelMain"/> …).
    /// </summary>
    public int Panel => panel;

    /// <summary>
    /// The profile the menu reads and writes.
    /// </summary>
    static UserProfile Profile => UserProfile.Current;

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Build(startPanel, fade: true);
        mod.Changed += Rebuild;
        mod.ExitRequested += OpenExitRequester;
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
        mod.ExitRequested -= OpenExitRequester;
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
    /// A write of <c>nMenu::System.worldActive</c> (<see cref="MainMenuRules.WorldWrite"/>); the picture follows it
    /// (<see cref="ApplyBackdrop"/>).
    /// </summary>
    void WriteWorld(MainMenuRules.WorldWrite write, string? bg3d = null)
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
            if (panel is not MainMenuRules.NoPanel && MainMenuRules.PresetOfPanel(panel) is { } p) backdrop.Preset = p;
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

    /// <summary>
    /// Builds the menu again on the panel it shows (the entries changed, the window was resized).
    /// </summary>
    public void Rebuild()
    {
        if (!IsInsideTree()) return;
        Build(panel is MainMenuRules.NoPanel ? startPanel : panel, fade: false);
    }

    void Build(int show, bool fade)
    {
        // the village outlives the menu's rebuilds (a resize, a mod's entry): it is made once
        foreach (var c in GetChildren())
        {
            if (c is MainMenuBackdrop) continue;
            RemoveChild(c);
            c.QueueFree();
        }
        buttons.Clear();
        extras.Clear();
        modsButton = modsBack = null;
        modsLayout = null;
        modsContent = null;
        modsScroll = null;
        modsTop = 0;
        Array.Clear(panels);
        requester = null;
        messageBox = null;
        panel = MainMenuRules.NoPanel;
        CampaignClear();

        back = new Panel { Name = "Back", ThemeTypeVariation = MainMenuTheme.Background, MouseFilter = MouseFilterEnum.Ignore };
        back.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(back);

        var size = GetViewportRect().Size;
        rc = new RenderContext(ctx);
        // the N% values are fractions of the screen (the original converts them at load time)
        ui = new UiBuilder(rc.Document(UiLayout.TemplatesFile), rc.Texture) { Screen = size };
        ui.Kinds["mainmenubutton"] = () => new MainMenuButton();
        ui.Kinds["overlaybutton"] = () => new UiButton();
        ui.Kinds["scroller"] = () => new MenuScroller();

        // [TODO] S 005deee0: Activate also makes the title picture (uiTitle_addon, 1024 × 768 of it, centred); whether and when the
        // main menu shows it is not read (it would cover the 3D world), so it is not built

        if (rc.Document(LayoutFile) is not { Root: { } rootXml } original)
        {
            GD.PrintErr($"core.mainmenu: {LayoutFile} missing");
            return;
        }
        // LoadFromXml S 0060cb80: the flag becomes the layout's BG_3D
        WriteWorld(MainMenuRules.WorldWrite.LayoutLoaded, (string?)rootXml.Attribute("BG_3D"));
        // a copy, as the mods' entries are added to it
        var doc = new XDocument(original);
        AddExtraEntries(doc.Root!);
        var root = ui.Templates.Element(doc.Root!);
        // root attributes (OnInitLoadXml S 005e0bb0): zoomInTime (+0x238), campaignName (+0x20c)
        zoomInTime = MainMenuRules.ParseFloat(root.Attr("zoomInTime"), 0f);
        campaignName = root.Attr("campaignName");

        Control Make(string name, string? kind = null) => ui.Build(root.Child(name), this, size, kind);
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

        var buildLine = new Label { Text = "!core.mainmenu.build", ThemeTypeVariation = MainMenuTheme.Build, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(buildLine);
        buildLine.Position = new Vector2(16, 8);

        for (int i = 0; i < panels.Length; i++)
            panels[i] = MainMenuRules.PanelNames[i] is { Length: > 0 } panelName ? banner.FindChild(panelName, true, false) as Control : null;
        foreach (var (p, key, name) in MainMenuRules.Buttons)
        {
            if (panels[p]?.FindChild(name, true, false) is not MainMenuButton b) continue;
            buttons.Add((p, key, name, b));
            int k = key;
            b.Pressed += () => OnButton(k);
        }
        foreach (var (item, i) in mod.Items.Where(IsExtra).Select((item, i) => (item, i)))
            if (banner.FindChild(ExtraName(i), true, false) is MainMenuButton b)
            {
                extras.Add((item, b));
                var intent = item.Intent;
                b.Pressed += () => Emit(intent);
            }
        if (banner.FindChild(ModsButtonName, true, false) is MainMenuButton more)
        {
            modsButton = more;
            more.Pressed += () => SwitchPanel(MainMenuRules.PanelMods);
        }
        if (banner.FindChild(ModsBackName, true, false) is MainMenuButton modsBackButton)
        {
            modsBack = modsBackButton;
            modsBackButton.Pressed += () => SwitchPanel(MainMenuRules.BackFrom(MainMenuRules.PanelMods));
        }
        BuildModsScroll(size);
        RefreshButtons();
        CampaignBuild(root, campaignName);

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
        // OnInitLoadXml ends with the switch to panel 0 and, when zoomInTime is not 0, the banner's scale-in
        // (nUi_AttachScaleInAnimation S 004c39b0: from scale 0 to 1 over zoomInTime; 0 in the install's layout)
        SwitchPanel(show, fade);
        ApplyBackdrop();
        if (fade && zoomInTime > 0 && banner is not null)
        {
            banner.PivotOffset = banner.Size / 2;
            banner.Scale = Vector2.Zero;
            CreateTween().TweenProperty(banner, "scale", Vector2.One, zoomInTime);
        }
    }

    static string ExtraName(int i) => $"BtMod{i}";

    /// <summary>
    /// The names of the remake's own buttons: <c>PanelMain</c>'s button that opens <c>PanelMods</c>, and the back button there.
    /// </summary>
    public const string ModsButtonName = "BtMods", ModsBackName = "BtModsBack";

    // an entry without a layout button of the menu's (or naming one the layout lacks) gets a button of its own
    bool IsExtra(MenuItem item) => item.Button is null || !MainMenuRules.Buttons.Any(b => b.Name == item.Button);

    static XElement MenuButton(string name, float row, string text, string? tip = null, string? hotkey = null)
    {
        var e = new XElement(name, new XAttribute("template", "mainmenubutton"), new XAttribute("controltype", "MainMenuButton"),
            new XElement("deployment", new XAttribute("pos", $"0 {row.ToString(System.Globalization.CultureInfo.InvariantCulture)}"),
                new XAttribute("alignx", "center")),
            new XElement("text", new XAttribute("content", text)));
        if (tip is { Length: > 0 }) e.Add(new XElement("tip", new XAttribute("description", tip)));
        if (hotkey is not null) e.SetAttributeValue("hotkey", hotkey);
        return e;
    }

    /// <summary>
    /// The mods' entries as buttons made from <c>mainmenubutton</c> like the original's. Up to
    /// <see cref="MainMenuRules.InlineEntries"/> stand on <c>PanelMain</c> from <c>BtExitGame</c>'s row on, each a row lower (the
    /// panel's spacing, <c>BtExitGame</c>'s row less <c>BtCredits</c>'), with <c>BtExitGame</c> below the last. With more, the
    /// panel would run into the banner's logo: one button <c>BtMods</c> (<c>!core.mainmenu.extras</c>) takes that row and opens
    /// the remake's fourth panel <c>PanelMods</c>, which lists them all, the original's way (<c>PanelSinglePlayer</c>'s rows and
    /// its <c>BtBack</c> with Esc); entries that do not fit above the back button scroll (<see cref="BuildModsScroll"/>).
    /// </summary>
    void AddExtraEntries(XElement root)
    {
        var bannerXml = root.Element("Banner");
        var panelMain = bannerXml?.Element("PanelMain");
        var exit = panelMain?.Element("BtExitGame");
        var before = panelMain?.Element("BtCredits");
        if (bannerXml is null || panelMain is null || exit is null) return;
        static float Row(XElement e) => UiLayout.Numbers((string?)e.Element("deployment")?.Attribute("pos")) is { Length: 2 } p ? p[1] : 0f;
        float exitRow = Row(exit), spacing = before is null ? 80f : exitRow - Row(before);
        var items = mod.Items.Where(IsExtra).ToList();
        if (items.Count == 0) return;
        if (items.Count <= MainMenuRules.InlineEntries)
        {
            var (rows, moved) = MainMenuRules.ExtraRows(exitRow, spacing, items.Count);
            for (int i = 0; i < items.Count; i++) exit.AddBeforeSelf(MenuButton(ExtraName(i), rows[i], items[i].Text, items[i].Tip));
            exit.Element("deployment")?.SetAttributeValue("pos", $"0 {moved.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
            return;
        }
        var (one, movedExit) = MainMenuRules.ExtraRows(exitRow, spacing, 1);
        exit.AddBeforeSelf(MenuButton(ModsButtonName, one[0], "!core.mainmenu.extras", "!core.mainmenu.extras.tip"));
        exit.Element("deployment")?.SetAttributeValue("pos", $"0 {movedExit.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        // the fourth panel, made as PanelSinglePlayer is (a picture anchored at the centre, hidden until switched to)
        var first = panelMain.Elements().Where(e => e.Attribute("controltype") is not null).Select(Row).DefaultIfEmpty(50f).Min();
        var layout = MainMenuRules.ModsPanel(items.Count, first, spacing, movedExit);
        modsLayout = layout;
        var modsPanel = new XElement("PanelMods", new XAttribute("controltype", "picture"), new XAttribute("visible", "false"),
            new XElement("deployment", new XAttribute("anchor", "center")));
        for (int i = 0; i < items.Count; i++) modsPanel.Add(MenuButton(ExtraName(i), layout.Entries[i], items[i].Text, items[i].Tip));
        modsPanel.Add(MenuButton(ModsBackName, layout.Back, "!BACK", hotkey: "27"));
        panelMain.AddAfterSelf(modsPanel);
    }

    /// <summary>
    /// The scroll of <c>PanelMods</c> when its entries do not fit above its back button (<see cref="ModsPanelLayout.Scrolls"/>):
    /// the entry buttons move into a clip as tall as the rows that fit, a scroll bar of the layouts' <c>ChatScrollbar</c> stands
    /// at the clip's right, and the wheel over the clip scrolls a row a notch, as the options panel's pages do
    /// [the remake's own].
    /// </summary>
    void BuildModsScroll(Vector2 size)
    {
        if (modsLayout is not { Scrolls: true } layout || panels[MainMenuRules.PanelMods] is not { } modsPanel || extras.Count < 2) return;
        var entries = extras.Select(x => x.Button).ToList();
        float top = entries[0].Position.Y;
        modsRowStep = entries[1].Position.Y - top;
        float left = entries.Min(b => b.Position.X), right = entries.Max(b => b.Position.X + b.Size.X);
        float height = (layout.Visible - 1) * modsRowStep + entries.Max(b => b.Size.Y);
        var clip = new Control
        {
            Name = "ModsClip", ClipContents = true, MouseFilter = MouseFilterEnum.Pass,
            Position = new Vector2(left, top), Size = new Vector2(right - left, height),
        };
        modsPanel.AddChild(clip);
        modsContent = new Control { Name = "ModsContent", MouseFilter = MouseFilterEnum.Pass, Size = new Vector2(right - left, layout.Entries.Length * modsRowStep) };
        clip.AddChild(modsContent);
        foreach (var b in entries)
        {
            var at = b.Position - new Vector2(left, top);
            b.GetParent().RemoveChild(b);
            modsContent.AddChild(b);
            b.Position = at;
        }
        clip.GuiInput += input =>
        {
            if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
            {
                clip.AcceptEvent();
                ScrollMods(modsTop + (wheel.ButtonIndex == MouseButton.WheelUp ? -1 : 1));
            }
        };
        // inside the banner's right edge (the panel and its buttons are centred on the banner) [inferred]
        float barX = (left + right) / 2 + (banner?.Size.X ?? right - left) / 2 - ModsScrollWidth - ModsScrollInset;
        var e = new XElement("modsScroll", new XAttribute("controltype", "sliderex"), new XAttribute("template", "ChatScrollbar"),
            new XElement("deployment", new XAttribute("alignx", "none"), new XAttribute("aligny", "none"), new XAttribute("offset", "0 0"),
                new XAttribute("pos", $"{barX.ToString(System.Globalization.CultureInfo.InvariantCulture)} {top.ToString(System.Globalization.CultureInfo.InvariantCulture)}"),
                new XAttribute("size", $"{ModsScrollWidth} {height.ToString(System.Globalization.CultureInfo.InvariantCulture)}")));
        if (ui.Templates.Template("ChatScrollbar") is not null && ui.Build(ui.Templates.Element(e), modsPanel, size) is UiSliderEx bar)
        {
            modsScroll = bar;
            bar.State.SetCount(layout.Positions);
            bar.State.ValueChanged += v => ScrollMods(v, fromBar: true);
        }
    }

    // the scroll bar's width (the layouts' ChatScrollbar is 19 wide) and its distance from the banner's right edge [the remake's own]
    const int ModsScrollWidth = 19, ModsScrollInset = 16;

    /// <summary>
    /// Shows <c>PanelMods</c>'s entries from <paramref name="first"/> on (clamped to the scroll positions).
    /// </summary>
    void ScrollMods(int first, bool fromBar = false)
    {
        if (modsLayout is not { Scrolls: true } layout || modsContent is null) return;
        modsTop = Math.Clamp(first, 0, layout.Positions - 1);
        modsContent.Position = new Vector2(0, -modsTop * modsRowStep);
        if (!fromBar) modsScroll?.State.SetValue(modsTop, notify: false);
    }

    /// <summary>
    /// The buttons' states: <c>BtContinue</c> disabled and grey without a last save (S 005e1dfd); <c>BtLobby</c> disabled (no
    /// lobby yet: [TODO] milestone 4, the multiplayer lobby; the original sets the lobby request, <c>System +0xb4</c>, S 005e27c0);
    /// a button whose click is an entry's (<c>BtFreegame</c>, <c>BtLoad</c>) disabled while no entry takes it.
    /// </summary>
    void RefreshButtons()
    {
        foreach (var (_, key, name, b) in buttons)
        {
            bool enabled = key switch
            {
                1 => false,
                8 => Profile.LastSaveName.Length > 0,
                6 or 7 => mod.ItemFor(name) is not null,
                _ => true,
            };
            b.SetEnabled(enabled);
        }
    }

    /// <summary>
    /// <c>HandleButtonClicks</c> S 005e27c0: a click of the button of <paramref name="key"/>. An entry that names the button takes
    /// the click over; else the original's action.
    /// </summary>
    void OnButton(int key)
    {
        var (_, _, name) = MainMenuRules.Buttons.First(b => b.Key == key);
        if (mod.ItemFor(name) is { } item)
        {
            // key 6, "free game": the panel is made or shown and the flag set (S 005e2b6d; its BindWidgets, S 005e9125, sets it again)
            if (key == 6) WriteWorld(MainMenuRules.WorldWrite.FreeGameOpened);
            Emit(item.Intent);
            return;
        }
        switch (key)
        {
            case 0: SwitchPanel(MainMenuRules.PanelSinglePlayer); break;
            case 1: break;
            // ShowOptionsPanel S 005de830 (the credits fade out)
            case 2: Emit(Intent.Parse("engine.options")); break;
            case 3: OpenCredits(); break;
            case 4: OpenExitRequester(); break;
            // Shutdown(false), StartUpNetwork(0): the network layer offline; then panel 2
            case 5: SwitchPanel(MainMenuRules.PanelCampaign); break;
            case 8: ContinueLastSavegame(); break;
            case 9 or 10 or 0x16: SwitchPanel(MainMenuRules.BackFrom(panel)); break;
        }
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
    void ContinueLastSavegame()
    {
        var name = Profile.LastSaveName;
        var path = SaveGame.FileExtensions.Select(x => Path.Combine(CurrentMatch.SaveFolder, name + x)).FirstOrDefault(File.Exists);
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
    /// <c>SwitchPanel</c> S 005df8b0: the old panel faded out (0.4 s), the legal lines faded out (1.0 s) for a panel other than
    /// 0, the hover help hidden; leaving the campaign panel forgets the hovered tile, hides <c>CampaignDesc</c>, snaps the
    /// scroller and fades <c>blackarea</c> out (0.2 s), entering it fades <c>blackarea</c> in (0.2 s); the credits close; the new
    /// panel fades in (0.4 s).
    /// </summary>
    public void SwitchPanel(int to, bool fade = true)
    {
        float t(float s) => fade ? s : 0f;
        if (panel is >= 0 and < 5 && panels[panel] is { } old && to != panel) UiFader.Of(old).Out(t(0.4f));
        if (to != MainMenuRules.PanelMain) FadeLegalLines(1.0f);
        if (buttonDesc is not null) buttonDesc.Visible = false;
        if (panel == MainMenuRules.PanelCampaign && to != panel) CampaignLeave(t(0.2f));
        if (to == MainMenuRules.PanelCampaign && to != panel) CampaignEnter(t(0.2f));
        CloseCredits(t(0.2f));
        if (panels[to] is { } shown) UiFader.Of(shown).In(t(0.4f), from: fade ? 0f : 1f);
        panel = to;
        // slot +8 of the lobby object (CLobby +0x80 → CLobbyCamera::SetPresetIndex S 004f54b0): panels 0 and 1 only, a cut
        if (MainMenuRules.PresetOfPanel(to) is { } preset && backdrop is not null) backdrop.Preset = preset;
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
    void OpenCredits()
    {
        if (credits is null) return;
        credits.Fill(ctx.Text);
        UiFader.Of(credits).In(0.2f, from: 0f);
        MoveChild(credits, -1);
        AudioService.Current?.MenuMusic.Play("credits");
    }

    // the credits faded out (0.2 s) with the main theme again (SwitchPanel step 6)
    void CloseCredits(float seconds = 0.2f)
    {
        if (credits is not { Visible: true }) return;
        AudioService.Current?.MenuMusic.Play("main");
        UiFader.Of(credits).Out(seconds);
    }

    /// <summary>
    /// <c>Update</c> S 005e3810, while no requester is open: the legal lines fade out (5.0 s) 8 s after the load, then the campaign
    /// hover and the hover help (the clicks come as the buttons' signals).
    /// </summary>
    public override void _Process(double delta)
    {
        UpdateBackdrop();
        if (requester is { Visible: true } || messageBox is { Visible: true }) return;
        if (Time.GetTicksMsec() / 1000.0 - loadTime >= 8.0) FadeLegalLines(5.0f);
        if (panel == MainMenuRules.PanelCampaign) UpdateCampaignMapHover();
        UpdateButtonDescription();
    }

    /// <summary>
    /// <c>UpdateButtonDescription</c> S 005dfc40: on panels 0 and 1 the first hovered button of the panel in key order (then the
    /// mods' buttons), on the campaign panel the highest hovered difficulty button; with both its caption and its tip
    /// description, <c>ButtonHeadline</c> shows the caption and <c>ButtonDesc</c> the description, the legal lines fade out
    /// (1.0 s); else <c>ButtonDesc</c> is hidden.
    /// </summary>
    void UpdateButtonDescription()
    {
        if (buttonDesc is null) return;
        (string Caption, string Description)? help = null;
        if (panel is MainMenuRules.PanelMain or MainMenuRules.PanelSinglePlayer or MainMenuRules.PanelMods)
        {
            foreach (var (p, _, _, b) in buttons)
                if (p == panel && b.IsHovered()) { help = (b.Caption, b.Description); break; }
            // the remake's buttons after the original's
            if (help is null)
                foreach (var b in extras.Select(x => x.Button).Append(modsButton))
                    if (b is not null && b.IsVisibleInTree() && b.IsHovered()) { help = (b.Caption, b.Description); break; }
        }
        else if (panel == MainMenuRules.PanelCampaign) help = DifficultyHelp();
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

    IEnumerable<MainMenuButton> AllButtons() =>
        buttons.Select(b => b.Button).Concat(extras.Select(x => x.Button)).Append(modsButton).Append(modsBack)
            .Concat(tiles.OfType<MainMenuButton>()).OfType<MainMenuButton>();
}

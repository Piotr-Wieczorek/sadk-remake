using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;
using Sadk.Engine.Text;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;

namespace Core.Game.Rendering.Options;

/// <summary>
/// The options panel (<c>menuoptions.xml</c>, <c>nMenu::OptionsPanel</c>; frontend-screens.md §2.5, §3.7, app-shell.md §3.9), built
/// from its layout: the frame 1024 × 768 in the screen's middle (<c>ui_ingame2</c> 130 4 259 628, border 128), the close button
/// (template <c>NormalDialog_CloseButton</c>, hotkey Esc) and the six groups <c>!VIDEO</c>, <c>!VIDEO LOBBY</c>, <c>!AUDIO</c>,
/// <c>!INPUT</c>, <c>!GAME</c>, <c>!NETWORK</c> with the 27 option controls, each bound by its name (<c>BindOptionControls</c>
/// S 005e6780) to the remake's setting with the original's value mapping (<see cref="OriginalOptions"/>). A change applies at
/// once; there is no apply or cancel.
/// <para>
/// The remake's own settings are added in the original's look, made from the layout's templates (<see cref="OptionsLayout"/>):
/// the groups <c>WINDOW</c>, <c>GRAPHICS</c>, <c>SHADOWS</c> and <c>QUALITY</c> after <c>!VIDEO</c>, the ambience and voice sliders
/// after the original's four volumes and the mute switch under them, the camera after the original's input options and the
/// key bindings (<c>KEYS</c>) after <c>!INPUT</c>, the language, the interface font and the pause band after the autosave, and the
/// mods' user settings (mods.md §6.2) last, only when a loaded mod declares any. The original's groups keep their order, their
/// controls and their places in them; the groups below a group with more rows move down. The content scrolls in the frame
/// (the wheel, and a scroll bar of the layouts' <c>ChatScrollbar</c> at the right edge) since it no longer fits 768 pixels: at
/// the top it is the original's page.
/// </para>
/// <para>
/// Opening (<see cref="FadeIn"/>, 0.2 s, linear: <c>Main::ShowOptionsPanel</c> S 005de880, <c>Game::SetOptionsPanelVisible</c>
/// S 005eac90) and closing: the close button or Esc fade it out over 0.2 s with the smoother-step (<c>OnButtonClicked</c> S 005e5b70)
/// and write the settings; <see cref="FadeOut"/> with <c>eased = false</c> is the game menu's hide (<c>SetOptionsPanelVisible(false)</c>).
/// <see cref="FadedOut"/> follows the end of a fade out; whoever opened the panel then frees it, which writes the settings again
/// and gives back the game speed (the destructor S 005e61b0; the in-game screen frees a hidden panel in its next update,
/// <c>nMenu::Game::Update</c> S 005efea0).
/// </para>
/// </summary>
public sealed partial class OptionsPanel : Control
{
    /// <summary>
    /// The panel's layout.
    /// </summary>
    public const string LayoutFile = "game/ui/layout/menuoptions.xml";

    /// <summary>
    /// The scroll bar's template (<c>templates.xml</c>) [the remake's own use of it].
    /// </summary>
    public const string ScrollTemplate = "ChatScrollbar";

    /// <summary>
    /// Pixels per scroll position of the scroll bar and the wheel (a row of controls).
    /// </summary>
    public const float ScrollStep = OptionsLayout.RowStep;

    readonly UiBuilder ui = null!;
    readonly OptionTargets targets = null!;
    readonly ModSettings? mods;
    readonly Sadk.Engine.Intents.IntentEmitter intents = null!;
    readonly Control?[] controls = new Control?[OriginalOptions.Count];
    readonly List<(int W, int H)> videoModes = new();
    readonly List<Action> refreshers = new();
    readonly Dictionary<string, Control> bars = new(StringComparer.Ordinal);
    readonly Dictionary<string, float> barY = new(StringComparer.Ordinal);
    Control clip = null!, content = null!;
    UiSliderEx? scroll;
    float contentHeight, scrollY;
    bool loading;

    /// <summary>
    /// The panel faded out and is hidden.
    /// </summary>
    public event Action? FadedOut;

    /// <summary>
    /// The close button or Esc closed the panel (the settings are written then, S 005e5b70).
    /// </summary>
    public event Action? CloseRequested;

    /// <summary>
    /// The minimum size of a listed video mode (the root's <c>minResolutionX</c>, <c>minResolutionY</c>; 1024 and 720 in the
    /// constructor S 005e62f0, replaced by the layout's, <c>OnXmlLoaded</c> S 005e6840).
    /// </summary>
    public (int X, int Y) MinResolution { get; private set; } = (1024, 720);

    /// <summary>
    /// The groups in their order, as built.
    /// </summary>
    public IReadOnlyList<string> Groups => bars.Keys.OrderBy(b => barY[b]).ToList();

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public OptionsPanel() { }

    /// <param name="ui">builds the layout's widgets</param>
    /// <param name="layout">the panel's layout (<see cref="LayoutFile"/>)</param>
    /// <param name="targets">the settings the controls show and change</param>
    /// <param name="mods">the loaded mods' settings, for their group</param>
    /// <param name="intents">where the language change goes (<c>engine.language</c>)</param>
    public OptionsPanel(UiBuilder ui, XDocument? layout, OptionTargets targets, ModSettings? mods, Sadk.Engine.Intents.IntentEmitter intents)
    {
        this.ui = ui;
        this.targets = targets;
        this.mods = mods;
        this.intents = intents;
        Name = "OptionsPanel";
        MouseFilter = MouseFilterEnum.Stop;
        ui.Kinds["comboboxnew"] = () => new UiCombo();
        ui.Kinds["keybinding"] = () => new KeyBindingBox();
        ui.Kinds["editex"] = () => new UiEdit();
        if (layout?.Root is null)
        {
            GD.PrintErr($"core.game.options: {LayoutFile} missing; no options panel");
            return;
        }
        // the layout is the asset cache's: the remake's elements go into a copy
        var doc = new XDocument(layout);
        AddRemakeElements(doc.Root!);
        Build(ui.Templates.Element(doc.Root!), doc.Root!);
        Load();
    }

    // ── the layout ──

    void AddRemakeElements(XElement root)
    {
        var at = 0;
        (float, float) Next() => OptionsLayout.Cell(at++);

        // WINDOW, GRAPHICS, SHADOWS, QUALITY after !VIDEO
        at = 0;
        var window = new List<XElement?>
        {
            Generic("win", targets.Window, nameof(WindowSettings.Mode), Next()),
            OptionsLayout.Combo("winScreen", Next(), ScreenEntries(), "!engine.window.screen"),
            Generic("win", targets.Window, nameof(WindowSettings.VSync), Next()),
            Generic("win", targets.Window, nameof(WindowSettings.MaxFps), Next()),
        }.OfType<XElement>();
        Insert(root, "barVideo", OptionsLayout.Bar("barWindow", "!engine.options.group.window", window));

        var covered = new HashSet<string>
        {
            nameof(RenderSettings.GroundDetail), nameof(RenderSettings.ReflectionDetail), nameof(RenderSettings.MirrorQuality),
            nameof(RenderSettings.ObjectDetails), nameof(RenderSettings.Detail), nameof(RenderSettings.TextureQuality),
        };
        string after = "barWindow";
        foreach (var (tab, bar, title) in new[] { ("", "barGraphics", "!engine.options.group.graphics"), ("shadows", "barShadows", "!engine.options.group.shadows"),
                                                  ("quality", "barQuality", "!engine.options.group.quality") })
        {
            at = 0;
            var list = SettingsSchema.Of<RenderSettings>().Settings.Where(s => s.Tab == tab && !covered.Contains(s.Name))
                .Select(s => Generic("gfx", targets.Render, s.Name, Next())).OfType<XElement>().ToList();
            Insert(root, after, OptionsLayout.Bar(bar, title, list));
            after = bar;
        }

        // !AUDIO: the ambience and the voice beside the original's four sliders, the mute switch under them
        var audioBase = root.Element("barAudio")?.Element("audioBase");
        audioBase?.Add(OptionsLayout.VolumeSlider("audAmbience", OptionsLayout.Cell(4), SettingsSchema.Of<AudioSettings>().Find(nameof(AudioSettings.Ambience))!.TextKey),
            OptionsLayout.VolumeSlider("audVoice", OptionsLayout.Cell(5), SettingsSchema.Of<AudioSettings>().Find(nameof(AudioSettings.Voice))!.TextKey),
            Generic("aud", targets.Audio, nameof(AudioSettings.MuteInBackground), OptionsLayout.Cell(6)));

        // the key bindings after !INPUT
        at = 0;
        var keys = InputSettings.Current.Actions.Where(a => InputMap.HasAction(a))
            .Select(a => OptionsLayout.KeyBinding("key" + KeyName(a), Next(), ActionLabel(a))).ToList();
        Insert(root, "barInput", OptionsLayout.Bar("barKeys", "!engine.options.group.keys", keys));

        // the interface after !GAME: the language and the fonts (the engine's)
        Insert(root, "barGame", OptionsLayout.Bar("barInterface", "!engine.options.group.interface", new[]
        {
            OptionsLayout.Combo("ifcLanguage", OptionsLayout.Cell(0), LanguageEntries(), "!engine.options.language"),
            Generic("ifc", targets.Interface, nameof(InterfaceSettings.Font), OptionsLayout.Cell(1))!,
        }));

        // the mods' user and startup settings (core.game's among them) that no control of the original shows: a group per mod in
        // load order, only when some loaded mod declares any
        string afterBar = "barNetwork";
        int n = 0;
        foreach (var group in ModsGroupSettings().GroupBy(d => d.ModId))
        {
            at = 0;
            var list = new List<XElement>();
            bool noted = false;
            foreach (var d in group)
            {
                if (d.Scope == SettingScope.Startup && !noted)
                {
                    // the startup settings from a new row, under the note that they apply when the mods load again
                    at = (at + OptionsLayout.Columns - 1) / OptionsLayout.Columns * OptionsLayout.Columns;
                    list.Add(OptionsLayout.Note("modsStartup" + n, OptionsLayout.Cell(at), "!engine.options.mods.startup"));
                    at += OptionsLayout.Columns;
                    noted = true;
                }
                list.Add(ModElement(d, Next()));
            }
            var bar = n == 0 ? "barMods" : $"barMods{n}";
            Insert(root, afterBar, OptionsLayout.Bar(bar, mods!.TitleOf(group.Key), list));
            afterBar = bar;
            n++;
        }
    }

    /// <summary>
    /// The loaded mods' settings the mods groups list: their user settings, then their startup settings (mods.md §6.2), all but
    /// core.game's options that the original's own controls show (<see cref="CoreGameSettings.InOriginalGroups"/>); in their
    /// mods' load order (the declarations' order) and their names' order.
    /// </summary>
    IEnumerable<SettingDeclaration> ModsGroupSettings() =>
        mods is null ? Enumerable.Empty<SettingDeclaration>()
            : mods.OfScope(SettingScope.User).Concat(mods.OfScope(SettingScope.Startup))
                .Where(d => !CoreGameSettings.InOriginalGroups.Contains(d.Name))
                .OrderBy(d => ModOrder(d.ModId)).ThenBy(d => d.Scope == SettingScope.Startup);

    // the mods' load order: the order their first declarations were made in
    int ModOrder(string modId) => mods!.Declarations.Select(d => d.ModId).Distinct().ToList().IndexOf(modId);

    /// <summary>
    /// A mod setting's control: a combo box for a switch or a list of choices, a slider for a number with a range, an edit
    /// field otherwise.
    /// </summary>
    static XElement ModElement(SettingDeclaration d, (float X, float Y) at)
    {
        string name = "mod" + KeyName(d.Name), label = ModLabel(d);
        if (d.Default is bool) return OptionsLayout.Combo(name, at, new[] { "!Off", "!On" }, label);
        if (d.Choices is { Count: > 0 } choices) return OptionsLayout.Combo(name, at, choices.Select(c => ChoiceLabel(d, c)).ToList(), label);
        if (d.HasRange && d.Default is int or float)
        {
            var (snap, format) = ModSlider(d);
            return OptionsLayout.RangeSlider(name, at, label, d.Min, d.Max, snap, format);
        }
        return OptionsLayout.Edit(name, at, label);
    }

    /// <summary>
    /// A mod number's slider: a position per whole number for an integer (at most 201), a hundredth of the range for a fraction.
    /// </summary>
    static (int SnapCount, string Format) ModSlider(SettingDeclaration d) =>
        d.Default is int ? ((d.Max - d.Min) is >= 1 and <= 200 ? (int)(d.Max - d.Min) + 1 : 0, "%.0f") : (101, "%.2f");

    /// <summary>
    /// A choice's label: the text key <c>!&lt;setting&gt;.&lt;choice&gt;</c> when a table has it, else the choice.
    /// </summary>
    static string ChoiceLabel(SettingDeclaration d, string choice) =>
        Locale.Current?.TryFetch($"!{d.Name}.{choice}", out _) == true ? $"!{d.Name}.{choice}" : choice;

    static void Insert(XElement root, string after, XElement bar)
    {
        if (root.Element(after) is { } a) a.AddAfterSelf(bar);
        else root.Add(bar);
    }

    /// <summary>
    /// The element of a remake setting: a combo box for a switch, an enum or a list of numbers, a slider for a range.
    /// </summary>
    static XElement? Generic(string prefix, SettingsSection section, string property, (float X, float Y) at)
    {
        var s = SettingsSchema.Of(section.GetType()).Find(property);
        if (s is null) return null;
        string name = prefix + s.Name;
        if (s.Type == typeof(bool)) return OptionsLayout.Combo(name, at, new[] { "!Off", "!On" }, s.TextKey);
        if (s.Type.IsEnum) return OptionsLayout.Combo(name, at, Enum.GetValues(s.Type).Cast<object>().Select(s.ValueKey).ToList(), s.TextKey);
        if (s.IsInteger && s.Choices is { Length: > 0 } choices)
            return OptionsLayout.Combo(name, at, choices.Select(c => Locale.Current?.TryFetch(s.ChoiceKey(c), out _) == true ? s.ChoiceKey(c)
                : c.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList(), s.TextKey);
        if (s.IsNumber && s.HasRange)
        {
            var (snap, format) = OptionsLayout.SliderOf(s);
            return OptionsLayout.RangeSlider(name, at, s.TextKey, s.Min, s.Max, snap, format);
        }
        return null;
    }

    static string KeyName(string id) => new(id.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());

    /// <summary>
    /// An action's label: the text key <c>!&lt;action&gt;</c> when a table has it, else the action's name.
    /// </summary>
    static string ActionLabel(string action) => Locale.Current?.TryFetch("!" + action, out _) == true ? "!" + action : action;

    static string ModLabel(SettingDeclaration d) =>
        Locale.Current?.TryFetch("!" + d.Name, out _) == true ? "!" + d.Name : d.Description.Length > 0 ? d.Description : d.Name;

    static List<string> ScreenEntries()
    {
        var list = new List<string> { "!engine.window.screen.auto" };
        int count = DisplayServer.GetName() == "headless" ? 1 : DisplayServer.GetScreenCount();
        for (int i = 0; i < count; i++)
        {
            var size = DisplayServer.GetName() == "headless" ? Vector2I.Zero : DisplayServer.ScreenGetSize(i);
            list.Add($"{i + 1}: {size.X}x{size.Y}");
        }
        return list;
    }

    static List<string> Languages() => Locale.Current?.Languages.ToList() ?? new List<string>();

    static List<string> LanguageEntries() =>
        Languages().Select(code => Locale.Current!.GameTable(code).TryGetValue("!engine.language.name", out var n) ? $"{n} ({code})" : code).ToList();

    void Build(UiElement root, XElement xml)
    {
        MinResolution = (root.Int("minResolutionX", 1024), root.Int("minResolutionY", 720));
        var rect = root.Rect(ui.Screen, ui.Screen);
        Size = rect.Size;
        SetAnchorsPreset(LayoutPreset.Center);
        OffsetLeft = -rect.Size.X / 2;
        OffsetRight = rect.Size.X / 2;
        OffsetTop = -rect.Size.Y / 2;
        OffsetBottom = rect.Size.Y / 2;
        ui.Shape(this, root.Child("shape"), root);
        // the groups scroll inside the frame (the remake's: the original's six fit the frame)
        clip = new Control { Name = "Groups", ClipContents = true, MouseFilter = MouseFilterEnum.Pass, Position = new Vector2(0, ClipTop),
                             Size = new Vector2(rect.Size.X, rect.Size.Y - ClipTop - ClipBottom) };
        AddChild(clip);
        content = new Control { Name = "Content", MouseFilter = MouseFilterEnum.Pass, Size = new Vector2(rect.Size.X, 0) };
        clip.AddChild(content);
        var rows = new List<int>();
        var order = new List<string>();
        var names = OptionsLayout.BarOrder.SelectMany(n => n == "barMods"
            ? xml.Elements().Select(e => e.Name.LocalName).Where(e => e.StartsWith("barMods", StringComparison.Ordinal)) : new[] { n });
        foreach (var name in names)
        {
            if (xml.Element(name) is not { } bar) continue;
            order.Add(name);
            rows.Add(OptionsLayout.Rows(bar));
        }
        var ys = OptionsLayout.BarPositions(rows);
        for (int i = 0; i < order.Count; i++)
        {
            var c = ui.Build(ui.Templates.Element(xml.Element(order[i])!), content, rect.Size);
            c.Position = new Vector2(c.Position.X, ys[i] - ClipTop);
            bars[order[i]] = c;
            barY[order[i]] = ys[i];
        }
        contentHeight = OptionsLayout.ContentHeight(rows);
        content.Size = new Vector2(rect.Size.X, contentHeight);
        // the close button over the groups
        foreach (var child in root.Created().Where(e => !bars.ContainsKey(e.Name)))
            ui.Build(child, this, rect.Size);
        if (FindChild("closeButton", true, false) is UiButton close) close.Pressed += Close;
        // the drop-downs open over everything (the frame's clip would cut them)
        foreach (var combo in content.FindChildren("*", "", true, false).OfType<UiCombo>()) combo.PopupLayer = this;
        FitLabels();
        BuildScroll(rect.Size);
        Bind();
    }

    /// <summary>
    /// The widest a control's label may be: its column less a gap (the original's labels fit; the remake's longer ones would run
    /// into the next column) [the remake's own].
    /// </summary>
    public const float LabelWidth = OptionsLayout.ColumnStep - 8;

    /// <summary>
    /// Cuts every control's label (<c>desc</c>, <c>headline</c>) that is wider than <see cref="LabelWidth"/> with an ellipsis and
    /// shows the whole label, or the setting's hint where its table has one, as the control's tip [the remake's own: the original's
    /// labels are short enough].
    /// </summary>
    void FitLabels()
    {
        foreach (var node in content.FindChildren("*", "", true, false).OfType<UiNode>())
        {
            if (node.Name != "desc" && node.Name != "headline" || node.Label is not { } label || node.GetParent() is not Control owner) continue;
            // a group's title spans its bar
            if (bars.ContainsValue(owner)) continue;
            var key = label.Text;
            label.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
            fitted.Add((label, key));
            if (owner.TooltipText.Length == 0 && key.StartsWith('!'))
            {
                owner.TooltipText = Locale.Current?.TryFetch(key + ".tip", out _) == true ? key + ".tip" : key;
                if (owner.MouseFilter == MouseFilterEnum.Ignore) owner.MouseFilter = MouseFilterEnum.Pass;
            }
        }
        Refit();
    }

    readonly List<(Label Label, string Key)> fitted = new();

    // the labels' texts in the current language, cut to LabelWidth as a combo box cuts its entry (UiCombo.FitText)
    void Refit()
    {
        foreach (var (label, key) in fitted)
        {
            if (!GodotObject.IsInstanceValid(label)) continue;
            var full = Locale.Localize(key);
            if (label.Uppercase) full = full.ToUpper(System.Globalization.CultureInfo.CurrentCulture);
            var font = label.GetThemeFont("font");
            int size = label.GetThemeFontSize("font_size");
            label.Text = font is null ? full
                : UiCombo.FitText(full, (int)LabelWidth, t => font.GetStringSize(t, HorizontalAlignment.Left, -1, size).X) ?? full;
        }
    }

    /// <summary>
    /// The groups' clip inside the frame: from y 30 (four above <c>barVideo</c>'s 34) to 28 above the bottom (the frame's lower
    /// edge) [inferred: the original does not clip; its last row, <c>cConnectionType</c>, ends at y 718].
    /// </summary>
    public const float ClipTop = 30, ClipBottom = 28;

    /// <summary>
    /// The scroll bar inside the frame's right edge, under the close button, beside the controls' last column (which ends at x
    /// 930) [inferred: the original's panel does not scroll].
    /// </summary>
    void BuildScroll(Vector2 size)
    {
        float view = size.Y - ClipTop - ClipBottom;
        if (contentHeight + FirstBarSlack <= view) return;
        var e = new XElement("optionsScroll", new XAttribute("controltype", "sliderex"), new XAttribute("template", ScrollTemplate),
            new XElement("deployment", new XAttribute("alignx", "none"), new XAttribute("aligny", "none"), new XAttribute("offset", "0 0"),
                new XAttribute("pos", $"{size.X - 56} {ClipTop + 44}"), new XAttribute("size", $"19 {view - 64}")));
        scroll = ui.Build(ui.Templates.Element(e), this, size) as UiSliderEx;
        if (scroll is null) return;
        scroll.State.SetCount(Positions(view));
        scroll.State.ValueChanged += v => ScrollTo(v * ScrollStep, fromBar: true);
    }

    // the content's top above the clip (the first bar's 34 less the clip's 30)
    const float FirstBarSlack = 4;

    int Positions(float view) => (int)Math.Ceiling(Math.Max(0, contentHeight + FirstBarSlack - view) / ScrollStep) + 1;

    /// <summary>
    /// The content's scroll offset in pixels.
    /// </summary>
    public float ScrollY => scrollY;

    void ScrollTo(float y, bool fromBar = false)
    {
        float view = clip.Size.Y;
        float max = Math.Max(0, contentHeight + FirstBarSlack - view);
        scrollY = Math.Clamp(y, 0, max);
        content.Position = new Vector2(0, -scrollY);
        if (!fromBar && scroll is not null) scroll.State.SetValue((int)Math.Round(scrollY / ScrollStep), notify: false);
    }

    /// <summary>
    /// Scrolls so that a group's bar stands where <c>barVideo</c> stands at the top: by a <c>tab</c> name of
    /// <see cref="OptionsLayout.Tabs"/> or a bar's name. False for a group that is not there.
    /// </summary>
    public bool ShowGroup(string name)
    {
        var bar = OptionsLayout.Tabs.TryGetValue(name, out var b) ? b : name;
        if (!barY.TryGetValue(bar, out var y)) return false;
        ScrollTo(y - OptionsLayout.FirstBarY);
        return true;
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
        {
            AcceptEvent();
            ScrollTo(scrollY + (wheel.ButtonIndex == MouseButton.WheelUp ? -ScrollStep : ScrollStep));
        }
    }

    // ── binding ──

    void Bind()
    {
        // BindOptionControls S 005e6780: each option's control by its name, its change applying the option at once
        for (int n = 0; n < OriginalOptions.Count; n++)
        {
            int option = n;
            var c = FindChild(OriginalOptions.Names[n], true, false) as Control;
            controls[n] = c;
            switch (c)
            {
                case UiCombo combo:
                    combo.ItemSelected += i =>
                    {
                        if (loading) return;
                        OriginalOptions.Apply(option, targets, i, combo.Entries.Count, entryText: Locale.Localize(combo.Entries[i]), modes: videoModes);
                    };
                    break;
                case UiSlider slider:
                    slider.ValueChanged += v =>
                    {
                        if (!loading) OriginalOptions.Apply(option, targets, value: v);
                    };
                    break;
                default:
                    GD.PrintErr($"core.game.options: {LayoutFile} has no control {OriginalOptions.Names[n]}");
                    break;
            }
        }
        BindRemake();
    }

    void BindRemake()
    {
        BindGeneric("win", targets.Window, nameof(WindowSettings.Mode), nameof(WindowSettings.VSync), nameof(WindowSettings.MaxFps));
        BindGeneric("gfx", targets.Render, SettingsSchema.Of<RenderSettings>().Settings.Select(s => s.Name).ToArray());
        BindGeneric("aud", targets.Audio, nameof(AudioSettings.MuteInBackground));
        BindGeneric("ifc", targets.Interface, nameof(InterfaceSettings.Font));
        BindVolume("audAmbience", nameof(AudioSettings.Ambience));
        BindVolume("audVoice", nameof(AudioSettings.Voice));
        if (Find("winScreen") is UiCombo screen)
        {
            screen.ItemSelected += i =>
            {
                if (loading || i - 1 == targets.Window.Screen) return;
                targets.Window.Screen = i - 1;
                targets.Window.NotifyChanged();
            };
            refreshers.Add(() => screen.Selected = Math.Clamp(targets.Window.Screen + 1, 0, screen.Entries.Count - 1));
        }
        if (Find("ifcLanguage") is UiCombo language)
        {
            var codes = Languages();
            language.ItemSelected += i =>
            {
                if (!loading && i >= 0 && i < codes.Count && codes[i] != Locale.Current?.Language) intents.Emit("engine.language", ("code", codes[i]));
            };
            refreshers.Add(() => language.Selected = codes.IndexOf(Locale.Current?.Language ?? ""));
        }
        foreach (var box in content.FindChildren("key*", "", true, false).OfType<KeyBindingBox>())
        {
            var action = InputSettings.Current.Actions.FirstOrDefault(a => "key" + KeyName(a) == box.Name);
            if (action is null) continue;
            box.Action = action;
            box.Refresh();
            refreshers.Add(box.Refresh);
        }
        foreach (var d in ModsGroupSettings())
        {
            var decl = d;
            switch (Find("mod" + KeyName(d.Name)))
            {
                case UiCombo combo when decl.Default is bool:
                    combo.ItemSelected += i => SetMod(decl, i == 1);
                    refreshers.Add(() => combo.Selected = (bool)mods!.NextValue(decl.Name) ? 1 : 0);
                    break;
                case UiCombo combo when decl.Choices is { Count: > 0 } choices:
                    combo.ItemSelected += i => SetMod(decl, choices[i]);
                    refreshers.Add(() => combo.Selected = choices.ToList().IndexOf((string)mods!.NextValue(decl.Name)));
                    break;
                case UiSlider slider:
                    slider.ValueChanged += v =>
                    {
                        double x = decl.Min + (decl.Max - decl.Min) * v;
                        SetMod(decl, decl.Default is int ? (object)(int)Math.Round(x) : (float)x);
                    };
                    refreshers.Add(() => slider.SetValue((float)((Convert.ToDouble(mods!.NextValue(decl.Name), System.Globalization.CultureInfo.InvariantCulture) - decl.Min)
                        / (decl.Max - decl.Min)), notify: false));
                    break;
                case UiEdit edit:
                    edit.TextChanged += text =>
                    {
                        if (ModSettings.Parse(decl, text) is { } v) SetMod(decl, v);
                    };
                    refreshers.Add(() => edit.SetText(ModSettings.Format(mods!.NextValue(decl.Name))));
                    break;
            }
        }
    }

    // a user setting changes at once; a startup setting is kept for the next load of the mods (the game keeps both in the profile)
    void SetMod(SettingDeclaration d, object value)
    {
        if (loading || mods is null || !d.Accepts(value) || Equals(mods.NextValue(d.Name), value)) return;
        if (d.Scope == SettingScope.Startup) mods.SetPending(d.Name, value);
        else mods.Set(d.Name, value);
    }

    Control? Find(string name) => content.FindChild(name, true, false) as Control;

    void BindGeneric(string prefix, SettingsSection section, params string[] properties)
    {
        foreach (var property in properties)
        {
            var s = SettingsSchema.Of(section.GetType()).Find(property);
            if (s is null || Find(prefix + s.Name) is not { } c) continue;
            switch (c)
            {
                case UiCombo combo when s.Type == typeof(bool):
                    combo.ItemSelected += i => Set(section, s, i == 1);
                    refreshers.Add(() => combo.Selected = (bool)s.Get(section) ? 1 : 0);
                    break;
                case UiCombo combo when s.Type.IsEnum:
                    var values = Enum.GetValues(s.Type).Cast<object>().ToList();
                    combo.ItemSelected += i => Set(section, s, values[i]);
                    refreshers.Add(() => combo.Selected = values.IndexOf(s.Get(section)));
                    break;
                case UiCombo combo when s.Choices is { Length: > 0 } choices:
                    combo.ItemSelected += i => Set(section, s, s.FromNumber(choices[i]));
                    refreshers.Add(() => combo.Selected = Array.IndexOf(choices, Convert.ToInt32(s.Get(section), System.Globalization.CultureInfo.InvariantCulture)));
                    break;
                case UiSlider slider:
                    slider.ValueChanged += v => Set(section, s, OptionsLayout.SettingValue(s, v));
                    refreshers.Add(() => slider.SetValue(OptionsLayout.SliderValue(s, Convert.ToDouble(s.Get(section), System.Globalization.CultureInfo.InvariantCulture)), notify: false));
                    break;
            }
        }
    }

    void BindVolume(string name, string property)
    {
        var s = SettingsSchema.Of<AudioSettings>().Find(property)!;
        if (Find(name) is not UiSlider slider) return;
        slider.ValueChanged += v => Set(targets.Audio, s, v);
        refreshers.Add(() => slider.SetValue((float)s.Get(targets.Audio), notify: false));
    }

    void Set(SettingsSection section, SettingInfo s, object value)
    {
        if (loading || Equals(s.Get(section), value)) return;
        s.Set(section, value);
        section.NotifyChanged();
    }

    // ── showing the settings ──

    /// <summary>
    /// Shows every control's setting: the original's 27 as <c>LoadOptionValue</c> S 005e55b0 (the video modes first,
    /// <c>FillVideoModeCombo</c> S 005e64b0), then the remake's. Showing writes nothing.
    /// </summary>
    public void Load()
    {
        loading = true;
        try
        {
            for (int n = 0; n < OriginalOptions.Count; n++)
            {
                if (n == OriginalOptions.VideoMode)
                {
                    FillVideoModes();
                    continue;
                }
                switch (controls[n])
                {
                    case UiCombo combo:
                        var shown = OriginalOptions.Load(n, targets, combo.Entries.Count, combo.Entries.Select(Locale.Localize).ToList());
                        if (shown.Index is { } i) combo.Selected = i;
                        if (shown.Enabled is { } on) combo.Enabled = on;
                        break;
                    case UiSlider slider:
                        if (OriginalOptions.Load(n, targets).Value is { } v) slider.SetValue(v, notify: false);
                        break;
                }
            }
            foreach (var r in refreshers) r();
            Refit();
        }
        finally { loading = false; }
    }

    void FillVideoModes()
    {
        if (controls[OriginalOptions.VideoMode] is not UiCombo combo) return;
        var t = targets;
        var sizes = t.Window.Sizes(t.Window.Screen).Select(v => (v.X, v.Y))
            // the adapter's order, ascending [inferred: Direct3D 9 lists an adapter's modes by size]
            .OrderBy(v => v.X).ThenBy(v => v.Y);
        videoModes.Clear();
        videoModes.AddRange(OriginalOptions.VideoModes(sizes, MinResolution.X, MinResolution.Y));
        var (entries, selected) = OriginalOptions.VideoModeEntries(videoModes, t.DisplaySize);
        combo.Clear();
        foreach (var e in entries) combo.Add(e);
        combo.Selected = selected;
    }

    // the panel fades in once, when it first stands in the tree (its owner adds it at once after making it)
    bool shown;

    public override void _Ready()
    {
        if (shown) return;
        shown = true;
        Modulate = new Color(1, 1, 1, 0);
        // just added, it already stands in front (its parent's last child) and the parent is still adding it: no move
        UiTips.FadeIn(this, eased: false);
    }

    public override void _EnterTree()
    {
        foreach (var s in Sections) s.Changed += Reload;
        if (Locale.Current is { } text) text.Changed += Reload;
        // the labels are measured in the theme's fonts, which they have in the tree
        Callable.From(Refit).CallDeferred();
    }

    public override void _ExitTree()
    {
        foreach (var s in Sections) s.Changed -= Reload;
        if (Locale.Current is { } text) text.Changed -= Reload;
    }

    IEnumerable<SettingsSection> Sections => new SettingsSection[]
        { targets.Render, targets.Window, targets.Audio, targets.Network, targets.Interface, InputSettings.Current };

    void Reload()
    {
        if (!loading) Load();
    }

    // ── opening and closing ──

    /// <summary>
    /// Shows the panel: in front, faded in over 0.2 s, linear (<c>FadeIn(0.2, false)</c>, S 005de880, S 005eac90).
    /// </summary>
    public void FadeIn()
    {
        GetParent()?.MoveChild(this, -1);
        UiTips.FadeIn(this, eased: false);
    }

    /// <summary>
    /// Hides the panel by a fade over 0.2 s: with the smoother-step for the close button (<c>Animation +0x30 = 1</c>, S 005e5b70),
    /// linear for the game menu (S 005eac90). <see cref="FadedOut"/> follows.
    /// </summary>
    public void FadeOut(bool eased) => UiTips.FadeOut(this, eased, () => FadedOut?.Invoke());

    /// <summary>
    /// The panel is shown and not fading out (<c>IsVisible</c>, vtbl+0x2c).
    /// </summary>
    public bool Shown => Visible;

    /// <summary>
    /// The close button and Esc (<c>OnButtonClicked</c> S 005e5b70, hotkey 27): the smooth fade out, then the settings are written.
    /// </summary>
    public void Close()
    {
        if (!Visible) return;
        FadeOut(eased: true);
        CloseRequested?.Invoke();
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (Visible && e.IsActionPressed("ui_cancel"))
        {
            GetViewport().SetInputAsHandled();
            Close();
        }
    }

    // ── unattended ──

    /// <summary>
    /// Chooses entry <paramref name="index"/> of a combo box or moves a slider to <paramref name="value"/> by the control's name,
    /// as the player would; false for an unknown name.
    /// </summary>
    public bool Change(string control, int index, float value)
    {
        switch (FindChild(control, true, false))
        {
            case UiCombo combo: combo.Choose(index); return true;
            case UiSlider slider: slider.SetValue(value, notify: true); return true;
            default: return false;
        }
    }

    /// <summary>
    /// A control by its name (an original option's <see cref="OriginalOptions.Names"/> or a remake element's).
    /// </summary>
    public Control? ControlNamed(string name) => FindChild(name, true, false) as Control;
}

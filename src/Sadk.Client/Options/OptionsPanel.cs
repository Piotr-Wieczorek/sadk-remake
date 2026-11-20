using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;
using Sadk.Engine.Text;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;

namespace Core.Game.Rendering.Options;

/// <summary>
/// The options panel (<c>menuoptions.xml</c>, <c>nMenu::OptionsPanel</c>; frontend-screens.md §2.5, §3.7, app-shell.md §3.9) as the
/// remake's tabbed options in the original's look (the maintainer, 2026-10-19): the panel's frame 1024 × 768 in the screen's
/// middle (<c>ui_ingame2</c> 130 4 259 628, border 128) and its close button (template <c>NormalDialog_CloseButton</c>, hotkey
/// Esc) from <c>menuoptions.xml</c>; the tab control of the in-game settings panel, which stands in the same frame
/// (<c>menuIngameSettings.xml</c> <c>tab</c>, template <c>tabControl</c>, <see cref="UiTabs"/>); on its pages the options' headline
/// bars with the original's combo boxes, sliders and labels (<see cref="OptionsLayout"/>). Every setting has one control: where an
/// original option and a remake setting stand for the same value the remake's finer control is shown; the original's own
/// controls that remain (<c>cVideoMode</c>, the four volumes, the input options, the autosave) keep their elements and their
/// value mapping (<see cref="OriginalOptions"/>, <c>ApplyOptionValue</c> S 005e5bd0, <c>LoadOptionValue</c> S 005e55b0). A change
/// applies at once; there is no apply or cancel.
/// <para>
/// A page whose groups do not fit scrolls (the wheel, and a scroll bar of the layouts' <c>ChatScrollbar</c> at its right edge)
/// [the remake's own: the original's panel does not scroll].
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
    /// The layout whose tab control the options use (<see cref="Panels.IngameSettingsPanel.LayoutFile"/>).
    /// </summary>
    public const string TabsLayoutFile = IngameSettingsPanel.LayoutFile;

    /// <summary>
    /// The scroll bar's template (<c>templates.xml</c>) [the remake's own use of it].
    /// </summary>
    public const string ScrollTemplate = "ChatScrollbar";

    /// <summary>
    /// Pixels per scroll position of the scroll bar and the wheel (a row of controls).
    /// </summary>
    public const float ScrollStep = OptionsLayout.RowStep;

    readonly UiBuilder ui = null!;
    readonly XDocument? layout, tabsLayout;
    readonly OptionTargets targets = null!;
    readonly ModSettings? mods;
    readonly Sadk.Engine.Intents.IntentEmitter intents = null!;
    readonly Control?[] controls = new Control?[OriginalOptions.Count];
    readonly List<(int W, int H)> videoModes = new();
    readonly List<Action> refreshers = new();
    readonly List<Page> pages = new();
    OptionsPlan? plan;
    UiTabs? tabs;
    bool loading;
    // whether the plan shows every graphics control (InterfaceSettings.AdvancedGraphics when it was made)
    bool advanced;

    // a tab's page: its clip, its content (the bars) and its scroll
    sealed class Page
    {
        public Control Clip = null!, Content = null!;
        public UiSliderEx? Scroll;
        public float ContentHeight, ScrollY;
    }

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
    /// The tabs' names in their order, as built.
    /// </summary>
    public IReadOnlyList<string> Tabs => plan?.Tabs.Select(t => t.Name).ToList() ?? new List<string>();

    /// <summary>
    /// The shown tab's name, or null.
    /// </summary>
    public string? ActiveTab => tabs is { Active: >= 0 } t && plan is not null && t.Active < plan.Tabs.Count ? plan.Tabs[t.Active].Name : null;

    /// <summary>
    /// The plan the panel was built from (its controls and the settings they show).
    /// </summary>
    public OptionsPlan? Plan => plan;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public OptionsPanel() { }

    /// <param name="ui">builds the layout's widgets</param>
    /// <param name="layout">the panel's layout (<see cref="LayoutFile"/>)</param>
    /// <param name="tabsLayout">the layout of the tab control (<see cref="TabsLayoutFile"/>)</param>
    /// <param name="targets">the settings the controls show and change</param>
    /// <param name="mods">the loaded mods' settings, for their groups</param>
    /// <param name="intents">where the language change goes (<c>engine.language</c>)</param>
    public OptionsPanel(UiBuilder ui, XDocument? layout, XDocument? tabsLayout, OptionTargets targets, ModSettings? mods,
                        Sadk.Engine.Intents.IntentEmitter intents)
    {
        this.ui = ui;
        this.layout = layout;
        this.tabsLayout = tabsLayout;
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
        if (tabsLayout?.Root?.Element("tab") is null) GD.PrintErr($"core.game.options: {TabsLayoutFile} has no tab control; the options have no tabs");
        plan = MakePlan(layout);
        Build(plan);
        Load();
    }

    OptionsPlan MakePlan(XDocument options)
    {
        advanced = targets.Interface.AdvancedGraphics;
        var p = OptionsLayout.Plan(new OptionsSources
        {
            Options = options, Settings = tabsLayout, Mods = mods, Actions = InputSettings.Current.Actions.Where(a => InputMap.HasAction(a)).ToList(),
            Languages = LanguageEntries(), Screens = ScreenEntries(), Advanced = advanced,
        });
        foreach (var problem in p.Registry.Problems) GD.PrintErr($"core.game.options: {problem}");
        return p;
    }

    /// <summary>
    /// Makes the tabs again (the advanced graphics were switched): every control anew from a new plan, the shown tab kept where
    /// it is still there (else the interface tab, where the switch is) [the remake's own].
    /// </summary>
    void Rebuild()
    {
        if (layout?.Root is null || plan is null) return;
        var shownTab = ActiveTab;
        foreach (var child in GetChildren())
        {
            RemoveChild(child);
            child.QueueFree();
        }
        Array.Clear(controls);
        videoModes.Clear();
        refreshers.Clear();
        pages.Clear();
        fitted.Clear();
        tabs = null;
        plan = MakePlan(layout);
        Build(plan);
        Load();
        if (shownTab is null || !ShowTab(shownTab, fade: false)) ShowTab(EngineOptions.InterfaceTab, fade: false);
    }

    // ── the layout ──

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

    void Build(OptionsPlan p)
    {
        var root = ui.Templates.Element(p.Document.Root!);
        MinResolution = (root.Int("minResolutionX", 1024), root.Int("minResolutionY", 720));
        var rect = root.Rect(ui.Screen, ui.Screen);
        Size = rect.Size;
        SetAnchorsPreset(LayoutPreset.Center);
        OffsetLeft = -rect.Size.X / 2;
        OffsetRight = rect.Size.X / 2;
        OffsetTop = -rect.Size.Y / 2;
        OffsetBottom = rect.Size.Y / 2;
        ui.Shape(this, root.Child("shape"), root);
        // the close button and the tab control; the bars go onto the pages
        var bars = p.Tabs.SelectMany(t => t.Bars).Select(b => b.Name.LocalName).ToHashSet();
        foreach (var child in root.Created().Where(e => !bars.Contains(e.Name)))
        {
            var c = ui.Build(child, this, rect.Size);
            if (c is UiTabs t) tabs = t;
        }
        if (FindChild("closeButton", true, false) is UiButton close) close.Pressed += Close;
        if (tabs is not null && p.TabControl is not null)
        {
            // the pages' frame (tabBox's shape border) keeps the groups inside it
            float inset = ui.Templates.Element(p.TabControl).Child("tab0").Child("shape").Float("border", 0f);
            for (int i = 0; i < p.Tabs.Count && i < tabs.Pages.Count; i++) pages.Add(BuildPage(p.Tabs[i], tabs.Pages[i], inset));
            tabs.Selected += _ => Callable.From(Refit).CallDeferred();
        }
        // the drop-downs open over everything (the pages' clips would cut them)
        foreach (var combo in FindChildren("*", "", true, false).OfType<UiCombo>()) combo.PopupLayer = this;
        FitLabels();
        Bind();
    }

    Page BuildPage(OptionsTab tab, Control pageControl, float inset)
    {
        var size = pageControl.Size;
        var page = new Page();
        page.Clip = new Control
        {
            Name = "Groups", ClipContents = true, MouseFilter = MouseFilterEnum.Pass, Position = new Vector2(0, inset),
            Size = new Vector2(size.X, Math.Max(0, size.Y - 2 * inset)),
        };
        pageControl.AddChild(page.Clip);
        page.Content = new Control { Name = "Content", MouseFilter = MouseFilterEnum.Pass, Size = new Vector2(size.X, tab.ContentHeight) };
        page.Clip.AddChild(page.Content);
        foreach (var bar in tab.Bars)
        {
            var c = ui.Build(ui.Templates.Element(bar), page.Content, size);
            c.Position -= new Vector2(0, inset);
        }
        page.ContentHeight = tab.ContentHeight;
        float view = page.Clip.Size.Y;
        if (page.ContentHeight - inset > view)
        {
            // [inferred] the scroll bar inside the page's right edge, beside the last column (which ends at x 900)
            var e = new XElement("optionsScroll", new XAttribute("controltype", "sliderex"), new XAttribute("template", ScrollTemplate),
                new XElement("deployment", new XAttribute("alignx", "none"), new XAttribute("aligny", "none"), new XAttribute("offset", "0 0"),
                    new XAttribute("pos", $"{size.X - 19 - inset - 4} {inset + 4}"), new XAttribute("size", $"19 {view - 8}")));
            page.Scroll = ui.Build(ui.Templates.Element(e), pageControl, size) as UiSliderEx;
            if (page.Scroll is not null)
            {
                page.Scroll.State.SetCount((int)Math.Ceiling((page.ContentHeight - inset - view) / ScrollStep) + 1);
                page.Scroll.State.ValueChanged += v => ScrollTo(page, v * ScrollStep, fromBar: true);
            }
        }
        return page;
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
        var bars = plan!.Tabs.SelectMany(t => t.Bars).Select(b => b.Name.LocalName).ToHashSet();
        foreach (var page in pages)
            foreach (var node in page.Content.FindChildren("*", "", true, false).OfType<UiNode>())
            {
                if (node.Name != "desc" && node.Name != "headline" || node.Label is not { } label || node.GetParent() is not Control owner) continue;
                // a group's title spans its bar
                if (bars.Contains(owner.Name)) continue;
                var key = label.Text;
                label.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
                fitted.Add((label, key));
                if (owner.TooltipText.Length == 0 && key.StartsWith('!'))
                {
                    owner.TooltipText = plan!.TipKey(owner.Name, key, k => Locale.Current?.TryFetch(k, out _) == true);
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

    // ── tabs and scrolling ──

    /// <summary>
    /// Shows a tab by its <c>tab</c> name (a tab's id, an alias of <see cref="EngineOptions.TabAliases"/>, a section's id) or the name
    /// of a group on it; with <paramref name="fade"/> as a click on its button (the pages fade over the template's
    /// <c>fadetime</c>), without at once. False for a name of no tab.
    /// </summary>
    public bool ShowTab(string name, bool fade = true)
    {
        if (tabs is null || plan?.TabOf(name) is not { } i || i < 0) return false;
        if (fade) tabs.Click(i);
        else tabs.Select(i, fade: false);
        Callable.From(Refit).CallDeferred();
        return true;
    }

    /// <summary>
    /// The shown page's scroll offset in pixels.
    /// </summary>
    public float ScrollY => CurrentPage?.ScrollY ?? 0f;

    Page? CurrentPage => tabs is { Active: >= 0 } t && t.Active < pages.Count ? pages[t.Active] : null;

    void ScrollTo(Page page, float y, bool fromBar = false)
    {
        float view = page.Clip.Size.Y;
        float max = Math.Max(0, page.ContentHeight - page.Clip.Position.Y - view);
        page.ScrollY = Math.Clamp(y, 0, max);
        page.Content.Position = new Vector2(0, -page.ScrollY);
        if (!fromBar && page.Scroll is not null) page.Scroll.State.SetValue((int)Math.Round(page.ScrollY / ScrollStep), notify: false);
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel && CurrentPage is { } page)
        {
            AcceptEvent();
            ScrollTo(page, page.ScrollY + (wheel.ButtonIndex == MouseButton.WheelUp ? -ScrollStep : ScrollStep));
        }
    }

    // ── binding ──

    void Bind()
    {
        // BindOptionControls S 005e6780: each option's control by its name, its change applying the option at once; the original's
        // controls the tabs do not show are left out (OptionsLayout.OriginalPlaces)
        for (int n = 0; n < OriginalOptions.Count; n++)
        {
            int option = n;
            var c = FindChild(OriginalOptions.Names[n], true, false) as Control;
            // the effects' and the interface's sliders show one category each (the remake's finer volumes; the original's sets
            // the ambience and the voice with them, S 005e5bd0 cases 18, 19)
            if (option is OriginalOptions.EffectVolume or OriginalOptions.InterfaceVolume) continue;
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
            }
        }
        BindVolume(OriginalOptions.Names[OriginalOptions.EffectVolume], nameof(AudioSettings.Effects));
        BindVolume(OriginalOptions.Names[OriginalOptions.InterfaceVolume], nameof(AudioSettings.Interface));
        BindRemake();
    }

    void BindRemake()
    {
        // every engine setting a remake control shows (a control the plan did not make is not found)
        foreach (var section in new SettingsSection[] { targets.Window, targets.Render, targets.Audio, targets.Interface, targets.Network })
        {
            var prefix = OptionsLayout.ControlPrefixes[section.GetType()];
            foreach (var s in SettingsSchema.Of(section.GetType()).Settings)
                if (section is AudioSettings && s.Type == typeof(float)) BindVolume(prefix + s.Name, s.Name);
                else BindGeneric(prefix, section, s.Name);
        }
        if (Find(OptionsLayout.PresetControl) is UiCombo preset)
        {
            // a preset sets its values; the entry shown is the preset the settings hold, or Custom after them (renderer.md §19)
            preset.ItemSelected += i =>
            {
                if (loading || i < 0 || i >= GraphicsPresets.All.Count || GraphicsPresets.All[i].Holds(targets.Render)) return;
                GraphicsPresets.All[i].Apply(targets.Render);
                targets.Render.NotifyChanged();
            };
            refreshers.Add(() =>
            {
                var held = GraphicsPresets.Of(targets.Render);
                var entries = OptionsLayout.PresetEntries(custom: held is null);
                if (!preset.Entries.SequenceEqual(entries))
                {
                    preset.Clear();
                    foreach (var e in entries) preset.Add(e);
                }
                preset.Selected = held?.Level ?? entries.Count - 1;
            });
        }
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
                if (!loading && i >= 0 && i < codes.Count && codes[i] != Locale.Current?.Language) intents.Emit(EngineIds.Language, ("code", codes[i]));
            };
            refreshers.Add(() =>
            {
                language.Selected = codes.IndexOf(Locale.Current?.Language ?? "");
                // who translated the original's texts into the chosen language, as the box's tip [the remake's own]
                language.TooltipText = Locale.Current is { } text && text.GameTable(text.Language).TryGetValue("!engine.language.credit", out var credit) ? credit : "";
            });
        }
        foreach (var box in FindChildren("key*", "", true, false).OfType<KeyBindingBox>())
        {
            var action = InputSettings.Current.Actions.FirstOrDefault(a => "key" + OptionsLayout.KeyName(a) == box.Name);
            if (action is null) continue;
            box.Action = action;
            box.Refresh();
            refreshers.Add(box.Refresh);
        }
        if (mods is null) return;
        // the mods' settings shown by a control of their own (those the original's controls show are bound above)
        foreach (var d in mods.Declarations)
        {
            var decl = d;
            switch (Find("mod" + OptionsLayout.KeyName(d.Name)))
            {
                case UiCombo combo when decl.Default is bool:
                    combo.ItemSelected += i => SetMod(decl, i == 1);
                    refreshers.Add(() => combo.Selected = (bool)ValueOf(decl) ? 1 : 0);
                    break;
                case UiCombo combo when decl.Choices is { Count: > 0 } choices:
                    combo.ItemSelected += i => SetMod(decl, decl.ChoiceValue(i));
                    refreshers.Add(() => combo.Selected = decl.ChoiceIndex(ValueOf(decl)));
                    break;
                case UiSlider slider:
                    slider.ValueChanged += v =>
                    {
                        double x = decl.Min + (decl.Max - decl.Min) * v;
                        SetMod(decl, decl.FromNumber(x));
                    };
                    refreshers.Add(() => slider.SetValue((float)((Convert.ToDouble(ValueOf(decl), System.Globalization.CultureInfo.InvariantCulture) - decl.Min)
                        / (decl.Max - decl.Min)), notify: false));
                    BindTyped(slider, decl.Min, decl.Max, OptionsLayout.ModSlider(decl).Format,
                        () => Convert.ToDouble(ValueOf(decl), System.Globalization.CultureInfo.InvariantCulture),
                        x => SetMod(decl, decl.FromNumber(decl.Default is int ? Math.Round(x) : x)));
                    break;
                case UiEdit edit:
                    edit.TextChanged += text =>
                    {
                        if (decl.Parse(text) is { } v) SetMod(decl, v);
                    };
                    refreshers.Add(() => edit.SetText(SettingValue.Format(ValueOf(decl))));
                    break;
            }
        }
    }

    // a user setting changes at once; a startup setting is kept for the next load of the mods (the game keeps both in the
    // profile); a match setting, in a match, goes to the match as its command (the profile keeps the value the next match
    // starts with, which only the panel outside a match sets)
    void SetMod(SettingDeclaration d, object value)
    {
        if (loading || mods is null || !d.Accepts(value) || Equals(ValueOf(d), value)) return;
        if (d.Scope == SettingScope.Match && targets.Match is { } match)
        {
            if (match.Send(d.Name, value)) sentToMatch[d.Name] = value;
            else Load();
        }
        else if (d.Scope == SettingScope.Startup) mods.SetPending(d.Name, value);
        else mods.Set(d.Name, value);
    }

    // the value a mod setting's control shows: in a match, a match setting's value there (or the one sent and not yet taken,
    // as a paused match takes it at its next tick); else the value from the next load of the mods on
    object ValueOf(SettingDeclaration d) =>
        d.Scope == SettingScope.Match && targets.Match is { } match
            ? sentToMatch.TryGetValue(d.Name, out var sent) ? sent : match.Value(d.Name) ?? mods!.NextValue(d.Name)
            : mods!.NextValue(d.Name);

    readonly Dictionary<string, object> sentToMatch = new(StringComparer.Ordinal);

    Control? Find(string name) => FindChild(name, true, false) as Control;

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
                    BindTyped(slider, s.Min, s.Max, OptionsLayout.SliderOf(s).Format,
                        () => Convert.ToDouble(s.Get(section), System.Globalization.CultureInfo.InvariantCulture),
                        x => Set(section, s, s.FromNumber(s.IsInteger ? Math.Round(x) : x)));
                    break;
            }
        }
    }

    /// <summary>
    /// A range slider's typed value (<see cref="OptionsLayout.TypedValue"/>): the field shows the setting's value, a number
    /// typed into it within the range sets the setting as typed (not snapped to the slider's positions) and moves the slider;
    /// what is not a number of the range changes nothing, and the field shows the value again when it loses the focus.
    /// </summary>
    void BindTyped(UiSlider slider, double min, double max, string format, Func<double> value, Action<double> set)
    {
        if (slider.FindChild(OptionsLayout.TypedValue, false, false) is not UiEdit edit || !(max > min)) return;
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        bool typing = false;
        // the shown text is rounded by the format: showing it must not set it
        void Show()
        {
            if (typing) return;
            typing = true;
            try { edit.SetText(UiSlider.Printf(format, value())); }
            finally { typing = false; }
        }
        edit.TextChanged += text =>
        {
            if (loading || typing) return;
            if (!double.TryParse(text.Replace(',', '.'), System.Globalization.NumberStyles.Float, invariant, out double x) || x < min || x > max) return;
            typing = true;
            try
            {
                set(x);
                slider.SetValue((float)((value() - min) / (max - min)), notify: false);
            }
            finally { typing = false; }
        };
        // the slider's own handler set the value before this one
        slider.ValueChanged += _ => Show();
        edit.FocusExited += Show;
        refreshers.Add(() =>
        {
            if (!edit.HasFocus()) Show();
        });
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
    /// Shows every control's setting: the original's shown options as <c>LoadOptionValue</c> S 005e55b0 (the video modes first,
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
        if (loading) return;
        // the advanced graphics switched: other tabs, made anew once the change is through (the switch's own combo box is among
        // what goes)
        if (targets.Interface.AdvancedGraphics != advanced)
        {
            advanced = targets.Interface.AdvancedGraphics;
            Callable.From(Rebuild).CallDeferred();
            return;
        }
        Load();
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

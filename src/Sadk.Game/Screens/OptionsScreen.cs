using System.Globalization;
using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;
using Sadk.Engine.Text;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;
using Sadk.Presentation.Ui;

namespace Sadk.Game.Screens;

/// <summary>
/// <c>engine.options {tab?}</c>: the options screen, an overlay of the game's own over any mode (the main menu's
/// "Settings", the map view's "Options"). Its tabs: the language, the graphics, the shadows, the quality settings, the
/// window, the sound volumes, and the mods' user settings (docs/remake/mods.md §6.2). Changes apply at once, as in the viewer, and the game
/// keeps them in the game folder's <c>settings.xml</c> (the mods' in their profile); "Defaults" puts the shown tab back.
/// </summary>
public sealed class OptionsOverlay : Overlay
{
    public override object? Open(Intent intent) => new OptionsScreen(Intents, Close, intent.String("tab"));

    public override void Reopen(Intent intent)
    {
        if (View is OptionsScreen screen && intent.String("tab") is { } tab) screen.ShowTab(tab);
    }
}

/// <summary>
/// The options screen's view.
/// </summary>
public sealed partial class OptionsScreen : Control
{
    /// <summary>
    /// The tabs in order: their names (the <c>tab</c> parameter, the text key <c>!engine.options.tab.&lt;name&gt;</c>).
    /// </summary>
    public static IReadOnlyList<string> Tabs { get; } = new[] { "language", "graphics", "shadows", "quality", "window", "audio", "mods" };

    readonly IntentEmitter intents = null!;
    readonly Action close = null!;
    readonly TabContainer tabs = new() { SizeFlagsVertical = SizeFlags.ExpandFill };
    readonly VBoxContainer languages = new();
    readonly ButtonGroup languageGroup = new();

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public OptionsScreen() { }

    public OptionsScreen(IntentEmitter intents, Action close, string? tab)
    {
        this.intents = intents;
        this.close = close;
        Name = "Options";
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(center);
        // the theme's dialog: opaque, so the mode below does not show through the settings
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(760, 620), ThemeTypeVariation = ThemeVariations.Dialog };
        center.AddChild(panel);
        var box = new VBoxContainer { ThemeTypeVariation = ThemeVariations.ListColumn };
        panel.AddChild(box);
        box.AddChild(UiFonts.Style(new Label { Text = "!engine.options", HorizontalAlignment = HorizontalAlignment.Center }, GaramondRole.Head));
        box.AddChild(tabs);

        AddTab("language", BuildLanguages());
        AddTab("graphics", new SettingsForm(RenderSettings.Current, tab: ""));
        AddTab("shadows", new SettingsForm(RenderSettings.Current, tab: "shadows"));
        AddTab("quality", new SettingsForm(RenderSettings.Current, tab: "quality"));
        AddTab("window", BuildWindow());
        // the volumes (the original's sound sliders of menuoptions.xml and the remake's own; AudioSettings)
        AddTab("audio", new SettingsForm(AudioSettings.Current));
        AddTab("mods", BuildMods());

        var bottom = new HBoxContainer();
        bottom.AddChild(new Label
        {
            Text = "!engine.options.note", ThemeTypeVariation = ThemeVariations.Note, SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        });
        var defaults = new Button { Text = "!engine.options.defaults" };
        defaults.Pressed += Defaults;
        bottom.AddChild(defaults);
        var back = new Button { Text = "!engine.options.back", CustomMinimumSize = new Vector2(120, 0) };
        back.Pressed += close;
        bottom.AddChild(back);
        box.AddChild(bottom);
        if (tab is not null) ShowTab(tab);
    }

    public override void _EnterTree()
    {
        if (Locale.Current is { } text) text.Changed += RefreshLanguages;
    }

    public override void _ExitTree()
    {
        if (Locale.Current is { } text) text.Changed -= RefreshLanguages;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!e.IsActionPressed("ui_cancel")) return;
        GetViewport().SetInputAsHandled();
        close();
    }

    /// <summary>
    /// Shows a tab by its name (<see cref="Tabs"/>); an unknown name changes nothing.
    /// </summary>
    public void ShowTab(string name)
    {
        int i = Tabs.ToList().IndexOf(name.ToLowerInvariant());
        if (i >= 0) tabs.CurrentTab = i;
    }

    void AddTab(string name, Control content)
    {
        var scroll = new ScrollContainer { Name = name, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        content.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(content);
        tabs.AddChild(scroll);
        tabs.SetTabTitle(tabs.GetTabCount() - 1, $"!engine.options.tab.{name}");
    }

    // ── language ──

    Control BuildLanguages()
    {
        var box = new VBoxContainer();
        box.AddChild(SettingsForm.Heading("!engine.options.language"));
        box.AddChild(languages);
        box.AddChild(new Label
        {
            Text = "!engine.options.language.note", ThemeTypeVariation = ThemeVariations.Note,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        });
        // the interface font: text, like the language
        box.AddChild(new SettingsForm(InterfaceSettings.Current));
        RefreshLanguages();
        return box;
    }

    /// <summary>
    /// The languages the text service has tables for, each by its own name (<c>!engine.language.name</c> in its own
    /// table) and code.
    /// </summary>
    void RefreshLanguages()
    {
        foreach (var c in languages.GetChildren()) { languages.RemoveChild(c); c.QueueFree(); }
        var service = Locale.Current;
        if (service is null) return;
        foreach (var code in service.Languages)
        {
            var name = service.GameTable(code).TryGetValue("!engine.language.name", out var n) ? n : code;
            var b = new CheckBox
            {
                Text = $"{name} ({code})", ButtonGroup = languageGroup, ButtonPressed = code == service.Language,
                AutoTranslateMode = AutoTranslateModeEnum.Disabled, Name = code,
            };
            b.Toggled += on =>
            {
                if (on && code != Locale.Current?.Language) intents.Emit("engine.language", ("code", code));
            };
            languages.AddChild(b);
            // who translated the original's texts into the language (its own table's credit)
            if (service.GameTable(code).TryGetValue("!engine.language.credit", out var credit) && credit.Length > 0)
                languages.AddChild(new Label
                {
                    Text = credit, ThemeTypeVariation = ThemeVariations.Note, AutoTranslateMode = AutoTranslateModeEnum.Disabled,
                    AutowrapMode = TextServer.AutowrapMode.WordSmart,
                });
        }
    }

    // ── window ──

    Control BuildWindow()
    {
        var s = WindowSettings.Current;
        var box = new VBoxContainer { ThemeTypeVariation = ThemeVariations.FormColumn };
        box.AddChild(new SettingsForm(s, only: new[] { nameof(WindowSettings.Mode) }));

        var sizes = new OptionButton { AutoTranslateMode = AutoTranslateModeEnum.Disabled, Name = "Resolution" };
        var listed = new List<Vector2I>();
        void ShowSizes()
        {
            listed.Clear();
            sizes.Clear();
            // a full screen always has the screen's resolution: shown, not chosen
            bool windowed = s.Mode == WindowMode.Windowed;
            sizes.Disabled = !windowed;
            if (!windowed)
            {
                var native = WindowSettings.ScreenSize(s.Screen);
                sizes.AddItem($"{native.X} × {native.Y}");
                sizes.Select(0);
                return;
            }
            listed.AddRange(s.Sizes(s.Screen));
            foreach (var v in listed) sizes.AddItem($"{v.X} × {v.Y}");
            sizes.Select(listed.IndexOf(new Vector2I(s.Width, s.Height)));
        }
        sizes.ItemSelected += i =>
        {
            var v = listed[(int)i];
            if (v == new Vector2I(s.Width, s.Height)) return;
            (s.Width, s.Height) = (v.X, v.Y);
            s.NotifyChanged();
        };
        box.AddChild(Hint(SettingsForm.Row("!engine.window.resolution", sizes), "!engine.window.resolution.tip"));

        var screens = new OptionButton { Name = "Screen" };
        int count = DisplayServer.GetName() == "headless" ? 1 : DisplayServer.GetScreenCount();
        screens.AddItem("!engine.window.screen.auto");
        for (int i = 0; i < count; i++)
        {
            var size = DisplayServer.GetName() == "headless" ? Vector2I.Zero : DisplayServer.ScreenGetSize(i);
            screens.AddItem($"{i + 1}: {size.X} × {size.Y}");
            screens.SetItemAutoTranslateMode(i + 1, AutoTranslateModeEnum.Disabled);
        }
        screens.ItemSelected += i =>
        {
            int screen = (int)i - 1;
            if (screen == s.Screen) return;
            s.Screen = screen;
            s.NotifyChanged();
        };
        box.AddChild(SettingsForm.Row("!engine.window.screen", screens));
        box.AddChild(new SettingsForm(s, only: new[] { nameof(WindowSettings.VSync), nameof(WindowSettings.MaxFps) }));

        void Refresh()
        {
            ShowSizes();
            screens.Select(Math.Clamp(s.Screen + 1, 0, count));
        }
        Refresh();
        // the screen and the sizes follow changes made elsewhere; the subscription goes with the view
        s.Changed += Refresh;
        box.TreeExiting += () => s.Changed -= Refresh;
        return box;
    }

    static Control Hint(Control row, string key)
    {
        if (Locale.Current?.TryFetch(key, out _) == true) row.TooltipText = key;
        return row;
    }

    // ── mods ──

    /// <summary>
    /// The loaded mods' user and startup settings (mods.md §6.2), grouped by mod in load order, each mod's user settings
    /// first. A user setting changes at once (<see cref="ModSettings.Set"/>); a startup setting (the switches of the
    /// <c>refined</c> mod's fixes, say) belongs to the mod set and its rules, so a change is kept in the profile and takes effect
    /// when the mods are loaded again (the mods screen's Apply, or the next start), which a note above them says.
    /// Both are kept in the profile.
    /// </summary>
    Control BuildMods()
    {
        var box = new VBoxContainer { ThemeTypeVariation = ThemeVariations.FormColumn };
        var settings = GameMods.Current?.Settings;
        var shown = settings?.OfScope(SettingScope.User).Concat(settings.OfScope(SettingScope.Startup)).ToList() ?? new List<SettingDeclaration>();
        if (settings is null || shown.Count == 0)
        {
            box.AddChild(new Label { Text = "!engine.options.mods.none", AutowrapMode = TextServer.AutowrapMode.WordSmart });
            return box;
        }
        var order = GameMods.Current!.Mods.Select(m => m.Id).ToList();
        foreach (var group in shown.GroupBy(d => d.ModId).OrderBy(g => order.IndexOf(g.Key)))
        {
            var title = GameMods.Catalog.Mods.FirstOrDefault(m => m.Id == group.Key)?.Manifest.Title is { Length: > 0 } t ? t : group.Key;
            var heading = SettingsForm.Heading(title);
            heading.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
            box.AddChild(heading);
            bool noted = false;
            foreach (var d in group)
            {
                if (d.Scope == SettingScope.Startup && !noted)
                {
                    box.AddChild(new Label { Text = "!engine.options.mods.startup", AutowrapMode = TextServer.AutowrapMode.WordSmart, ThemeTypeVariation = ThemeVariations.Note });
                    noted = true;
                }
                box.AddChild(ModSettingRow(settings, d));
            }
        }
        return box;
    }

    static Control ModSettingRow(ModSettings settings, SettingDeclaration d)
    {
        // the label: the mod's own text key !<mod id>.<name> where a table has it, else the description or the name
        var key = "!" + d.Name;
        bool keyed = Locale.Current?.TryFetch(key, out _) == true;
        var label = keyed ? key : d.Description.Length > 0 ? d.Description : d.Name;
        bool startup = d.Scope == SettingScope.Startup;
        void Store(object value)
        {
            // a startup setting waits in the profile for the next load of the mods
            if (!startup) settings.Set(d.Name, value);
            GameMods.Profile.SetSettingValue(d.Name, ModSettings.Format(value));
            if (!GameMods.Profile.TrySave()) GD.PrintErr($"cannot write {GameMods.Profile.Path}");
        }
        // a startup setting shows what the profile holds (the next load's value), which may differ from the running one
        var stored = startup ? GameMods.Profile.SettingValues.Where(v => v.Name == d.Name).Select(v => ModSettings.Parse(d, v.Value)).FirstOrDefault() : null;
        var current = stored ?? settings.Value(d.Name);
        Control control;
        switch (d.Default)
        {
            case bool:
                var c = new CheckBox { Text = label, ButtonPressed = (bool)current, AutoTranslateMode = keyed ? AutoTranslateModeEnum.Inherit : AutoTranslateModeEnum.Disabled };
                c.Toggled += v => Store(v);
                return c;
            case int or float:
                var spin = new SpinBox
                {
                    AllowGreater = true, AllowLesser = true, Step = d.Default is int ? 1 : 0.01,
                    Value = System.Convert.ToDouble(current, CultureInfo.InvariantCulture),
                };
                spin.ValueChanged += v => Store(d.Default is int ? (object)(int)Math.Round(v) : (float)v);
                control = spin;
                break;
            default:
                var edit = new LineEdit { Text = (string)current };
                edit.TextSubmitted += t => Store(t);
                edit.FocusExited += () => { if (edit.Text != (string)settings.Value(d.Name)) Store(edit.Text); };
                control = edit;
                break;
        }
        var row = SettingsForm.Row(label, control);
        if (!keyed) ((Label)row.GetChild(0)).AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        return row;
    }

    // ── defaults ──

    /// <summary>
    /// Puts the shown tab back to its defaults: the language to the installation's, the graphics tabs' and the window's
    /// settings to theirs, the mods' user settings to their declarations' defaults.
    /// </summary>
    void Defaults()
    {
        var tab = Tabs[tabs.CurrentTab];
        switch (tab)
        {
            case "language":
                if (Locale.Current is { BaseLanguage.Length: > 0 } text && text.Language != text.BaseLanguage)
                    intents.Emit("engine.language", ("code", text.BaseLanguage));
                SettingsSchema.Of<InterfaceSettings>().Reset(InterfaceSettings.Current);
                InterfaceSettings.Current.NotifyChanged();
                break;
            case "window":
                SettingsSchema.Of<WindowSettings>().Reset(WindowSettings.Current);
                WindowSettings.Current.NotifyChanged();
                break;
            case "audio":
                SettingsSchema.Of<AudioSettings>().Reset(AudioSettings.Current);
                AudioSettings.Current.NotifyChanged();
                break;
            case "mods":
                if (GameMods.Current?.Settings is { } settings)
                {
                    foreach (var d in settings.OfScope(SettingScope.User))
                    {
                        settings.Set(d.Name, d.Default);
                        GameMods.Profile.SetSettingValue(d.Name, null);
                    }
                    // the startup settings' defaults apply from the next load of the mods
                    foreach (var d in settings.OfScope(SettingScope.Startup)) GameMods.Profile.SetSettingValue(d.Name, null);
                    GameMods.Profile.TrySave();
                    var scroll = (ScrollContainer)tabs.GetChild(tabs.CurrentTab);
                    var old = scroll.GetChild(0);
                    scroll.RemoveChild(old);
                    old.QueueFree();
                    var fresh = BuildMods();
                    fresh.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                    scroll.AddChild(fresh);
                }
                break;
            default:
                var section = RenderSettings.Current;
                foreach (var s in SettingsSchema.Of<RenderSettings>().Settings.Where(s => s.Tab == (tab == "graphics" ? "" : tab)))
                    s.Set(section, s.Default);
                section.NotifyChanged();
                break;
        }
    }
}

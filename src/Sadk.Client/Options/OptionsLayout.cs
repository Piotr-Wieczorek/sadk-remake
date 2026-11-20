using System.Globalization;
using System.Xml.Linq;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;
using Sadk.Engine.Text;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;

namespace Core.Game.Rendering.Options;

/// <summary>
/// A control of the options and the settings it shows: <c>Section.Property</c> of an engine section (<c>RenderSettings.Shadows</c>),
/// a mod setting's name (<c>core.game.camera.scrollSpeed</c>), <c>input:&lt;action&gt;</c> for a key binding, <c>language</c>.
/// </summary>
public sealed record OptionsControl(string Name, IReadOnlyList<string> Settings);

/// <summary>
/// A tab of the options: its <c>tab</c> name, its button's text key, its groups (headline bars with their controls, placed on the
/// page) and the height they take.
/// </summary>
public sealed record OptionsTab(string Name, string TitleKey, IReadOnlyList<XElement> Bars, float ContentHeight);

/// <summary>
/// What the options are made of: the options panel's layout, the in-game settings panel's layout (its tab control), the loaded
/// mods' settings, the input actions, the languages' and the screens' entries, and the text lookup for labels.
/// </summary>
public sealed class OptionsSources
{
    /// <summary>
    /// <c>menuoptions.xml</c>.
    /// </summary>
    public required XDocument Options { get; init; }

    /// <summary>
    /// <c>menuIngameSettings.xml</c>, whose tab control (<c>tab</c>, in the same frame) the options' tabs are made of.
    /// </summary>
    public XDocument? Settings { get; init; }

    public ModSettings? Mods { get; init; }

    /// <summary>
    /// The declared input actions in their order (<see cref="InputSettings.Actions"/>).
    /// </summary>
    public IReadOnlyList<string> Actions { get; init; } = Array.Empty<string>();

    /// <summary>
    /// The language combo box's entries (each language by its own name and code).
    /// </summary>
    public IReadOnlyList<string> Languages { get; init; } = Array.Empty<string>();

    /// <summary>
    /// The screen combo box's entries (the system's choice, then each screen).
    /// </summary>
    public IReadOnlyList<string> Screens { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Whether a text table has the key (labels fall back to names without one).
    /// </summary>
    public Func<string, bool> HasText { get; init; } = key => Locale.Current?.TryFetch(key, out _) == true;

    /// <summary>
    /// Every graphics control is shown (<see cref="InterfaceSettings.AdvancedGraphics"/>); false: the graphics presets only.
    /// </summary>
    public bool Advanced { get; init; }
}

/// <summary>
/// The options as built: <see cref="Document"/> is a copy of <c>menuoptions.xml</c> without the original's six groups, with the
/// tab control (<see cref="TabControl"/>) and every tab's bars as children of its root (so that the layout's own templates
/// <c>t_combo</c>, <c>t_sliderVolume</c>, ... resolve for them); <see cref="Controls"/> lists every control with the settings it
/// shows, each setting once.
/// </summary>
public sealed class OptionsPlan
{
    internal OptionsPlan(XDocument document, XElement? tabControl, IReadOnlyList<OptionsTab> tabs, IReadOnlyList<OptionsControl> controls,
                         (float Width, float Height) page, OptionsRegistry registry)
    {
        Document = document;
        TabControl = tabControl;
        Tabs = tabs;
        Controls = controls;
        PageSize = page;
        Registry = registry;
    }

    /// <summary>
    /// The tabs and sections the plan was made from (the engine's and the mods' places).
    /// </summary>
    public OptionsRegistry Registry { get; }

    public XDocument Document { get; }

    /// <summary>
    /// The tab control's element (a copy of <c>menuIngameSettings.xml</c>'s <c>tab</c> with a page and a button per tab), or null
    /// when that layout is missing.
    /// </summary>
    public XElement? TabControl { get; }

    public IReadOnlyList<OptionsTab> Tabs { get; }

    public IReadOnlyList<OptionsControl> Controls { get; }

    /// <summary>
    /// The text key of a control's tip [the remake's own]: the <c>.tip</c> of the first setting it shows that has one, else the
    /// <c>.tip</c> of its label, else the label itself. A setting's text key is an engine setting's
    /// <see cref="SettingInfo.TextKey"/> or <c>!</c> and a mod setting's name; an original control keeps the original's label,
    /// which carries no tip of ours, so its tip is its setting's.
    /// </summary>
    /// <param name="control">the control's name in the layout</param>
    /// <param name="labelKey">the text key of its label</param>
    /// <param name="hasText">whether a text table has a key</param>
    public string TipKey(string control, string labelKey, Func<string, bool> hasText) =>
        (Controls.FirstOrDefault(c => c.Name == control)?.Settings ?? Array.Empty<string>())
            .Select(s => (EngineOptions.SettingOf(s)?.Setting.TextKey ?? "!" + s) + ".tip")
            .Append(labelKey + ".tip")
            .FirstOrDefault(hasText) ?? labelKey;

    /// <summary>
    /// A tab page's size (<c>tab0</c>'s deployment in <c>menuIngameSettings.xml</c>).
    /// </summary>
    public (float Width, float Height) PageSize { get; }

    /// <summary>
    /// The tab a <c>tab</c> name stands for (a tab's id, an alias of <see cref="EngineOptions.TabAliases"/>, a section's id or its
    /// group's name), or −1.
    /// </summary>
    public int TabOf(string name)
    {
        var ids = Tabs.Select(t => t.Name).ToList();
        if (EngineOptions.TabNamed(Registry, ids, name) is { } tab) return ids.IndexOf(tab);
        for (int i = 0; i < Tabs.Count; i++)
            if (Tabs[i].Bars.Any(b => string.Equals(b.Name.LocalName, name, StringComparison.Ordinal)))
                return i;
        return -1;
    }
}

/// <summary>
/// The options' tabs and groups, made from the layouts' own elements and templates and placed on the original's grid. Pure XML,
/// so the composition can be checked without Godot.
/// <para>
/// The tabs (the maintainer, 2026-10-19: the remake's tabbed options in the original's look, every setting once): the tab control
/// is <c>menuIngameSettings.xml</c>'s <c>tab</c> (template <c>tabControl</c>: buttons <c>tabButton</c> 82 × 20, 90 apart, eight in
/// the template, pages <c>tabBox</c>), which stands in the same frame as the options (<c>ui_ingame2</c> 130 4 259 628, 1024 × 768).
/// The tabs and their sections come from the options registry (<see cref="EngineOptions.Build"/>, mods.md §6.2: the engine's, then
/// the mods' places, in insertion order); each section is a group on its tab's page: the options panel's headline bar
/// (<c>t_headlinebar</c>, the title in <c>Head_Garamond</c>) with its controls below, as in <c>menuoptions.xml</c>. The original's
/// groups <c>barVideo</c>, <c>barAudio</c>, <c>barInput</c>, <c>barGame</c> are taken over with their titles for the sections of
/// those names, the remake's groups made from the same template. Without the advanced graphics
/// (<see cref="OptionsSources.Advanced"/>) the advanced sections are left out: the graphics tab shows the display and the graphics
/// preset (renderer.md §19).
/// </para>
/// <para>
/// The grid [known: data, <c>menuoptions.xml</c>]: the controls in a base 20 / 70 below the bar's corner, rows 50 apart; a group
/// of one row is 110 high and each further row adds 46 (<c>barVideo</c> at 34 with two rows, the next bar at 190; the one-row
/// bars 110 apart). On a page [the remake's own]: the bars span the page's width and start 10 below its top, and the six
/// columns stand 150 apart instead of the original's 160, so that a slider (130 wide) in the sixth column ends inside the page
/// (20 + 5 · 150 + 130 = 900 of 940).
/// </para>
/// </summary>
public static class OptionsLayout
{
    /// <summary>
    /// The y of the first bar on a page [the remake's own].
    /// </summary>
    public const float FirstBarY = 10;

    /// <summary>
    /// The height of a group of one row (the step between the original's one-row bars 190, 300, 410, 520, 630).
    /// </summary>
    public const float GroupHeight = 110;

    /// <summary>
    /// What each further row adds (<c>barVideo</c> at 34 with two rows, the next bar at 190).
    /// </summary>
    public const float FurtherRow = 46;

    /// <summary>
    /// The columns' distance on a page [the remake's own: the original's 160 narrowed to the page] and the rows' (y 0 and 50 in
    /// <c>videoBase</c>).
    /// </summary>
    public const float ColumnStep = 150, RowStep = 50;

    /// <summary>
    /// The number of columns of a row (six, as the original's x 0 to 800).
    /// </summary>
    public const int Columns = 6;

    /// <summary>
    /// The original's six groups (<c>menuoptions.xml</c>), taken out of the panel; their controls and four of them are used in the
    /// tabs.
    /// </summary>
    public static IReadOnlyList<string> OriginalBars { get; } = new[] { "barVideo", "barVideoLobby", "barAudio", "barInput", "barGame", "barNetwork" };

    /// <summary>
    /// The template's tab buttons (<c>tabButton0</c> .. <c>tabButton7</c> of <c>tabControl</c>, 90 apart from x 5) and pages
    /// [known: data, <c>templates.xml</c>]; a tab beyond them gets a button of the same template further along the row
    /// [the remake's own: the original's tab controls never have more].
    /// </summary>
    public const int TemplateTabs = 8;

    /// <summary>
    /// The tab buttons' first x and their distance (<c>tabControl</c>'s <c>tabButton0</c> at 5 0, <c>tabButton1</c> at 95 0).
    /// </summary>
    public const float TabButtonX = 5, TabButtonStep = 90;

    /// <summary>
    /// The original's 27 options and where each is now: its own control in a tab, the remake's finer control for the same value
    /// (named; on the advanced graphics' tabs for the graphics), or not shown (why).
    /// </summary>
    public static IReadOnlyDictionary<string, string> OriginalPlaces { get; } = new Dictionary<string, string>
    {
        ["cVideoMode"] = "shown: graphics", ["cDisplayMode"] = "the remake's winMode", ["cGroundDetail"] = "the remake's gfxGroundDetail",
        ["cShadowQuality"] = "the remake's gfxShadows and gfxShadowMapSize", ["cShadowDetail"] = "the remake's gfxShadowQuality",
        ["cMirrorStrength"] = "the remake's gfxReflectionDetail", ["cMirrorQuality"] = "the remake's gfxMirrorQuality",
        ["cObjectDetails"] = "the remake's gfxBuildingLod and gfxObjectDetails", ["cDetail"] = "not shown: stored, no effect yet",
        ["cTextureQuality"] = "not shown: stored, no effect yet", ["cLobbyShadowQuality"] = "not shown: no lobby",
        ["cLobbyMirrorQuality"] = "not shown: no lobby", ["cLobbyShaderDetail"] = "not shown: no lobby",
        ["cLobbyTextureQuality"] = "not shown: no lobby", ["cLobbyObjectDetails"] = "not shown: no lobby", ["cLobbyInvertMouse"] = "not shown: no lobby",
        ["masterVol"] = "shown: audio", ["musicVol"] = "shown: audio", ["effectVol"] = "shown: audio (the effects only)",
        ["interfaceVol"] = "shown: audio (the interface only)", ["sScrollSpeed"] = "shown: keys", ["cBorderScrolling"] = "shown: keys",
        ["cSmartCursor"] = "shown: keys", ["cFreeCamera"] = "shown: keys", ["cInvertScrolling"] = "shown: keys", ["cAutosave"] = "shown: game",
        ["cConnectionType"] = "not shown: stored, no network session yet",
    };

    /// <summary>
    /// The original's controls that show an engine setting, by item (<see cref="EngineOptions.Item{T}"/>): the four volume sliders.
    /// </summary>
    public static IReadOnlyDictionary<string, string> OriginalEngineControls { get; } = new Dictionary<string, string>
    {
        [EngineOptions.Item<AudioSettings>(nameof(AudioSettings.Master))] = "masterVol",
        [EngineOptions.Item<AudioSettings>(nameof(AudioSettings.Music))] = "musicVol",
        [EngineOptions.Item<AudioSettings>(nameof(AudioSettings.Effects))] = "effectVol",
        [EngineOptions.Item<AudioSettings>(nameof(AudioSettings.Interface))] = "interfaceVol",
    };

    /// <summary>
    /// The prefix of a remake control's name by the engine section it shows a setting of (<c>gfxShadows</c>, <c>winMode</c>).
    /// </summary>
    public static IReadOnlyDictionary<Type, string> ControlPrefixes { get; } = new Dictionary<Type, string>
    {
        [typeof(RenderSettings)] = "gfx", [typeof(WindowSettings)] = "win", [typeof(AudioSettings)] = "aud", [typeof(InterfaceSettings)] = "ifc",
        [typeof(NetworkSettings)] = "net",
    };

    /// <summary>
    /// The name of the graphics preset's combo box.
    /// </summary>
    public const string PresetControl = "gfxPreset";

    /// <summary>
    /// The graphics preset's entries: the five presets (<see cref="GraphicsPresets.All"/>), and <c>Custom</c> after them when
    /// <paramref name="custom"/>.
    /// </summary>
    public static IReadOnlyList<string> PresetEntries(bool custom) =>
        GraphicsPresets.All.Select(p => p.TitleKey).Concat(custom ? new[] { GraphicsPresets.CustomKey } : Array.Empty<string>()).ToList();

    // ── the plan ──

    /// <summary>
    /// Makes the options' tabs from <paramref name="src"/>: the shown tabs of the registry (<see cref="EngineOptions.Build"/>, the
    /// engine's places, then the mods'), each section a group: one of the original's (<c>barVideo</c>, <c>barAudio</c>,
    /// <c>barInput</c>, <c>barGame</c>) when the section's bar has the original's name, with the original's title, else a group of
    /// the remake's (<see cref="Bar"/>); its items' controls on the grid in their order.
    /// </summary>
    public static OptionsPlan Plan(OptionsSources src)
    {
        var doc = new XDocument(src.Options);
        var root = doc.Root!;
        var originals = OriginalBars.Select(b => root.Element(b)).OfType<XElement>().ToList();
        foreach (var b in originals) b.Remove();
        var controls = new List<OptionsControl>();
        var page = PageSize(src.Settings);
        var registry = EngineOptions.Build(src.Mods, src.Actions);

        XElement? Original(string name) =>
            originals.SelectMany(b => b.Descendants(name)).FirstOrDefault() is { } e ? new XElement(e) : null;
        XElement? OriginalBar(string name) => originals.FirstOrDefault(b => b.Name.LocalName == name);

        // a group: the controls on the grid in their order, each control's settings noted
        XElement Group(string name, string titleKey, IEnumerable<(XElement? Control, string[] Settings)> list)
        {
            var placed = new List<XElement>();
            int at = 0;
            foreach (var (c, settings) in list)
            {
                if (c is null) continue;
                if (c.Attribute("controltype")?.Value == "label" && c.Name.LocalName.StartsWith("note", StringComparison.Ordinal))
                {
                    // a note across a row of its own
                    at = (at + Columns - 1) / Columns * Columns;
                    Place(c, Cell(at));
                    at += Columns;
                }
                else Place(c, Cell(at++));
                placed.Add(c);
                if (settings.Length > 0) controls.Add(new OptionsControl(c.Name.LocalName, settings));
            }
            return OriginalBar(name) is { } bar ? FromOriginal(bar, placed) : Bar(name, titleKey, placed);
        }

        // an item's control and the settings it shows
        (XElement?, string[]) ControlOf(string item)
        {
            switch (item)
            {
                case EngineOptions.WindowSize:
                    return (Original("cVideoMode"), new[]
                    {
                        EngineOptions.Item<WindowSettings>(nameof(WindowSettings.Width)), EngineOptions.Item<WindowSettings>(nameof(WindowSettings.Height)),
                    });
                case EngineOptions.Preset:
                    return (Combo(PresetControl, PresetEntries(custom: false), "!engine.options.preset"), new[] { item });
                case EngineOptions.Language:
                    return (Combo("ifcLanguage", src.Languages, "!engine.options.language"), new[] { item });
            }
            if (item.StartsWith(EngineOptions.InputPrefix, StringComparison.Ordinal))
            {
                var action = item[EngineOptions.InputPrefix.Length..];
                return (KeyBinding("key" + KeyName(action), ActionLabel(action, src.HasText)), new[] { item });
            }
            if (EngineOptions.SettingOf(item) is var (type, s))
            {
                if (OriginalEngineControls.TryGetValue(item, out var original)) return (Original(original), new[] { item });
                string name = ControlPrefixes[type] + s.Name;
                if (type == typeof(WindowSettings) && s.Name == nameof(WindowSettings.Screen))
                    return (Combo(name, src.Screens, "!engine.window.screen"), new[] { item });
                // a volume of the remake's beside the original's four, made as theirs
                if (type == typeof(AudioSettings) && s.Type == typeof(float))
                    return (VolumeSlider(name, s.TextKey), new[] { item });
                return (Generic(ControlPrefixes[type], type, s.Name, src.HasText), new[] { item });
            }
            if (src.Mods?.Find(item) is { } d)
                return (CoreGameSettings.OriginalControls.TryGetValue(d.Name, out var original) ? Original(original) : ModElement(d, src.HasText),
                        new[] { d.Name });
            return (null, Array.Empty<string>());
        }

        var tabs = new List<OptionsTab>();
        int notes = 0;
        foreach (var tab in registry.Shown(src.Advanced))
        {
            var bars = new List<XElement>();
            foreach (var section in registry.SectionsOf(tab.Id, src.Advanced))
            {
                var items = new List<(XElement?, string[])>();
                // a mod's user settings first, the original's controls among them first in the order the original places them,
                // then its match settings and its startup settings, each under its note
                var user = section.Items.Where(i => src.Mods?.Find(i)?.Scope is not (SettingScope.Startup or SettingScope.Match))
                    .Select(ControlOf).ToList();
                items.AddRange(user.Where(c => IsOriginal(c.Item1)).OrderBy(c => OriginalX(c.Item1)));
                items.AddRange(user.Where(c => !IsOriginal(c.Item1)));
                var match = section.Items.Where(i => src.Mods?.Find(i)?.Scope == SettingScope.Match).ToList();
                if (match.Count > 0)
                {
                    items.Add((Note("noteMatch" + notes++, "!engine.options.mods.match"), Array.Empty<string>()));
                    items.AddRange(match.Select(ControlOf));
                }
                var startup = section.Items.Where(i => src.Mods?.Find(i)?.Scope == SettingScope.Startup).ToList();
                if (startup.Count > 0)
                {
                    items.Add((Note("noteStartup" + notes++, "!engine.options.mods.startup"), Array.Empty<string>()));
                    items.AddRange(startup.Select(ControlOf));
                }
                if (items.All(i => i.Item1 is null)) continue;
                bars.Add(Group(BarName(section.Id), section.TitleKey, items));
            }
            if (bars.Count > 0) tabs.Add(Tab(page.Width, tab.Id, tab.TitleKey, bars));
        }
        var tabControl = TabControlOf(src.Settings, tabs);
        foreach (var t in tabs)
            foreach (var b in t.Bars) root.Add(b);
        if (tabControl is not null) root.Add(tabControl);
        return new OptionsPlan(doc, tabControl, tabs, controls, page, registry);

        // an original control (one of menuoptions.xml's, the names of OriginalOptions) rather than one of the remake's
        static bool IsOriginal(XElement? e) => e is not null && OriginalOptions.Names.Contains(e.Name.LocalName);
    }

    /// <summary>
    /// The name of a section's group: <c>bar</c> and its id in Pascal case, other characters than letters and digits as <c>_</c>
    /// (<c>input</c> → <c>barInput</c>, the original's group; <c>keys.core.game</c> → <c>barKeys_core_game</c>).
    /// </summary>
    public static string BarName(string sectionId)
    {
        var key = KeyName(sectionId);
        return key.Length == 0 ? "bar" : "bar" + char.ToUpperInvariant(key[0]) + key[1..];
    }

    // the tab's bars one below the other from the page's top, each as wide as the page
    static OptionsTab Tab(float width, string name, string titleKey, List<XElement> bars)
    {
        float y = FirstBarY;
        foreach (var b in bars)
        {
            SetPos(b, 0, y);
            if (width > 0) SetBarWidth(b, width);
            y += GroupHeight + FurtherRow * (Math.Max(1, Rows(b)) - 1);
        }
        return new OptionsTab(name, titleKey, bars, y);
    }

    // an original control's x in its base (its order in the original's row)
    static float OriginalX(XElement? e) => UiLayout.Pair(e?.Element("deployment"), "pos")?.X ?? float.MaxValue;

    /// <summary>
    /// The page size: <c>tab0</c>'s deployment size of <c>menuIngameSettings.xml</c>'s <c>tab</c> (940 × 670), or 0 × 0 without it.
    /// </summary>
    public static (float Width, float Height) PageSize(XDocument? settings) =>
        settings?.Root?.Element("tab")?.Element("tab0")?.Element("deployment")?.Attribute("size")?.Value is { } v && UiLayout.Pair(v) is { } n
            ? (n.X, n.Y) : (0, 0);

    /// <summary>
    /// The tab control: a copy of <c>menuIngameSettings.xml</c>'s <c>tab</c> (its deployment, its template <c>tabControl</c>) with
    /// a page per tab (the size of its <c>tab0</c>) and a button per tab with the tab's text, upper case as the original's tab
    /// captions (beyond the template's eight, <see cref="TemplateTabs"/>, further along its row); null without that layout.
    /// </summary>
    static XElement? TabControlOf(XDocument? settings, IReadOnlyList<OptionsTab> tabs)
    {
        if (settings?.Root?.Element("tab") is not { } source) return null;
        var tab = new XElement(source.Name, source.Attributes(), source.Element("deployment") is { } d ? new XElement(d) : null);
        tab.SetAttributeValue("count", tabs.Count.ToString(CultureInfo.InvariantCulture));
        tab.SetAttributeValue("defaultTab", "0");
        var pageDeployment = source.Element("tab0")?.Element("deployment");
        for (int i = 0; i < tabs.Count; i++)
        {
            var p = new XElement($"tab{i}", pageDeployment is null ? null : new XElement(pageDeployment));
            if (i >= TemplateTabs) p.SetAttributeValue("template", "tabBox");
            tab.Add(p);
        }
        for (int i = 0; i < tabs.Count; i++)
        {
            var b = new XElement($"tabButton{i}", new XAttribute("visible", "true"),
                new XElement("text", new XAttribute("content", tabs[i].TitleKey), new XAttribute("uppercase", "true")));
            if (i >= TemplateTabs)
            {
                b.SetAttributeValue("template", "tabButton");
                b.AddFirst(new XElement("deployment", new XAttribute("pos", Pair(TabButtonX + i * TabButtonStep, 0))));
            }
            tab.Add(b);
        }
        return tab;
    }

    // ── groups and controls ──

    /// <summary>
    /// The place of the <paramref name="index"/>-th control of a group: six to a row.
    /// </summary>
    public static (float X, float Y) Cell(int index) => (index % Columns * ColumnStep, index / Columns * RowStep);

    /// <summary>
    /// The number of rows a group's base holds: its controls' greatest y over the row step, plus one.
    /// </summary>
    public static int Rows(XElement bar)
    {
        float max = 0;
        var baseElement = bar.Elements().FirstOrDefault(e => e.Name.LocalName.EndsWith("Base", StringComparison.Ordinal));
        if (baseElement is null) return 1;
        foreach (var c in baseElement.Elements().Where(e => e.Attribute("controltype") is not null))
            if (c.Element("deployment")?.Attribute("pos")?.Value is { } pos && UiLayout.Numbers(pos) is { Length: 2 } p)
                max = Math.Max(max, p[1]);
        return (int)(max / RowStep) + 1;
    }

    /// <summary>
    /// The height of groups of <paramref name="rows"/> rows each, from the first bar's top to the last group's end.
    /// </summary>
    public static float ContentHeight(IReadOnlyList<int> rows) =>
        FirstBarY + rows.Sum(r => GroupHeight + FurtherRow * (Math.Max(1, r) - 1));

    /// <summary>
    /// A group of the remake's: a headline bar (<c>t_headlinebar</c>) with the title in <c>Head_Garamond</c> at 10 23, upper case
    /// (as <c>barVideo</c>'s <c>desc</c>), and a base 20 / 70 below with the controls.
    /// </summary>
    public static XElement Bar(string name, string titleKey, IEnumerable<XElement> controls) =>
        new(name, new XAttribute("controltype", "picture"), new XAttribute("template", "t_headlinebar"),
            new XElement("deployment", new XAttribute("pos", "0 0")),
            new XElement("desc", new XAttribute("controltype", "Label"),
                new XElement("text", new XAttribute("content", titleKey), new XAttribute("font", "Head_Garamond"), new XAttribute("pos", "10 23"),
                    new XAttribute("uppercase", "true"))),
            new XElement(BaseName(name), new XAttribute("controltype", "picture"), new XElement("deployment", new XAttribute("pos", "20 70")),
                controls));

    /// <summary>
    /// One of the original's groups with other controls: a copy of its bar and title, its base keeping its place with
    /// <paramref name="controls"/> in it.
    /// </summary>
    static XElement FromOriginal(XElement bar, IEnumerable<XElement> controls)
    {
        var copy = new XElement(bar);
        var baseElement = copy.Elements().FirstOrDefault(e => e.Name.LocalName.EndsWith("Base", StringComparison.Ordinal));
        if (baseElement is null)
        {
            baseElement = new XElement(BaseName(bar.Name.LocalName), new XAttribute("controltype", "picture"),
                new XElement("deployment", new XAttribute("pos", "20 70")));
            copy.Add(baseElement);
        }
        baseElement.Elements().Where(e => e.Attribute("controltype") is not null).Remove();
        baseElement.Add(controls);
        return copy;
    }

    /// <summary>
    /// The base element's name of a bar (<c>barAudio</c> → <c>audioBase</c>, as the layout names them).
    /// </summary>
    public static string BaseName(string bar) =>
        bar.StartsWith("bar", StringComparison.Ordinal) && bar.Length > 3 ? char.ToLowerInvariant(bar[3]) + bar[4..] + "Base" : bar + "Base";

    // an element's place in its parent
    static void SetPos(XElement e, float x, float y)
    {
        var d = e.Element("deployment");
        if (d is null) e.AddFirst(d = new XElement("deployment"));
        d.SetAttributeValue("pos", Pair(x, y));
    }

    static void Place(XElement e, (float X, float Y) at) => SetPos(e, at.X, at.Y);

    /// <summary>
    /// Sets a bar's width (its <c>deployment size</c>; the template's 980 × 45 otherwise).
    /// </summary>
    public static void SetBarWidth(XElement bar, float width)
    {
        var d = bar.Element("deployment") ?? new XElement("deployment");
        if (d.Parent is null) bar.AddFirst(d);
        d.SetAttributeValue("size", Pair(width, 45));
    }

    /// <summary>
    /// A combo box of the original's kind (<c>comboboxnew</c>, template <c>t_combo</c>: <c>comboboxSettings</c>, 109 × 18) with its
    /// label above (<c>desc</c>, <c>t_combodesc</c>: <c>Subline_Garamond</c> at 5 −10, upper case).
    /// </summary>
    public static XElement Combo(string name, IReadOnlyList<string> entries, string labelKey, string template = "t_combo")
    {
        var e = new XElement(name, new XAttribute("controltype", "comboboxnew"), new XAttribute("template", template),
            new XAttribute("size", entries.Count.ToString(CultureInfo.InvariantCulture)));
        for (int i = 0; i < entries.Count; i++) e.Add(new XAttribute($"string{i}", entries[i]));
        e.Add(new XElement("deployment", new XAttribute("pos", "0 0")),
            new XElement("desc", new XAttribute("controltype", "label"), new XAttribute("template", "t_combodesc"),
                new XElement("text", new XAttribute("content", labelKey))));
        return e;
    }

    /// <summary>
    /// A volume slider as the original's four (<c>slider2</c>, template <c>t_sliderVolume</c>: ten snap positions, 0% and 100%
    /// under its ends, the value in the middle) with its headline (<c>t_sliderVolumeHeadline</c>).
    /// </summary>
    public static XElement VolumeSlider(string name, string labelKey) =>
        new(name, new XAttribute("controltype", "slider2"), new XAttribute("template", "t_sliderVolume"),
            new XElement("deployment", new XAttribute("pos", "0 0")),
            new XElement("headline", new XAttribute("controltype", "label"), new XAttribute("template", "t_sliderVolumeHeadline"),
                new XElement("text", new XAttribute("content", labelKey), new XAttribute("uppercase", "true"))));

    /// <summary>
    /// The name of a range slider's edit field, the typed value (child of the slider's element).
    /// </summary>
    public const string TypedValue = "typed";

    /// <summary>
    /// A slider for a setting with a range, made as the original's sliders (<c>slider_snap</c>; the ends under it in
    /// <c>t_slidersubline</c> as <c>sScrollSpeed</c>'s <c>!LOW</c> and <c>!HIGH</c>, the value in its middle as <c>t_sliderVolume</c>'s,
    /// the headline above): <paramref name="snapCount"/> positions. The value in its middle is an edit field
    /// (<see cref="TypedValue"/>, the remake's: the original's sliders show a label there), so a number is typed as well as
    /// dragged; it shows <paramref name="format"/> of <c>min + (max − min) · v</c>.
    /// </summary>
    public static XElement RangeSlider(string name, string labelKey, double min, double max, int snapCount, string format) =>
        new(name, new XAttribute("controltype", "slider2"), new XAttribute("template", "slider_snap"),
            new XAttribute("value", "0"), new XAttribute("snapCount", snapCount.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("textValMin", Number(min)), new XAttribute("textValMax", Number(max)), new XAttribute("textFormat", format),
            new XElement("deployment", new XAttribute("pos", "0 0")),
            new XElement("min", new XAttribute("controltype", "label"), new XAttribute("template", "t_slidersubline"),
                new XElement("text", new XAttribute("content", Printf(format, min)))),
            new XElement("max", new XAttribute("controltype", "label"), new XAttribute("template", "t_slidersubline"),
                new XElement("text", new XAttribute("align", "right"), new XAttribute("content", Printf(format, max))),
                new XElement("deployment", new XAttribute("alignx", "right"))),
            new XElement(TypedValue, new XAttribute("controltype", "editex"), new XAttribute("font", "Subline_Garamond"),
                new XAttribute("allowedChars", "0123456789.,-"), new XAttribute("maxLength", "9"), new XAttribute("textFormat", format),
                new XAttribute("padding", "5 1 2 0"),
                new XElement("deployment", new XAttribute("pos", "40 19"), new XAttribute("size", "50 17"))),
            new XElement("headline", new XAttribute("controltype", "label"), new XAttribute("template", "t_sliderVolumeHeadline"),
                new XElement("text", new XAttribute("content", labelKey), new XAttribute("uppercase", "true"))));

    /// <summary>
    /// A key binding of the remake's (no original element): a box in the combo boxes' frame (template <c>t_combo</c>'s shape)
    /// showing the action's first key, with the action's label above as a combo box's.
    /// </summary>
    public static XElement KeyBinding(string name, string labelKey) =>
        new(name, new XAttribute("controltype", "keybinding"), new XAttribute("template", "t_combo"),
            new XElement("deployment", new XAttribute("pos", "0 0")),
            new XElement("desc", new XAttribute("controltype", "label"), new XAttribute("template", "t_combodesc"),
                new XElement("text", new XAttribute("content", labelKey))));

    /// <summary>
    /// A note across a row (the remake's: the mods' startup settings' note), a label in <c>Body_Arial</c> wrapped at the row's
    /// width.
    /// </summary>
    public static XElement Note(string name, string textKey) =>
        new(name, new XAttribute("controltype", "label"),
            new XElement("deployment", new XAttribute("pos", "0 0")),
            new XElement("text", new XAttribute("content", textKey), new XAttribute("font", "Body_Arial"), new XAttribute("pos", "5 0"),
                new XAttribute("wrapSize", "880 40")));

    /// <summary>
    /// An edit field (<c>editex</c>) for a mod's number or text setting, 109 × 18 as a combo box, with the label above.
    /// </summary>
    public static XElement Edit(string name, string labelKey) =>
        new(name, new XAttribute("controltype", "editex"),
            new XElement("deployment", new XAttribute("pos", "0 0"), new XAttribute("size", "109 18")),
            new XElement("desc", new XAttribute("controltype", "label"), new XAttribute("template", "t_combodesc"),
                new XElement("text", new XAttribute("content", labelKey))));

    /// <summary>
    /// The element of an engine setting: a combo box for a switch, an enum or a list of numbers, a slider for a range; null for
    /// another kind.
    /// </summary>
    public static XElement? Generic(string prefix, Type section, string property, Func<string, bool> hasText)
    {
        var s = SettingsSchema.Of(section).Find(property);
        if (s is null) return null;
        string name = prefix + s.Name;
        if (s.Type == typeof(bool)) return Combo(name, new[] { "!Off", "!On" }, s.TextKey);
        if (s.Type.IsEnum) return Combo(name, Enum.GetValues(s.Type).Cast<object>().Select(s.ValueKey).ToList(), s.TextKey);
        if (s.IsInteger && s.Choices is { Length: > 0 } choices)
            return Combo(name, choices.Select(c => hasText(s.ChoiceKey(c)) ? s.ChoiceKey(c) : c.ToString(CultureInfo.InvariantCulture)).ToList(), s.TextKey);
        if (s.IsNumber && s.HasRange)
        {
            var (snap, format) = SliderOf(s);
            return RangeSlider(name, s.TextKey, s.Min, s.Max, snap, format);
        }
        return null;
    }

    /// <summary>
    /// A mod setting's control: a combo box for a switch or a list of choices, a slider for a number with a range, an edit
    /// field otherwise.
    /// </summary>
    public static XElement ModElement(SettingDeclaration d, Func<string, bool> hasText)
    {
        string name = "mod" + KeyName(d.Name), label = ModLabel(d, hasText);
        if (d.Default is bool) return Combo(name, new[] { "!Off", "!On" }, label);
        if (d.Choices is { Count: > 0 } choices)
            return Combo(name, choices.Select(c => hasText($"!{d.Name}.{c}") ? $"!{d.Name}.{c}" : c).ToList(), label);
        if (d.HasRange && d.IsNumber)
        {
            var (snap, format) = ModSlider(d);
            return RangeSlider(name, label, d.Min, d.Max, snap, format);
        }
        return Edit(name, label);
    }

    /// <summary>
    /// A mod number's slider: a position per whole number for an integer (at most 201), a hundredth of the range for a fraction.
    /// </summary>
    public static (int SnapCount, string Format) ModSlider(SettingDeclaration d) =>
        d.Default is int ? ((d.Max - d.Min) is >= 1 and <= 200 ? (int)(d.Max - d.Min) + 1 : 0, "%.0f") : (101, "%.2f");

    /// <summary>
    /// A name made of letters, digits and underscores (for an element's name).
    /// </summary>
    public static string KeyName(string id) => new(id.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());

    /// <summary>
    /// An action's label: the text key <c>!&lt;action&gt;</c> when a table has it, else the action's name.
    /// </summary>
    public static string ActionLabel(string action, Func<string, bool> hasText) => hasText("!" + action) ? "!" + action : action;

    static string ModLabel(SettingDeclaration d, Func<string, bool> hasText) =>
        hasText("!" + d.Name) ? "!" + d.Name : d.Description.Length > 0 ? d.Description : d.Name;

    /// <summary>
    /// The slider's snap positions for a setting's range and step (one per step, at most 201; 0 for none beyond that), and
    /// the value text's format by the step's size.
    /// </summary>
    public static (int SnapCount, string Format) SliderOf(SettingInfo s)
    {
        double steps = (s.Max - s.Min) / s.Step;
        int snap = steps >= 1 && steps <= 200 ? (int)Math.Round(steps) + 1 : 0;
        string format = s.IsInteger || s.Step >= 1 ? "%.0f" : s.Step >= 0.1 ? "%.1f" : "%.2f";
        return (snap, format);
    }

    /// <summary>
    /// The slider position 0..1 of a setting's value.
    /// </summary>
    public static float SliderValue(SettingInfo s, double value) =>
        s.Max > s.Min ? (float)Math.Clamp((value - s.Min) / (s.Max - s.Min), 0, 1) : 0f;

    /// <summary>
    /// A setting's value at slider position <paramref name="v"/>: on its range, rounded to its step.
    /// </summary>
    public static object SettingValue(SettingInfo s, float v)
    {
        double x = s.Min + (s.Max - s.Min) * v;
        if (s.Step > 0) x = s.Min + Math.Round((x - s.Min) / s.Step) * s.Step;
        return s.FromNumber(Math.Clamp(x, s.Min, s.Max));
    }

    static string Pair(float x, float y) => $"{x.ToString(CultureInfo.InvariantCulture)} {y.ToString(CultureInfo.InvariantCulture)}";

    static string Number(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    static string Printf(string format, double v) => UiSlider.Printf(format, v);
}

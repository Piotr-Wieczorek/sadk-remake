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
                         (float Width, float Height) page)
    {
        Document = document;
        TabControl = tabControl;
        Tabs = tabs;
        Controls = controls;
        PageSize = page;
    }

    public XDocument Document { get; }

    /// <summary>
    /// The tab control's element (a copy of <c>menuIngameSettings.xml</c>'s <c>tab</c> with a page and a button per tab), or null
    /// when that layout is missing.
    /// </summary>
    public XElement? TabControl { get; }

    public IReadOnlyList<OptionsTab> Tabs { get; }

    public IReadOnlyList<OptionsControl> Controls { get; }

    /// <summary>
    /// A tab page's size (<c>tab0</c>'s deployment in <c>menuIngameSettings.xml</c>).
    /// </summary>
    public (float Width, float Height) PageSize { get; }

    /// <summary>
    /// The tab a <c>tab</c> name (<see cref="OptionsLayout.TabAliases"/> included) or a bar's name stands for, or −1.
    /// </summary>
    public int TabOf(string name)
    {
        var n = OptionsLayout.TabAliases.TryGetValue(name, out var alias) ? alias : name;
        for (int i = 0; i < Tabs.Count; i++)
            if (string.Equals(Tabs[i].Name, n, StringComparison.OrdinalIgnoreCase)
                || Tabs[i].Bars.Any(b => string.Equals(b.Name.LocalName, name, StringComparison.Ordinal)))
                return i;
        return -1;
    }
}

/// <summary>
/// The options' tabs and groups, made from the layouts' own elements and templates and placed on the original's grid. Pure XML,
/// so the composition can be checked without Godot.
/// <para>
/// The tabs (the maintainer, 2026-10-19: the remake's tabbed options in the original's look, every setting once): the tab control
/// is <c>menuIngameSettings.xml</c>'s <c>tab</c> (template <c>tabControl</c>: buttons <c>tabButton</c> 82 × 20, 90 apart, at most
/// eight, pages <c>tabBox</c>), which stands in the same frame as the options (<c>ui_ingame2</c> 130 4 259 628, 1024 × 768). On
/// each page the groups are the options panel's headline bars (<c>t_headlinebar</c>, the title in <c>Head_Garamond</c>) with their
/// controls below, as in <c>menuoptions.xml</c>: the original's groups <c>barVideo</c>, <c>barAudio</c>, <c>barInput</c>,
/// <c>barGame</c> are taken over with their titles, the remake's groups made from the same template.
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
    /// The tabs in their order with their buttons' text keys: the graphics (the window's display and the renderer's world
    /// settings), the shadows, the picture quality, the sound, the keys, the interface (language, font) and the mods' settings
    /// (core.game's camera, input and game options among them).
    /// </summary>
    public static IReadOnlyList<(string Name, string TitleKey)> TabOrder { get; } = new[]
    {
        ("graphics", "!engine.options.tab.graphics"), ("shadows", "!engine.options.tab.shadows"), ("quality", "!engine.options.tab.quality"),
        ("audio", "!engine.options.tab.audio"), ("keys", "!engine.options.tab.keys"), ("interface", "!engine.options.tab.interface"),
        ("mods", "!engine.options.tab.mods"),
    };

    /// <summary>
    /// Other <c>tab</c> names of <c>engine.options</c> and the tab they open (the old screens' names among them).
    /// </summary>
    public static IReadOnlyDictionary<string, string> TabAliases { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["video"] = "graphics", ["window"] = "graphics", ["display"] = "graphics", ["sound"] = "audio", ["input"] = "keys",
        ["language"] = "interface", ["game"] = "mods", ["camera"] = "mods",
    };

    /// <summary>
    /// The renderer's settings the options do not show: <c>Detail</c> (<c>cDetail</c>) and <c>TextureQuality</c>
    /// (<c>cTextureQuality</c>) are stored but do nothing yet (their [TODO]s in <see cref="RenderSettings"/>); the maintainer may
    /// decide to show them.
    /// </summary>
    public static IReadOnlyList<string> NotShownRender { get; } = new[] { nameof(RenderSettings.Detail), nameof(RenderSettings.TextureQuality) };

    /// <summary>
    /// The original's 27 options and where each is now: its own control in a tab, the remake's finer control for the same value
    /// (named), or not shown (why).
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
        ["interfaceVol"] = "shown: audio (the interface only)", ["sScrollSpeed"] = "shown: mods", ["cBorderScrolling"] = "shown: mods",
        ["cSmartCursor"] = "shown: mods", ["cFreeCamera"] = "shown: mods", ["cInvertScrolling"] = "shown: mods", ["cAutosave"] = "shown: mods",
        ["cConnectionType"] = "not shown: stored, no network session yet",
    };

    // ── the plan ──

    /// <summary>
    /// Makes the options' tabs from <paramref name="src"/>.
    /// </summary>
    public static OptionsPlan Plan(OptionsSources src)
    {
        var doc = new XDocument(src.Options);
        var root = doc.Root!;
        var originals = OriginalBars.Select(b => root.Element(b)).OfType<XElement>().ToList();
        foreach (var b in originals) b.Remove();
        var controls = new List<OptionsControl>();
        var page = PageSize(src.Settings);
        var tabs = new List<OptionsTab>();

        XElement? Original(string name) =>
            originals.SelectMany(b => b.Descendants(name)).FirstOrDefault() is { } e ? new XElement(e) : null;
        XElement? OriginalBar(string name) => originals.FirstOrDefault(b => b.Name.LocalName == name);

        // a group: the controls on the grid in their order, each control's settings noted
        XElement Group(string name, string titleKey, IEnumerable<(XElement? Control, string[] Settings)> list, bool original = false)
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
            return original && OriginalBar(name) is { } bar ? FromOriginal(bar, placed) : Bar(name, titleKey, placed);
        }

        string Id<T>(string property) => $"{typeof(T).Name}.{property}";
        (XElement?, string[]) Gen<T>(string prefix, SettingsSection section, string property) =>
            (Generic(prefix, section, property, src.HasText), new[] { Id<T>(property) });

        // graphics: the window's display, then the renderer's world settings under the original's !VIDEO
        var window = WindowSettings.Current;
        var render = RenderSettings.Current;
        var graphics = new List<XElement>
        {
            Group("barDisplay", "!engine.options.group.display", new[]
            {
                (Original("cVideoMode"), new[] { Id<WindowSettings>(nameof(WindowSettings.Width)), Id<WindowSettings>(nameof(WindowSettings.Height)) }),
                Gen<WindowSettings>("win", window, nameof(WindowSettings.Mode)),
                ((XElement?)Combo("winScreen", src.Screens, "!engine.window.screen"), new[] { Id<WindowSettings>(nameof(WindowSettings.Screen)) }),
                Gen<WindowSettings>("win", window, nameof(WindowSettings.VSync)),
                Gen<WindowSettings>("win", window, nameof(WindowSettings.MaxFps)),
            }),
            Group("barVideo", "!VIDEO", RenderOf("").Select(s => Gen<RenderSettings>("gfx", render, s.Name)), original: true),
        };
        tabs.Add(Tab(page.Width, "graphics", graphics));
        tabs.Add(Tab(page.Width, "shadows", new List<XElement>
        {
            Group("barShadows", "!engine.options.group.shadows", RenderOf("shadows").Select(s => Gen<RenderSettings>("gfx", render, s.Name))),
        }));
        tabs.Add(Tab(page.Width, "quality", new List<XElement>
        {
            Group("barQuality", "!engine.options.group.quality", RenderOf("quality").Select(s => Gen<RenderSettings>("gfx", render, s.Name))),
        }));

        // the sound: the original's four sliders, each for its own category (the remake's ambience and voice beside them)
        var audio = SettingsSchema.Of<AudioSettings>();
        tabs.Add(Tab(page.Width, "audio", new List<XElement>
        {
            Group("barAudio", "!AUDIO", new[]
            {
                (Original("masterVol"), new[] { Id<AudioSettings>(nameof(AudioSettings.Master)) }),
                (Original("musicVol"), new[] { Id<AudioSettings>(nameof(AudioSettings.Music)) }),
                (Original("effectVol"), new[] { Id<AudioSettings>(nameof(AudioSettings.Effects)) }),
                (Original("interfaceVol"), new[] { Id<AudioSettings>(nameof(AudioSettings.Interface)) }),
                ((XElement?)VolumeSlider("audAmbience", audio.Find(nameof(AudioSettings.Ambience))!.TextKey), new[] { Id<AudioSettings>(nameof(AudioSettings.Ambience)) }),
                ((XElement?)VolumeSlider("audVoice", audio.Find(nameof(AudioSettings.Voice))!.TextKey), new[] { Id<AudioSettings>(nameof(AudioSettings.Voice)) }),
                Gen<AudioSettings>("aud", AudioSettings.Current, nameof(AudioSettings.MuteInBackground)),
            }, original: true),
        }));

        // the keys: a group for the engine's actions, then one per mod
        tabs.Add(Tab(page.Width, "keys", KeyGroups(src).Select((g, n) => Group(n == 0 ? "barKeys" : $"barKeys{n}", g.Title,
            g.Actions.Select(a => ((XElement?)KeyBinding("key" + KeyName(a), ActionLabel(a, src.HasText)), new[] { "input:" + a })))).ToList()));

        // the interface: the language and the font (the engine's)
        tabs.Add(Tab(page.Width, "interface", new List<XElement>
        {
            Group("barInterface", "!engine.options.group.interface", new[]
            {
                ((XElement?)Combo("ifcLanguage", src.Languages, "!engine.options.language"), new[] { "language" }),
                Gen<InterfaceSettings>("ifc", InterfaceSettings.Current, nameof(InterfaceSettings.Font)),
            }),
        }));

        // the mods: core.game's settings in the original's groups !INPUT and !GAME (its own controls for its options), then a
        // group per mod with its user settings and, under a note, its startup settings
        tabs.Add(Tab(page.Width, "mods", ModGroups(src, Original, Group)));

        var shown = tabs.Where(t => t.Bars.Count > 0).ToList();
        var tabControl = TabControlOf(src.Settings, shown);
        foreach (var t in shown)
            foreach (var b in t.Bars) root.Add(b);
        if (tabControl is not null) root.Add(tabControl);
        return new OptionsPlan(doc, tabControl, shown, controls, page);
    }

    // the tab's bars one below the other from the page's top, each as wide as the page
    static OptionsTab Tab(float width, string name, List<XElement> bars)
    {
        float y = FirstBarY;
        foreach (var b in bars)
        {
            SetPos(b, 0, y);
            if (width > 0) SetBarWidth(b, width);
            y += GroupHeight + FurtherRow * (Math.Max(1, Rows(b)) - 1);
        }
        return new OptionsTab(name, TabOrder.First(t => t.Name == name).TitleKey, bars, y);
    }

    /// <summary>
    /// The renderer's settings of a tab (<c>""</c> the world, <c>shadows</c>, <c>quality</c>) in their declared order, without
    /// <see cref="NotShownRender"/>.
    /// </summary>
    public static IEnumerable<SettingInfo> RenderOf(string tab) =>
        SettingsSchema.Of<RenderSettings>().Settings.Where(s => s.Tab == tab && !NotShownRender.Contains(s.Name));

    /// <summary>
    /// The key groups: the engine's actions (<c>engine.</c>), then each mod's (an action belongs to the mod whose id it starts
    /// with; one of no known mod to its first name part), in the actions' order.
    /// </summary>
    static List<(string Title, List<string> Actions)> KeyGroups(OptionsSources src)
    {
        var mods = src.Mods?.Declarations.Select(d => d.ModId).Distinct().ToList() ?? new List<string>();
        string Owner(string action)
        {
            if (action.StartsWith("engine.", StringComparison.Ordinal)) return "engine";
            return mods.Where(m => action.StartsWith(m + ".", StringComparison.Ordinal)).OrderByDescending(m => m.Length).FirstOrDefault()
                ?? action.Split('.')[0];
        }
        var groups = new List<(string Owner, string Title, List<string> Actions)>();
        foreach (var a in src.Actions)
        {
            var owner = Owner(a);
            int i = groups.FindIndex(g => g.Owner == owner);
            if (i < 0)
            {
                groups.Add((owner, owner == "engine" ? "!engine.options.group.keys" : src.Mods?.TitleOf(owner) ?? owner, new List<string>()));
                i = groups.Count - 1;
            }
            groups[i].Actions.Add(a);
        }
        return groups.OrderBy(g => g.Owner == "engine" ? 0 : 1).Select(g => (g.Title, g.Actions)).ToList();
    }

    static List<XElement> ModGroups(OptionsSources src, Func<string, XElement?> original,
                                    Func<string, string, IEnumerable<(XElement?, string[])>, bool, XElement> group)
    {
        var bars = new List<XElement>();
        if (src.Mods is not { } mods) return bars;
        var shown = mods.OfScope(SettingScope.User).Concat(mods.OfScope(SettingScope.Startup))
            .Where(d => !CoreGameSettings.NotShown.Contains(d.Name)).ToList();
        var order = mods.Declarations.Select(d => d.ModId).Distinct().ToList();
        int n = 0;
        foreach (var mod in shown.GroupBy(d => d.ModId).OrderBy(g => order.IndexOf(g.Key)))
        {
            // core.game's settings in the original's groups, the original's controls first in the order the original places them
            foreach (var bar in new[] { "barInput", "barGame" })
            {
                var inBar = mod.Where(d => CoreGameSettings.OptionsGroups.GetValueOrDefault(d.Name) == bar).ToList();
                if (inBar.Count == 0) continue;
                var list = inBar.Where(d => CoreGameSettings.OriginalControls.ContainsKey(d.Name))
                    .Select(d => (original(CoreGameSettings.OriginalControls[d.Name]), d))
                    .OrderBy(p => OriginalX(p.Item1))
                    .Concat(inBar.Where(d => !CoreGameSettings.OriginalControls.ContainsKey(d.Name)).Select(d => ((XElement?)ModElement(d, src.HasText), d)))
                    .Select(p => (p.Item1, new[] { p.d.Name }));
                bars.Add(group(bar, bar == "barInput" ? "!INPUT" : "!GAME", list, true));
            }
            var rest = mod.Where(d => !CoreGameSettings.OptionsGroups.ContainsKey(d.Name)).OrderBy(d => d.Scope == SettingScope.Startup).ToList();
            if (rest.Count == 0) continue;
            var items = new List<(XElement?, string[])>();
            bool noted = false;
            foreach (var d in rest)
            {
                if (d.Scope == SettingScope.Startup && !noted)
                {
                    items.Add((Note("noteStartup" + n, "!engine.options.mods.startup"), Array.Empty<string>()));
                    noted = true;
                }
                items.Add((ModElement(d, src.HasText), new[] { d.Name }));
            }
            bars.Add(group(n == 0 ? "barMods" : $"barMods{n}", mods.TitleOf(mod.Key), items, false));
            n++;
        }
        return bars;
    }

    // an original control's x in its base (its order in the original's row)
    static float OriginalX(XElement? e) =>
        e?.Element("deployment")?.Attribute("pos")?.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: 2 } p
        && float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : float.MaxValue;

    /// <summary>
    /// The page size: <c>tab0</c>'s deployment size of <c>menuIngameSettings.xml</c>'s <c>tab</c> (940 × 670), or 0 × 0 without it.
    /// </summary>
    public static (float Width, float Height) PageSize(XDocument? settings) =>
        settings?.Root?.Element("tab")?.Element("tab0")?.Element("deployment")?.Attribute("size")?.Value is { } v && Numbers(v) is { Length: 2 } n
            ? (n[0], n[1]) : (0, 0);

    /// <summary>
    /// The tab control: a copy of <c>menuIngameSettings.xml</c>'s <c>tab</c> (its deployment, its template <c>tabControl</c>) with
    /// a page per tab (the size of its <c>tab0</c>) and a button per tab with the tab's text, upper case as the original's tab
    /// captions; null without that layout.
    /// </summary>
    static XElement? TabControlOf(XDocument? settings, IReadOnlyList<OptionsTab> tabs)
    {
        if (settings?.Root?.Element("tab") is not { } source) return null;
        var tab = new XElement(source.Name, source.Attributes(), source.Element("deployment") is { } d ? new XElement(d) : null);
        tab.SetAttributeValue("count", tabs.Count.ToString(CultureInfo.InvariantCulture));
        tab.SetAttributeValue("defaultTab", "0");
        var pageDeployment = source.Element("tab0")?.Element("deployment");
        for (int i = 0; i < tabs.Count; i++)
            tab.Add(new XElement($"tab{i}", pageDeployment is null ? null : new XElement(pageDeployment)));
        for (int i = 0; i < tabs.Count; i++)
            tab.Add(new XElement($"tabButton{i}", new XAttribute("visible", "true"),
                new XElement("text", new XAttribute("content", tabs[i].TitleKey), new XAttribute("uppercase", "true"))));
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
            if (c.Element("deployment")?.Attribute("pos")?.Value is { } pos && Numbers(pos) is { Length: 2 } p)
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
    /// A slider for a setting with a range, made as the original's sliders (<c>slider_snap</c>; the ends under it in
    /// <c>t_slidersubline</c> as <c>sScrollSpeed</c>'s <c>!LOW</c> and <c>!HIGH</c>, the value in its middle as <c>t_sliderVolume</c>'s,
    /// the headline above): <paramref name="snapCount"/> positions, the value text <paramref name="format"/> of
    /// <c>min + (max − min) · v</c>.
    /// </summary>
    public static XElement RangeSlider(string name, string labelKey, double min, double max, int snapCount, string format) =>
        new(name, new XAttribute("controltype", "slider2"), new XAttribute("template", "slider_snap"),
            new XAttribute("value", "0"), new XAttribute("snapCount", snapCount.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("useText", "true"), new XAttribute("textValMin", Number(min)), new XAttribute("textValMax", Number(max)),
            new XAttribute("textFormat", format),
            new XElement("deployment", new XAttribute("pos", "0 0")),
            new XElement("min", new XAttribute("controltype", "label"), new XAttribute("template", "t_slidersubline"),
                new XElement("text", new XAttribute("content", Printf(format, min)))),
            new XElement("max", new XAttribute("controltype", "label"), new XAttribute("template", "t_slidersubline"),
                new XElement("text", new XAttribute("align", "right"), new XAttribute("content", Printf(format, max))),
                new XElement("deployment", new XAttribute("alignx", "right"))),
            new XElement("text", new XElement("deployment", new XAttribute("pos", "65 25"), new XAttribute("size", "130 10")),
                new XElement("text", new XAttribute("align", "center"), new XAttribute("content", ""), new XAttribute("font", "Subline_Garamond"),
                    new XAttribute("uppercase", "true"))),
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
    public static XElement? Generic(string prefix, SettingsSection section, string property, Func<string, bool> hasText)
    {
        var s = SettingsSchema.Of(section.GetType()).Find(property);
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
        if (d.HasRange && d.Default is int or float)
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

    static float[] Numbers(string v) =>
        v.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : 0f).ToArray();

    static string Pair(float x, float y) => $"{x.ToString(CultureInfo.InvariantCulture)} {y.ToString(CultureInfo.InvariantCulture)}";

    static string Number(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    static string Printf(string format, double v) => Panels.UiSlider.Printf(format, v);
}

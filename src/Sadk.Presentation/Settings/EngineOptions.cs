using Sadk.Engine.Mods;
using Sadk.Engine.Settings;
using Sadk.Presentation.Rendering;

namespace Sadk.Presentation.Settings;

/// <summary>
/// The engine's tabs and sections of the options (<see cref="OptionsRegistry"/>, docs/remake/mods.md §6.2) and the registry the
/// options screens are made from: the engine's places first, then the mods' (<see cref="ModSettings.Tab"/>,
/// <see cref="ModSettings.Section"/>). The engine's tabs in their order: <c>graphics</c> (the display, the graphics preset and,
/// with the advanced graphics, the renderer's world settings under the original's <c>!VIDEO</c>), <c>shadows</c> and
/// <c>quality</c> (advanced only), <c>audio</c> (the original's <c>!AUDIO</c>), <c>keys</c> (the key bindings: the engine's
/// actions, then one section per mod with actions), <c>interface</c> (the language, the font, the advanced graphics switch).
/// </summary>
public static class EngineOptions
{
    /// <summary>
    /// The item of the language list (the text service's languages; not a setting of a section).
    /// </summary>
    public const string Language = "language";

    /// <summary>
    /// The item of the window's size (<see cref="WindowSettings.Width"/> and <see cref="WindowSettings.Height"/>, one control).
    /// </summary>
    public const string WindowSize = "window.size";

    /// <summary>
    /// The item of the graphics preset (<see cref="GraphicsPresets"/>; it sets many of the renderer's settings and is none itself).
    /// </summary>
    public const string Preset = "graphics.preset";

    /// <summary>
    /// The start of a key binding's item: <c>input:&lt;action&gt;</c>.
    /// </summary>
    public const string InputPrefix = "input:";

    /// <summary>
    /// The engine's tab ids in their order.
    /// </summary>
    public const string GraphicsTab = "graphics", ShadowsTab = "shadows", QualityTab = "quality", AudioTab = "audio", KeysTab = "keys",
        InterfaceTab = "interface";

    /// <summary>
    /// Other <c>tab</c> names of <c>engine.options</c> and the tab they open (the former screens' names among them).
    /// </summary>
    public static IReadOnlyDictionary<string, string> TabAliases { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["video"] = GraphicsTab, ["window"] = GraphicsTab, ["display"] = GraphicsTab, ["sound"] = AudioTab, ["input"] = KeysTab,
        ["camera"] = KeysTab, ["language"] = InterfaceTab,
    };

    /// <summary>
    /// The renderer's settings the options do not show: <c>Detail</c> (<c>cDetail</c>) and <c>TextureQuality</c>
    /// (<c>cTextureQuality</c>) are stored but do nothing yet (their [TODO]s in <see cref="RenderSettings"/>); the presets set them
    /// as the original's.
    /// </summary>
    public static IReadOnlyList<string> NotShownRender { get; } = new[] { nameof(RenderSettings.Detail), nameof(RenderSettings.TextureQuality) };

    /// <summary>
    /// The item of an engine setting: <c>&lt;section type&gt;.&lt;property&gt;</c>.
    /// </summary>
    public static string Item<T>(string property) where T : SettingsSection => $"{typeof(T).Name}.{property}";

    /// <summary>
    /// The engine's sections whose settings an item can name, by type name.
    /// </summary>
    public static IReadOnlyList<Type> Sections { get; } = new[]
    {
        typeof(RenderSettings), typeof(WindowSettings), typeof(AudioSettings), typeof(InterfaceSettings), typeof(NetworkSettings),
    };

    /// <summary>
    /// The run's object of an engine section type (<c>RenderSettings.Current</c>, ...), which the game keeps in <c>settings.xml</c>.
    /// </summary>
    public static SettingsSection CurrentOf(Type section) =>
        section == typeof(RenderSettings) ? RenderSettings.Current
        : section == typeof(WindowSettings) ? WindowSettings.Current
        : section == typeof(AudioSettings) ? AudioSettings.Current
        : section == typeof(InterfaceSettings) ? InterfaceSettings.Current
        : section == typeof(NetworkSettings) ? NetworkSettings.Current
        : throw new ArgumentException($"{section.Name} is no engine section of the options");

    /// <summary>
    /// The engine setting an item names (its section type and setting), or null for another item.
    /// </summary>
    public static (Type Section, SettingInfo Setting)? SettingOf(string item)
    {
        int dot = item.IndexOf('.');
        if (dot <= 0) return null;
        var type = Sections.FirstOrDefault(t => t.Name == item[..dot]);
        return type is not null && SettingsSchema.Of(type).Find(item[(dot + 1)..]) is { } s ? (type, s) : null;
    }

    /// <summary>
    /// The renderer's settings of a tab (<c>""</c> the world, <c>shadows</c>, <c>quality</c>) in their declared order, without
    /// <see cref="NotShownRender"/>.
    /// </summary>
    public static IEnumerable<SettingInfo> RenderOf(string tab) =>
        SettingsSchema.Of<RenderSettings>().Settings.Where(s => s.Tab == tab && !NotShownRender.Contains(s.Name));

    /// <summary>
    /// The options' tabs and sections: the engine's, then the mods' places.
    /// </summary>
    /// <param name="mods">the loaded mods' settings (null: none)</param>
    /// <param name="actions">the declared input actions in their order (<see cref="InputSettings.Actions"/>), for the keys tab</param>
    public static OptionsRegistry Build(ModSettings? mods, IReadOnlyList<string> actions)
    {
        var r = new OptionsRegistry();
        r.AddTab(GraphicsTab, "!engine.options.tab.graphics");
        r.AddTab(ShadowsTab, "!engine.options.tab.shadows");
        r.AddTab(QualityTab, "!engine.options.tab.quality");
        r.AddTab(AudioTab, "!engine.options.tab.audio");
        r.AddTab(KeysTab, "!engine.options.tab.keys");
        r.AddTab(InterfaceTab, "!engine.options.tab.interface");

        r.AddSection(GraphicsTab, "display", "!engine.options.group.display", new[]
        {
            WindowSize, Item<WindowSettings>(nameof(WindowSettings.Mode)), Item<WindowSettings>(nameof(WindowSettings.Screen)),
            Item<WindowSettings>(nameof(WindowSettings.VSync)), Item<WindowSettings>(nameof(WindowSettings.MaxFps)),
        });
        r.AddSection(GraphicsTab, "preset", "!engine.options.group.preset", new[] { Preset });
        // the original's !VIDEO group with the renderer's world settings
        r.AddSection(GraphicsTab, "video", "!VIDEO", RenderOf("").Select(s => Item<RenderSettings>(s.Name)), advanced: true);
        r.AddSection(ShadowsTab, "shadows", "!engine.options.group.shadows", RenderOf("shadows").Select(s => Item<RenderSettings>(s.Name)), advanced: true);
        r.AddSection(QualityTab, "quality", "!engine.options.group.quality", RenderOf("quality").Select(s => Item<RenderSettings>(s.Name)), advanced: true);
        // the original's four sliders first, then the remake's ambience and voice and the mute switch
        r.AddSection(AudioTab, "audio", "!AUDIO", new[]
        {
            nameof(AudioSettings.Master), nameof(AudioSettings.Music), nameof(AudioSettings.Effects), nameof(AudioSettings.Interface),
            nameof(AudioSettings.Ambience), nameof(AudioSettings.Voice), nameof(AudioSettings.MuteInBackground),
        }.Select(Item<AudioSettings>));
        foreach (var (id, owner, title, list) in KeyGroups(mods, actions))
            r.AddSection(KeysTab, id, title, list.Select(a => InputPrefix + a), owner);
        r.AddSection(InterfaceTab, "interface", "!engine.options.group.interface", new[]
        {
            Language, Item<InterfaceSettings>(nameof(InterfaceSettings.Font)), Item<InterfaceSettings>(nameof(InterfaceSettings.AdvancedGraphics)),
            Item<InterfaceSettings>(nameof(InterfaceSettings.OriginalCursor)),
        });
        if (mods is not null) r.AddMods(mods);
        return r;
    }

    /// <summary>
    /// The key sections: the engine's actions (<c>engine.</c>), then each mod's (an action belongs to the mod whose id it starts
    /// with; one of no known mod to its first name part), in the actions' order; each with its section id (<c>keys</c>, then
    /// <c>keys.&lt;owner&gt;</c>), owner and title.
    /// </summary>
    static List<(string Id, string Owner, string Title, List<string> Actions)> KeyGroups(ModSettings? mods, IReadOnlyList<string> actions)
    {
        var known = mods?.Mods ?? (IReadOnlyList<string>)Array.Empty<string>();
        string Owner(string action)
        {
            if (action.StartsWith("engine.", StringComparison.Ordinal)) return OptionsRegistry.Engine;
            return known.Where(m => action.StartsWith(m + ".", StringComparison.Ordinal)).OrderByDescending(m => m.Length).FirstOrDefault()
                ?? action.Split('.')[0];
        }
        var groups = new List<(string Id, string Owner, string Title, List<string> Actions)>();
        foreach (var a in actions)
        {
            var owner = Owner(a);
            int i = groups.FindIndex(g => g.Owner == owner);
            if (i < 0)
            {
                bool engine = owner == OptionsRegistry.Engine;
                groups.Add((engine ? "keys" : $"keys.{owner}", owner, engine ? "!engine.options.group.keys" : mods?.TitleOf(owner) ?? owner, new List<string>()));
                i = groups.Count - 1;
            }
            groups[i].Actions.Add(a);
        }
        return groups.OrderBy(g => g.Owner == OptionsRegistry.Engine ? 0 : 1).ToList();
    }

    /// <summary>
    /// The tab a <c>tab</c> name of <c>engine.options</c> stands for: a shown tab's id, an alias (<see cref="TabAliases"/>), or a
    /// section's id (its tab); null for none.
    /// </summary>
    public static string? TabNamed(OptionsRegistry r, IReadOnlyList<string> shownTabs, string name)
    {
        string? Shown(string id) => shownTabs.FirstOrDefault(t => string.Equals(t, id, StringComparison.OrdinalIgnoreCase));
        if (Shown(name) is { } tab) return tab;
        if (TabAliases.TryGetValue(name, out var alias) && Shown(alias) is { } aliased) return aliased;
        var section = r.Sections.FirstOrDefault(s => string.Equals(s.Id, name, StringComparison.OrdinalIgnoreCase));
        return section is null ? null : Shown(section.Tab);
    }
}

using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;
using Sadk.Presentation.Rendering;

namespace Sadk.Presentation.Settings;

/// <summary>
/// The engine's tabs and sections of the options (<see cref="OptionsRegistry"/>, docs/remake/mods.md §6.2) and the registry the
/// options screens are made from: the engine's places, then the mods' (<see cref="ModSettings.Tab"/>,
/// <see cref="ModSettings.Section"/>), then the key bindings. Every setting is shown, each exactly once; there is no simple
/// and advanced view (the maintainer, 2026-11-26: the options streamlined, related settings together, fewer tabs). The
/// engine's tabs in their order, after the original's option groups (<c>!VIDEO</c>, <c>!AUDIO</c>, <c>!INPUT</c>,
/// <c>!GAME</c>):
/// <list type="bullet">
/// <item><c>display</c>: the original's <c>!VIDEO</c> group (the window, the graphics preset, which sets many of the
/// renderer's settings at once, then the picture: scaling, anti-aliasing, texture filtering), the post effects and the
/// renderer's performance tuning;</item>
/// <item><c>graphics</c>: how the world is drawn: the landscape, the objects, the shadows, the water and its reflections;</item>
/// <item><c>audio</c>: the original's <c>!AUDIO</c> with the remake's ambience, voice and mute switch;</item>
/// <item><c>keys</c>: the mods' sections first (core.game's camera and mouse, the original's <c>!INPUT</c>), then the key
/// bindings: the engine's actions (the camera's), then one section per mod with actions;</item>
/// <item><c>game</c>: the interface (language, font, cursor), then the mods' game sections (core.game's <c>!GAME</c> with its
/// match settings, the rule switches of other mods).</item>
/// </list>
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
    public const string DisplayTab = "display", GraphicsTab = "graphics", AudioTab = "audio", KeysTab = "keys", GameTab = "game";

    /// <summary>
    /// Other <c>tab</c> names of <c>engine.options</c> and the tab they open (the former tabs' and screens' names among them).
    /// </summary>
    public static IReadOnlyDictionary<string, string> TabAliases { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["video"] = DisplayTab, ["window"] = DisplayTab, ["quality"] = DisplayTab, ["shadows"] = GraphicsTab, ["sound"] = AudioTab,
        ["input"] = KeysTab, ["controls"] = KeysTab, ["camera"] = KeysTab, ["interface"] = GameTab, ["language"] = GameTab,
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
    /// The settings sections the options find an item's setting in (<c>&lt;key&gt;.&lt;property&gt;</c>,
    /// <see cref="SettingsSectionEntry.Key"/>): the engine's own, each registered by its owner with the prefix of its controls'
    /// names, and those the loaded mods register (<see cref="ModContext.AddSettingsSection"/>, the host hands this registry to
    /// the mod set), which go with their mod (the run's objects, which the game keeps in <c>settings.xml</c>). The options
    /// builder, both options screens and core.game's options panel go through it, not through a list of section types.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static SettingsSections Sections { get; } = EngineSections();

    static SettingsSections EngineSections()
    {
        var sections = new SettingsSections();
        sections.Register(RenderSettings.Current, controlPrefix: "gfx");
        sections.Register(WindowSettings.Current, controlPrefix: "win");
        sections.Register(AudioSettings.Current, controlPrefix: "aud");
        sections.Register(InterfaceSettings.Current, controlPrefix: "ifc");
        sections.Register(NetworkSettings.Current, controlPrefix: "net");
        sections.Register(UpdateSettings.Current, controlPrefix: "upd");
        return sections;
    }

    /// <summary>
    /// The run's object of a registered section type (<c>RenderSettings.Current</c>, ...).
    /// </summary>
    public static SettingsSection CurrentOf(Type section) =>
        Sections.Of(section)?.Section ?? throw new ArgumentException($"{section.Name} is no registered section of the options");

    /// <summary>
    /// The registered setting an item names (its section type and setting), or null for another item.
    /// </summary>
    public static (Type Section, SettingInfo Setting)? SettingOf(string item) =>
        Sections.SettingOf(item) is var (entry, s) ? (entry.Type, s) : null;

    /// <summary>
    /// The renderer's settings on the options, by section: its tab, id and title, then its settings in their order. Every
    /// setting of <see cref="RenderSettings"/> but <see cref="NotShownRender"/> stands in one of them, once. The section
    /// <c>video</c> is the original's VIDEO group, which holds the window's settings and the graphics preset
    /// (<see cref="Preset"/>) before these, as the original's group holds the resolution and the display mode before its
    /// quality values.
    /// </summary>
    public static IReadOnlyList<(string Tab, string Id, string TitleKey, IReadOnlyList<string> Settings)> RenderSections { get; } =
        new (string, string, string, IReadOnlyList<string>)[]
        {
            (DisplayTab, "video", "!VIDEO", new[]
            {
                nameof(RenderSettings.RenderScale), nameof(RenderSettings.Upscaler), nameof(RenderSettings.FsrSharpness),
                nameof(RenderSettings.Msaa), nameof(RenderSettings.ScreenSpaceAA), nameof(RenderSettings.Taa),
                nameof(RenderSettings.Anisotropy), nameof(RenderSettings.MipmapBias),
            }),
            (DisplayTab, "effects", "!engine.options.group.effects", new[]
            {
                nameof(RenderSettings.Ssao), nameof(RenderSettings.SsaoIntensity), nameof(RenderSettings.SsaoRadius),
                nameof(RenderSettings.SsaoLightAffect), nameof(RenderSettings.DepthOfField), nameof(RenderSettings.DepthOfFieldStrength),
            }),
            (DisplayTab, "performance", "!engine.options.group.performance", new[]
            {
                nameof(RenderSettings.RegionBlocks), nameof(RenderSettings.ObjectVisibility), nameof(RenderSettings.Impostors),
            }),
            (GraphicsTab, "landscape", "!engine.options.group.landscape", new[]
            {
                nameof(RenderSettings.TerrainDetail), nameof(RenderSettings.TerrainLod), nameof(RenderSettings.GroundDetail),
                nameof(RenderSettings.TerrainOcclusion), nameof(RenderSettings.TerrainOcclusionStrength), nameof(RenderSettings.Sky),
                nameof(RenderSettings.Fog), nameof(RenderSettings.FogCurve), nameof(RenderSettings.FogOfWar),
            }),
            (GraphicsTab, "objects", "!engine.options.group.objects", new[]
            {
                nameof(RenderSettings.BuildingLod), nameof(RenderSettings.ObjectDetails), nameof(RenderSettings.CharacterLod),
                nameof(RenderSettings.CharacterOwnPhase), nameof(RenderSettings.PixelLight), nameof(RenderSettings.BlendedFoliage),
                nameof(RenderSettings.Particles), nameof(RenderSettings.StreetCrossings),
            }),
            (GraphicsTab, "shadows", "!engine.options.group.shadows", new[]
            {
                nameof(RenderSettings.Shadows), nameof(RenderSettings.ShadowQuality), nameof(RenderSettings.ShadowMapSize),
                nameof(RenderSettings.ShadowSplits), nameof(RenderSettings.ShadowFilter), nameof(RenderSettings.ShadowRange),
                nameof(RenderSettings.ShadowDarkness), nameof(RenderSettings.ShadowSoftness), nameof(RenderSettings.ShadowBlur),
            }),
            (GraphicsTab, "water", "!engine.options.group.water", new[]
            {
                nameof(RenderSettings.WaterLook), nameof(RenderSettings.Reflections), nameof(RenderSettings.ReflectionStrength),
                nameof(RenderSettings.MirrorQuality), nameof(RenderSettings.ReflectionDetail), nameof(RenderSettings.ReflectionScale),
                nameof(RenderSettings.ReflectionRange), nameof(RenderSettings.ReflectionRate), nameof(RenderSettings.ReflectObjects),
                nameof(RenderSettings.ReflectionShadows), nameof(RenderSettings.ReflectionFog), nameof(RenderSettings.MirrorMinDepth),
            }),
        };

    /// <summary>
    /// The options' tabs and sections: the engine's, then the mods' places, then the sections the mods registered (each where
    /// its declaration names, <see cref="OptionsRegistry.AddSections"/>), then the key bindings (after the mods' sections on
    /// the keys tab, so that the camera and mouse settings stand above the long lists of keys).
    /// </summary>
    /// <param name="mods">the loaded mods' settings (null: none)</param>
    /// <param name="actions">the declared input actions in their order (<see cref="InputSettings.Actions"/>), for the keys tab</param>
    public static OptionsRegistry Build(ModSettings? mods, IReadOnlyList<string> actions)
    {
        var r = new OptionsRegistry();
        r.AddTab(DisplayTab, "!engine.options.tab.display");
        r.AddTab(GraphicsTab, "!engine.options.tab.graphics");
        r.AddTab(AudioTab, "!engine.options.tab.audio");
        r.AddTab(KeysTab, "!engine.options.tab.keys");
        r.AddTab(GameTab, "!engine.options.tab.game");

        // the original's !VIDEO group: the window (its first control, cVideoMode, is the window's size), the preset, then the
        // renderer's picture settings
        var window = new[]
        {
            WindowSize, Item<WindowSettings>(nameof(WindowSettings.Mode)), Item<WindowSettings>(nameof(WindowSettings.Screen)),
            Item<WindowSettings>(nameof(WindowSettings.VSync)), Item<WindowSettings>(nameof(WindowSettings.MaxFps)), Preset,
        };
        foreach (var (tab, id, title, settings) in RenderSections)
        {
            var items = settings.Select(Item<RenderSettings>);
            r.AddSection(tab, id, title, id == "video" ? window.Concat(items) : items);
        }
        // the original's four sliders first, then the remake's ambience and voice and the mute switch
        r.AddSection(AudioTab, "audio", "!AUDIO", new[]
        {
            nameof(AudioSettings.Master), nameof(AudioSettings.Music), nameof(AudioSettings.Effects), nameof(AudioSettings.Interface),
            nameof(AudioSettings.Ambience), nameof(AudioSettings.Voice), nameof(AudioSettings.MuteInBackground),
        }.Select(Item<AudioSettings>));
        r.AddSection(GameTab, "interface", "!engine.options.group.interface", new[]
        {
            Language, Item<InterfaceSettings>(nameof(InterfaceSettings.Size)), Item<InterfaceSettings>(nameof(InterfaceSettings.Font)), Item<InterfaceSettings>(nameof(InterfaceSettings.OriginalCursor)),
            Item<InterfaceSettings>(nameof(InterfaceSettings.Performance)),
        });
        // a release's updates (UpdateSettings.Skipped is the dialog's, not an option)
        r.AddSection(GameTab, "updates", "!engine.options.group.updates", new[] { Item<UpdateSettings>(nameof(UpdateSettings.Mode)) });
        if (mods is not null) r.AddMods(mods);
        // the sections a mod registered (ModContext.AddSettingsSection), where each declares itself
        r.AddSections(Sections.Entries, mods is null ? null : mods.TitleOf);
        foreach (var (id, owner, title, list) in KeyGroups(mods, actions))
        {
            // a mod's section may have taken the id first
            var free = r.Sections.Any(s => s.Id == id) ? $"{id}.bindings" : id;
            r.AddSection(KeysTab, free, title, list.Select(a => InputPrefix + a), owner);
        }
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

using Sadk.Engine.Mods;

namespace Sadk.Engine.Settings;

/// <summary>
/// A tab of the options: its id (the <c>tab</c> of <c>engine.options</c>, the name sections are inserted by), its title (a text
/// key, or a title as it is shown) and who added it (<see cref="OptionsRegistry.Engine"/> or a mod's id).
/// </summary>
public sealed record OptionsTabInfo(string Id, string TitleKey, string Owner);

/// <summary>
/// A section of the options: a titled group of controls on a tab. Its items name what each control shows, in order: an engine
/// setting <c>&lt;section type&gt;.&lt;property&gt;</c> (<c>RenderSettings.Shadows</c>), a mod setting's full name
/// (<c>core.game.camera.scrollSpeed</c>), <c>input:&lt;action&gt;</c> for a key binding, or a control of the engine's own that
/// the options screens know by name (the language, the window's size, the graphics preset).
/// </summary>
/// <param name="Id">unique among the sections (an options screen names its group after it)</param>
/// <param name="Tab">the tab it stands on</param>
/// <param name="TitleKey">a text key, or a title as it is shown</param>
/// <param name="Owner"><see cref="OptionsRegistry.Engine"/> or the mod's id</param>
/// <param name="Items">what its controls show, in order</param>
/// <param name="Advanced">shown only while the advanced graphics are switched on (renderer.md §19)</param>
public sealed record OptionsSectionInfo(string Id, string Tab, string TitleKey, string Owner, IReadOnlyList<string> Items, bool Advanced);

/// <summary>
/// The options' tabs and sections (docs/remake/mods.md §6.2, "Where a mod's settings show"): an open registry in which the
/// engine's tabs and every tab a mod adds are equal and any mod may insert a section into any of them. Tabs stand in the order
/// they were added (the engine's first, then the mods' in load order), the sections of a tab in the order they were inserted
/// (the engine's first, then the mods' in load order); there is no other ordering. There is no tab for mods as such: a mod that
/// names no place gets a tab of its own under its title. Only the place in the menu comes from here: who owns a setting, where
/// it is stored and its scope are the setting's own (<see cref="SettingsSection"/>, <see cref="ModSettings"/>).
/// <para>
/// Both options screens are made from it: core.game's panel in the original's look and the engine's own screen.
/// </para>
/// </summary>
public sealed class OptionsRegistry
{
    /// <summary>
    /// The owner of the engine's tabs and sections.
    /// </summary>
    public const string Engine = EngineIds.Owner;

    readonly List<OptionsTabInfo> tabs = new();
    readonly List<OptionsSectionInfo> sections = new();
    readonly List<string> problems = new();

    public IReadOnlyList<OptionsTabInfo> Tabs => tabs;
    public IReadOnlyList<OptionsSectionInfo> Sections => sections;

    /// <summary>
    /// What a mod's placement had wrong (a tab added twice, a section id already taken), one line each; the options are made
    /// all the same.
    /// </summary>
    public IReadOnlyList<string> Problems => problems;

    /// <summary>
    /// The tab of that id, or null.
    /// </summary>
    public OptionsTabInfo? Tab(string id) => tabs.FirstOrDefault(t => t.Id == id);

    /// <summary>
    /// Adds a tab after the ones added so far; an id already taken throws.
    /// </summary>
    public OptionsTabInfo AddTab(string id, string titleKey, string owner = Engine)
    {
        if (Tab(id) is not null) throw new InvalidOperationException($"options tab {id} added twice");
        var t = new OptionsTabInfo(id, titleKey, owner);
        tabs.Add(t);
        return t;
    }

    /// <summary>
    /// Inserts a section after the sections inserted so far; a tab not added or an id already taken throws.
    /// </summary>
    public OptionsSectionInfo AddSection(string tab, string id, string titleKey, IEnumerable<string> items, string owner = Engine,
                                         bool advanced = false)
    {
        if (Tab(tab) is null) throw new InvalidOperationException($"options section {id}: no tab {tab}");
        if (sections.Any(s => s.Id == id)) throw new InvalidOperationException($"options section {id} inserted twice");
        var s = new OptionsSectionInfo(id, tab, titleKey, owner, items.ToList(), advanced);
        sections.Add(s);
        return s;
    }

    /// <summary>
    /// A tab's sections in their order; <paramref name="advanced"/> false leaves out the advanced ones.
    /// </summary>
    public IEnumerable<OptionsSectionInfo> SectionsOf(string tab, bool advanced = true) =>
        sections.Where(s => s.Tab == tab && (advanced || !s.Advanced));

    /// <summary>
    /// The tabs that have a section to show (<paramref name="advanced"/> false: one that is not advanced), in their order.
    /// </summary>
    public IEnumerable<OptionsTabInfo> Shown(bool advanced) => tabs.Where(t => SectionsOf(t.Id, advanced).Any(s => s.Items.Count > 0));

    /// <summary>
    /// Adds the mods' places (<see cref="ModSettings.Tab"/>, <see cref="ModSettings.Section"/>) after what is there: first every
    /// mod's tabs in load order, so that a mod may name the tab of a mod loaded after it, then every mod's sections in load
    /// order. A section lists the mod's user and startup settings (match settings are the host's, set in the pre-game room);
    /// one without them is left out. A section that names no tab, or a tab no one added, goes onto a tab of its mod's own (its
    /// id the mod's, titled by <paramref name="titleOf"/>, made at the mod's first such section). A section id already taken
    /// becomes <c>&lt;mod id&gt;.&lt;id&gt;</c>.
    /// </summary>
    /// <param name="mods">the loaded mods' settings</param>
    /// <param name="titleOf">a mod's title (its manifest's; <see cref="ModSettings.TitleOf"/>)</param>
    public void AddMods(ModSettings mods, Func<string, string>? titleOf = null)
    {
        titleOf ??= mods.TitleOf;
        var order = mods.Mods.ToList();
        int Rank(string mod) => order.IndexOf(mod) is var i and >= 0 ? i : order.Count;
        foreach (var t in mods.Tabs.OrderBy(t => Rank(t.ModId)))
        {
            if (Tab(t.Id) is not null)
            {
                problems.Add($"{t.ModId}: options tab {t.Id} is there already; its sections go there");
                continue;
            }
            AddTab(t.Id, t.TitleKey, t.ModId);
        }
        foreach (var s in mods.Sections.OrderBy(s => Rank(s.ModId)))
        {
            var items = s.Settings.Where(n => mods.Find(n)?.Scope is SettingScope.User or SettingScope.Startup).ToList();
            if (items.Count == 0) continue;
            string tab = s.Tab is { } named && Tab(named) is not null ? named : OwnTab(s.ModId, titleOf);
            string id = sections.Any(x => x.Id == s.Id) ? $"{s.ModId}.{s.Id}" : s.Id;
            if (sections.Any(x => x.Id == id))
            {
                problems.Add($"{s.ModId}: options section {s.Id} is there already; left out");
                continue;
            }
            AddSection(tab, id, s.TitleKey ?? titleOf(s.ModId), items, s.ModId, s.Advanced);
        }
    }

    // a mod's own tab: its id the mod's (another if a tab has that id and is not the mod's)
    string OwnTab(string mod, Func<string, string> titleOf)
    {
        var id = mod.Length > 0 ? mod : "settings";
        if (Tab(id) is { } t)
        {
            if (t.Owner == mod) return id;
            id = $"{id}.settings";
            if (Tab(id) is not null) return id;
        }
        AddTab(id, titleOf(mod), mod);
        return id;
    }
}

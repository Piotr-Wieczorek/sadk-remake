using Sadk.Engine.Mods;

namespace Sadk.Engine.Settings;

/// <summary>
/// One registered settings section (<see cref="SettingsSections"/>): the object whose values the options show and change, who
/// registered it, and the prefix of its controls' names in core.game's options panel (<c>gfx</c>: <c>gfxShadows</c>).
/// </summary>
[ModApi(Since = "0.4")]
public sealed record SettingsSectionEntry(SettingsSection Section, string Owner, string ControlPrefix)
{
    /// <summary>
    /// The section's type.
    /// </summary>
    public Type Type => Section.GetType();

    /// <summary>
    /// The section's name as an options item names it: its type's name (<c>RenderSettings</c>).
    /// </summary>
    public string Name => Type.Name;

    /// <summary>
    /// Its settings (<see cref="SettingsSchema"/>).
    /// </summary>
    public SettingsSchema Schema => SettingsSchema.Of(Type);
}

/// <summary>
/// The settings sections the options show (docs/remake/mods.md §6.2): each registered by its owner, as a mod's settings are
/// declared by their mod, in the order of registration, so that the options builder and both options screens find an
/// engine setting through the registry (an item <c>&lt;section type&gt;.&lt;property&gt;</c>, <see cref="SettingOf"/>) instead of
/// knowing the section types. The engine registers its own (<c>EngineOptions.Sections</c>); what a section keeps in the game's
/// settings file is the host's to bind (<see cref="GameFolderSettings.Bind"/>).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SettingsSections
{
    readonly List<SettingsSectionEntry> entries = new();

    /// <summary>
    /// The sections in the order they were registered.
    /// </summary>
    public IReadOnlyList<SettingsSectionEntry> Entries => entries;

    /// <summary>
    /// Registers a section after the ones registered so far. <paramref name="controlPrefix"/> null takes the first three letters
    /// of its element in lower case. A second section of the same type or name throws.
    /// </summary>
    public SettingsSectionEntry Register(SettingsSection section, string owner = OptionsRegistry.Engine, string? controlPrefix = null)
    {
        var type = section.GetType();
        if (entries.Any(e => e.Type == type || e.Name == type.Name)) throw new InvalidOperationException($"settings section {type.Name} registered twice");
        var schema = SettingsSchema.Of(type);
        var entry = new SettingsSectionEntry(section, owner, controlPrefix ?? schema.Element[..Math.Min(3, schema.Element.Length)].ToLowerInvariant());
        entries.Add(entry);
        return entry;
    }

    /// <summary>
    /// The section of a type, or null.
    /// </summary>
    public SettingsSectionEntry? Of(Type type) => entries.FirstOrDefault(e => e.Type == type);

    /// <summary>
    /// The section an item's first part names (its type's name), or null.
    /// </summary>
    public SettingsSectionEntry? Named(string name) => entries.FirstOrDefault(e => e.Name == name);

    /// <summary>
    /// The registered section and setting an options item names (<c>&lt;section type&gt;.&lt;property&gt;</c>), or null for another
    /// item.
    /// </summary>
    public (SettingsSectionEntry Section, SettingInfo Setting)? SettingOf(string item)
    {
        int dot = item.IndexOf('.');
        if (dot <= 0) return null;
        return Named(item[..dot]) is { } e && e.Schema.Find(item[(dot + 1)..]) is { } s ? (e, s) : null;
    }

    /// <summary>
    /// The options item of a section's setting: <c>&lt;section type&gt;.&lt;property&gt;</c>.
    /// </summary>
    public static string Item(Type section, string property) => $"{section.Name}.{property}";
}

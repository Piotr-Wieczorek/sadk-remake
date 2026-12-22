using System.Text;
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
    /// The section's type's name (<c>RenderSettings</c>).
    /// </summary>
    public string Name => Type.Name;

    /// <summary>
    /// The section's key, by which its options items name it (<see cref="Item"/>): an engine section's its type's name
    /// (<c>RenderSettings</c>), another owner's <c>&lt;owner&gt;/&lt;element&gt;</c> (<c>mymod/Mist</c>), the place it is kept in
    /// the settings file under its owner (<see cref="GameFolderSettings"/>). Two owners' sections of one element or one type
    /// name have two keys.
    /// </summary>
    public string Key => Owner == OptionsRegistry.Engine ? Name : $"{Owner}/{Schema.Element}";

    /// <summary>
    /// Its settings (<see cref="SettingsSchema"/>).
    /// </summary>
    public SettingsSchema Schema => SettingsSchema.Of(Type);

    /// <summary>
    /// The options item of one of its settings: <c>&lt;key&gt;.&lt;property&gt;</c> (<c>RenderSettings.Shadows</c>,
    /// <c>mymod/Mist.Density</c>).
    /// </summary>
    public string Item(string property) => $"{Key}.{property}";

    /// <summary>
    /// A setting's descriptor as this section's owner has it: an engine section's as the schema describes it
    /// (<see cref="SettingInfo.Descriptor"/>), another owner's owned by it and named by its item (<see cref="Item"/>).
    /// </summary>
    public SettingDescriptor Descriptor(SettingInfo setting) =>
        Owner == OptionsRegistry.Engine ? setting.Descriptor : setting.Descriptor with { Owner = Owner, Name = Item(setting.Name) };
}

/// <summary>
/// The settings sections the options show (docs/remake/mods.md §6.2): each registered by its owner, as a mod's settings are
/// declared by their mod, in the order of registration, so that the options builder and both options screens find a setting
/// through the registry (an item <c>&lt;key&gt;.&lt;property&gt;</c>, <see cref="SettingOf"/>) instead of knowing the section
/// types. The engine registers its own (<c>EngineOptions.Sections</c>); a mod registers its own through its context
/// (<see cref="ModContext.AddSettingsSection"/>), which takes it away again when the mod unloads. What a section keeps in
/// the game's settings file is the host's to bind (<see cref="GameFolderSettings.Bind(SettingsSection)"/>,
/// <see cref="GameFolderSettings.Follow"/>), and where a mod's section stands in the options is its own declaration
/// (<see cref="SettingsSectionAttribute.Tab"/>, <see cref="OptionsRegistry.AddSections"/>).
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
    /// Raised after a section was registered.
    /// </summary>
    public event Action<SettingsSectionEntry>? Registered;

    /// <summary>
    /// Raised after a section was taken away (<see cref="Remove"/>).
    /// </summary>
    public event Action<SettingsSectionEntry>? Removed;

    /// <summary>
    /// Registers a section after the ones registered so far. <paramref name="controlPrefix"/> null takes, for the engine's,
    /// the first three letters of its element in lower case, for another owner's <c>sec</c> with the owner and the element
    /// (<c>secmymod_Mist_</c>). A second section of the same type, or of the same key (<see cref="SettingsSectionEntry.Key"/>),
    /// throws.
    /// </summary>
    public SettingsSectionEntry Register(SettingsSection section, string owner = OptionsRegistry.Engine, string? controlPrefix = null)
    {
        var type = section.GetType();
        var schema = SettingsSchema.Of(type);
        var entry = new SettingsSectionEntry(section, owner, controlPrefix ?? DefaultPrefix(owner, schema.Element));
        if (entries.Any(e => e.Type == type || e.Key == entry.Key)) throw new InvalidOperationException($"settings section {entry.Key} registered twice");
        entries.Add(entry);
        Registered?.Invoke(entry);
        return entry;
    }

    static string DefaultPrefix(string owner, string element)
    {
        if (owner == OptionsRegistry.Engine) return element[..Math.Min(3, element.Length)].ToLowerInvariant();
        var b = new StringBuilder("sec");
        foreach (var c in $"{owner}_{element}_") b.Append(char.IsAsciiLetterOrDigit(c) ? c : '_');
        return b.ToString();
    }

    /// <summary>
    /// Takes a registered section away (a mod that unloads: its context does it); false when it was not registered.
    /// </summary>
    public bool Remove(SettingsSectionEntry entry)
    {
        if (!entries.Remove(entry)) return false;
        Removed?.Invoke(entry);
        return true;
    }

    /// <summary>
    /// The section of a type, or null.
    /// </summary>
    public SettingsSectionEntry? Of(Type type) => entries.FirstOrDefault(e => e.Type == type);

    /// <summary>
    /// The section of a key (<see cref="SettingsSectionEntry.Key"/>: an engine section's type name, another owner's
    /// <c>&lt;owner&gt;/&lt;element&gt;</c>), or null.
    /// </summary>
    public SettingsSectionEntry? Named(string name) => entries.FirstOrDefault(e => e.Key == name);

    /// <summary>
    /// The registered section and setting an options item names (<c>&lt;key&gt;.&lt;property&gt;</c>), or null for another
    /// item.
    /// </summary>
    public (SettingsSectionEntry Section, SettingInfo Setting)? SettingOf(string item)
    {
        int dot = item.LastIndexOf('.');
        if (dot <= 0) return null;
        return Named(item[..dot]) is { } e && e.Schema.Find(item[(dot + 1)..]) is { } s ? (e, s) : null;
    }

    /// <summary>
    /// The options item of an engine section's setting: <c>&lt;section type&gt;.&lt;property&gt;</c> (another owner's:
    /// <see cref="SettingsSectionEntry.Item"/>).
    /// </summary>
    public static string Item(Type section, string property) => $"{section.Name}.{property}";
}

namespace Sadk.Engine.Mods;

/// <summary>
/// A section of a mod's settings in the options (<see cref="ModSettings.Section"/>): its id, its title (null: the mod's title),
/// the tab it is inserted into (null: a tab of the mod's own), and its settings' full names in their declaration order.
/// </summary>
public sealed class ModOptionsSection
{
    readonly List<string> settings = new();

    internal ModOptionsSection(string modId, string id, string? titleKey, string? tab)
    {
        ModId = modId;
        Id = id;
        TitleKey = titleKey;
        Tab = tab;
    }

    public string ModId { get; }
    public string Id { get; }
    public string? TitleKey { get; }
    public string? Tab { get; }
    public IReadOnlyList<string> Settings => settings;

    internal void Add(string name) => settings.Add(name);
}

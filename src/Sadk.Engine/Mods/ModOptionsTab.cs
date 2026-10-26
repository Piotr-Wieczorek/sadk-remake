namespace Sadk.Engine.Mods;

/// <summary>
/// A tab a mod adds to the options (<see cref="ModSettings.Tab"/>): its id, by which any mod puts a section into it, and its
/// title (a text key, or a title as it is shown).
/// </summary>
public sealed record ModOptionsTab(string ModId, string Id, string TitleKey);

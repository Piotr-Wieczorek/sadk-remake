using Sadk.Engine.Data;

namespace Sadk.Engine.Mods;

/// <summary>
/// A kind of file in a mod's folder (mods.md §2, §9.1) and what it means for a match: whether a mod that has one changes the
/// simulation (it is in the match set, <see cref="ModSource.ChangesSimulationIn"/>), and whether the file is part of the mod's
/// content hash (<see cref="ModSource.ContentHashOf"/>), which peers compare.
/// </summary>
/// <param name="Name">the kind's name, for messages and tests</param>
/// <param name="Matches">whether a file key (<see cref="Assets.LogicalPath.Key"/>, relative to the mod's folder) is of the kind</param>
/// <param name="AffectsSimulation">a mod with such a file changes the simulation</param>
/// <param name="InHash">such a file is part of the content hash</param>
[ModApi(Since = "0.3")]
public sealed record ModContentKind(string Name, Func<string, bool> Matches, bool AffectsSimulation, bool InHash);

/// <summary>
/// The one table of the kinds of files in a mod's folder that reach the simulation (mods.md §2, §9.1): the match-set decision
/// (<see cref="ModSource.ChangesSimulationIn"/>) and the content hash (<see cref="ModSource.ContentHashOf"/>) both read it, so a
/// new kind is one row here and cannot reach one decision and miss the other. A key is of the first kind that matches it;
/// a key of none is neither (assets, patches, maps, client code). The data stage's files (<see cref="ModSet.DataFiles"/>)
/// and the definitions (<see cref="ModSet.DefinitionFiles"/>) are named by their kinds' rows. The simulation code a manifest
/// names (assemblies, source parts) is the manifest's, not a folder kind (<see cref="ModManifest.HasSimulationCode"/>).
/// </summary>
[ModApi(Since = "0.3")]
public static class ModContentKinds
{
    /// <summary>
    /// The data stage's scripts (<c>data/data.lua</c>, <c>data/data-updates.lua</c>, <c>data/data-final-fixes.lua</c>).
    /// </summary>
    public static readonly ModContentKind DataScripts = new("data-stage scripts", IsDataScript, AffectsSimulation: true, InHash: true);

    /// <summary>
    /// The rest of <c>data/</c>: <c>data/settings.lua</c> only declares settings, other files are what the scripts read.
    /// </summary>
    public static readonly ModContentKind DataFolder = new("data folder", k => k.StartsWith("data/", StringComparison.Ordinal),
        AffectsSimulation: false, InHash: true);

    /// <summary>
    /// The XML definitions: <c>defs/*.xml</c> directly in <c>defs/</c> (mods.md §14.1).
    /// </summary>
    public static readonly ModContentKind Definitions = new("definitions", IsDefinition, AffectsSimulation: true, InHash: true);

    /// <summary>
    /// The rest of <c>defs/</c>.
    /// </summary>
    public static readonly ModContentKind DefinitionsFolder = new("definitions folder",
        k => k.StartsWith(XmlDefinitions.Folder, StringComparison.Ordinal), AffectsSimulation: false, InHash: true);

    /// <summary>
    /// Lua libraries under <c>scripts/</c>: map scripts of a match require them.
    /// </summary>
    public static readonly ModContentKind Scripts = new("scripts", k => k.StartsWith("scripts/", StringComparison.Ordinal),
        AffectsSimulation: true, InHash: true);

    /// <summary>
    /// Libraries directly in <c>bin/</c> (<c>bin/*.dll</c>) that simulation code may load; the hash leaves out the ones the
    /// manifest names as client code and stale builds of a source part (<see cref="ModSource.ContentHashOf"/>).
    /// </summary>
    public static readonly ModContentKind Libraries = new("libraries", IsLibrary, AffectsSimulation: false, InHash: true);

    /// <summary>
    /// The kinds, most specific first.
    /// </summary>
    public static IReadOnlyList<ModContentKind> All { get; } = new[] { DataScripts, DataFolder, Definitions, DefinitionsFolder, Scripts, Libraries };

    /// <summary>
    /// The kind of a file key, or null for a file that does not reach the simulation.
    /// </summary>
    public static ModContentKind? Of(string key)
    {
        foreach (var kind in All)
            if (kind.Matches(key)) return kind;
        return null;
    }

    /// <summary>
    /// Whether a mod with that file changes the simulation.
    /// </summary>
    public static bool AffectsSimulation(string key) => Of(key) is { AffectsSimulation: true };

    /// <summary>
    /// Whether that file is part of the mod's content hash (before the manifest's exclusions of <see cref="Libraries"/>).
    /// </summary>
    public static bool InHash(string key) => Of(key) is { InHash: true };

    static bool IsDataScript(string key)
    {
        foreach (var (_, file) in ModSet.DataFiles)
            if (key == file) return true;
        return false;
    }

    /// <summary>
    /// A definitions file: <c>defs/&lt;name&gt;.xml</c>, not in a subfolder.
    /// </summary>
    internal static bool IsDefinition(string key) =>
        key.StartsWith(XmlDefinitions.Folder, StringComparison.Ordinal) && key.EndsWith(".xml", StringComparison.Ordinal)
        && key.IndexOf('/', XmlDefinitions.Folder.Length) < 0;

    /// <summary>
    /// A library the mod ships: an assembly directly in its <c>bin/</c>, where its load context finds it.
    /// </summary>
    internal static bool IsLibrary(string key) =>
        key.StartsWith("bin/", StringComparison.Ordinal) && key.EndsWith(".dll", StringComparison.Ordinal) && key.IndexOf('/', 4) < 0;
}

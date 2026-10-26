namespace Sadk.Formats.Install;

/// <summary>
/// A file reference as the original's data and code write it, and the paths it names (docs/remake/assets.md §5.2, §5.4).
/// <c>[data]</c> stands for the data folder <c>data\game</c>: <c>[data]\map\textures\x.dds</c> names the file
/// <c>map/textures/x.dds</c> below it, the logical path <c>game/map/textures/x.dds</c>. Backslashes and slashes are the same,
/// <c>[data]</c> is matched in any case, surrounding white space and the separators after <c>[data]</c> go; the rest keeps its
/// spelling (the lookups compare without regard to case).
/// <para>
/// The forms in the shipped data: <c>[data]\dir\file</c> (nearly all), <c>[data]/dir/file</c> (<c>settings/projectiles.xml</c>,
/// the lobby's body parts), and three colour ramps of <c>character/color_slots.xml</c> written
/// <c>data\character\colormaps\skin_*_table.tga</c> without the prefix, which every Egyptian settler uses: the original finds
/// them by a rule not read yet ([TODO] animation-models.md §6.3, open question 17); they are read below <c>[data]</c>
/// (<see cref="WithDataPrefix"/>). References into a wrong folder (<c>[data]\game\scripts\...</c>,
/// <c>[data]\scripts\campaignMaps\...</c>) are found only by the original's bare-name rule (<see cref="BareNameIndex"/>).
/// </para>
/// </summary>
public static class OriginalReference
{
    /// <summary>
    /// The prefix that stands for the data folder.
    /// </summary>
    public const string DataPrefix = "[data]";

    /// <summary>
    /// The logical folder <see cref="DataPrefix"/> stands for (the original's <c>data\game</c>).
    /// </summary>
    public const string DataFolder = "game";

    /// <summary>
    /// Whether the reference starts with <c>[data]</c>.
    /// </summary>
    public static bool IsBelowData(string reference) => Slashed(reference).StartsWith(DataPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The path below the data folder the reference names, with slashes: <c>[data]\map\x.dds</c> → <c>map/x.dds</c>. A reference
    /// without <c>[data]</c> is taken as written, as below the data folder (how the settings files' references are read):
    /// <c>map\x.dds</c> → <c>map/x.dds</c>.
    /// </summary>
    public static string BelowData(string reference)
    {
        var p = Slashed(reference);
        if (p.StartsWith(DataPrefix, StringComparison.OrdinalIgnoreCase)) p = p[DataPrefix.Length..];
        return p.TrimStart('/');
    }

    /// <summary>
    /// The logical path of the file the reference names below the data folder: <c>[data]\map\x.dds</c> →
    /// <c>game/map/x.dds</c> (<see cref="BelowData"/>).
    /// </summary>
    public static string ToLogical(string reference) => DataFolder + "/" + BelowData(reference);

    /// <summary>
    /// A reference written <c>data\...</c> without the prefix, read below <c>[data]</c>: <c>data\character\x.tga</c> →
    /// <c>[data]/character/x.tga</c>; null for any other. A lookup tries it after the reference as written.
    /// </summary>
    public static string? WithDataPrefix(string reference)
    {
        var p = Slashed(reference);
        return p.StartsWith("data/", StringComparison.OrdinalIgnoreCase) ? DataPrefix + p[4..] : null;
    }

    /// <summary>
    /// The paths below the data folder a settings file's reference may name, in the order a lookup tries them: the reference
    /// as written (<see cref="BelowData"/>), then its reading below <c>[data]</c> (<see cref="WithDataPrefix"/>) where it has one.
    /// </summary>
    public static IEnumerable<string> Readings(string reference)
    {
        yield return BelowData(reference);
        if (WithDataPrefix(reference) is { } other) yield return BelowData(other);
    }

    static string Slashed(string reference) => reference.Replace('\\', '/').Trim();
}

using System.Globalization;
using System.Text;
using Sadk.Engine.Assets;
using Sadk.Formats.Text;

namespace Core.Game.Rendering.FreeGame;

/// <summary>
/// A map of the map chooser: the package's logical path and name, its title (the translation of its title key), the
/// manifest's player count and size, and whether the name starts with <c>MP_</c> (the shipped multiplayer maps).
/// </summary>
public sealed record FreeGameMap(string Path, string Name, string Title, int Players, int Width, int Height)
{
    /// <summary>
    /// <c>MapListEntry.isMp</c>: the name starts with <c>MP_</c> (case-sensitive, S 00614ec0).
    /// </summary>
    public bool IsMp => Name.StartsWith("MP_", StringComparison.Ordinal);

    /// <summary>
    /// The map is not of the installation: the player's own or a mod's.
    /// </summary>
    public bool Added { get; init; }

    /// <summary>
    /// The title as the panel's <c>MapName</c> shows it: cut before its first <c>(</c> when that is not at position 0
    /// (<c>Fata Morgana (2 Spieler)</c> → <c>Fata Morgana </c>; <c>SetMap</c> S 005e8410).
    /// </summary>
    public string ShortTitle => Title.IndexOf('(') is > 0 and var at ? Title[..at] : Title;
}

/// <summary>
/// The map chooser's list (<c>SelectMapDialog::RefreshMapList</c> S 00615370, <c>MapSelect_FillMapList</c> S 00614ec0;
/// frontend-screens.md §3.5) from the converted map packages (docs/remake/assets.md §7): the packages whose manifest has
/// <c>type="free"</c> (the original's map type 0, <c>maps\freeGameMaps\</c>), each titled by the translation of its title key
/// (the package's own <c>locale/&lt;lang&gt;/map.txt</c> in the player's language, then the installation's, then the game's
/// tables, then the name), sorted as <c>MapListEntry::Less</c> S 00612ec0 sorts: the names without <c>MP_</c> first, then by
/// title, ordinal. The original sorts its user maps (type 3) apart and after these; the remake's packages from mods are one
/// list with the installation's.
/// </summary>
public static class FreeGameMaps
{
    /// <summary>
    /// The manifest's map type of a free-game map.
    /// </summary>
    public const string FreeType = "free";

    /// <summary>
    /// The picture a package carries for the panel (the original's <c>&lt;name&gt;.bmp</c>, 128 × 128).
    /// </summary>
    public const string PreviewFile = "preview.png";

    /// <param name="vfs">the game's file system</param>
    /// <param name="language">the player's language</param>
    /// <param name="baseLanguage">the installation's language</param>
    /// <param name="fetch">a game-scope text lookup, for a title key the package does not translate</param>
    public static IReadOnlyList<FreeGameMap> List(VirtualFileSystem vfs, string language, string baseLanguage, Func<string, string>? fetch = null)
    {
        var maps = new List<FreeGameMap>();
        foreach (var entry in vfs.Enumerate(AssetKinds.Map))
        {
            try
            {
                using var package = MapPackage.Open(vfs, entry);
                var root = package.Manifest.Root;
                if (root is null || !string.Equals((string?)root.Attribute("type"), FreeType, StringComparison.Ordinal)) continue;
                var name = package.Name.Length > 0 ? package.Name : System.IO.Path.GetFileNameWithoutExtension(entry.Path);
                var key = (string?)root.Attribute("titleKey") ?? name;
                maps.Add(new FreeGameMap(entry.Path, name, Title(package.Files, key, language, baseLanguage, fetch),
                    Int(root, "players"), Int(root, "width"), Int(root, "height"))
                    { Added = entry.Layer.Name != "install" });
            }
            catch (Exception e) when (e is IOException or InvalidDataException or System.Xml.XmlException)
            {
                // a broken package is left out of the list; the asset check reports it
            }
        }
        return Sort(maps);
    }

    /// <summary>
    /// <c>MapListEntry::Less</c>: <c>isMp</c> false first, then the title, ordinal.
    /// </summary>
    public static IReadOnlyList<FreeGameMap> Sort(IEnumerable<FreeGameMap> maps) =>
        maps.OrderBy(m => m.IsMp).ThenBy(m => m.Title, StringComparer.Ordinal).ToList();

    /// <summary>
    /// The package's preview picture (PNG bytes), or null when it has none.
    /// </summary>
    public static byte[]? Preview(VirtualFileSystem vfs, string path)
    {
        if (vfs.Resolve(path, AssetKinds.Map) is not { } entry) return null;
        using var package = MapPackage.Open(vfs, entry);
        return package.Files.Find(PreviewFile) is { } p ? package.Files.ReadAllBytes(p) : null;
    }

    static string Title(VirtualFileSystem files, string key, string language, string baseLanguage, Func<string, string>? fetch)
    {
        foreach (var lang in new[] { language, baseLanguage })
        {
            if (string.IsNullOrEmpty(lang) || files.Find($"locale/{lang}/map.txt") is not { } table) continue;
            var text = Encoding.UTF8.GetString(files.ReadAllBytes(table));
            foreach (var (k, v) in TextTable.Entries(text))
                if (k == key) return v;
        }
        return fetch?.Invoke(key) ?? key;
    }

    static int Int(System.Xml.Linq.XElement e, string name) =>
        int.TryParse((string?)e.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
}

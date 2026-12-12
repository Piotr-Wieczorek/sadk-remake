using System.Security.Cryptography;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Formats.Map;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A map's world part as a world is built from it: the package's logical path, the hash of the bytes read (the
/// simulation's input), the parsed map.
/// </summary>
/// <param name="Ref">what a setup names: the package's logical path and the hash of its world part</param>
/// <param name="Map">the parsed world part</param>
/// <param name="HasScript">the package carries a map script (<c>script/&lt;name&gt;.lua</c>)</param>
public sealed record LoadedMap(MapRef Ref, S2mMap Map, bool HasScript)
{
    /// <summary>
    /// The package's type from its <c>map.xml</c> (<c>free</c>, <c>campaign</c>; docs/remake/assets.md §7); empty when it has none.
    /// </summary>
    public string Type { get; init; } = "";

    /// <summary>
    /// The map script (<c>script/&lt;name&gt;.lua</c>), null without one.
    /// </summary>
    public MapScriptFile? Script { get; init; }

    /// <summary>
    /// The package's other script files (cutscene paths), by bare name for <c>Default.CallScript</c>.
    /// </summary>
    public IReadOnlyList<MapScriptFile> ScriptFiles { get; init; } = Array.Empty<MapScriptFile>();

    /// <summary>
    /// The package's C# scripts (<c>script/*.cs</c>, docs/remake/map-editor.md §6.2) as the files' bytes, in path order.
    /// </summary>
    public IReadOnlyList<MapScriptFile> CodeFiles { get; init; } = Array.Empty<MapScriptFile>();

    /// <summary>
    /// A campaign map: the original starts it with map type 1, which reads the slots stored in the map
    /// (<c>nMenu::Main::StartCampaignMap</c> S 005df2c0; players-victory.md §3.4).
    /// </summary>
    public bool IsCampaign => string.Equals(Type, "campaign", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What a world needs to run the map's script (<see cref="WorldInputs.Script"/>): null for a map without one.
    /// </summary>
    public MapScriptSource? ScriptSource(VirtualFileSystem files, MatchScriptSupport support, Action<string>? log = null) =>
        Script is null ? null : new MapScriptSource(Script, files, support) { PackageFiles = ScriptFiles, Log = log };
}

/// <summary>
/// An installed map package as a network session finds it by its GUID (<see cref="MatchMaps.FindByGuid"/>).
/// </summary>
/// <param name="Path">the package's logical path, what <see cref="MatchMaps.Load(VirtualFileSystem, Registry.Registry, string)"/> takes</param>
/// <param name="Name">the map's name (the original's file name without the extension), what the session's map name becomes</param>
public sealed record InstalledMap(string Path, string Name);

/// <summary>
/// Finds and reads the world part of a map package for a world (docs/remake/assets.md §7): the <c>world/&lt;name&gt;.s2m</c> of a
/// <c>.sadkmap</c> in the file system, with the overlays mods lay over the package, and the sections beside it
/// (<see cref="S2mMap.Sections"/>). The hash in the <see cref="MapRef"/> is the SHA-256 of exactly those bytes (the world part's
/// alone for a map without sections or C# scripts), so a mod's overlay that changes the world part changes the reference, and a replay
/// refuses a map whose bytes differ from the ones it was recorded with.
/// </summary>
public static class MatchMaps
{
    /// <summary>
    /// The package by logical path or name (<c>MP_2P_steinfjord</c> finds <c>maps/MP_2P_steinfjord.sadkmap</c>), read and
    /// parsed; the registry decides which doodad records carry a lifetime (map-format.md §4.13).
    /// </summary>
    public static LoadedMap Load(VirtualFileSystem vfs, Registry.Registry registry, string map)
    {
        var entry = Find(vfs, map) ?? throw new FileNotFoundException($"no map package {map}");
        using var package = MapPackage.Open(vfs, entry);
        var bytes = WorldPart(package);
        var (script, others) = Scripts(package);
        var code = CodeFiles(package);
        var parsed = Parse(bytes, registry);
        parsed.Sections.PutAll(Sections(package));
        return new LoadedMap(new MapRef(entry.Path, Hash(bytes, parsed.Sections, code)), parsed, script is not null)
        {
            Type = (string?)package.Manifest.Root?.Attribute("type") ?? "",
            Script = script,
            ScriptFiles = others,
            CodeFiles = code,
        };
    }

    /// <summary>
    /// The package of a logical path or a name (<c>MP_2P_steinfjord</c> finds <c>maps/MP_2P_steinfjord.sadkmap</c>), null when there is
    /// none.
    /// </summary>
    public static VfsEntry? Find(VirtualFileSystem vfs, string map) =>
        vfs.Resolve(map, AssetKinds.Map) ?? vfs.Resolve("maps/" + map, AssetKinds.Map);

    /// <summary>
    /// The map a save shows and runs: the save's own world part (<see cref="SaveGame.Map"/>) under the package its setup names
    /// (<see cref="SaveGame.LoadSetup"/>; one of the original's saves: <c>maps/&lt;name&gt;.sadkmap</c>), with that package's
    /// type, map script and script files. <c>GameFile_LoadMap</c> S 005aa7b0 derives the script's path from the map's name and
    /// type as the save stores them, so a save finds the script of the map it was started from, and its top-level chunk runs
    /// before the logic part is read (lua-runtime.md §4.2 step 4). When no such package is installed the map has no script,
    /// as the original sets the script path empty when the file does not exist (<c>Fs_FileExists</c>) and calls neither
    /// callback. The package's world part is not read: the save carries its own.
    /// </summary>
    public static LoadedMap ForSave(VirtualFileSystem vfs, SaveGame save)
    {
        var map = save.LoadSetup.Map ?? new MapRef("maps/" + save.Map.Info.Name + ".sadkmap", "");
        if (Find(vfs, map.Path) is not { } entry)
            return new LoadedMap(map, save.Map, false);
        using var package = MapPackage.Open(vfs, entry);
        var (script, others) = Scripts(package);
        // a save's map part has no sections; those of the map it was started from say what the match does not change (a script's
        // named points)
        save.Map.Sections.Clear();
        save.Map.Sections.PutAll(Sections(package));
        return new LoadedMap(map, save.Map, script is not null)
        {
            Type = (string?)package.Manifest.Root?.Attribute("type") ?? "",
            Script = script,
            ScriptFiles = others,
            CodeFiles = CodeFiles(package),
        };
    }

    // the package's sections (world/sections/*.xml), those a mod's overlay lays over it included
    static IEnumerable<MapSection> Sections(MapPackage package) =>
        package.Files.EnumerateFiles().Select(e => MapSection.Read(e.Path, () => package.Files.ReadAllBytes(e))).OfType<MapSection>();

    // the package's C# scripts (script/**/*.cs) in path order, as bytes
    internal static List<MapScriptFile> CodeFiles(MapPackage package) =>
        package.Files.EnumerateFiles()
            .Where(e => e.Key.StartsWith("script/", StringComparison.Ordinal) && e.Key.EndsWith(".cs", StringComparison.Ordinal))
            .OrderBy(e => e.Path, StringComparer.Ordinal)
            .Select(e => new MapScriptFile(e.Path, package.Files.ReadAllBytes(e)))
            .ToList();

    // the package's map script (script/<name>.lua) and its other script files in path order
    static (MapScriptFile? Script, List<MapScriptFile> Others) Scripts(MapPackage package)
    {
        var scriptEntry = package.Files.Find($"script/{package.Name}.lua");
        var script = scriptEntry is null ? null : new MapScriptFile(scriptEntry.Path, package.Files.ReadAllBytes(scriptEntry));
        var others = package.Files.EnumerateFiles()
            .Where(e => e.Path.StartsWith("script/", StringComparison.OrdinalIgnoreCase) && e.Path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(e.Path, scriptEntry?.Path, StringComparison.Ordinal))
            .OrderBy(e => e.Path, StringComparer.Ordinal)
            .Select(e => new MapScriptFile(e.Path, package.Files.ReadAllBytes(e)))
            .ToList();
        return (script, others);
    }

    /// <summary>
    /// The installed map whose header carries this GUID (the map's <c>MapInfo</c> UUID, the manifest's <c>id</c>), null when
    /// none does: <c>GameFile_FindMapByGuidAnyType</c> S 005ac2f0, the map lookup of a network session (network-session.md
    /// §3.6, match-setup-room.md §3.6). The original lists every map file of one map type after the other
    /// (<c>GameFile_FindMapNameByGuid</c> S 005ab3d0: types 0, 1, 0x65, 2, 3, 100, 0x65, 0x66, 0x67, so the free-game
    /// folder, the campaign folder, the tutorial folder, the player's documents folder), reads each one's <c>MapInfo</c>
    /// and answers the first whose UUID equals the GUID, by its file name without the extension; the file's name plays no
    /// part in the match. The remake reads the GUID from each package's manifest and takes the packages in the same
    /// order of folders: <c>type="free"</c> (types 0 and 100), then <c>type="campaign"</c> (1, 0x65), then any other type (a
    /// mod's packages; the documents folder's maps, types 3 and 0x67, are not converted). The conversion files a map of type
    /// 2 (the tutorial folder) as free, so it comes before the campaign's here and after them in the original. Within one
    /// type the packages come in the file system's order [inferred: the original takes its recursive file listing's order].
    /// Both orders matter only for two installed maps of one GUID. An empty GUID finds nothing
    /// [inferred: the original compares it like any other; no converted map carries one, the converter leaves the id empty
    /// for a map without a UUID].
    /// </summary>
    public static InstalledMap? FindByGuid(VirtualFileSystem vfs, Guid guid)
    {
        if (guid == Guid.Empty) return null;
        InstalledMap? campaign = null, other = null;
        foreach (var entry in vfs.Enumerate(AssetKinds.Map))
        {
            try
            {
                using var package = MapPackage.Open(vfs, entry);
                var root = package.Manifest.Root;
                if (root is null || !Guid.TryParse((string?)root.Attribute("id"), out var id) || id != guid) continue;
                var name = package.Name.Length > 0 ? package.Name : Path.GetFileNameWithoutExtension(entry.Path);
                var found = new InstalledMap(entry.Path, name);
                switch ((string?)root.Attribute("type"))
                {
                    case "free": return found;
                    case "campaign": campaign ??= found; break;
                    default: other ??= found; break;
                }
            }
            catch (Exception e) when (e is IOException or InvalidDataException or System.Xml.XmlException)
            {
                // a broken package is no map of the session; the asset check reports it
            }
        }
        return campaign ?? other;
    }

    /// <summary>
    /// The package a setup names, checked against its hash: an <c>InvalidDataException</c> when the bytes differ.
    /// </summary>
    public static LoadedMap Load(VirtualFileSystem vfs, Registry.Registry registry, MapRef map)
    {
        var loaded = Load(vfs, registry, map.Path);
        if (map.ContentHash.Length > 0 && loaded.Ref.ContentHash != map.ContentHash)
            throw new InvalidDataException($"{map.Path}: its world part is not the one named ({loaded.Ref.ContentHash[..12]}… instead of {map.ContentHash[..Math.Min(12, map.ContentHash.Length)]}…)");
        return loaded;
    }

    /// <summary>
    /// Parses a world part with the registry's doodad lifetimes: a record carries a lifetime when its doodad type's
    /// <c>LifeTime</c> is at least 0 (<c>NDoodads::Object::Load</c> S 00545260); an unknown type carries none.
    /// </summary>
    public static S2mMap Parse(byte[] s2m, Registry.Registry registry) =>
        S2mReader.Parse(s2m, id => registry.TryGetById(BaseKinds.Doodad, id, out var d) && d.Definition is DoodadDef { LifeTime: >= 0 });

    static byte[] WorldPart(MapPackage package)
    {
        var s2m = package.Files.Find($"world/{package.Name}.s2m")
                  ?? package.Files.EnumerateFiles().FirstOrDefault(e => e.Path.StartsWith("world/", StringComparison.OrdinalIgnoreCase)
                                                                         && e.Path.EndsWith(".s2m", StringComparison.OrdinalIgnoreCase))
                  ?? throw new InvalidDataException($"{package.Entry.Path}: no world/*.s2m");
        return package.Files.ReadAllBytes(s2m);
    }

    // the world part's hash; a map with sections or C# scripts hashes them too, the sections in the order of their ids and the
    // scripts in that of their paths, each as its path, length and bytes
    static string Hash(byte[] bytes, MapSectionList sections, List<MapScriptFile> code)
    {
        if (sections.Count == 0 && code.Count == 0) return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(bytes);
        foreach (var s in sections)
        {
            sha.AppendData(System.Text.Encoding.UTF8.GetBytes($"{s.Path}\n{s.Bytes.Length}\n"));
            sha.AppendData(s.Bytes);
        }
        foreach (var f in code)
        {
            sha.AppendData(System.Text.Encoding.UTF8.GetBytes($"{f.Name}\n{f.Code.Length}\n"));
            sha.AppendData(f.Code);
        }
        return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }
}

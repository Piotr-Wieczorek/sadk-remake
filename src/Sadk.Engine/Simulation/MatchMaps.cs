using System.Security.Cryptography;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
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
    /// The package's C# script (<c>script/**/*.cs</c>, docs/remake/map-editor.md §6.2) as the files' bytes, in path order.
    /// </summary>
    public IReadOnlyList<MapScriptFile> CodeFiles { get; init; } = Array.Empty<MapScriptFile>();

    /// <summary>
    /// What the map uses of its mods' content (<c>ModContent</c> in <c>map.xml</c>).
    /// </summary>
    public MapContent Content { get; init; } = MapContent.None;

    /// <summary>
    /// For the map of a save (<see cref="MatchMaps.ForSave"/>): what became of the package it was started from.
    /// </summary>
    public SavedMapState SinceSave { get; init; } = SavedMapState.Same;

    /// <summary>
    /// The package's name, which names the map in the messages about its script.
    /// </summary>
    public string Name => Path.GetFileNameWithoutExtension(Ref.Path);

    /// <summary>
    /// A campaign map: the original starts it with map type 1, which reads the slots stored in the map
    /// (<c>nMenu::Main::StartCampaignMap</c> S 005df2c0; players-victory.md §3.4).
    /// </summary>
    public bool IsCampaign => string.Equals(Type, "campaign", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What a world needs to run the map's script (<see cref="WorldInputs.Script"/>): null for a map without one. A map with a C# script
    /// runs that and never a Lua script beside it; it is compiled and loaded here, so a script that does not compile is a
    /// <see cref="MapScriptException"/>.
    /// </summary>
    /// <param name="files">the game's file system</param>
    /// <param name="support">what the mod set gives a match's script</param>
    /// <param name="log">where the script's lines go</param>
    /// <param name="runCode">the player allowed the map's code (<see cref="MapAdmission.ScriptAllowed"/>); without it a C# script
    /// does not run, and the map has no script</param>
    public MapScriptSource? ScriptSource(VirtualFileSystem files, MatchScriptSupport support, Action<string>? log = null, bool runCode = false)
    {
        if (CodeFiles.Count == 0)
            return Script is null ? null : new MapScriptSource(Script, files, support) { PackageFiles = ScriptFiles, Log = log };
        if (!runCode) return null;
        var compiler = support.Code ?? throw new InvalidOperationException("this mod set compiles no map scripts");
        return new MapScriptSource(null, files, support) { PackageFiles = ScriptFiles, Log = log, Code = compiler.Load(Name, CodeFiles) };
    }
}

/// <summary>
/// The package of a save's map now, against the one the match was started from (<see cref="LoadedMap.SinceSave"/>).
/// </summary>
public enum SavedMapState
{
    /// <summary>
    /// The same, or the save does not say.
    /// </summary>
    Same,

    /// <summary>
    /// Its map, sections or scripts are others than the match started with (<see cref="MapRef.ContentHash"/>). The save has its own ground;
    /// the scripts, texts and mods are the present package's.
    /// </summary>
    Changed,

    /// <summary>
    /// There is no such package any more: the match runs without its script, its texts and its mods.
    /// </summary>
    Missing,
}

/// <summary>
/// An installed map package as a network session finds it by its GUID (<see cref="MatchMaps.FindByGuid(VirtualFileSystem, Guid)"/>).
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
        var content = MapContent.Read(package.Manifest.Root);
        var parsed = Parse(bytes, registry, content);
        parsed.Sections.PutAll(Sections(package));
        return new LoadedMap(new MapRef(entry.Path, Hash(bytes, parsed.Sections, code)), parsed, script is not null)
        {
            Type = (string?)package.Manifest.Root?.Attribute("type") ?? "",
            Script = script,
            ScriptFiles = others,
            CodeFiles = code,
            Content = content,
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
            return new LoadedMap(map, save.Map, false) { SinceSave = SavedMapState.Missing };
        using var package = MapPackage.Open(vfs, entry);
        var (script, others) = Scripts(package);
        // a save's map part has no sections; those of the map it was started from say what the match does not change (a script's
        // named points)
        save.Map.Sections.Clear();
        save.Map.Sections.PutAll(Sections(package));
        var code = CodeFiles(package);
        var now = map.ContentHash.Length > 0 && FindWorldPart(package) is { } part ? Hash(package.Files.ReadAllBytes(part), save.Map.Sections, code) : "";
        return new LoadedMap(map, save.Map, script is not null)
        {
            Content = MapContent.Read(package.Manifest.Root),
            SinceSave = now.Length > 0 && now != map.ContentHash ? SavedMapState.Changed : SavedMapState.Same,
            Type = (string?)package.Manifest.Root?.Attribute("type") ?? "",
            Script = script,
            ScriptFiles = others,
            CodeFiles = code,
        };
    }

    // the package's sections (world/sections/*.xml), those a mod's overlay lays over it included
    static IEnumerable<MapSection> Sections(MapPackage package) =>
        package.Files.EnumerateFiles().Select(e => MapSection.Read(e.Path, () => package.Files.ReadAllBytes(e))).OfType<MapSection>();

    // a C# script's path in a package, as a layer's key
    internal static bool IsCodeFile(string key) => key.StartsWith("script/", StringComparison.Ordinal) && key.EndsWith(".cs", StringComparison.Ordinal);

    // the package's C# scripts (script/**/*.cs) in path order, as bytes
    internal static List<MapScriptFile> CodeFiles(MapPackage package) =>
        package.Files.EnumerateFiles()
            .Where(e => IsCodeFile(e.Key))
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
    public static InstalledMap? FindByGuid(VirtualFileSystem vfs, Guid guid) => AllByGuid(vfs, guid).FirstOrDefault();

    /// <summary>
    /// <see cref="FindByGuid(VirtualFileSystem, Guid)"/> for a room's map (<c>RoomNeeds.MapHash</c>, docs/remake/multiplayer.md §4): of
    /// the packages of the GUID, in that order, the first whose content hash (<see cref="HashOf(VirtualFileSystem, string)"/>) begins with
    /// <paramref name="hash"/>, so a map received from a host is found beside the player's own copy of another version. Null when
    /// none has it; an empty hash finds as <see cref="FindByGuid(VirtualFileSystem, Guid)"/>.
    /// </summary>
    public static InstalledMap? FindByGuid(VirtualFileSystem vfs, Guid guid, string hash) =>
        hash.Length == 0 ? FindByGuid(vfs, guid)
        : AllByGuid(vfs, guid).FirstOrDefault(m => HashOf(vfs, m.Path) is { } h && h.StartsWith(hash, StringComparison.OrdinalIgnoreCase));

    // every package of the GUID in the order of FindByGuid: type free, then campaign, then the others; each in the file system's order
    static List<InstalledMap> AllByGuid(VirtualFileSystem vfs, Guid guid)
    {
        if (guid == Guid.Empty) return new();
        List<InstalledMap> free = new(), campaign = new(), other = new();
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
                    case "free": free.Add(found); break;
                    case "campaign": campaign.Add(found); break;
                    default: other.Add(found); break;
                }
            }
            catch (Exception e) when (e is IOException or InvalidDataException or System.Xml.XmlException)
            {
                // a broken package is no map of the session; the asset check reports it
            }
        }
        return free.Concat(campaign).Concat(other).ToList();
    }

    /// <summary>
    /// The content hash of an installed package as <see cref="MapRef.ContentHash"/> has it, without parsing the map; null when there is no
    /// such package or it has no world part.
    /// </summary>
    public static string? HashOf(VirtualFileSystem vfs, string map)
    {
        if (Find(vfs, map) is not { } entry) return null;
        using var package = MapPackage.Open(vfs, entry);
        if (FindWorldPart(package) is not { } part) return null;
        var sections = new MapSectionList();
        sections.PutAll(Sections(package));
        return Hash(package.Files.ReadAllBytes(part), sections, CodeFiles(package));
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
    /// <c>LifeTime</c> is at least 0 (<c>NDoodads::Object::Load</c> S 00545260). An unknown type carries none, unless the map says that it
    /// does (<see cref="MapContentRow.Lifetime"/>: the type of a mod that is not loaded).
    /// </summary>
    public static S2mMap Parse(byte[] s2m, Registry.Registry registry, MapContent? content = null) =>
        S2mReader.Parse(s2m, id => registry.TryGetById(BaseKinds.Doodad, id, out var d) ? d.Definition is DoodadDef { LifeTime: >= 0 }
            : content?.Find(BaseKinds.Doodad, id) is { Lifetime: true });

    static byte[] WorldPart(MapPackage package) =>
        package.Files.ReadAllBytes(FindWorldPart(package) ?? throw new InvalidDataException($"{package.Entry.Path}: no world/*.s2m"));

    static VfsEntry? FindWorldPart(MapPackage package) =>
        package.Files.Find($"world/{package.Name}.s2m")
        ?? package.Files.EnumerateFiles().FirstOrDefault(e => e.Path.StartsWith("world/", StringComparison.OrdinalIgnoreCase)
                                                             && e.Path.EndsWith(".s2m", StringComparison.OrdinalIgnoreCase));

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
        Append(sha, code);
        return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }

    static void Append(IncrementalHash sha, IEnumerable<MapScriptFile> code)
    {
        foreach (var f in code)
        {
            sha.AppendData(System.Text.Encoding.UTF8.GetBytes($"{f.Name}\n{f.Code.Length}\n"));
            sha.AppendData(f.Code);
        }
    }

    /// <summary>
    /// The hash of a map's C# script alone (<see cref="MatchIdentity.MapScript"/>), over each file's path, length and bytes.
    /// </summary>
    public static string HashOf(IEnumerable<MapScriptFile> code)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(sha, code);
        return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }
}

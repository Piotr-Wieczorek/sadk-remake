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
/// Finds and reads the world part of a map package for a world (docs/remake/assets.md §7): the <c>world/&lt;name&gt;.s2m</c> of a
/// <c>.sadkmap</c> in the file system, with the overlays mods lay over the package. The hash in the <see cref="MapRef"/> is
/// the SHA-256 of exactly those bytes, so a mod's overlay that changes the world part changes the reference, and a replay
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
        var entry = vfs.Resolve(map, AssetKinds.Map) ?? vfs.Resolve("maps/" + map, AssetKinds.Map)
                    ?? throw new FileNotFoundException($"no map package {map}");
        using var package = MapPackage.Open(vfs, entry);
        var bytes = WorldPart(package);
        var scriptEntry = package.Files.Find($"script/{package.Name}.lua");
        var script = scriptEntry is null ? null : new MapScriptFile(scriptEntry.Path, package.Files.ReadAllBytes(scriptEntry));
        var others = package.Files.EnumerateFiles()
            .Where(e => e.Path.StartsWith("script/", StringComparison.OrdinalIgnoreCase) && e.Path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(e.Path, scriptEntry?.Path, StringComparison.Ordinal))
            .OrderBy(e => e.Path, StringComparer.Ordinal)
            .Select(e => new MapScriptFile(e.Path, package.Files.ReadAllBytes(e)))
            .ToList();
        return new LoadedMap(new MapRef(entry.Path, Hash(bytes)), Parse(bytes, registry), script is not null)
        {
            Type = (string?)package.Manifest.Root?.Attribute("type") ?? "",
            Script = script,
            ScriptFiles = others,
        };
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
        S2mReader.Parse(s2m, id => registry.TryGetByOriginalId(BaseKinds.Doodad, id, out var d) && d.Definition is DoodadDef { LifeTime: >= 0 });

    static byte[] WorldPart(MapPackage package)
    {
        var s2m = package.Files.Find($"world/{package.Name}.s2m")
                  ?? package.Files.EnumerateFiles().FirstOrDefault(e => e.Path.StartsWith("world/", StringComparison.OrdinalIgnoreCase)
                                                                         && e.Path.EndsWith(".s2m", StringComparison.OrdinalIgnoreCase))
                  ?? throw new InvalidDataException($"{package.Entry.Path}: no world/*.s2m");
        return package.Files.ReadAllBytes(s2m);
    }

    static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}

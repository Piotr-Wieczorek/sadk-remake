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
public sealed record LoadedMap(MapRef Ref, S2mMap Map, bool HasScript);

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
        bool script = package.Files.Find($"script/{package.Name}.lua") is not null;
        return new LoadedMap(new MapRef(entry.Path, Hash(bytes)), Parse(bytes, registry), script);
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

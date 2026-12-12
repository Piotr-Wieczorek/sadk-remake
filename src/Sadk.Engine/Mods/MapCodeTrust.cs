using System.Security.Cryptography;
using Sadk.Engine.Simulation;

namespace Sadk.Engine.Mods;

/// <summary>
/// The code of a map its author knows (docs/remake/map-editor.md §6.3): the mods and scripts they put into it themselves, and what
/// they allowed when the map was opened. A map all of whose code is in it is not asked about when it is saved and entered again
/// (<see cref="MapGate.AllowOwn"/>); a part that came with somebody else's map and was not allowed still is. Each part counts by its
/// content.
/// </summary>
public sealed class MapCodeTrust
{
    readonly HashSet<string> parts = new(StringComparer.Ordinal);

    /// <summary>
    /// The author put this mod into the map.
    /// </summary>
    public void Add(ModSource mod) => parts.Add(PartOf(mod));

    /// <summary>
    /// The author wrote this script of the map.
    /// </summary>
    public void Add(MapScriptFile script) => parts.Add(PartOf(script));

    /// <summary>
    /// Everything the map brings, which the player allowed.
    /// </summary>
    public void AddAll(MapBrings map)
    {
        foreach (var m in map.Mods) Add(m.Source);
        foreach (var s in map.Scripts) Add(s);
    }

    /// <summary>
    /// Whether all the code the map brings is known.
    /// </summary>
    public bool Covers(MapBrings map) =>
        map.Mods.All(m => !m.Source.HasCode || parts.Contains(PartOf(m.Source))) && map.Scripts.All(s => parts.Contains(PartOf(s)));

    static string PartOf(MapScriptFile script) => $"{script.Name} {Convert.ToHexString(SHA256.HashData(script.Code))}";

    // every file of the mod, its client code too
    static string PartOf(ModSource mod)
    {
        using var files = mod.OpenFiles();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var e in files.Entries.OrderBy(e => e.Key, StringComparer.Ordinal))
        {
            var bytes = files.ReadAllBytes(e);
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes($"{e.Key}\0{bytes.Length}\0"));
            hash.AppendData(bytes);
        }
        return $"{mod.Id} {Convert.ToHexString(hash.GetHashAndReset())}";
    }
}

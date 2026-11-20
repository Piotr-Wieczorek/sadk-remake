using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Cinematics;

/// <summary>
/// Finds the cutscene file a cinematic page names (camera-input-cutscenes.md §3.7 "Paths"). The conversion keeps a map's
/// cutscene files in its package beside the map script (<c>script/C01_1intro.lua</c>: every <c>&lt;stem&gt;_*.lua</c> of the map's
/// folder, converted); the original builds the file's path in <c>Cutscene_BuildScriptPath</c> S 0078a940:
/// <list type="bullet">
/// <item><description>a page without a cell names a short name, the file is <c>&lt;map folder&gt;&lt;map name&gt;_&lt;name&gt;.lua</c>
/// (<c>CutsceneCamera::Play</c> S 0078aeb0): here the package's <c>script/&lt;map&gt;_&lt;name&gt;.lua</c>;</description></item>
/// <item><description>a page with a cell names a whole path (<c>[data]\maps\campaignMaps\C07_5farm.lua</c>; <c>PlayAtOffset</c>
/// S 0078aed0 passes it unchanged), which every read resolves by the file's name alone (<c>FileScanHolder::ResolvePath</c>
/// S 006e3fd0 → <c>FileScan::ResolvePath</c> S 006ef8a0), so the scripts' six paths into a <c>scripts\campaignMaps</c> folder that
/// does not exist find their files in <c>maps\campaignMaps</c>: here the file's name among this package's scripts, then among
/// every map package's (<c>C01.lua</c> plays <c>C02_11bigBUILD.lua</c> of <c>C02</c>'s package).</description></item>
/// </list>
/// A name not found gives null; the original's read fails and faults [inferred], the remake plays no path (a deviation: no
/// crash).
/// </summary>
[ModApi]
public sealed class CutsceneFiles
{
    readonly string mapName;
    readonly IReadOnlyList<MapScriptFile> own;
    readonly VirtualFileSystem? vfs;
    Dictionary<string, MapScriptFile>? everyPackage;

    /// <param name="mapName">the map's name (its script's stem: <c>C01</c>)</param>
    /// <param name="own">the map package's other script files (<see cref="LoadedMap.ScriptFiles"/>)</param>
    /// <param name="vfs">the file system whose map packages a whole path may name, or null for this package only</param>
    public CutsceneFiles(string mapName, IReadOnlyList<MapScriptFile> own, VirtualFileSystem? vfs)
    {
        this.mapName = mapName;
        this.own = own;
        this.vfs = vfs;
    }

    /// <summary>
    /// The file a page names: a short name without a cell, a path with one (<paramref name="hasCell"/>).
    /// </summary>
    public MapScriptFile? Find(string cutscene, bool hasCell)
    {
        if (cutscene.Length == 0) return null;
        if (!hasCell) return ByName($"{mapName}_{cutscene}.lua");
        int slash = Math.Max(cutscene.LastIndexOf('\\'), cutscene.LastIndexOf('/'));
        return ByName(cutscene[(slash + 1)..]);
    }

    MapScriptFile? ByName(string fileName)
    {
        foreach (var f in own)
            if (string.Equals(FileName(f.Name), fileName, StringComparison.OrdinalIgnoreCase)) return f;
        if (vfs is null) return null;
        everyPackage ??= ReadEveryPackage(vfs);
        return everyPackage.GetValueOrDefault(fileName.ToLowerInvariant());
    }

    static string FileName(string path) => path[(path.LastIndexOf('/') + 1)..];

    // every map package's script files by lower-cased name, the first package (by path) keeping a name
    static Dictionary<string, MapScriptFile> ReadEveryPackage(VirtualFileSystem vfs)
    {
        var found = new Dictionary<string, MapScriptFile>();
        foreach (var entry in vfs.EnumerateFiles().Where(e => e.Path.EndsWith(".sadkmap", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(e => e.Path, StringComparer.Ordinal).ToList())
        {
            try
            {
                using var package = MapPackage.Open(vfs, entry);
                foreach (var f in package.Files.EnumerateFiles())
                {
                    if (!f.Path.StartsWith("script/", StringComparison.OrdinalIgnoreCase) || !f.Path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)) continue;
                    found.TryAdd(FileName(f.Path).ToLowerInvariant(), new MapScriptFile(f.Path, package.Files.ReadAllBytes(f)));
                }
            }
            catch (Exception e) when (e is IOException or InvalidDataException)
            {
                // a package that does not open names no cutscene
            }
        }
        return found;
    }
}

using System.IO.Compression;
using Sadk.Engine.Assets;

namespace Sadk.Engine.Mods;

/// <summary>
/// An installed mod as one zip (docs/remake/map-editor.md §6.1): what a map package carries as <c>mods/&lt;id&gt;.zip</c>. It holds what
/// a release of the mod has: not a folder <c>obj/</c>, not what an editor keeps beside the code (project and solution files, hidden
/// files and folders), and of a source mod not the builds of its parts in a <c>bin/</c> folder, since the game compiles the sources.
/// The entries are in name order, stored without compression and with a fixed time, so the same mod gives the same bytes on every
/// machine (the map package around it compresses them).
/// </summary>
[ModApi(Since = "0.3")]
public static class ModPack
{
    static readonly DateTimeOffset Time = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The zip of a mod.
    /// </summary>
    public static byte[] Pack(ModSource mod)
    {
        using var files = mod.OpenFiles();
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var e in FilesOf(mod.Manifest, files))
            {
                var entry = zip.CreateEntry(e.Path, CompressionLevel.NoCompression);
                entry.LastWriteTime = Time;
                using var s = entry.Open();
                s.Write(files.ReadAllBytes(e));
            }
        return ms.ToArray();
    }

    /// <summary>
    /// The files of a mod that belong into a release of it, in name order.
    /// </summary>
    public static IReadOnlyList<VfsEntry> FilesOf(ModManifest manifest, VfsLayer files)
    {
        var parts = manifest.SimulationSources.Concat(manifest.ClientSources).ToList();
        // the assemblies the manifest names are the mod's own, whatever their name
        var named = manifest.SimulationAssemblies.Concat(manifest.ClientAssemblies).Select(LogicalPath.Key).ToHashSet(StringComparer.Ordinal);
        bool Built(string key)
        {
            if (parts.Count == 0 || named.Contains(key)) return false;
            var folders = key.Split('/');
            if (!folders.SkipLast(1).Contains("bin")) return false;
            // below a source folder a bin/ is an editor's; in the mod's own bin/ a part's build has the part's name
            if (parts.Any(p => key.StartsWith(LogicalPath.Key(p.Folder).TrimEnd('/') + "/", StringComparison.Ordinal))) return true;
            var file = key[(key.LastIndexOf('/') + 1)..];
            return parts.Any(p => file.StartsWith(p.Name.ToLowerInvariant() + ".", StringComparison.Ordinal)
                && file[(p.Name.Length + 1)..] is "dll" or "pdb" or "xml" or "deps.json" or "runtimeconfig.json");
        }
        return files.Entries
            .Where(e => !e.Key.Split('/').Any(s => s.StartsWith('.')) && !e.Key.Split('/').SkipLast(1).Contains("obj")
                && !EditorFiles.Any(x => e.Key.EndsWith(x, StringComparison.Ordinal)) && !Built(e.Key))
            .OrderBy(e => e.Path, StringComparer.Ordinal)
            .ToList();
    }

    static readonly string[] EditorFiles = [".csproj", ".csproj.user", ".sln", ".slnx", ".suo"];
}

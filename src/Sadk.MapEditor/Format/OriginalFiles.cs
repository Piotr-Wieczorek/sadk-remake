using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Sadk.Engine;
using Sadk.Formats.Container;
using Sadk.Formats.Images;
using Sadk.Formats.Settings;

namespace Core.MapEditor;

/// <summary>
/// The map in the Original format (docs/remake/map-editor.md §6.4): the files the original game loads, made from the package
/// Save writes, so the two always hold the same map.
/// <list type="bullet">
/// <item><description><c>&lt;name&gt;.s2m</c>: the package's <c>world/&lt;name&gt;.s2m</c> (the world's map part,
/// <c>EditorWorlds.ExportMap</c> + <c>S2mWriter</c>, MapInfo's name set to the file's base name, map-format.md §7 X2) in the
/// encrypted container the shipped maps have (<see cref="SadkContainer.Encrypt(ReadOnlySpan{byte}, string)"/>, the base key of an <c>.s2m</c>).
/// [TODO] whether the original also loads an unencrypted <c>.s2m</c> (DnG-AdK-Mapedit's output, which it loads, is packed
/// too; the maintainer's question, §6.4): the editor writes what the shipped maps are, so the answer does not block it;</description></item>
/// <item><description><c>&lt;name&gt;.bin</c>: the package's <c>world/environment.xml</c> written back into the sidecar
/// (<see cref="EnvDataBin"/>, read by <c>MapEnvData::LoadBin</c> S 006aea80); none when the map has no environment of its own
/// (the original then keeps <c>local_enviroment.xml</c>'s values, S 006aee30);</description></item>
/// <item><description><c>&lt;name&gt;.bmp</c>: the preview (Render map's render, §3.1) as the shipped previews are
/// (<see cref="BmpWriter"/>; the map list looks for it by the file name, <c>UpdateMapPreviewImage</c> S 005e7220, and the original
/// crashes without it, DnG-AdK-Mapedit's finding; [inferred] the cause: S 005e7220 releases the texture shown before and, when the
/// new map has no <c>.bmp</c>, leaves that released texture on the picture);</description></item>
/// <item><description><c>&lt;name&gt;.lua</c> and the cutscene paths <c>&lt;name&gt;_*.lua</c>: the map's scripts as the
/// original reads them (<c>GameFile_LoadMap</c> S 005aa7b0, <c>Cutscene_BuildScriptPath</c> S 0078a940): the original's own
/// text where the package keeps it (<c>.lua.orig</c>, the converter's copy of the shipped script), else the package's
/// script.</description></item>
/// </list>
/// They go into <see cref="Folder"/> (<c>&lt;user data&gt;/maps/original/&lt;name&gt;/</c>, beside the packages, which File, Open
/// user maps folder shows), from where the map maker copies them into the original's folder of user maps,
/// <c>Documents\SAdK\maps\</c> (where the maintainer saw a map saved so load and play in the original, 2026-12-11, its preview
/// shown; <c>ResourcePath::ctor</c> S 004bdc60 looks for the preview there after <c>[data]\maps\freeGameMaps</c>).
/// </summary>
[ModApi(Since = "0.3")]
public static class OriginalFiles
{
    /// <summary>
    /// The folder of a map's original files.
    /// </summary>
    public static string Folder(string name) => Path.Combine(EditorMaps.Folder, "original", name);

    /// <summary>
    /// The extensions of the files <see cref="Write"/> owns in a map's folder (an old one of them that the new save does not
    /// write is deleted, so a removed environment does not stay behind).
    /// </summary>
    static readonly string[] Owned = [".s2m", ".bin", ".bmp", ".lua"];

    /// <summary>
    /// The original files of a package, by file name.
    /// </summary>
    /// <param name="name">the map's name (the package's <c>world/&lt;name&gt;.s2m</c>)</param>
    /// <param name="package">the package's bytes, as Save wrote them</param>
    /// <param name="preview">the preview's pixels (RGBA, row 0 at the top), or null for none</param>
    /// <param name="cutscenePrefix">the name the package's cutscene paths start with (the name the map was opened under, whose
    /// cutscene files a save under another name carries over unrenamed); null: <paramref name="name"/></param>
    public static SortedDictionary<string, byte[]> Of(string name, byte[] package, Preview? preview, string? cutscenePrefix = null)
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        var world = zip.GetEntry($"world/{name}.s2m") ?? throw new InvalidDataException($"the package has no world/{name}.s2m");
        files[name + ".s2m"] = SadkContainer.Encrypt(Read(world), name + ".s2m");
        if (zip.GetEntry("world/environment.xml") is { } env)
        {
            using var s = env.Open();
            files[name + ".bin"] = EnvDataBin.Write(EnvData.FromXml(XDocument.Load(s).Root!));
        }
        if (preview is { } p) files[name + ".bmp"] = BmpWriter.WritePreview(p.Width, p.Height, p.Rgba);
        var prefix = (cutscenePrefix ?? name) + "_";
        foreach (var e in zip.Entries.Where(e => e.FullName.StartsWith("script/", StringComparison.Ordinal) && e.FullName.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)))
        {
            var file = e.FullName["script/".Length..];
            if (file.Contains('/')) continue;
            string stem = Path.GetFileNameWithoutExtension(file);
            string? target = string.Equals(stem, name, StringComparison.OrdinalIgnoreCase) ? name + ".lua"
                : stem.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? name + "_" + stem[prefix.Length..] + ".lua"
                : null;
            if (target is null) continue;
            files[target] = Read(zip.GetEntry(e.FullName + ".orig") ?? e);
        }
        return files;
    }

    /// <summary>
    /// Writes a map's original files into its <see cref="Folder"/>, each first as <c>.tmp</c> and then moved over the old one;
    /// a file of an owned kind that the save does not write any more is deleted. Returns the folder.
    /// </summary>
    public static string Write(string name, IReadOnlyDictionary<string, byte[]> files)
    {
        var folder = Folder(name);
        Directory.CreateDirectory(folder);
        foreach (var old in Directory.EnumerateFiles(folder))
            if (Owned.Contains(Path.GetExtension(old), StringComparer.OrdinalIgnoreCase) && !files.ContainsKey(Path.GetFileName(old)))
                File.Delete(old);
        foreach (var (file, bytes) in files)
        {
            var path = Path.Combine(folder, file);
            File.WriteAllBytes(path + ".tmp", bytes);
            File.Move(path + ".tmp", path, overwrite: true);
        }
        return folder;
    }

    /// <summary>
    /// What the package of an Original-format map keeps of the files it carries over (<see cref="MapPackages.Companions"/>):
    /// everything but what only the Remake format holds, the map's own assets (<c>assets/</c>) and bundled mods (<c>mods/</c>);
    /// its environment reduced to what the <c>.bin</c> holds (<see cref="EnvData"/>: the zones' and the remake's additions
    /// dropped, §3.3), so the remake plays the map as the original does.
    /// </summary>
    public static SortedDictionary<string, byte[]> KeepOriginal(IReadOnlyDictionary<string, byte[]> companions)
    {
        var kept = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var (path, bytes) in companions)
        {
            if (RemakeOnlyPath(path)) continue;
            kept[path] = path == "world/environment.xml" ? Environment(bytes) : bytes;
        }
        return kept;
    }

    /// <summary>
    /// Whether a package path holds what only the Remake format has: the map's own assets and its bundled mods (assets.md §7,
    /// §7.1).
    /// </summary>
    public static bool RemakeOnlyPath(string path) =>
        path.StartsWith("assets/", StringComparison.Ordinal) || path.StartsWith("mods/", StringComparison.Ordinal);

    /// <summary>
    /// An environment file as the <c>.bin</c> holds it: read and written again through <see cref="EnvData"/>, the remake's partial
    /// zones filled from the map's values and every zone blended linearly (<see cref="EnvData.AsOriginal"/>, map-editor.md §3.3).
    /// </summary>
    public static byte[] Environment(byte[] xml)
    {
        using var s = new MemoryStream(xml);
        var env = EnvData.FromXml(XDocument.Load(s).Root!).AsOriginal();
        var settings = new System.Xml.XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false), NewLineChars = "\n" };
        using var ms = new MemoryStream();
        using (var w = System.Xml.XmlWriter.Create(ms, settings)) new XDocument(env.ToXml()).Save(w);
        return ms.ToArray();
    }

    static byte[] Read(ZipArchiveEntry e)
    {
        using var s = e.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }
}

/// <summary>
/// A preview's pixels: RGBA, 4 bytes a pixel, row 0 at the top.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record Preview(int Width, int Height, byte[] Rgba);

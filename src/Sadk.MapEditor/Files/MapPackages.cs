using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.MapEditor;

/// <summary>
/// The map package the editor writes (docs/remake/map-editor.md §6, version 1; assets.md §7): a <c>.sadkmap</c> zip with the map as
/// <c>world/&lt;name&gt;.s2m</c> (the world's map part, <see cref="S2mWriter"/>) and its sections beside it
/// (<see cref="MapSection"/>, the Remake format), <c>preview.png</c>, the manifest <c>map.xml</c>
/// and the editor's own file <see cref="EditorFile"/>, plus what the map was opened with and the editor does not change (its
/// environment, script, texts, assets and bundled mods). Laid out as the converter lays out a converted map (entries in name
/// order with a fixed time, the content hash over the other files), so the same map gives the same bytes.
/// </summary>
[ModApi(Since = "0.3")]
public static class MapPackages
{
    /// <summary>
    /// The editor's file in the package: what only the editor keeps (drawn cliffs), one <c>Part</c> element per
    /// registered part (<see cref="MapEditorParts.Sidecar"/>). The game never reads it.
    /// </summary>
    public const string EditorFile = "editor.xml";

    /// <summary>
    /// The manifest's <c>format</c> of a package whose map is an <c>.s2m</c> (the only format version 1 writes, map-editor.md §6).
    /// </summary>
    public const string S2mFormat = "s2m";

    /// <summary>
    /// The files of an opened package that a save carries over unchanged: everything but the manifest, the world part, its
    /// sections (the world exports them, the ones it does not read too), the preview and the editor's file, which the save writes anew. A map saved under another name takes its main script along
    /// as <c>script/&lt;new name&gt;.lua</c> (and its <c>.orig</c>), since the game finds a map's script by the map's name
    /// (<see cref="Sadk.Engine.Simulation.MatchMaps"/>); the cutscene paths keep their names, which the script names them by.
    /// </summary>
    /// <param name="zip">the opened package's bytes</param>
    /// <param name="oldName">the map's name in that package</param>
    /// <param name="newName">the name it is saved under</param>
    public static SortedDictionary<string, byte[]> Companions(byte[] zip, string oldName, string newName)
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        foreach (var e in archive.Entries)
        {
            if (e.FullName.EndsWith('/')) continue;
            var path = e.FullName.Replace('\\', '/');
            if (path is "map.xml" or "preview.png" or EditorFile) continue;
            if (path.StartsWith("world/", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".s2m", StringComparison.OrdinalIgnoreCase)) continue;
            if (path.StartsWith(MapSection.Folder, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var ext in new[] { ".lua", ".lua.orig" })
                if (string.Equals(path, $"script/{oldName}{ext}", StringComparison.OrdinalIgnoreCase)) path = $"script/{newName}{ext}";
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            files[path] = ms.ToArray();
        }
        return files;
    }

    /// <summary>
    /// A package's bytes.
    /// </summary>
    /// <param name="name">the map's name (the map info's name is set to it: map-format.md §7 X2)</param>
    /// <param name="map">the world's map part with its sections (<c>EditorWorlds.ExportMap</c>)</param>
    /// <param name="preview">the preview picture (PNG), or null for none</param>
    /// <param name="editor">the editor's file, or null for none</param>
    /// <param name="companions">the files carried over (<see cref="Companions"/>)</param>
    /// <param name="previous">the manifest of the package the map was opened from, or null: its type, title and description
    /// keys (kept while the name is), script profile and version (counted up) are taken over</param>
    /// <param name="format">the map's format (map-editor.md §6.4; null: <see cref="MapFormats.Default"/>): the package keeps what it
    /// holds of the companions (<see cref="MapFormats.Kept"/>), its sections only in a format with sections, and its required mods
    /// only in one with mods</param>
    /// <param name="requiredMods">the manifest's <c>RequiredMods</c> (<see cref="MapMods.RequiredXml"/>); null: the previous manifest's</param>
    /// <param name="content">what the map uses of mods' content (<see cref="ModUses.ToNote"/>); null: the previous manifest's</param>
    public static byte[] Build(string name, S2mMap map, byte[]? preview, XElement? editor, IReadOnlyDictionary<string, byte[]> companions,
        XElement? previous, MapFormat? format = null, XElement? requiredMods = null, MapContent? content = null)
    {
        format ??= MapFormats.Default;
        companions = MapFormats.Kept(companions, format);
        map.Info.Name = name;
        map.Info.Width = map.Width;
        map.Info.Height = map.Height;
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var (path, bytes) in companions) files[path] = bytes;
        files[$"world/{name}.s2m"] = S2mWriter.Write(map);
        // a format without sections (the original's files) has no place for them (map-editor.md §6.4)
        if (format.Sections)
            foreach (var s in map.Sections) files[s.Path] = s.Bytes;
        if (preview is not null) files["preview.png"] = preview;
        if (editor is not null) files[EditorFile] = Xml(editor);
        previous = ScriptFiles.NoteApi(previous, files.Keys);
        files["map.xml"] = Xml(Manifest(name, map, previous, ContentHash(files), files.ContainsKey($"script/{name}.lua"), format, requiredMods, content));
        return Zip(files);
    }

    /// <summary>
    /// The manifest (assets.md §7, the fields the converter writes): <c>id</c> the map info's UUID, <c>name</c>, <c>version</c>,
    /// <c>contentHash</c>, <c>format</c>, <c>type</c>, <c>players</c> (the start positions), <c>width</c>, <c>height</c>,
    /// <c>originalClients</c> false (a remake package), <c>scriptApi</c> when the map has a script, the title and description keys
    /// of the package it came from when the name is the same, the required mods and the mods' content the map uses (<see cref="MapContent"/>); <c>mapFormat</c> the
    /// map's format's id (<see cref="MapFormats"/>), <c>originalClients</c> true for a format the original loads, no required mods in a
    /// format without mods and no note of the mods' content in one without mods' entries.
    /// </summary>
    public static XElement Manifest(string name, S2mMap map, XElement? previous, string contentHash, bool hasScript,
        MapFormat? format = null, XElement? requiredMods = null, MapContent? content = null)
    {
        format ??= MapFormats.Default;
        bool sameName = previous is not null && string.Equals((string?)previous.Attribute("name"), name, StringComparison.Ordinal);
        int version = int.TryParse((string?)previous?.Attribute("version"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && sameName ? v + 1 : 1;
        var e = new XElement("Map",
            new XAttribute("id", map.Info.GuidValid ? new Guid(map.Info.Guid).ToString() : ""),
            new XAttribute("name", name),
            new XAttribute("version", version),
            new XAttribute("contentHash", contentHash),
            new XAttribute("format", S2mFormat),
            new XAttribute("type", (string?)previous?.Attribute("type") is { Length: > 0 } t ? t : EditorMaps.FreeType),
            new XAttribute("players", map.Info.StartPositions.Count),
            new XAttribute("width", map.Width),
            new XAttribute("height", map.Height),
            new XAttribute("originalClients", format.OriginalClients ? "true" : "false"),
            new XAttribute(MapFormats.Attribute, format.Id));
        if (hasScript || ScriptFiles.HasApi(previous)) e.Add(new XAttribute("scriptApi", (string?)previous?.Attribute("scriptApi") ?? "original"));
        if (sameName)
        {
            if ((string?)previous!.Attribute("titleKey") is { } title) e.Add(new XAttribute("titleKey", title));
            if ((string?)previous.Attribute("descriptionKey") is { } description) e.Add(new XAttribute("descriptionKey", description));
        }
        e.Add((requiredMods ?? previous?.Element("RequiredMods")) is { } mods && format.Mods ? new XElement(mods) : new XElement("RequiredMods"));
        if (format.ModEntries && (content ?? MapContent.Read(previous)).ToXml() is { } uses) e.Add(uses);
        return e;
    }

    /// <summary>
    /// The package's content hash as the converter computes it (<c>MapJob</c>): SHA-256 over every file but the manifest, in
    /// ordinal path order, each as its path, its length and its bytes.
    /// </summary>
    public static string ContentHash(IReadOnlyDictionary<string, byte[]> files)
    {
        using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        foreach (var (path, bytes) in files.Where(f => f.Key != "map.xml").OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            sha.AppendData(Encoding.UTF8.GetBytes(path + "\n" + bytes.Length + "\n"));
            sha.AppendData(bytes);
        }
        return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>
    /// The editor's file: one <c>Part</c> per registered sidecar part that has something to keep, in the registry's order.
    /// </summary>
    public static XElement? EditorXml(EditorContext c)
    {
        var root = new XElement("Editor", new XAttribute("version", 1));
        foreach (var part in MapEditorParts.Sidecar.All())
        {
            XElement? content;
            try { content = part.Save(c); }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Godot.GD.PushError($"core.mapeditor: the sidecar part {part.Id} failed to save: {e.Message}");
                continue;
            }
            if (content is null) continue;
            root.Add(new XElement("Part", new XAttribute("id", part.Id), content));
        }
        return root.HasElements ? root : null;
    }

    /// <summary>
    /// The editor's file of a package's bytes, or null when it has none.
    /// </summary>
    public static XElement? ReadEditorXml(byte[] zip)
    {
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        if (archive.GetEntry(EditorFile) is not { } e) return null;
        using var s = e.Open();
        return XDocument.Load(s).Root;
    }

    /// <summary>
    /// Hands each part of an editor's file to the registered part of its id (the parts of an id nobody registered are left).
    /// </summary>
    public static void LoadEditorXml(EditorContext c, XElement? root)
    {
        if (root is null) return;
        foreach (var e in root.Elements("Part"))
        {
            if ((string?)e.Attribute("id") is not { } id || MapEditorParts.Sidecar.Get(id) is not { } part) continue;
            try { part.Load(c, e.Elements().FirstOrDefault() ?? e); }
            catch (Exception x) when (x is not OutOfMemoryException) { Godot.GD.PushError($"core.mapeditor: the sidecar part {id} failed to load: {x.Message}"); }
        }
    }

    static byte[] Xml(XElement e)
    {
        var settings = new System.Xml.XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false), NewLineChars = "\n" };
        using var ms = new MemoryStream();
        using (var w = System.Xml.XmlWriter.Create(ms, settings)) new XDocument(e).Save(w);
        return ms.ToArray();
    }

    // entries in name order with a fixed time, so the archive's bytes depend only on its contents (as the converter's)
    static byte[] Zip(SortedDictionary<string, byte[]> files)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, bytes) in files)
            {
                var e = zip.CreateEntry(path, CompressionLevel.Optimal);
                e.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var s = e.Open();
                s.Write(bytes);
            }
        return ms.ToArray();
    }
}

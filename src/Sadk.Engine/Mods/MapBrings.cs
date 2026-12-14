using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Sadk.Engine.Assets;
using Sadk.Engine.Simulation;

namespace Sadk.Engine.Mods;

/// <summary>
/// A mod a map package carries (docs/remake/map-editor.md §6.1).
/// </summary>
/// <param name="Source">the copy in the package (<see cref="ModOrigin.Map"/>)</param>
/// <param name="Accepts">the versions of an installed mod of the same id that are used instead of the copy: the range
/// <c>RequiredMods</c> names for the id, or the copy's own version alone when it names none</param>
public sealed record MapMod(ModSource Source, VersionRange Accepts)
{
    /// <summary>
    /// Where it lies in the package: <c>mods/&lt;name&gt;.zip</c>, or <c>mods/&lt;name&gt;</c> for a folder.
    /// </summary>
    public string Place { get; init; } = "";
}

/// <summary>
/// A mod a map needs and does not carry: a row of <c>RequiredMods</c> in <c>map.xml</c>.
/// </summary>
/// <param name="Id">the mod's id</param>
/// <param name="Range">the versions that do</param>
/// <param name="ContentHash">the content hash (<see cref="ModSource.ContentHash"/>) the mod must have; empty: any</param>
public sealed record MapRequirement(string Id, VersionRange Range, string ContentHash);

/// <summary>
/// What a map package brings besides its map (docs/remake/map-editor.md §6.1, §6.2): the mods in it (<c>mods/&lt;id&gt;/</c> or
/// <c>mods/&lt;id&gt;.zip</c>, each laid out as an installed mod), the mods it requires and its C# scripts (<c>script/*.cs</c>).
/// <code><![CDATA[
/// <Map ...>
///   <RequiredMods>
///     <Mod id="alchemy" version="^1.0"/>                        <!-- not in the package: the player has it installed -->
///     <Mod id="salzfeld" version="^1.2" contentHash="3f9a…"/>   <!-- exactly this content -->
///   </RequiredMods>
/// </Map>
/// ]]></code>
/// The mods are read from the package file itself, not from what loaded mods lay over it, so the answer does not depend on the
/// set that is loaded; the scripts are read as a match reads them, overlays included.
/// </summary>
public sealed class MapBrings
{
    /// <summary>
    /// The folder of the package its mods lie in.
    /// </summary>
    public const string ModsFolder = "mods/";

    /// <summary>
    /// No map, or a map that brings nothing.
    /// </summary>
    public static MapBrings None { get; } = new("", "");

    MapBrings(string path, string name)
    {
        Path = path;
        Name = name;
    }

    /// <summary>
    /// The package's logical path; empty for no map.
    /// </summary>
    public string Path { get; }

    /// <summary>
    /// The map's name.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The mods in the package, by id.
    /// </summary>
    public IReadOnlyList<MapMod> Mods { get; private init; } = Array.Empty<MapMod>();

    /// <summary>
    /// The mods the map needs and does not carry.
    /// </summary>
    public IReadOnlyList<MapRequirement> Required { get; private init; } = Array.Empty<MapRequirement>();

    /// <summary>
    /// Every readable row of <c>RequiredMods</c>, those that name the accepted versions of a mod in the package among them.
    /// </summary>
    public IReadOnlyList<MapRequirement> Rows { get; private init; } = Array.Empty<MapRequirement>();

    /// <summary>
    /// The C# scripts by path.
    /// </summary>
    public IReadOnlyList<MapScriptFile> Scripts { get; private init; } = Array.Empty<MapScriptFile>();

    /// <summary>
    /// What is wrong with it: a mod in the package without a readable manifest, a row of <c>RequiredMods</c> without an id or with
    /// a range that is none.
    /// </summary>
    public Diagnostics Problems { get; } = new();

    /// <summary>
    /// What the package of a logical path or a name brings; <see cref="None"/> when there is no such package (the mode that
    /// shows the map reports it).
    /// </summary>
    public static MapBrings Of(VirtualFileSystem vfs, string map)
    {
        if (MatchMaps.Find(vfs, map) is not { } entry) return None;
        using var package = MapPackage.Open(vfs, entry);
        bool mods = package.Files.EnumerateFiles().Any(e => e.Key.StartsWith(ModsFolder, StringComparison.Ordinal));
        return Read(entry.Path, package.Name, mods ? ModFiles(vfs.ReadAllBytes(entry)) : NoFiles, package.Manifest.Root?.Element("RequiredMods"),
            MatchMaps.CodeFiles(package));
    }

    static readonly IReadOnlyDictionary<string, byte[]> NoFiles = new Dictionary<string, byte[]>();

    /// <summary>
    /// What a package's bytes bring, as <see cref="Of"/> reads it from the file system (without what loaded mods lay over its scripts).
    /// </summary>
    /// <param name="path">the package's logical path, for the messages</param>
    /// <param name="package">the <c>.sadkmap</c></param>
    public static MapBrings OfPackage(string path, byte[] package)
    {
        using var zip = new ZipLayer(path, package);
        if (!zip.TryGet("map.xml", out var xml)) throw new InvalidDataException($"{path}: no map.xml");
        using var stream = zip.Open(xml);
        var manifest = XDocument.Load(stream).Root;
        var scripts = zip.Entries.Where(e => MatchMaps.IsCodeFile(e.Key)).OrderBy(e => e.Path, StringComparer.Ordinal)
            .Select(e => new MapScriptFile(e.Path, zip.ReadAllBytes(e))).ToList();
        return Read(path, (string?)manifest?.Attribute("name") ?? "", ModFiles(package), manifest?.Element("RequiredMods"), scripts);
    }

    /// <summary>
    /// The files of a package under <see cref="ModsFolder"/> by their path in it.
    /// </summary>
    public static IReadOnlyDictionary<string, byte[]> ModFiles(byte[] package)
    {
        using var zip = new ZipLayer("package", package);
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var e in zip.Entries)
            if (e.Key.StartsWith(ModsFolder, StringComparison.Ordinal)) files[ModsFolder + e.Path[ModsFolder.Length..]] = zip.ReadAllBytes(e);
        return files;
    }

    /// <summary>
    /// What a map brings, from its parts.
    /// </summary>
    /// <param name="path">the package's logical path, for the messages</param>
    /// <param name="name">the map's name</param>
    /// <param name="modFiles">the package's files under <see cref="ModsFolder"/> (<see cref="ModFiles"/>)</param>
    /// <param name="required">the manifest's <c>RequiredMods</c>, or null</param>
    /// <param name="scripts">its C# scripts</param>
    public static MapBrings Read(string path, string name, IReadOnlyDictionary<string, byte[]> modFiles, XElement? required, IReadOnlyList<MapScriptFile> scripts)
    {
        var ranges = new Dictionary<string, MapRequirement>(StringComparer.Ordinal);
        var problems = new List<(string Owner, string Message)>();
        foreach (var e in required?.Elements("Mod") ?? Enumerable.Empty<XElement>())
        {
            var id = (string?)e.Attribute("id") ?? "";
            if (!ModManifest.IsValidId(id)) { problems.Add((id, $"map.xml: <RequiredMods> names \"{id}\", which is no mod id")); continue; }
            try
            {
                var range = (string?)e.Attribute("version") is { Length: > 0 } text ? VersionRange.Parse(text) : VersionRange.Any;
                ranges[id] = new MapRequirement(id, range, (string?)e.Attribute("contentHash") ?? "");
            }
            catch (FormatException x) { problems.Add((id, $"map.xml: <RequiredMods> {id}: {x.Message}")); }
        }
        var rows = ranges.Values.OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
        var mods = new List<MapMod>();
        foreach (var (folder, files) in Carried(modFiles))
        {
            try
            {
                using var layer = files();
                if (!layer.TryGet("mod.xml", out var xml)) throw new InvalidDataException("no mod.xml");
                var manifest = ModManifest.Parse(Encoding.UTF8.GetString(layer.ReadAllBytes(xml)).TrimStart('\uFEFF'), $"{path}/{folder}/mod.xml");
                var source = new ModSource { Manifest = manifest, Origin = ModOrigin.Map, Location = $"{path}/{folder}", Files = files };
                var accepts = ranges.Remove(manifest.Id, out var named) ? named.Range : VersionRange.Parse("=" + manifest.Version);
                if (mods.Any(m => m.Source.Id == manifest.Id)) problems.Add((manifest.Id, $"{path} carries the mod {manifest.Id} twice"));
                else mods.Add(new MapMod(source, accepts) { Place = folder });
            }
            catch (Exception x) when (x is InvalidDataException or IOException or FormatException)
            {
                problems.Add(("", $"{path}/{folder}: {x.Message}"));
            }
        }
        var brings = new MapBrings(path, name)
        {
            Mods = mods.OrderBy(m => m.Source.Id, StringComparer.Ordinal).ToList(),
            Required = ranges.Values.OrderBy(r => r.Id, StringComparer.Ordinal).ToList(),
            Rows = rows,
            Scripts = scripts,
        };
        foreach (var (owner, message) in problems) brings.Problems.Error(owner, message, path);
        return brings;
    }

    // each mod of the package as its folder's or zip's place and what opens its files, which are kept in memory
    static List<(string Place, Func<VfsLayer> Files)> Carried(IReadOnlyDictionary<string, byte[]> modFiles)
    {
        var folders = new SortedDictionary<string, Dictionary<string, byte[]>>(StringComparer.Ordinal);
        var found = new List<(string, Func<VfsLayer>)>();
        foreach (var (path, bytes) in modFiles.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            var inner = path[ModsFolder.Length..];
            int slash = inner.IndexOf('/');
            if (slash > 0)
            {
                if (!folders.TryGetValue(inner[..slash], out var files)) folders[inner[..slash]] = files = new();
                files[inner[(slash + 1)..]] = bytes;
            }
            else if (slash < 0 && inner.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                found.Add((ModsFolder + inner, () => new ZipLayer($"map:{path}", bytes)));
        }
        foreach (var (name, files) in folders) found.Add((ModsFolder + name, () => new MemoryLayer($"map:{ModsFolder}{name}", files)));
        return found;
    }

    /// <summary>
    /// Whether the package brings anything at all: mods, mods it requires or C# scripts.
    /// </summary>
    public bool Any => Mods.Count > 0 || Required.Count > 0 || Scripts.Count > 0 || Problems.Count > 0;

    /// <summary>
    /// The hash (SHA-256, hex) of the code the map would run, what the player's consent is remembered by
    /// (<see cref="MapConsents"/>): every file of the given mods of the package and every C# script.
    /// </summary>
    public string CodeHash(IEnumerable<ModSource> mods)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string path, byte[] bytes)
        {
            hash.AppendData(Encoding.UTF8.GetBytes($"{path}\0{bytes.Length}\0"));
            hash.AppendData(bytes);
        }
        foreach (var m in mods.OrderBy(m => m.Id, StringComparer.Ordinal))
        {
            using var files = m.OpenFiles();
            foreach (var e in files.Entries.OrderBy(e => e.Key, StringComparer.Ordinal)) Add($"{ModsFolder}{m.Id}/{e.Key}", files.ReadAllBytes(e));
        }
        foreach (var s in Scripts) Add(s.Name, s.Code);
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }
}

/// <summary>
/// Why a mod a map requires does not do (<see cref="MissingMod"/>).
/// </summary>
public enum MissingReason
{
    /// <summary>
    /// The player has no mod of the id.
    /// </summary>
    NotInstalled,

    /// <summary>
    /// The installed one is of a version the map does not name.
    /// </summary>
    OtherVersion,

    /// <summary>
    /// The installed one has the version and other content than the map names.
    /// </summary>
    OtherBuild,

    /// <summary>
    /// The room's host plays with it, and the player has it neither installed nor received in the host's version and build: it is
    /// fetched from the host (docs/remake/multiplayer.md §4).
    /// </summary>
    FromHost,
}

/// <summary>
/// A mod a map requires and the player does not have as the map needs it: what a screen names before the map is entered.
/// </summary>
/// <param name="Need">the row of <c>RequiredMods</c></param>
/// <param name="Reason">what is wrong with it</param>
/// <param name="Installed">the installed version, null when there is none</param>
public sealed record MissingMod(MapRequirement Need, MissingReason Reason, SemVer? Installed)
{
    /// <summary>
    /// The line for the player, in the game's language.
    /// </summary>
    public string Text => Sadk.Engine.Text.Locale.Format(Reason switch
    {
        MissingReason.NotInstalled => "!engine.map.missing.notinstalled",
        MissingReason.OtherVersion => "!engine.map.missing.otherversion",
        MissingReason.FromHost => "!engine.map.missing.fromhost",
        _ => "!engine.map.missing.otherbuild",
    }, Need.Id, VersionWords.Of(Need.Range), Installed?.ToString() ?? "");
}

/// <summary>
/// The mods a room's host plays with (docs/remake/mods.md §9.2, multiplayer.md §4): a player who joins loads them in place of its own
/// mods of the match set, so the host's set wins; mods that reach no simulation stay as the player has them.
/// </summary>
/// <param name="Mods">the host's mods that are not built in, as <c>RoomNeeds</c> lists them: id, version, the first digits of the content
/// hash</param>
/// <param name="Whole">the list holds every one of them; a list cut short leaves the player's own mods in the set, since it cannot say
/// which the host plays without</param>
public sealed record RoomMods(IReadOnlyList<(string Id, string Version, string Hash)> Mods, bool Whole = true)
{
    /// <summary>
    /// Whether the player's mod stays out of the room's set: one that changes the simulation (<see cref="ModSource.ChangesSimulation"/>)
    /// and is not among the host's.
    /// </summary>
    public bool Leaves(ModSource? mod) =>
        Whole && mod is { Origin: not ModOrigin.BuiltIn, ChangesSimulation: true } && !Mods.Any(m => m.Id == mod.Id);

    /// <summary>
    /// The mod of the catalog that is one of the host's: the player's own in that version and build, else one received from a host.
    /// </summary>
    public static ModSource? Find(ModCatalog catalog, string id, string version, string hash) =>
        catalog.Mods.Where(m => m.Id == id && Is(m, version, hash)).OrderBy(m => m.Origin == ModOrigin.Received ? 1 : 0).FirstOrDefault();

    /// <summary>
    /// Whether a mod is the host's of that version and the first digits of its content hash; the hash of a mod whose client code
    /// patches the simulation covers that code too (<see cref="ModSource.ContentHashOf"/>), so both are compared.
    /// </summary>
    public static bool Is(ModSource mod, string version, string hash)
    {
        if (mod.Manifest.Version.ToString() != version) return false;
        if (hash.Length == 0 || mod.ContentHash.StartsWith(hash, StringComparison.OrdinalIgnoreCase)) return true;
        if (!mod.Manifest.HasClientCode) return false;
        try
        {
            using var files = mod.OpenFiles();
            return ModSource.ContentHashOf(mod.Manifest, files, clientCode: true).StartsWith(hash, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>
/// The mod set for a map (docs/remake/map-editor.md §6.1): the player's mods with the ones the map adds for itself alone.
/// </summary>
public sealed class MapModSet
{
    MapModSet(ModCatalog catalog, IReadOnlyList<string> enabled, string key, IReadOnlyList<ModSource> code)
    {
        Catalog = catalog;
        Enabled = enabled;
        Key = key;
        Code = code;
    }

    /// <summary>
    /// The player's catalog with the map's copies in it.
    /// </summary>
    public ModCatalog Catalog { get; }

    /// <summary>
    /// The ids to load: the player's and the map's.
    /// </summary>
    public IReadOnlyList<string> Enabled { get; }

    /// <summary>
    /// Names what the map adds to the player's set (each mod's id, version and content hash); empty when it adds nothing. Two maps
    /// of one key load the same set.
    /// </summary>
    public string Key { get; }

    /// <summary>
    /// The mods of the package that are loaded and have code: what the player is asked about.
    /// </summary>
    public IReadOnlyList<ModSource> Code { get; }

    /// <summary>
    /// The mods the map requires that the player does not have as it needs them.
    /// </summary>
    public IReadOnlyList<MissingMod> Missing { get; private init; } = Array.Empty<MissingMod>();

    /// <summary>
    /// The mods with code of the package that are left out because the player declined the map's code.
    /// </summary>
    public IReadOnlyList<ModSource> Declined { get; private init; } = Array.Empty<ModSource>();

    /// <summary>
    /// Why the map cannot be entered: a mod it requires that is not installed, or not in the version it names.
    /// </summary>
    public Diagnostics Problems { get; } = new();

    /// <summary>
    /// The set for a map. A mod of the package is loaded from the package unless the player has one of the id in a version the map
    /// accepts (<see cref="MapMod.Accepts"/>), which is then used, switched on for this map if it is off. A mod the map requires
    /// is switched on for it. The installed mods these require are switched on with them.
    /// </summary>
    /// <param name="map">what the map brings</param>
    /// <param name="catalog">the player's catalog</param>
    /// <param name="enabled">the ids of the player's set</param>
    /// <param name="withCode">false: the player declined the map's code, so its mods with code are left out</param>
    /// <param name="room">the mods of the room's host the set is for (docs/remake/mods.md §9.2): they come in place of the player's own
    /// mods of the match set, each from the player's mods or those received from a host in exactly its version and content hash; null
    /// for the player's own set</param>
    public static MapModSet For(MapBrings map, ModCatalog catalog, IReadOnlyList<string> enabled, bool withCode, RoomMods? room = null)
    {
        var ids = enabled.Where(id => room is null || !room.Leaves(catalog.Find(id))).ToList();
        int playerCount = ids.Count;
        var copies = new List<ModSource>();
        var code = new List<ModSource>();
        var added = new SortedSet<string>(StringComparer.Ordinal);
        var missing = new List<MissingMod>();
        var declined = new List<ModSource>();
        var hosts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in enabled.Where(id => !ids.Contains(id))) added.Add($"-{id}");
        void Enable(ModSource mod, bool copy)
        {
            if (!ids.Contains(mod.Id)) ids.Add(mod.Id);
            else if (!copy) return;
            added.Add($"{mod.Id} {mod.Manifest.Version} {mod.ContentHash}");
        }
        foreach (var (id, version, hash) in room?.Mods ?? Array.Empty<(string, string, string)>())
        {
            hosts.Add(id);
            // the map's copy, when it is the host's; else the player's or a received one
            var carried = map.Mods.FirstOrDefault(m => m.Source.Id == id && RoomMods.Is(m.Source, version, hash))?.Source;
            var source = carried ?? RoomMods.Find(catalog, id, version, hash);
            if (source is null)
            {
                missing.Add(new(new MapRequirement(id, VersionRange.Parse("=" + version), hash), MissingReason.FromHost,
                    catalog.Find(id) is { Origin: not ModOrigin.Received } mine ? mine.Manifest.Version : null));
                continue;
            }
            if (source.Origin == ModOrigin.BuiltIn) continue;
            bool installed = source.Origin is ModOrigin.Player or ModOrigin.Development && ReferenceEquals(catalog.Find(id), source);
            if (installed)
            {
                Enable(source, copy: false);
                added.Add($"{source.Id} {source.Manifest.Version} {source.ContentHash}");
                continue;
            }
            if (!withCode && source.HasCode)
            {
                declined.Add(source);
                continue;
            }
            copies.Add(source);
            if (source.HasCode) code.Add(source);
            Enable(source, copy: true);
        }
        foreach (var m in map.Mods)
        {
            if (hosts.Contains(m.Source.Id)) continue;
            if (catalog.Find(m.Source.Id) is { Origin: not ModOrigin.Received } own && m.Accepts.Contains(own.Manifest.Version))
            {
                if (own.Origin != ModOrigin.BuiltIn) Enable(own, copy: false);
                continue;
            }
            if (!withCode && m.Source.HasCode)
            {
                declined.Add(m.Source);
                continue;
            }
            copies.Add(m.Source);
            if (m.Source.HasCode) code.Add(m.Source);
            Enable(m.Source, copy: true);
        }
        foreach (var r in map.Required)
        {
            if (hosts.Contains(r.Id)) continue;
            if (catalog.Find(r.Id) is not { Origin: not ModOrigin.Received } own) missing.Add(new(r, MissingReason.NotInstalled, null));
            else if (!r.Range.Contains(own.Manifest.Version)) missing.Add(new(r, MissingReason.OtherVersion, own.Manifest.Version));
            else if (r.ContentHash.Length > 0 && !string.Equals(r.ContentHash, own.ContentHash, StringComparison.OrdinalIgnoreCase))
                missing.Add(new(r, MissingReason.OtherBuild, own.Manifest.Version));
            else if (own.Origin != ModOrigin.BuiltIn) Enable(own, copy: false);
        }
        var with = copies.Count == 0 ? catalog : catalog.With(copies);
        // what the added mods require comes on with them, when it is installed (the load order reports what is not)
        for (int i = playerCount; i < ids.Count; i++)
            foreach (var d in with.Find(ids[i])?.Manifest.Dependencies.Where(d => d.Kind == DependencyKind.Requires) ?? Enumerable.Empty<ModDependency>())
                if (with.Find(d.Id) is { Origin: not (ModOrigin.BuiltIn or ModOrigin.Received) } dependency) Enable(dependency, copy: false);
        var set = new MapModSet(with, ids, string.Join("\n", added), code) { Missing = missing, Declined = declined };
        foreach (var m in missing)
            set.Problems.Error(m.Need.Id, m.Reason switch
            {
                MissingReason.NotInstalled => $"the map needs the mod \"{m.Need.Id}\" ({m.Need.Range}), which is not installed",
                MissingReason.OtherVersion => $"the map needs the mod \"{m.Need.Id}\" in version {m.Need.Range}; {m.Installed} is installed",
                MissingReason.FromHost => $"the room's host plays with the mod \"{m.Need.Id}\" {m.Need.Range}, which is not here in that version and build",
                _ => $"the map needs another build of the mod \"{m.Need.Id}\" {m.Installed} than the one installed",
            }, map.Path);
        return set;
    }
}

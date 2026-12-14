using System.IO.Compression;
using Sadk.Engine.Assets;

namespace Sadk.Engine.Mods;

public enum ModOrigin
{
    /// <summary>
    /// Part of the engine (<c>core.game</c>, <c>core.mainmenu</c>; maintainer's decision 2026-10-22): its code is part of
    /// the game's own assemblies, its data in the game folder's <c>base/&lt;id&gt;/</c>. Always loaded, before every other
    /// mod, and never listed on the mods screen; other mods still name it as a dependency and override its rules by name.
    /// </summary>
    BuiltIn,
    /// <summary>
    /// The player's: <c>&lt;game folder&gt;/mods/&lt;id&gt;/</c> or <c>&lt;id&gt;.zip</c>.
    /// </summary>
    Player,
    /// <summary>
    /// Received from a peer for a match: <c>&lt;game folder&gt;/mods/received/&lt;id&gt;-&lt;version&gt;-&lt;hash&gt;/</c> (mods.md §4).
    /// </summary>
    Received,
    /// <summary>
    /// A folder given with <c>--mod-dir=</c> while working on a mod; wins over a player mod of the same id.
    /// </summary>
    Development,
    /// <summary>
    /// A copy in a map package (<c>mods/&lt;id&gt;/</c> or <c>mods/&lt;id&gt;.zip</c>), loaded while the game is in that map
    /// (docs/remake/map-editor.md §6.1, <see cref="MapBrings"/>); never in the player's catalog.
    /// </summary>
    Map,
}

/// <summary>
/// A mod as found: its manifest and where its files are. The files are opened only when the mod is loaded.
/// </summary>
public sealed class ModSource
{
    public required ModManifest Manifest { get; init; }
    public required ModOrigin Origin { get; init; }

    /// <summary>
    /// The folder or zip; for a built-in mod its folder (<c>mod.xml</c>, <c>intents.xml</c>, <c>assets/</c>), which may not
    /// exist; for a map's mod the place in the package, for messages (<see cref="Files"/> opens it).
    /// </summary>
    public required string Location { get; init; }

    /// <summary>
    /// Opens the mod's files where they are no folder or zip on disk: a mod in a map package. Null for the others.
    /// </summary>
    public Func<VfsLayer>? Files { get; init; }

    /// <summary>
    /// Whether loading the mod runs C# code of its author's: assemblies or source parts of either side. A mod without any is data
    /// (Lua is sandboxed), which a map may bring without a question (docs/remake/mods.md §7.4).
    /// </summary>
    public bool HasCode => Manifest.HasSimulationCode || Manifest.HasClientCode;

    public string Id => Manifest.Id;

    /// <summary>
    /// A built-in mod from its folder (<c>&lt;game folder&gt;/base/&lt;id&gt;/</c>, laid out as a mod's folder). The manifest
    /// is the folder's <c>mod.xml</c>, so the id a match, a replay or a save records stays that of the mod the base game was
    /// before it moved into the engine, and its version is the engine's (<see cref="EngineInfo.Version"/>, the repository's
    /// <c>SadkVersion</c>, which the file carries); its <c>&lt;Assemblies&gt;</c> name the game's own assemblies, which the
    /// loader finds in the engine's load context and then treats as a mod's: entry points, the Godot check, intents and
    /// systems (mods.md §11a). A host without client code (the headless runner) loads the mod without its client
    /// assemblies, as every mod's.
    /// </summary>
    public static ModSource BuiltIn(string folder)
    {
        var path = Path.Combine(folder, "mod.xml");
        return new ModSource
        {
            Manifest = ModManifest.Parse(File.ReadAllText(path), path),
            Origin = ModOrigin.BuiltIn,
            Location = Path.GetFullPath(folder),
        };
    }
    public bool IsZip => Files is null && Location.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    bool? changesSimulation;

    /// <summary>
    /// Whether the mod changes the simulation, read from its contents (mods.md §2, <see cref="ChangesSimulationIn"/>). Every
    /// player of a match needs such a mod; the registry checksum (mods.md §6.5) catches what this misses. The files are
    /// looked at once, on the first question. Harmony patches are not in it: they are known only once the mod's code ran, so a
    /// mod whose client code patches simulation code is a simulation mod of the loaded set (<see cref="ModSet.MatchSet"/>), not
    /// of this view before the load.
    /// </summary>
    public bool ChangesSimulation => changesSimulation ??= ReadChangesSimulation();

    bool ReadChangesSimulation()
    {
        if (Manifest.HasSimulationCode) return true;
        try
        {
            using var files = OpenFiles();
            return ChangesSimulationIn(files);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return false;   // unreadable: the load reports it
        }
    }

    /// <summary>
    /// The rule of mods.md §2 over the mod's files (<see cref="OpenFiles"/>): the mod changes the simulation when it has
    /// simulation code (a simulation assembly or simulation sources), a data-stage script
    /// (<c>data/data.lua</c>, <c>data/data-updates.lua</c>, <c>data/data-final-fixes.lua</c>; <c>data/settings.lua</c> only
    /// declares settings), XML definitions (<c>defs/*.xml</c>) or a Lua library under <c>scripts/</c> (map scripts of a match require them). The catalog
    /// (<see cref="ChangesSimulation"/>) and a loaded set's match set (<see cref="LoadedMod.ChangesSimulation"/>) both ask it.
    /// </summary>
    public bool ChangesSimulationIn(VfsLayer files) =>
        Manifest.HasSimulationCode
        || ModSet.DataFiles.Any(f => files.TryGet(LogicalPath.Key(f.File), out _))
        || ModSet.DefinitionFiles(files).Any()
        || files.Entries.Any(e => e.Key.StartsWith("scripts/", StringComparison.Ordinal));

    string? contentHash;

    /// <summary>
    /// The mod's content hash (mods.md §9.1, <see cref="ContentHashOf"/>), read once, on the first question; empty when the
    /// files cannot be read (the load reports it).
    /// </summary>
    public string ContentHash => contentHash ??= ReadContentHash();

    string ReadContentHash()
    {
        try
        {
            using var files = OpenFiles();
            return ContentHashOf(Manifest, files);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>
    /// The hash (SHA-256, hex) of the files of a mod that reach the simulation (mods.md §9.1): <c>mod.xml</c>, <c>data/</c>,
    /// <c>defs/</c>, <c>scripts/</c>, the simulation assemblies, the sources of the simulation parts
    /// (<see cref="SourceCompiler.FilesOf"/>) and the libraries in <c>bin/</c> that simulation code may load (not a declared
    /// client assembly, nor a stale build of a source part). Client code and assets are left out: peers may differ in them.
    /// With <paramref name="clientCode"/> (a mod whose client code patches simulation code, mod-surface.md §3.2 P8) the client
    /// assemblies and the sources of the client parts are in it too.
    /// A source mod's hash is that of its sources: its build is deterministic (<see cref="SourceCompiler"/>), so the same
    /// sources run the same code everywhere, and the cached build in the user data is no file of the mod.
    /// </summary>
    public static string ContentHashOf(ModManifest manifest, VfsLayer files, bool clientCode = false)
    {
        var parts = manifest.SimulationSources.Concat(manifest.ClientSources).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var client = clientCode ? new HashSet<string>(StringComparer.Ordinal) : manifest.ClientAssemblies.Select(LogicalPath.Key).ToHashSet(StringComparer.Ordinal);
        var keys = new SortedSet<string>(StringComparer.Ordinal) { "mod.xml" };
        foreach (var e in files.Entries)
            if (e.Key.StartsWith("data/", StringComparison.Ordinal) || e.Key.StartsWith("defs/", StringComparison.Ordinal)
                || e.Key.StartsWith("scripts/", StringComparison.Ordinal)
                || (e.Key.StartsWith("bin/", StringComparison.Ordinal) && e.Key.EndsWith(".dll", StringComparison.Ordinal) && e.Key.IndexOf('/', 4) < 0
                    && !client.Contains(e.Key) && !parts.Contains(Path.GetFileNameWithoutExtension(e.Key))))
                keys.Add(e.Key);
        foreach (var a in manifest.SimulationAssemblies) keys.Add(LogicalPath.Key(a));
        foreach (var part in manifest.SimulationSources)
            foreach (var e in SourceCompiler.FilesOf(manifest, files, part)) keys.Add(e.Key);
        if (clientCode)
        {
            foreach (var a in manifest.ClientAssemblies) keys.Add(LogicalPath.Key(a));
            foreach (var part in manifest.ClientSources)
                foreach (var e in SourceCompiler.FilesOf(manifest, files, part)) keys.Add(e.Key);
        }
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        foreach (var key in keys)
        {
            if (!files.TryGet(key, out var entry)) continue;
            var bytes = files.ReadAllBytes(entry);
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes($"{key}\0{bytes.Length}\0"));
            hash.AppendData(bytes);
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>
    /// The whole mod as a layer of its own (manifest, <c>bin/</c>, <c>data/</c>, <c>assets/</c>, <c>patches/</c>, <c>scripts/</c>, <c>maps/</c>);
    /// not mounted into the game's file system, only its <c>assets/</c> folder is (assets.md §5.1).
    /// </summary>
    public VfsLayer OpenFiles()
    {
        if (Files is { } open) return open();
        if (IsZip) return new ZipLayer($"mod:{Id}", Location);
        return new DirectoryLayer($"mod:{Id}", Location);
    }

    public override string ToString() => $"{Manifest} ({Origin}: {Location})";
}

/// <summary>
/// Every mod the game can see (docs/remake/mods.md §4, maintainer's choice 2026-10-15: the player's mods live in the
/// game folder's <c>mods/</c>). Unreadable manifests and duplicate ids are problems (diagnostics), not exceptions: the mods
/// screen lists them and the other mods stay usable.
/// </summary>
public sealed class ModCatalog
{
    readonly List<ModSource> mods = new();
    public IReadOnlyList<ModSource> Mods => mods;
    public Diagnostics Problems { get; } = new();

    readonly HashSet<ModSource> picked = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The mod of the id: one received from a peer that a room's set picked (<see cref="With"/>), else an installed one before one
    /// received; null when there is none.
    /// </summary>
    public ModSource? Find(string id) =>
        mods.Find(m => m.Id == id && picked.Contains(m)) ?? mods.Find(m => m.Id == id && m.Origin != ModOrigin.Received) ?? mods.Find(m => m.Id == id);

    /// <summary>
    /// Whether the mod loads when its id is enabled: every mod but one received from a peer, which loads only where a room's set picked it
    /// (docs/remake/mods.md §4: received mods are kept apart, a match picks its own).
    /// </summary>
    public bool Loads(ModSource mod) => mod.Origin != ModOrigin.Received || picked.Contains(mod);

    /// <summary>
    /// <c>builtIns</c>: the game's own mods; <c>modsFolder</c>: <c>&lt;game folder&gt;/mods</c>; <c>developmentFolders</c>: <c>--mod-dir=</c> values.
    /// </summary>
    public static ModCatalog Scan(IEnumerable<ModSource> builtIns, string? modsFolder, IEnumerable<string> developmentFolders)
    {
        var catalog = new ModCatalog();
        foreach (var b in builtIns) catalog.Add(b);
        if (modsFolder is not null && Directory.Exists(modsFolder))
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(modsFolder).Order(StringComparer.Ordinal))
            {
                var name = Path.GetFileName(entry);
                if (name.Equals("received", StringComparison.OrdinalIgnoreCase) || name.StartsWith('.')) continue;
                if (Directory.Exists(entry) || entry.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    catalog.TryAdd(entry, ModOrigin.Player);
            }
            var received = Path.Combine(modsFolder, "received");
            if (Directory.Exists(received))
                foreach (var entry in Directory.EnumerateDirectories(received).Order(StringComparer.Ordinal))
                    catalog.TryAdd(entry, ModOrigin.Received);
        }
        foreach (var dir in developmentFolders) catalog.TryAdd(dir, ModOrigin.Development);
        return catalog;
    }

    /// <summary>
    /// This catalog with a map's copies of mods, each in the place of an installed mod of its id; a copy received from a room's host
    /// (docs/remake/mods.md §9.2) is picked in the place of the player's.
    /// </summary>
    public ModCatalog With(IEnumerable<ModSource> copies)
    {
        var with = new ModCatalog();
        with.mods.AddRange(mods);
        with.picked.UnionWith(picked);
        foreach (var copy in copies)
        {
            if (copy.Origin == ModOrigin.Received)
            {
                if (with.mods.Find(m => m.Id == copy.Id && m.Origin == ModOrigin.BuiltIn) is { } builtIn)
                {
                    with.Problems.Error(copy.Id, $"\"{copy.Id}\" is a built-in mod's id; ignored", copy.Location);
                    continue;
                }
                with.mods.RemoveAll(m => m.Id == copy.Id && m.Origin != ModOrigin.Received);
                with.picked.RemoveWhere(m => m.Id == copy.Id);
                with.picked.Add(copy);
                if (!with.mods.Contains(copy)) with.mods.Add(copy);
                continue;
            }
            int i = with.mods.FindIndex(m => m.Id == copy.Id && m.Origin != ModOrigin.Received);
            if (i < 0) with.mods.Add(copy);
            else if (with.mods[i].Origin == ModOrigin.BuiltIn)
                with.Problems.Error(copy.Id, $"\"{copy.Id}\" is a built-in mod's id; ignored", copy.Location);
            else with.mods[i] = copy;
        }
        return with;
    }

    void TryAdd(string location, ModOrigin origin)
    {
        ModManifest manifest;
        try { manifest = ReadManifest(location); }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            if (!File.Exists(Path.Combine(location, "mod.xml")) && Directory.Exists(location) && origin != ModOrigin.Development)
                return;   // a folder that is no mod (a mod's leftovers, notes): not worth a problem line
            Problems.Error("", e.Message, location);
            return;
        }
        var name = Path.GetFileName(location.TrimEnd('/', '\\'));
        // only a zip's extension goes: ids have dots ("core.mainmenu")
        var stem = name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        if (origin == ModOrigin.Player && !stem.Equals(manifest.Id, StringComparison.Ordinal))
            Problems.Warning(manifest.Id, $"the folder is named \"{name}\" but the mod's id is \"{manifest.Id}\"; the id counts", location);
        Add(new ModSource { Manifest = manifest, Origin = origin, Location = Path.GetFullPath(location) });
    }

    void Add(ModSource source)
    {
        // received mods are kept apart: several versions may be present, a match picks its own (mods.md §4)
        if (source.Origin == ModOrigin.Received) { mods.Add(source); return; }
        int i = mods.FindIndex(m => m.Id == source.Id && m.Origin != ModOrigin.Received);
        if (i < 0) { mods.Add(source); return; }
        var existing = mods[i];
        if (existing.Origin == ModOrigin.BuiltIn)
            Problems.Error(source.Id, $"\"{source.Id}\" is a built-in mod's id; ignored", source.Location);
        else if (source.Origin == ModOrigin.Development)
        {
            Problems.Warning(source.Id, $"the development folder {source.Location} is used instead of {existing.Location}");
            mods[i] = source;
        }
        else Problems.Error(source.Id, $"a second mod with the id \"{source.Id}\" ({existing.Location}); ignored", source.Location);
    }

    static ModManifest ReadManifest(string location)
    {
        if (location.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(location);
            var entry = zip.Entries.FirstOrDefault(e => e.FullName.Equals("mod.xml", StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidDataException("no mod.xml at the top of the zip");
            using var reader = new StreamReader(entry.Open());
            return ModManifest.Parse(reader.ReadToEnd(), location + "/mod.xml");
        }
        var path = Path.Combine(location, "mod.xml");
        if (!File.Exists(path)) throw new InvalidDataException("no mod.xml");
        return ModManifest.Parse(File.ReadAllText(path), path);
    }
}

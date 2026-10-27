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
    /// exist.
    /// </summary>
    public required string Location { get; init; }

    /// <summary>
    /// Entry point types of a built-in mod (its code is compiled with the game, mods.md §2).
    /// </summary>
    public IReadOnlyList<Type> BuiltInEntryTypes { get; init; } = Array.Empty<Type>();

    /// <summary>
    /// A built-in mod that has client code (Godot) which a host without it (the headless runner) cannot hand over: the
    /// mod is then loaded as a mod whose client assemblies are not loaded, and its client-side intents are not checked.
    /// </summary>
    public bool BuiltInClientCode { get; init; }

    public string Id => Manifest.Id;

    /// <summary>
    /// A built-in mod from its folder (<c>&lt;game folder&gt;/base/&lt;id&gt;/</c>, laid out as a mod's folder) and the entry
    /// point types the host hands over; the manifest is the folder's <c>mod.xml</c>, so the id and version a match, a
    /// replay or a save records stay those of the mod the base game was before it moved into the engine.
    /// </summary>
    public static ModSource BuiltIn(string folder, params Type[] entryTypes) => BuiltIn(folder, false, entryTypes);

    /// <summary>
    /// A built-in mod as <see cref="BuiltIn(string, Type[])"/>; <paramref name="clientCode"/>: it has client code the host
    /// leaves out or hands over (<see cref="BuiltInClientCode"/>).
    /// </summary>
    public static ModSource BuiltIn(string folder, bool clientCode, params Type[] entryTypes)
    {
        var path = Path.Combine(folder, "mod.xml");
        return new ModSource
        {
            Manifest = ModManifest.Parse(File.ReadAllText(path), path),
            Origin = ModOrigin.BuiltIn,
            Location = Path.GetFullPath(folder),
            BuiltInEntryTypes = entryTypes,
            BuiltInClientCode = clientCode || entryTypes.Any(t => typeof(IClientMod).IsAssignableFrom(t)),
        };
    }
    public bool IsZip => Location.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    bool? changesSimulation;

    /// <summary>
    /// Whether the mod changes the simulation, read from its contents (mods.md §2, <see cref="ChangesSimulationIn"/>). Every
    /// player of a match needs such a mod; the registry checksum (mods.md §6.5) catches what this misses. The files are
    /// looked at once, on the first question.
    /// </summary>
    public bool ChangesSimulation => changesSimulation ??= ReadChangesSimulation();

    bool ReadChangesSimulation()
    {
        if (HasSimulationCode) return true;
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
    /// simulation code (a simulation assembly; a built-in mod's simulation entry point), a data-stage script
    /// (<c>data/data.lua</c>, <c>data/data-updates.lua</c>, <c>data/data-final-fixes.lua</c>; <c>data/settings.lua</c> only
    /// declares settings), XML definitions (<c>defs/*.xml</c>) or a Lua library under <c>scripts/</c> (map scripts of a match require them). The catalog
    /// (<see cref="ChangesSimulation"/>) and a loaded set's match set (<see cref="LoadedMod.ChangesSimulation"/>) both ask it.
    /// </summary>
    public bool ChangesSimulationIn(VfsLayer files) =>
        HasSimulationCode
        || ModSet.DataFiles.Any(f => files.TryGet(LogicalPath.Key(f.File), out _))
        || ModSet.DefinitionFiles(files).Any()
        || files.Entries.Any(e => e.Key.StartsWith("scripts/", StringComparison.Ordinal));

    bool HasSimulationCode =>
        Origin == ModOrigin.BuiltIn ? BuiltInEntryTypes.Any(t => typeof(IMod).IsAssignableFrom(t)) : Manifest.SimulationAssemblies.Count > 0;

    /// <summary>
    /// The whole mod as a layer of its own (manifest, <c>bin/</c>, <c>data/</c>, <c>assets/</c>, <c>patches/</c>, <c>scripts/</c>, <c>maps/</c>);
    /// not mounted into the game's file system, only its <c>assets/</c> folder is (assets.md §5.1).
    /// </summary>
    public VfsLayer OpenFiles()
    {
        if (IsZip) return new ZipLayer($"mod:{Id}", Location);
        return new DirectoryLayer($"mod:{Id}", Location);
    }

    public override string ToString() => $"{Manifest} ({Origin}: {Location})";
}

/// <summary>
/// Every mod the game can see (docs/remake/mods.md §4, maintainer's choice 2026-10-15: the player's mods live in the
/// game folder's <c>mods/</c>). Unreadable manifests and duplicate ids are problems, not exceptions: the mods screen
/// lists them and the other mods stay usable.
/// </summary>
public sealed class ModCatalog
{
    readonly List<ModSource> mods = new();
    readonly List<string> problems = new();

    public IReadOnlyList<ModSource> Mods => mods;
    public IReadOnlyList<string> Problems => problems;

    public ModSource? Find(string id) => mods.Find(m => m.Id == id);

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

    void TryAdd(string location, ModOrigin origin)
    {
        ModManifest manifest;
        try { manifest = ReadManifest(location); }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            if (!File.Exists(Path.Combine(location, "mod.xml")) && Directory.Exists(location) && origin != ModOrigin.Development)
                return;   // a folder that is no mod (a mod's leftovers, notes): not worth a problem line
            problems.Add($"{location}: {e.Message}");
            return;
        }
        var name = Path.GetFileName(location.TrimEnd('/', '\\'));
        // only a zip's extension goes: ids have dots ("core.mainmenu")
        var stem = name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        if (origin == ModOrigin.Player && !stem.Equals(manifest.Id, StringComparison.Ordinal))
            problems.Add($"{location}: the folder is named \"{name}\" but the mod's id is \"{manifest.Id}\"; the id counts");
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
            problems.Add($"{source.Location}: \"{source.Id}\" is a built-in mod's id; ignored");
        else if (source.Origin == ModOrigin.Development)
        {
            problems.Add($"{source.Id}: the development folder {source.Location} is used instead of {existing.Location}");
            mods[i] = source;
        }
        else problems.Add($"{source.Location}: a second mod with the id \"{source.Id}\" ({existing.Location}); ignored");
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

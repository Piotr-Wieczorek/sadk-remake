using System.IO.Compression;
using Sadk.Engine.Assets;

namespace Sadk.Engine.Mods;

public enum ModOrigin
{
    /// Comes with the game (`base`, `refined`): its code is part of the game's own assemblies.
    BuiltIn,
    /// The player's: `<game folder>/mods/<id>/` or `<id>.zip`.
    Player,
    /// Received from a peer for a match: `<game folder>/mods/received/<id>-<version>-<hash>/` (mods.md §4).
    Received,
    /// A folder given with `--mod-dir=` while working on a mod; wins over a player mod of the same id.
    Development,
}

/// A mod as found: its manifest and where its files are. The files are opened only when the mod is loaded.
public sealed class ModSource
{
    public required ModManifest Manifest { get; init; }
    public required ModOrigin Origin { get; init; }

    /// The folder or zip; for a built-in mod its assets folder, which may not exist.
    public required string Location { get; init; }

    /// Entry point types of a built-in mod (its code is compiled with the game, mods.md §2).
    public IReadOnlyList<Type> BuiltInEntryTypes { get; init; } = Array.Empty<Type>();

    public string Id => Manifest.Id;
    public bool IsZip => Location.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    /// The whole mod as a layer of its own (manifest, `bin/`, `data/`, `assets/`, `patches/`, `scripts/`, `maps/`);
    /// not mounted into the game's file system, only its `assets/` folder is (assets.md §5.1).
    public VfsLayer OpenFiles()
    {
        if (IsZip) return new ZipLayer($"mod:{Id}", Location);
        return new DirectoryLayer($"mod:{Id}", Location);
    }

    public override string ToString() => $"{Manifest} ({Origin}: {Location})";
}

/// Every mod the game can see (docs/remake/mods.md §4, maintainer's choice 2026-10-15: the player's mods live in the
/// game folder's `mods/`). Unreadable manifests and duplicate ids are problems, not exceptions: the mods screen
/// lists them and the other mods stay usable.
public sealed class ModCatalog
{
    readonly List<ModSource> mods = new();
    readonly List<string> problems = new();

    public IReadOnlyList<ModSource> Mods => mods;
    public IReadOnlyList<string> Problems => problems;

    public ModSource? Find(string id) => mods.Find(m => m.Id == id);

    /// `builtIns`: the game's own mods; `modsFolder`: `<game folder>/mods`; `developmentFolders`: `--mod-dir=` values.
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

using Godot;
using Sadk.Engine;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;

namespace Sadk.Game;

/// The game's mods (docs/remake/mods.md §4-§6): the catalog of `<game folder>/mods/`, the profile in
/// `<game folder>/profiles/`, and the loaded set. Changing the enabled mods unloads the current set in the process
/// and loads the new one (maintainer's decision, 2026-10-15); a mod whose code cannot be released is reported, and
/// only a restart removes it.
public static class GameMods
{
    public static ModCatalog Catalog { get; private set; } = new();
    public static ModProfile Profile { get; private set; } = null!;
    public static ModSet? Current { get; private set; }

    /// The intent bus of the whole run (mods.md §11a); each loaded set's table is put under it, and taken away
    /// before the set unloads.
    public static IntentBus Intents { get; private set; } = null!;

    public static void Attach(IntentBus bus) => Intents = bus;

    /// Mods that survived an unload: their code stays in the process until the game restarts.
    public static List<string> Lingering { get; } = new();

    public static string ModsFolder => Path.Combine(Boot.GameFolder, "mods");
    public static string ProfilesFolder => Path.Combine(Boot.GameFolder, "profiles");

    /// The game's own mods: `base` (its code is part of the game; its assets folder is `mods/base/` of the game).
    static IEnumerable<ModSource> BuiltIns()
    {
        yield return new ModSource
        {
            Manifest = new ModManifest
            {
                Id = LoadOrder.Base, Version = new SemVer(1, 0, 0), Simulation = true,
                Title = "Die Siedler – Aufbruch der Kulturen", Description = "The base game, from the original installation.",
            },
            Origin = ModOrigin.BuiltIn,
            Location = Path.Combine(ModsFolder, LoadOrder.Base),
            BuiltInEntryTypes = BaseEntryTypes,
        };
    }

    /// Set by the game's composition root once `Sadk.Base` exists.
    public static IReadOnlyList<Type> BaseEntryTypes { get; set; } = Array.Empty<Type>();

    public static void Scan(IEnumerable<string> developmentFolders)
    {
        Catalog = ModCatalog.Scan(BuiltIns(), ModsFolder, developmentFolders);
        Profile = ModProfile.Load(ProfilesFolder);
        foreach (var p in Catalog.Problems) GD.PrintErr($"mods: {p}");
    }

    static ModHost Host() => new()
    {
        Vfs = GameAssets.Vfs,
        AssetLoaders = GameAssets.Loaders,
        AssetCache = GameAssets.Cache,
        LoadClientCode = true,
        Log = line => GD.Print(line),
        Intents = Intents,
    };

    /// Loads the given mods (with `base`); on failure nothing is loaded and the errors are returned.
    public static IReadOnlyList<string> Load(IEnumerable<string> enabled)
    {
        var (order, errors) = LoadOrder.Resolve(Catalog, enabled);
        if (errors.Count > 0) return errors;
        try
        {
            Current = ModSet.Load(Host(), order);
            GD.Print($"mods: {string.Join(", ", Current.Mods.Select(m => m.Source.Manifest.ToString()))}");
            Intents.Use(Current.Intents!, Current);
            if (Intents.Trace) foreach (var line in Current.Intents!.Describe()) GD.Print("  " + line);
            return Array.Empty<string>();
        }
        catch (ModLoadException e) { return e.Errors; }
    }

    /// Unloads the current set; mods whose code stays alive are remembered in `Lingering`.
    public static UnloadResult Unload()
    {
        if (Current is null) return new UnloadResult(Array.Empty<string>());
        Intents.Release();
        var result = Current.Unload();
        Current = null;
        foreach (var id in result.StillLoaded)
            if (!Lingering.Contains(id)) Lingering.Add(id);
        if (!result.Clean) GD.PrintErr($"mods still loaded after unloading (restart to remove them): {string.Join(", ", result.StillLoaded)}");
        return result;
    }

    /// Switches to another set of enabled mods and keeps it in the profile.
    public static (UnloadResult Unload, IReadOnlyList<string> Errors) Apply(IReadOnlyList<string> enabled)
    {
        var unload = Unload();
        var errors = Load(enabled);
        if (errors.Count == 0)
        {
            Profile.SetEnabled(enabled, Catalog);
            if (!Profile.TrySave()) GD.PrintErr($"cannot write {Profile.Path}");
        }
        return (unload, errors);
    }
}

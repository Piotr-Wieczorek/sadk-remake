using Sadk.Engine;
using Sadk.Engine.Assets;

namespace Sadk.Headless;

static partial class Program
{
    static int ValidateModsCommand(Dictionary<string, string> opts)
    {
        var (_, output) = Locate(opts);
        var order = ResolveLoadOrder(opts, catalog => opts.TryGetValue("enable", out var list)
            ? list.Split(',', StringSplitOptions.RemoveEmptyEntries)
            : Sadk.Engine.Mods.ModProfile.Load(Path.Combine(UserData.Root, "profiles"), opts.GetValueOrDefault("profile") ?? "default").EnabledIn(catalog).ToArray());
        if (order is null) return 1;
        Console.WriteLine($"load order: {string.Join(", ", order.Select(m => m.Manifest.ToString()))}");
        if (LoadModSet(opts, output, order, Console.WriteLine) is not { } loaded) return 1;
        using var vfs = loaded.Vfs;
        bool patchesFailed = Report(loaded.Set, vfs, opts);
        var result = loaded.Set.Unload();
        Console.WriteLine(result.Clean ? "unloaded: every mod's code released" : $"unloaded, but still in memory: {string.Join(", ", result.StillLoaded)}");
        return result.Clean && !patchesFailed ? 0 : 1;
    }

    /// <summary>
    /// The diagnostics to print: all, or with <c>--mod=&lt;id&gt;</c> only those of that mod (<see cref="Diagnostic.Owner"/>).
    /// </summary>
    static Func<Diagnostic, bool> Shown(Dictionary<string, string> opts) =>
        opts.TryGetValue("mod", out var id) ? d => d.Owner == id : _ => true;

    /// <summary>
    /// What the loaded set holds; true when a patch failed. In a frame of its own: a Debug build keeps a method's hidden
    /// locals (a loop over the registry's kinds, which are the mods' types) alive to its end, which would keep the mods'
    /// code alive through the unload that follows.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static bool Report(Sadk.Engine.Mods.ModSet set, VirtualFileSystem vfs, Dictionary<string, string> opts)
    {
        Console.WriteLine($"layers: {string.Join(", ", vfs.Layers.Select(l => $"{l.Name} ({l.Count} files)"))}");
        foreach (var (name, value) in set.Settings.Startup()) Console.WriteLine($"startup setting {name} = {value}");
        // every patched document built now, so patches that miss their target show here and not first in the game
        int patchProblems = set.Documents!.Problems.Count;
        foreach (var file in set.Documents.PatchedFiles.Order(StringComparer.Ordinal))
            Console.WriteLine(set.Documents.Get(file) is null ? $"error: a patch names {file}, which no layer has" : $"patched document: {file}");
        bool patchesFailed = set.Documents.Problems.Count > patchProblems;
        foreach (var kind in set.Registry.Kinds) Console.WriteLine($"registry {kind.Name,-15} {kind.Entries.Count,4} entries");
        foreach (var w in set.Registry.Warnings.Where(Shown(opts)).Take(10)) Console.WriteLine($"registry warning: {w}");
        Console.WriteLine($"registry checksum: {(set.Registry.Checksum.Length > 0 ? set.Registry.Checksum : "(none)")}");
        foreach (var w in Sadk.Engine.Mods.BuiltInRanges.Missing(set.Mods).Where(Shown(opts))) Console.WriteLine($"warning: {w}");
        foreach (var rule in set.Simulation!.Rules.Rules) Console.WriteLine($"rule {rule}");
        foreach (var line in set.Intents!.Describe()) Console.WriteLine($"intents: {line}");
        foreach (var c in set.Simulation!.Commands.Types) Console.WriteLine($"command {c} [{c.Owner}]");
        Console.WriteLine($"systems: {string.Join(", ", set.Simulation.Systems.Select(s => s.Id))}");
        var headless = set.Mods.Where(m => m.ClientCodeMissing).Select(m => m.Id).ToList();
        if (headless.Count > 0) Console.WriteLine($"intents: client code not loaded, not checked: {string.Join(", ", headless)}");
        return patchesFailed;
    }

    /// <summary>
    /// The built-in base game without its Godot side: <c>core.game</c>'s simulation (<c>Sadk.Simulation</c>), its data
    /// from the game folder's <c>base/</c> when there is one, else from the copy next to this program (built from
    /// <c>src/Base</c>). Their client assemblies (core.game's renderer, core.mainmenu) are left out, as every mod's are here,
    /// and their client-side intents are not checked.
    /// </summary>
    static Sadk.Engine.Mods.ModSource[] BuiltIns(string gameFolder)
    {
        var baseFolder = Path.Combine(gameFolder, "base");
        if (!Directory.Exists(Path.Combine(baseFolder, "core.game"))) baseFolder = Path.Combine(AppContext.BaseDirectory, "base");
        return new[]
        {
            Sadk.Engine.Mods.ModSource.BuiltIn(Path.Combine(baseFolder, "core.game")),
            Sadk.Engine.Mods.ModSource.BuiltIn(Path.Combine(baseFolder, "core.mainmenu")),
            Sadk.Engine.Mods.ModSource.BuiltIn(Path.Combine(baseFolder, "core.mapeditor")),
        };
    }

    static string GameFolder(Dictionary<string, string> opts) => opts.GetValueOrDefault("game-folder") ?? Environment.CurrentDirectory;

    /// <summary>
    /// The load order of the mods <paramref name="enabled"/> names for the catalog of the game folder (<c>--game-folder</c>,
    /// <c>--mod-dir</c>); null (after the catalog's problems and the errors are printed) when it does not resolve.
    /// </summary>
    static List<Sadk.Engine.Mods.ModSource>? ResolveLoadOrder(Dictionary<string, string> opts, Func<Sadk.Engine.Mods.ModCatalog, IEnumerable<string>> enabled) =>
        Catalog(opts) is var catalog ? Order(opts, catalog, enabled(catalog)) : null;

    // the catalog of the game folder, its problems printed
    static Sadk.Engine.Mods.ModCatalog Catalog(Dictionary<string, string> opts)
    {
        var gameFolder = GameFolder(opts);
        var dev = opts.GetValueOrDefault("mod-dir")?.Split(';', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();
        var catalog = Sadk.Engine.Mods.ModCatalog.Scan(BuiltIns(gameFolder), Path.Combine(gameFolder, "mods"), dev);
        foreach (var p in catalog.Problems.Where(Shown(opts))) Console.WriteLine($"catalog: {p}");
        return catalog;
    }

    // the load order of the ids, or null after the errors are printed
    static List<Sadk.Engine.Mods.ModSource>? Order(Dictionary<string, string> opts, Sadk.Engine.Mods.ModCatalog catalog, IEnumerable<string> enabled)
    {
        var (order, errors) = Sadk.Engine.Mods.LoadOrder.Resolve(catalog, enabled);
        foreach (var e in errors.Where(Shown(opts)))
            Console.WriteLine($"{(e.Severity == Sadk.Engine.DiagnosticSeverity.Warning ? "warning" : "error")}: {e}");
        return errors.HasErrors ? null : order;
    }

    /// <summary>
    /// The mod set of the given mods for no map, loaded quietly: the load order resolved, then the set; null (after the errors are
    /// printed) when either fails. <see cref="LoadModSetFor"/> is the one for a map.
    /// </summary>
    static (Sadk.Engine.Mods.ModSet Set, VirtualFileSystem Vfs)? LoadModSet(Dictionary<string, string> opts, string output, IReadOnlyList<string> enabled) =>
        ResolveLoadOrder(opts, _ => enabled) is { } order ? LoadModSet(opts, output, order, QuietLog) : null;

    /// <summary>
    /// The log of a quiet load: of the load's lines only its warnings about the mods are printed (a mod that uses the slots'
    /// deprecated attribute names, <see cref="Sadk.Engine.Mods.ModSet.Deprecations"/>), as the load order's warnings are.
    /// </summary>
    static void QuietLog(string line)
    {
        if (line.StartsWith("mods: warning: ", StringComparison.Ordinal)) Console.WriteLine(line);
    }

    // the conversion's file system
    static VirtualFileSystem Files(string output)
    {
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(output, "data")));
        // the maps received from hosts (docs/remake/multiplayer.md §4)
        ReceivedAssets.MountMaps(vfs);
        return vfs;
    }

    /// <summary>
    /// The mod set of a load order with the conversion's file system, as the game loads it without client code; null
    /// (after the errors are printed) when it does not load. The caller disposes the file system. <paramref name="entered"/> is the
    /// map the set is for, handed to the mods (<see cref="Sadk.Engine.Mods.ModContext.EnteredMap"/>).
    /// </summary>
    static (Sadk.Engine.Mods.ModSet Set, VirtualFileSystem Vfs)? LoadModSet(Dictionary<string, string> opts, string output, List<Sadk.Engine.Mods.ModSource> order, Action<string> log,
        Sadk.Engine.Mods.MapAdmission? entered = null)
    {
        var vfs = Files(output);
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        var host = new Sadk.Engine.Mods.ModHost
        {
            Vfs = vfs, AssetLoaders = loaders, Log = log, SettingValues = SettingValues(opts), EnteredMap = entered,
            // source mods compile as in the game (their simulation parts; the user folder's cache)
            Sources = new Sadk.Engine.Mods.SourceCompiler(Path.Combine(Sadk.Engine.UserData.Root, "cache", "mods")),
        };
        try { return (Sadk.Engine.Mods.ModSet.Load(host, order), vfs); }
        catch (Sadk.Engine.Mods.ModLoadException e)
        {
            foreach (var x in e.Errors.Where(Shown(opts))) Console.WriteLine($"error: {x}");
            vfs.Dispose();
            return null;
        }
    }

    /// <summary>
    /// The mods' setting values of <c>--setting=&lt;name&gt;=&lt;value&gt;;…</c> (mods.md §6.2), as the game's profile hands them to the
    /// mod set: <c>--setting=builderprofession.builderUsesBuildingProfession=false</c>.
    /// </summary>
    static List<(string Name, string Value)> SettingValues(Dictionary<string, string> opts) =>
        (opts.GetValueOrDefault("setting") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).Select(kv => (kv[0].Trim(), kv.Length > 1 ? kv[1].Trim() : "")).ToList();
}

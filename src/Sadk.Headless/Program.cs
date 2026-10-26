using System.Diagnostics;
using Sadk.Convert;
using Sadk.Engine;
using Sadk.Engine.Assets;

namespace Sadk.Headless;

/// <summary>
/// Command-line runner without Godot (docs/remake/sim-boundary.md §3).
/// <code><![CDATA[
/// convert [--install=<game folder>] [--out=<folder>] [--full] [--jobs=<n>]
///     start check, then the conversion of what is stale (everything with --full)
/// check   [--install=...] [--out=...]      the start check alone
/// verify  [--install=...] [--out=...]      loads every converted asset through the virtual file system
/// compare <folder a> <folder b>            compares two conversions output by output (determinism)
/// validate-mods [--install=...] [--out=...] [--game-folder=<folder>] [--mod-dir=<a>;<b>] [--enable=<id>,<id>] [--setting=<name>=<value>;...]
///     loads a mod set like the game (without client code): load order, patch report, settings, data stage,
///     registry checksum, the game rules with their layers, the intent table (declarations, listeners, routes; ids of mods whose client code is not
///     loaded are not checked); then unloads it and checks that every mod's code was released (mods.md §11)
/// reference --install=<original> --name=<id> [--drm-free=<exe>] --out=<file.json.gz>
///     the fingerprint of an unmodified installation (every file's hash), for Sadk.Convert/Reference
/// replay --log=<file.sadkreplay> [--ticks=<n>] [--install=...] [--out=...] [--game-folder=...] [--mod-dir=...] [--enable=...] [--setting=...]
///     builds the log's world with the mod set it names (or --enable's; a warning when its game rules differ from the log's) and, for a world from a map, the map its setup names
///     (refused when the map's bytes differ), runs its commands at their ticks for n ticks (by default as many as the logged
///     session ran), compares every net tick's checksum with the log's and prints the checksum at the end (sim-boundary.md
///     §2, §4); exit code 1 when a checksum differs
/// world --map=<name> [--slots=<list>] [--resources=<0..3>] [--reveal] [--win=<0..3>] [--god[=<slots>]] [--commands=<file>] [--ticks=<n>]
///       [--log=<file.sadkreplay>] [--save=<file.aav>] [--install=...] [--out=...] [--game-folder=...] [--mod-dir=...] [--enable=...]
///       [--setting=<name>=<value>;...]
///     builds the world of a free game on a map package with the mod set (the built-in core.game and the mods --enable names,
///     e.g. --enable=refined for the remake's fixes of the original's simulation bugs; --setting gives the mods' settings
///     values as the profile would, --setting=refined.fieldBlessing=false): the
///     map's own slots, changed by --slots (human:bavarians,computer:egyptians::2,closed); prints the map, the unique id
///     counter, the entities by kind, the players, the build's warnings, the checksum that opens net tick 0 and the hash of
///     the whole state; --commands runs a scripted session (one command per line: tick, command id, fields as JSON), with
///     --ticks runs that many ticks offline after it and prints the checksum then (a script's milestones and its end
///     summary cover those ticks too; each player message says whether the message list adds it or refreshes a listed one,
///     and the summary counts both per key); --log writes the session, which replay runs again; --save writes the world at the
///     end as a save (the original's .aav container); --god makes the local human a god (the remake's debug god mode:
///     buildings placed complete, depots full, the map seen), --god=0,2 the named slots; --navy prints the sea routes and the
///     ships at the end; without --commands the --ticks run lists the buildings placed and completed, the attacks
///     ("!You are under attack!"), the territory buildings removed and every destroy countdown started (a computer player
///     burning a building it expects to lose), then each player's buildings and stock
/// world --load=<file.aav> [--commands=<file>] [--ticks=<n>] [--save=<file.aav>] [--navy]
///     builds the world from a save instead of a map and runs on as above (a script's commands from the save's tick on)
/// world --map=<name> --roundtrip=<tick>,<tick> [--ticks=<end>] [--commands=<file>] [--save=<folder>]
///     the save and load check: saves at each tick, loads, saves again (bytes equal?) and runs to the end tick, comparing the
///     checksum and the state hash after every tick with the uninterrupted run; --save keeps the saves in a folder
/// ]]></code>
/// <para>
/// <c>convert</c> and <c>check</c> compare the installation with the original and list the differences; <c>--accept-differences</c>
/// records that the player accepts them (the game asks instead).
/// </para>
/// <para>
/// Without --out the conversion goes to the game's default folder (<c>UserData.DefaultConversionFolder/&lt;install id&gt;</c>);
/// a game that was told another folder at its first start keeps it in its <c>settings.xml</c>.
/// </para>
/// </summary>
static partial class Program
{
    static int Main(string[] args)
    {
        if (args.Length == 0) return Usage();
        var opts = args.Skip(1).Where(a => a.StartsWith("--")).Select(a => a[2..].Split('=', 2))
                       .ToDictionary(kv => kv[0], kv => kv.Length > 1 ? kv[1] : "");
        var positional = args.Skip(1).Where(a => !a.StartsWith("--")).ToList();
        try
        {
            return args[0] switch
            {
                "convert" => ConvertCommand(opts),
                "check" => CheckCommand(opts),
                "verify" => VerifyCommand(opts),
                "compare" when positional.Count == 2 => CompareCommand(positional[0], positional[1]),
                "reference" => ReferenceCommand(opts),
                "validate-mods" => ValidateModsCommand(opts),
                "replay" => ReplayCommand(opts),
                "world" => WorldCommand(opts),
                _ => Usage(),
            };
        }
        catch (Exception e) when (e is DirectoryNotFoundException or InvalidOperationException)
        {
            Console.Error.WriteLine(e.Message);
            return 2;
        }
    }

    static int Usage()
    {
        Console.Error.WriteLine("usage: Sadk.Headless convert|check [--install=<game folder>] [--out=<folder>] [--full] [--jobs=<n>] [--accept-differences]");
        Console.Error.WriteLine("       Sadk.Headless verify [--install=<game folder>] [--out=<folder>]");
        Console.Error.WriteLine("       Sadk.Headless compare <conversion a> <conversion b>");
        Console.Error.WriteLine("       Sadk.Headless reference --install=<original> --name=<id> [--exe-kind=<kind>] [--drm-free=<exe>] [--description=<text>] --out=<file.json.gz>");
        Console.Error.WriteLine("       Sadk.Headless validate-mods [--game-folder=<folder>] [--mod-dir=<a>;<b>] [--enable=<id>,<id>] [--profile=<name>] [--setting=<name>=<value>;...]");
        Console.Error.WriteLine("       Sadk.Headless replay --log=<file.sadkreplay> [--ticks=<n>] [--game-folder=<folder>] [--mod-dir=<a>;<b>] [--enable=<id>,<id>] [--setting=<name>=<value>;...]");
        Console.Error.WriteLine("       Sadk.Headless world --map=<name> [--slots=<list>] [--resources=<0..3>] [--reveal] [--win=<0..3>] [--god[=<slots>]] [--commands=<file>] [--enable=<id>,<id>] [--setting=<name>=<value>;...] [--ticks=<n>] [--log=<file>] [--save=<file.aav>] [--navy]");
        Console.Error.WriteLine("       Sadk.Headless world --load=<file.aav> [--commands=<file>] [--ticks=<n>] [--save=<file.aav>] [--navy]");
        Console.Error.WriteLine("       Sadk.Headless world --map=<name> --roundtrip=<tick>,<tick> [--ticks=<end>] [--commands=<file>] [--save=<folder>]");
        return 2;
    }

    static (Installation install, string output) Locate(Dictionary<string, string> opts)
    {
        var install = Installation.Find(opts.GetValueOrDefault("install"))
                      ?? throw new DirectoryNotFoundException("no installation found: pass --install=<folder that holds data>");
        var output = opts.GetValueOrDefault("out") is { Length: > 0 } o ? o : Path.Combine(UserData.DefaultConversionFolder, install.InstallId);
        Console.WriteLine($"installation {install.Root}: {install.Identity}{(install.Identity.IsKnown ? "" : " (not the known build)")}");
        Console.WriteLine($"conversion   {output}");
        return (install, output);
    }

    static string Show(string s) => s.Length == 0 ? "?" : s;

    static int CheckCommand(Dictionary<string, string> opts)
    {
        var (install, output) = Locate(opts);
        var clock = Stopwatch.StartNew();
        var check = StartCheck.Run(install, output);
        Console.WriteLine($"{check.State}: {check.JobsToRun.Count} jobs to run ({clock.ElapsedMilliseconds} ms)");
        foreach (var r in check.Reasons) Console.WriteLine("  " + r);
        if (Converter.Reverify(install, output) is { } record) ShowVerification(record, opts, output);
        return check.NeedsConversion ? 1 : 0;
    }

    static int ConvertCommand(Dictionary<string, string> opts)
    {
        var (install, output) = Locate(opts);
        IReadOnlySet<string>? only = null;
        if (!opts.ContainsKey("full"))
        {
            var check = StartCheck.Run(install, output);
            Console.WriteLine($"start check: {check.State}, {check.JobsToRun.Count} jobs");
            if (!check.NeedsConversion) return 0;
            if (check.State == CheckState.Stale) only = check.JobsToRun;
        }
        int lastTenth = -1;
        var progress = new SyncProgress(p =>
        {
            int tenth = p.Done * 10 / Math.Max(1, p.Total);
            if (tenth <= lastTenth) return;
            lastTenth = tenth;
            Console.WriteLine($"  {tenth * 10,3} %  {p.Done}/{p.Total}  failed {p.Failed}");
        });
        int jobs = opts.TryGetValue("jobs", out var j) && int.TryParse(j, out var n) ? n : 0;
        var result = Converter.RunAsync(install, output, only, progress, default, jobs).GetAwaiter().GetResult();
        Console.WriteLine($"ran {result.Ran} jobs in {result.Elapsed.TotalSeconds:F1} s, {result.Failed} failed, {result.Removed} removed");
        foreach (var (topic, lines) in result.Report.Topics)
            Console.WriteLine($"  {topic}: {lines.Count}");
        Console.WriteLine($"report: {Path.Combine(output, "report.md")}");
        if (ConversionRecord.Load(output) is { } record) ShowVerification(record, opts, output);
        return result.Failed == 0 ? 0 : 1;
    }

    static int VerifyCommand(Dictionary<string, string> opts)
    {
        var (_, output) = Locate(opts);
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(output, "data")));
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        HeadlessProbes.Register(loaders);
        var cache = new AssetCache(vfs, loaders);
        int failed = 0;
        foreach (var kind in AssetKinds.All)
        {
            int ok = 0, bad = 0, unsupported = 0;
            var clock = Stopwatch.StartNew();
            foreach (var e in vfs.Enumerate(kind))
            {
                IAssetLoader loader;
                try { loader = cache.LoaderFor(e, kind); }
                catch (AssetLoadException) { unsupported++; continue; }
                try { loader.Finish(cache.Decode(loader, e, kind)); ok++; }
                catch (AssetLoadException x) { bad++; if (bad <= 10) Console.WriteLine($"  BAD {x.Message}"); }
            }
            if (ok + bad + unsupported == 0) continue;
            failed += bad;
            Console.WriteLine($"{kind.Name,-14} {ok,5} loaded, {bad} failed{(unsupported > 0 ? $", {unsupported} without a headless loader" : "")} ({clock.ElapsedMilliseconds} ms)");
        }
        return failed == 0 ? 0 : 1;
    }

    static void ShowVerification(ConversionRecord record, Dictionary<string, string> opts, string output)
    {
        var v = record.Verification;
        if (v is null) return;
        if (v.Edition is null) Console.WriteLine("original: no reference edition for this installation; its files were not compared");
        else Console.WriteLine($"original: compared with {v.Edition}: {v.Differences.Count} differences"
                               + $" (content {(v.ContentIsOriginal ? "original" : "modified")}, simulation {(v.SimulationIsOriginal ? "original" : "modified")})");
        foreach (var d in v.Differences.Take(30)) Console.WriteLine("  " + d);
        if (v.Differences.Count > 30) Console.WriteLine($"  ... {v.Differences.Count - 30} more (report.md)");
        if (!v.HasWarnings) return;
        if (opts.ContainsKey("accept-differences")) { Converter.AcceptDifferences(output); Console.WriteLine("differences accepted"); }
        else if (!record.DifferencesSettled) Console.WriteLine("not accepted yet: --accept-differences accepts them (the game asks)");
    }

    static int ValidateModsCommand(Dictionary<string, string> opts)
    {
        var (_, output) = Locate(opts);
        var gameFolder = opts.GetValueOrDefault("game-folder") ?? Environment.CurrentDirectory;
        var modsFolder = Path.Combine(gameFolder, "mods");
        var dev = opts.GetValueOrDefault("mod-dir")?.Split(';', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();
        var catalog = Sadk.Engine.Mods.ModCatalog.Scan(BuiltIns(gameFolder), modsFolder, dev);
        foreach (var p in catalog.Problems) Console.WriteLine($"catalog: {p}");
        var enabled = opts.TryGetValue("enable", out var list)
            ? list.Split(',', StringSplitOptions.RemoveEmptyEntries)
            : Sadk.Engine.Mods.ModProfile.Load(Path.Combine(gameFolder, "profiles"), opts.GetValueOrDefault("profile") ?? "default").EnabledIn(catalog).ToArray();
        var (order, errors) = Sadk.Engine.Mods.LoadOrder.Resolve(catalog, enabled);
        foreach (var e in errors) Console.WriteLine($"error: {e}");
        if (errors.Count > 0) return 1;
        Console.WriteLine($"load order: {string.Join(", ", order.Select(m => m.Manifest.ToString()))}");
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(output, "data")));
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        var host = new Sadk.Engine.Mods.ModHost { Vfs = vfs, AssetLoaders = loaders, Log = Console.WriteLine, SettingValues = SettingValues(opts) };
        Sadk.Engine.Mods.ModSet set;
        try { set = Sadk.Engine.Mods.ModSet.Load(host, order); }
        catch (Sadk.Engine.Mods.ModLoadException e)
        {
            foreach (var x in e.Errors) Console.WriteLine($"error: {x}");
            return 1;
        }
        bool patchesFailed = Report(set, vfs);
        var result = set.Unload();
        Console.WriteLine(result.Clean ? "unloaded: every mod's code released" : $"unloaded, but still in memory: {string.Join(", ", result.StillLoaded)}");
        return result.Clean && !patchesFailed ? 0 : 1;
    }

    /// <summary>
    /// What the loaded set holds; true when a patch failed. In a frame of its own: a Debug build keeps a method's hidden
    /// locals (a loop over the registry's kinds, which are the mods' types) alive to its end, which would keep the mods'
    /// code alive through the unload that follows.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static bool Report(Sadk.Engine.Mods.ModSet set, VirtualFileSystem vfs)
    {
        Console.WriteLine($"layers: {string.Join(", ", vfs.Layers.Select(l => $"{l.Name} ({l.Count} files)"))}");
        foreach (var (name, value) in set.Settings.Startup()) Console.WriteLine($"startup setting {name} = {value}");
        // every patched document built now, so patches that miss their target show here and not first in the game
        int patchProblems = set.Documents!.Problems.Count;
        foreach (var file in set.Documents.PatchedFiles.Order(StringComparer.Ordinal))
            Console.WriteLine(set.Documents.Get(file) is null ? $"error: a patch names {file}, which no layer has" : $"patched document: {file}");
        bool patchesFailed = set.Documents.Problems.Count > patchProblems;
        foreach (var kind in set.Registry.Kinds) Console.WriteLine($"registry {kind.Name,-15} {kind.Entries.Count,4} entries");
        foreach (var w in set.Registry.Warnings.Take(10)) Console.WriteLine($"registry warning: {w}");
        Console.WriteLine($"registry checksum: {(set.Registry.Checksum.Length > 0 ? set.Registry.Checksum : "(none)")}");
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
    /// <c>src/Base</c>). Their client code (core.game's renderer, core.mainmenu) is left out, as every mod's is here: the
    /// mods are marked so, and their client-side intents are not checked.
    /// </summary>
    static Sadk.Engine.Mods.ModSource[] BuiltIns(string gameFolder)
    {
        var baseFolder = Path.Combine(gameFolder, "base");
        if (!Directory.Exists(Path.Combine(baseFolder, "core.game"))) baseFolder = Path.Combine(AppContext.BaseDirectory, "base");
        return new[]
        {
            Sadk.Engine.Mods.ModSource.BuiltIn(Path.Combine(baseFolder, "core.game"), true, typeof(Core.Game.CoreGameMod)),
            Sadk.Engine.Mods.ModSource.BuiltIn(Path.Combine(baseFolder, "core.mainmenu"), true),
        };
    }

    /// <summary>
    /// The mod set of the given mods with the conversion's file system, as the game loads it without client code; null
    /// (after the errors are printed) when it does not load.
    /// </summary>
    static (Sadk.Engine.Mods.ModSet Set, VirtualFileSystem Vfs)? LoadModSet(Dictionary<string, string> opts, string output, IReadOnlyList<string> enabled)
    {
        var gameFolder = opts.GetValueOrDefault("game-folder") ?? Environment.CurrentDirectory;
        var dev = opts.GetValueOrDefault("mod-dir")?.Split(';', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();
        var catalog = Sadk.Engine.Mods.ModCatalog.Scan(BuiltIns(gameFolder), Path.Combine(gameFolder, "mods"), dev);
        foreach (var p in catalog.Problems) Console.WriteLine($"catalog: {p}");
        var (order, errors) = Sadk.Engine.Mods.LoadOrder.Resolve(catalog, enabled);
        foreach (var e in errors) Console.WriteLine($"error: {e}");
        if (errors.Count > 0) return null;
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(output, "data")));
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        var host = new Sadk.Engine.Mods.ModHost { Vfs = vfs, AssetLoaders = loaders, Log = _ => { }, SettingValues = SettingValues(opts) };
        try { return (Sadk.Engine.Mods.ModSet.Load(host, order), vfs); }
        catch (Sadk.Engine.Mods.ModLoadException e)
        {
            foreach (var x in e.Errors) Console.WriteLine($"error: {x}");
            vfs.Dispose();
            return null;
        }
    }

    static int ReplayCommand(Dictionary<string, string> opts)
    {
        var path = opts.GetValueOrDefault("log") is { Length: > 0 } l ? l : throw new InvalidOperationException("--log=<file.sadkreplay> needed");
        var data = File.ReadAllBytes(path);
        var header = Sadk.Session.CommandLog.ReadHeader(data);
        Console.WriteLine($"log {path}: mods {string.Join(", ", header.Mods.Select(m => $"{m.Id} {m.Version}"))}, players {string.Join(",", header.Setup.Players)}" +
                          (header.Setup.Map is { } m ? $", map {m.Path}" : ""));
        var (_, output) = Locate(opts);
        // the log's simulation mods, unless --enable names others
        var enabled = opts.TryGetValue("enable", out var list) ? list.Split(',', StringSplitOptions.RemoveEmptyEntries) : header.Mods.Select(m => m.Id).ToArray();
        if (LoadModSet(opts, output, enabled) is not { } loaded) return 1;
        int ticks = opts.TryGetValue("ticks", out var t) && int.TryParse(t, out var n) ? n : -1;
        int code = RunReplay(loaded.Set, loaded.Vfs, data, ticks);
        loaded.Set.Unload();
        loaded.Vfs.Dispose();
        return code;
    }

    /// <summary>
    /// The replay itself, in a frame of its own, so nothing of the mods' code outlives it into the unload.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int RunReplay(Sadk.Engine.Mods.ModSet set, VirtualFileSystem vfs, byte[] data, int ticks)
    {
        Sadk.Session.CommandLog log;
        try { log = Sadk.Session.CommandLog.Read(data, set.Simulation!.Commands); }
        catch (InvalidDataException e) { Console.WriteLine($"error: {e.Message}"); return 1; }
        if (log.RegistryChecksum.Length > 0 && log.RegistryChecksum != set.Registry.Checksum)
            Console.WriteLine($"warning: the log's registry checksum {log.RegistryChecksum[..Math.Min(16, log.RegistryChecksum.Length)]}… differs from this mod set's {set.Registry.Checksum[..Math.Min(16, set.Registry.Checksum.Length)]}…");
        if (log.Rules.Count > 0 && Sadk.Engine.Simulation.RuleSet.FingerprintOf(log.Rules) is var logged && logged != set.Simulation!.Rules.Fingerprint)
            Console.WriteLine($"warning: the log ran by the rules {logged}; this mod set's are {set.Simulation.Rules.Fingerprint}");
        Sadk.Engine.Simulation.WorldInputs? inputs = null;
        if (log.Setup.Map is { } mapRef)
        {
            try
            {
                var loaded = Sadk.Engine.Simulation.MatchMaps.Load(vfs, set.Registry, mapRef);
                inputs = new(set.Registry, loaded.Map, set.MatchScripts is { } support ? loaded.ScriptSource(vfs, support) : null);
            }
            catch (Exception e) when (e is IOException or InvalidDataException)
            {
                Console.WriteLine($"error: {e.Message}");
                return 1;
            }
        }
        var options = Sadk.Session.SimHostOptions.For(set) with { Fences = true };
        var clock = Stopwatch.StartNew();
        var result = Sadk.Session.Replay.Run(set.Simulation!, log, options, ticks >= 0 ? ticks : null, inputs);
        Console.WriteLine($"replay: {result.EndTick + 1} ticks, {log.Commands.Count} commands in the log, {result.Compared} net tick checksums compared, " +
                          $"{result.Mismatches.Count} differ ({clock.ElapsedMilliseconds} ms)");
        foreach (var m in result.Mismatches.Take(10))
            Console.WriteLine($"  net tick {m.NetTick} (tick {m.Tick}): log {m.Logged:x8}, replay {m.Replayed:x8}");
        if (result.CommandsLeft > 0) Console.WriteLine($"  {result.CommandsLeft} commands of the log did not run");
        Console.WriteLine($"checksum at tick {result.EndTick}: {result.EndChecksum:x8}" +
                          (result.LoggedEndChecksum is { } end ? (end == result.EndChecksum ? " (as logged)" : $" (the log has {end:x8})") : ""));
        return result.Matches ? 0 : 1;
    }

    static int WorldCommand(Dictionary<string, string> opts)
    {
        string? load = opts.GetValueOrDefault("load") is { Length: > 0 } l ? l : null;
        var mapName = opts.GetValueOrDefault("map") is { Length: > 0 } m ? m
            : load is null ? throw new InvalidOperationException("--map=<name> or --load=<save> needed") : "";
        var (_, output) = Locate(opts);
        // the built-in base game (core.game) is always loaded; --enable adds mods
        var enabled = opts.TryGetValue("enable", out var list) ? list.Split(',', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();
        if (LoadModSet(opts, output, enabled) is not { } loaded) return 1;
        int code = load is not null ? RunLoadedWorld(loaded.Set, load, opts)
            : opts.ContainsKey("roundtrip") ? RunRoundTrip(loaded.Set, loaded.Vfs, mapName, opts)
            : RunWorld(loaded.Set, loaded.Vfs, mapName, opts);
        loaded.Set.Unload();
        loaded.Vfs.Dispose();
        return code;
    }

    /// <summary>
    /// The mods' setting values of <c>--setting=&lt;name&gt;=&lt;value&gt;;…</c> (mods.md §6.2), as the game's profile hands them to the
    /// mod set: <c>--setting=refined.fieldBlessing=false</c>.
    /// </summary>
    static IReadOnlyList<(string Name, string Value)> SettingValues(Dictionary<string, string> opts) =>
        (opts.GetValueOrDefault("setting") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).Select(kv => (kv[0].Trim(), kv.Length > 1 ? kv[1].Trim() : "")).ToList();

    /// <summary>
    /// The god players of <c>--god</c> (the local human) or <c>--god=&lt;slots&gt;</c> (<see cref="Sadk.Engine.Simulation.MatchSetups.GodPlayers"/>).
    /// </summary>
    static IReadOnlyList<int> God(Dictionary<string, string> opts, Sadk.Engine.Simulation.MatchSetup setup) =>
        opts.TryGetValue("god", out var g) ? Sadk.Engine.Simulation.MatchSetups.GodPlayers(g is { Length: > 0 } ? g : "true", setup.Slots) : Array.Empty<int>();

    /// <summary>
    /// The world's build and its report, in a frame of its own (the mods' code must not outlive it).
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int RunWorld(Sadk.Engine.Mods.ModSet set, VirtualFileSystem vfs, string mapName, Dictionary<string, string> opts)
    {
        int Int(string key, int fallback) => opts.TryGetValue(key, out var v) && int.TryParse(v, out var n) ? n : fallback;
        Sadk.Engine.Simulation.LoadedMap map;
        Sadk.Engine.Simulation.MatchSetup setup;
        try
        {
            map = Sadk.Engine.Simulation.MatchMaps.Load(vfs, set.Registry, mapName);
            setup = Sadk.Engine.Simulation.MatchSetups.ForMap(map, set.Registry, opts.GetValueOrDefault("slots")) with
            {
                StartResources = Int("resources", 2), RevealMap = opts.ContainsKey("reveal"), WinCondition = Int("win", 0),
            };
            setup = setup with { GodPlayers = God(opts, setup) };
        }
        catch (Exception e) when (e is IOException or InvalidDataException or FormatException)
        {
            Console.WriteLine($"error: {e.Message}");
            return 1;
        }
        var clock = Stopwatch.StartNew();
        var scriptLog = new List<string>();
        var scriptSource = set.MatchScripts is { } support ? map.ScriptSource(vfs, support, scriptLog.Add) : null;
        var world = new Sadk.Engine.Simulation.World(set.Simulation!, setup, new Sadk.Engine.Simulation.WorldInputs(set.Registry, map.Map, scriptSource));
        long buildMs = clock.ElapsedMilliseconds;
        var options = Sadk.Session.SimHostOptions.For(set) with { Fences = true };
        var host = new Sadk.Session.SimHost(world, new Sadk.Session.OfflineTransport(set.Simulation!.Commands), options);
        Messages.TickSeconds = host.Clock.TickInterval;
        // the build's events are published with the first advance: run none and read them
        var built = host.Flush().Records.SelectMany(r => r.Events.ToArray()).ToList();
        Console.WriteLine($"map {map.Ref.Path}: {map.Map.Info.Name}, {map.Map.Width} × {map.Map.Height} cells, world part {map.Ref.ContentHash[..16]}…, " +
                          $"map type {setup.MapType}" + (map.Script is { } mapScript ? $", map script {mapScript.Name}" : ""));
        if (scriptSource is not null) PrintScriptEvents(-1, built);
        Console.WriteLine($"built in {buildMs} ms: tick {world.Tick}, unique id counter {world.Ids.Next} (the map stores {map.Map.UidCounter})");
        foreach (var rule in world.Rules.Rules) Console.WriteLine($"  rule {rule}");
        foreach (var g in built.OfType<Sadk.Engine.Simulation.EntityAdded>().GroupBy(e => e.Kind.Name).OrderBy(g => g.Key, StringComparer.Ordinal))
            Console.WriteLine($"  {g.Key,-12} {g.Count(),6} added{(g.Any(e => e.Reason != Sadk.Engine.Simulation.AddReason.Loaded) ? $" ({g.Count(e => e.Reason != Sadk.Engine.Simulation.AddReason.Loaded)} new)" : "")}");
        var names = new Dictionary<int, string>();
        foreach (var e in built)
            switch (e)
            {
                case Sadk.Engine.Simulation.PlayerAdded p:
                    names[p.Index] = $"player {p.Index}: kind {p.Kind}, {p.Tribe?.Key ?? "no tribe"}, colour {p.Colour}, team {p.Team}, \"{p.Name}\"";
                    break;
                case Sadk.Engine.Simulation.PlayerRenamed r when names.ContainsKey(r.Index):
                    names[r.Index] += $" → \"{r.Name}\"{(r.NameIsKey ? " (text key)" : "")}";
                    break;
            }
        foreach (var (_, line) in names.OrderBy(k => k.Key)) Console.WriteLine("  " + line);
        foreach (var w in world.BuildWarnings) Console.WriteLine($"  warning: {w}");
        // the placed buildings and flags, and per player its territory and construction flags
        foreach (var b in built.OfType<Sadk.Engine.Simulation.BuildingAdded>())
        {
            world.TryGet<Sadk.Engine.Simulation.IBuildingView>(b.Id, out var view);
            Console.WriteLine($"  building {b.Id}: {b.Type?.Key}, player {b.Owner}, anchor {b.Cell}, entrance {b.Entrance}, flag {view?.EntranceFlag}, " +
                              (view is { UnderConstruction: false } ? "completed" : $"site {view?.RemainingA}/{view?.RemainingB}"));
        }
        foreach (var f in built.OfType<Sadk.Engine.Simulation.EntityAdded>().Where(e => e.Kind == Sadk.Engine.Simulation.EntityKind.Flag))
            Console.WriteLine($"  flag {f.Id}: player {f.Owner}, cell {f.Cell}");
        if (world.Map is { } mv)
            foreach (var p in names.Keys.Order())
            {
                int owned = 0, flagCells = 0, military = 0;
                var sizes = new SortedDictionary<uint, int>();
                for (int y = 0; y < mv.Height; y++)
                    for (int x = 0; x < mv.Width; x++)
                    {
                        var c = new Sadk.Engine.Simulation.MapPos(x, y);
                        if (mv.Territory[y * mv.Width + x] == p) owned++;
                        uint f = mv.ConstructionFlagsAt(c, p);
                        if ((f & 0x1f) != 0) sizes[f & 0x1f] = sizes.GetValueOrDefault(f & 0x1f) + 1;
                        if ((f & 0x20) != 0) flagCells++;
                        if ((f & 0x40) != 0) military++;
                    }
                Console.WriteLine($"  player {p}: territory {owned} cells; construction flags {string.Join(", ", sizes.Select(kv => $"{kv.Key}: {kv.Value}"))}; " +
                                  $"flag {flagCells}, military {military}");
            }
        Console.WriteLine($"net tick 0 checksum: {host.Log.Checksums[0].Value:x8}");
        Console.WriteLine($"state hash: {world.ComputeStateHash():x8}");
        int ticks = Int("ticks", 0);
        var script = opts.GetValueOrDefault("commands");
        bool scripted = !string.IsNullOrEmpty(script);
        if (scripted && RunScript(script!, set, host, world) < 0) return 1;
        if (ticks > 0 && scriptSource is not null && !scripted)
        {
            // a map script: tick by tick, its events printed, and every cinematic it starts finished at once, as a
            // presentation that skips it would (lua.md §4.3: the command core.game.cinematicfinished)
            clock.Restart();
            set.Simulation!.Commands.TryGet("core.game.cinematicfinished", out var finished);
            int cinematics = 0;
            for (int i = 0; i < ticks; i++)
            {
                var step = host.Step(1);
                foreach (var r in step.Records)
                {
                    var events = r.Events.ToArray();
                    PrintScriptEvents(r.Tick, events);
                    if (finished is not null && events.Any(e => e is Sadk.Engine.Simulation.ScriptUi { Function: "menu.startCinematic" }))
                    {
                        host.Submit((Sadk.Engine.Simulation.IGameCommand)Activator.CreateInstance(finished.Type)!, force: true);
                        cinematics++;
                    }
                }
            }
            long ms = clock.ElapsedMilliseconds;
            var log = host.FinishLog();
            Console.WriteLine($"{ticks} ticks in {ms} ms: tick {world.Tick}, net tick {host.Net.NetTick}, checksum {log.EndChecksum:x8}, state hash {world.ComputeStateHash():x8}");
            PrintScriptSummary(world, cinematics, scriptLog);
        }
        else if (ticks > 0)
        {
            clock.Restart();
            // without a script one tick at a time: a building's destroy countdown starting (a player's demolish order on an attacked
            // building, or a computer player burning a building it expects to lose, ai-player.md §3.13) shows no event
            var countdowns = new List<string>();
            Sadk.Session.FrameTicks frame;
            if (scripted || !world.TryGetSystem<Core.Game.VillageSystem>(out var countdownVillage)) frame = host.Step(ticks);
            else
            {
                var running = new HashSet<Sadk.Engine.Simulation.EntityId>();
                var records = new List<Sadk.Session.TickRecord>();
                for (int t = 0; t < ticks; t++)
                {
                    records.AddRange(host.Step(1).Records);
                    foreach (var b in countdownVillage.Buildings)
                        if (b.DestroyCountdown >= 0 && running.Add(b.Id))
                            countdowns.Add($"  tick {world.Tick}: building {b.Id} ({b.Type?.Key} of player {b.Owner} at {b.Cell}): destroy countdown {b.DestroyCountdown} started");
                }
                frame = new Sadk.Session.FrameTicks(records, ticks, false);
            }
            long ms = clock.ElapsedMilliseconds;
            // a script's milestones and its end summary cover the ticks run after it
            if (scripted) PrintMilestones(frame);
            var log = host.FinishLog();
            if (scripted) PrintScriptSummary(world);
            Console.WriteLine($"{ticks} ticks in {ms} ms: tick {world.Tick}, net tick {host.Net.NetTick}, checksum {log.EndChecksum:x8}, state hash {world.ComputeStateHash():x8}");
            if (!scripted)
            {
                // without a script: the buildings placed and completed (a computer player's build order) and per player the
                // buildings by type, flags, streets and depot stock
                foreach (var r in frame.Records)
                    foreach (var e in r.Events.ToArray())
                        if (e is Sadk.Engine.Simulation.BuildingAdded { Reason: Sadk.Engine.Simulation.AddReason.Placed } a)
                            Console.WriteLine($"  tick {r.Tick}: building {a.Id} placed: {a.Type?.Key} of player {a.Owner} at {a.Cell}");
                        else if (e is Sadk.Engine.Simulation.BuildingCompleted c)
                            Console.WriteLine($"  tick {r.Tick}: building {c.Id} completed");
                        else if (e is Sadk.Engine.Simulation.StreetUpgraded u)
                            Console.WriteLine($"  tick {r.Tick}: street {u.Street} of player {u.Owner} upgraded");
                        else if (e is Sadk.Engine.Simulation.MessagePosted { MessageKey: "!You are under attack!" } m)
                            // the attacks: StartAttack's message to the defender
                            Console.WriteLine($"  tick {r.Tick}: player {m.Player}: {m.MessageKey} at {m.Cell}");
                        else if (e is Sadk.Engine.Simulation.BuildingRemoved { Type.Definition: Sadk.Engine.Content.BuildingDef { Military.TerritoryBuilding: true } } rm && rm.Reason != Sadk.Engine.Simulation.RemoveReason.TypeChanged)
                            // a territory building gone (captured, destroyed, burnt by its owner's destroy countdown)
                            Console.WriteLine($"  tick {r.Tick}: building {rm.Id} removed: {rm.Type?.Key} of player {rm.Owner} at {rm.Cell} ({rm.Reason})");
                foreach (var line in countdowns) Console.WriteLine(line);
                PrintPlayerSummary(world);
            }
        }
        else if (scripted) PrintScriptSummary(world);
        if (opts.ContainsKey("navy")) PrintNavy(world);
        if (opts.GetValueOrDefault("log") is { Length: > 0 } path)
        {
            host.FinishLog().Write(path, set.Simulation!.Commands);
            Console.WriteLine($"log written to {path}");
        }
        if (opts.GetValueOrDefault("save") is { Length: > 0 } savePath)
        {
            host.SaveFile(savePath);
            Console.WriteLine($"saved to {savePath} after tick {world.Tick}");
        }
        return 0;
    }

    /// <summary>
    /// <c>--commands=&lt;file&gt;</c>: a scripted session, one command per line, <c>&lt;tick&gt; &lt;command id&gt; &lt;fields as JSON&gt;</c>
    /// (<c>12 core.game.createflag {"X": 40, "Y": 52}</c>; <c>#</c> starts a comment), submitted as the local player when the
    /// world has run up to that tick, and one tick after the last; prints each command's result and the milestones of those
    /// ticks (<see cref="PrintMilestones"/>). The caller prints the milestones of the <c>--ticks</c> run after it and then the
    /// end summary (<see cref="PrintScriptSummary(Sadk.Engine.Simulation.World)"/>).
    /// Returns the last tick run, −1 on an error.
    /// </summary>
    static int RunScript(string path, Sadk.Engine.Mods.ModSet set, Sadk.Session.SimHost host, Sadk.Engine.Simulation.World world)
    {
        var registry = set.Simulation!.Commands;
        var json = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Split('#', 2)[0].Trim();
            if (line.Length == 0) continue;
            var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !int.TryParse(parts[0], out int tick) || !registry.TryGet(parts[1], out var type))
            {
                Console.WriteLine($"error: {path}: cannot read \"{line}\"");
                return -1;
            }
            var command = (Sadk.Engine.Simulation.IGameCommand)(System.Text.Json.JsonSerializer.Deserialize(parts.Length > 2 ? parts[2] : "{}", type.Type, json)
                ?? throw new InvalidDataException($"{path}: no fields for {parts[1]}"));
            if (tick > world.Tick) PrintMilestones(host.Step(tick - world.Tick));
            var queued = host.Submit(command, force: true);
            if (!queued.Queued) Console.WriteLine($"  tick {world.Tick}: {parts[1]} not queued: {queued.Reason}");
        }
        PrintMilestones(host.Step(1));
        return world.Tick;
    }

    /// <summary>
    /// A map script's events of one tick (−1: the build): the quest slots that changed, the player messages, the presentation
    /// requests (letters, tutorial and cinematic pages, book pages; the rest counted), the host's reports.
    /// </summary>
    static void PrintScriptEvents(int tick, IEnumerable<Sadk.Engine.Simulation.SimEvent> events)
    {
        string at = tick < 0 ? "build" : $"tick {tick}";
        foreach (var e in events)
            switch (e)
            {
                case Sadk.Engine.Simulation.QuestChanged q:
                    Console.WriteLine($"  {at}: quest {q.Slot} {(q.Kind == 2 ? "freed" : q.Kind == 0 ? "main" : "sub")} \"{q.Id}\"" +
                                      $"{(q.Finished ? " finished" : "")}{(q.Failed ? " failed" : "")}{(q.Visible ? "" : " hidden")}" +
                                      $"{(q.Marker.IsNone ? "" : $" at {q.Marker}")}{(q.Text.Length > 0 ? $": {q.Text}" : "")}");
                    break;
                // the recurring warnings of the 22-tick recount (!low resources, !low soldiers) are left out
                case Sadk.Engine.Simulation.MessagePosted { Refresh: false } m:
                    Console.WriteLine($"  {at}: message {m.MessageKey} (type {m.Type}) for player {m.Player}{(m.Cell.IsNone ? "" : $" at {m.Cell}")}" +
                                      (m.Args.Count > 0 ? $": {string.Join(", ", m.Args)}" : ""));
                    break;
                case Sadk.Engine.Simulation.ScriptUi u when u.Function is not ("ui.createPicture" or "ui.createLabel" or "ui.show" or "menu.addMinimapSymbol"
                                                                              or "menu.removeMinimapSymbol" or "menu.addCutsceneDebugName"):
                    Console.WriteLine($"  {at}: {u.Function}({string.Join(", ", Enumerable.Range(0, u.Args.Count).Select(u.Text))})" +
                                      (u.Player >= 0 ? $" for player {u.Player}" : ""));
                    break;
                case Sadk.Engine.Simulation.ScriptReport r:
                    Console.WriteLine($"  {at}: script report: {r.Message}");
                    break;
                case Sadk.Engine.Simulation.BuildingAdded { Reason: not Sadk.Engine.Simulation.AddReason.Loaded } b:
                    Console.WriteLine($"  {at}: building {b.Id} added ({b.Reason}): {b.Type?.Key} of player {b.Owner} at {b.Cell}");
                    break;
                case Sadk.Engine.Simulation.BuildingRemoved b:
                    Console.WriteLine($"  {at}: building {b.Id} removed ({b.Reason}): {b.Type?.Key} of player {b.Owner}");
                    break;
                case Sadk.Engine.Simulation.MatchDecided d:
                    Console.WriteLine($"  {at}: match decided for player {d.Declared}: winners {string.Join(",", d.Winners)}");
                    break;
            }
    }

    /// <summary>
    /// The end of a map script's run: the store, the quest slots in use, the reports, the error count.
    /// </summary>
    static void PrintScriptSummary(Sadk.Engine.Simulation.World world, int cinematics, IReadOnlyList<string> log)
    {
        if (world.View<Sadk.Engine.Simulation.IMapScriptView>() is not { } script) return;
        Console.WriteLine($"map script: {cinematics} cinematics finished, {script.ErrorCount} Lua errors, {log.Count} log lines");
        foreach (var (key, value) in script.ScriptData) Console.WriteLine($"  sd {key} = {value}");
        foreach (var line in script.Reports) Console.WriteLine($"  report: {line}");
    }

    /// <summary>
    /// The players' message lists of a scripted session (<see cref="PrintMilestones"/> feeds them, the end prints their counts).
    /// </summary>
    static readonly MessageTally Messages = new();

    /// <summary>
    /// The milestones of a scripted session's ticks with their ticks: each command's result, the settlers made, the buildings
    /// added, removed, upgraded and completed, the player messages (added to the players' lists or refreshing a listed one,
    /// <see cref="MessageTally"/>), the ships and harbours, the packages made and taken off
    /// the map, the deposits harvested, the military's garrisons, fights, strikes and deaths, the eliminations and the winner.
    /// </summary>
    static void PrintMilestones(Sadk.Session.FrameTicks frame)
    {
        foreach (var r in frame.Records)
        {
            // the message lists first, as the match takes a tick off its messages before the tick's posts
            if (r.Tick >= 0) Messages.Tick();
            foreach (var e in r.Events.ToArray())
                switch (e)
                {
                    case Sadk.Engine.Simulation.CommandResolved c:
                        Console.WriteLine($"  {c.Command}: {c.Result}");
                        break;
                    // the economy's milestones: settlers made, buildings completed, player messages
                    case Sadk.Engine.Simulation.EntityAdded { Kind.Name: "settler" } a:
                        Console.WriteLine($"  tick {r.Tick}: settler {a.Id} ({a.Type?.Key}) of player {a.Owner} at {a.Cell}");
                        break;
                    case Sadk.Engine.Simulation.BuildingAdded a:
                        Console.WriteLine($"  tick {r.Tick}: building {a.Id} added ({a.Reason}): {a.Type?.Key} of player {a.Owner} at {a.Cell}");
                        break;
                    case Sadk.Engine.Simulation.BuildingRemoved b:
                        Console.WriteLine($"  tick {r.Tick}: building {b.Id} removed ({b.Reason}{(b.Destroyed ? ", destroyed" : "")}): {b.Type?.Key} of player {b.Owner}");
                        break;
                    case Sadk.Engine.Simulation.UpgradeStarted u:
                        Console.WriteLine($"  tick {r.Tick}: building {u.Id} upgrade to {u.Target?.Key} started");
                        break;
                    case Sadk.Engine.Simulation.UpgradeCancelled u:
                        Console.WriteLine($"  tick {r.Tick}: building {u.Id} upgrade cancelled");
                        break;
                    case Sadk.Engine.Simulation.BuildingCompleted b:
                        Console.WriteLine($"  tick {r.Tick}: building {b.Id} completed");
                        break;
                    // the streets' upgrades (a busy street of a tribe with a second carrier)
                    case Sadk.Engine.Simulation.StreetUpgraded su:
                        Console.WriteLine($"  tick {r.Tick}: street {su.Street} of player {su.Owner} upgraded");
                        break;
                    case Sadk.Engine.Simulation.MessagePosted m:
                        // whether the message list adds it or refreshes a listed one (MessageTally)
                        var refreshed = Messages.Note(m);
                        Console.WriteLine($"  tick {r.Tick}: message {m.MessageKey}{(m.Args.Count > 0 && m.Args[0].Length > 0 ? $" ({m.Args[0]})" : "")} " +
                                          $"for player {m.Player} at {m.Cell}: {(refreshed is null ? "added" : $"refreshes the one at {refreshed.Cell}")}");
                        break;
                    // the navy: ships made and gone, harbours linked to their flags
                    case Sadk.Engine.Simulation.EntityAdded { Kind.Name: "ship" } sa:
                        Console.WriteLine($"  tick {r.Tick}: ship {sa.Id} of player {sa.Owner} at {sa.Cell}");
                        break;
                    case Sadk.Engine.Simulation.EntityRemoved { Kind.Name: "ship" } sr:
                        Console.WriteLine($"  tick {r.Tick}: ship {sr.Id} gone ({sr.Reason}) at {sr.Cell}");
                        break;
                    case Sadk.Engine.Simulation.HarbourLinked hl:
                        Console.WriteLine($"  tick {r.Tick}: harbour {hl.Harbour} {(hl.Flag.IsValid ? $"linked to flag {hl.Flag}, player {hl.Owner}" : "lost its flag")}");
                        break;
                    // the goods: packages made and taken off the map, deposits harvested
                    case Sadk.Engine.Simulation.EntityAdded { Kind.Name: "package" } p:
                        Console.WriteLine($"  tick {r.Tick}: package {p.Id} ({p.Type?.Key}) of player {p.Owner} at {p.Cell}");
                        break;
                    case Sadk.Engine.Simulation.EntityRemoved { Kind.Name: "package" } p:
                        Console.WriteLine($"  tick {r.Tick}: package {p.Id} gone ({p.Reason}) at {p.Cell}");
                        break;
                    case Sadk.Engine.Simulation.EntityRemoved { Kind.Name: "deposit" } d:
                        Console.WriteLine($"  tick {r.Tick}: deposit {d.Id} ({d.Type?.Key}) gone ({d.Reason}) at {d.Cell}");
                        break;
                    // the military's milestones: garrisons, fights, strikes, deaths, ownership changes
                    case Sadk.Engine.Simulation.GarrisonChanged g:
                        Console.WriteLine($"  tick {r.Tick}: building {g.Building} garrison: {g.FlagSoldiers} present, zone {g.Zone}");
                        break;
                    case Sadk.Engine.Simulation.EntityAdded { Kind.Name: "fight" } fa:
                        Console.WriteLine($"  tick {r.Tick}: fight {fa.Id} of player {fa.Owner} started");
                        break;
                    case Sadk.Engine.Simulation.EntityRemoved { Kind.Name: "fight" } fr:
                        Console.WriteLine($"  tick {r.Tick}: fight {fr.Id} ended");
                        break;
                    case Sadk.Engine.Simulation.StrikeLanded st:
                        Console.WriteLine($"  tick {r.Tick}: strike {st.Attacker} → {st.Target}, {st.Damage} life points");
                        break;
                    case Sadk.Engine.Simulation.EntityRemoved { Kind.Name: "settler", Reason: Sadk.Engine.Simulation.RemoveReason.Died } died:
                        Console.WriteLine($"  tick {r.Tick}: settler {died.Id} ({died.Type?.Key}) of player {died.Owner} died at {died.Cell}");
                        break;
                    case Sadk.Engine.Simulation.EntityAdded { Kind.Name: "building", Reason: Sadk.Engine.Simulation.AddReason.Transferred } ba:
                        Console.WriteLine($"  tick {r.Tick}: building {ba.Id} ({ba.Type?.Key}) now of player {ba.Owner}");
                        break;
                    // the outcome: eliminations of players (not of the unused slots) and the declared winner
                    case Sadk.Engine.Simulation.PlayerDefeated { WasActive: true } d:
                        Console.WriteLine($"  tick {r.Tick}: player {d.Index} eliminated");
                        break;
                    case Sadk.Engine.Simulation.MatchDecided d:
                        Console.WriteLine($"  tick {r.Tick}: won by player {d.Declared} (side {string.Join(", ", d.Winners)}; lost {string.Join(", ", d.Losers)})");
                        break;
                }
        }
    }

    /// <summary>
    /// The end summary of a scripted session: the stores' stocks, the attached streets and the flags per player, the
    /// buildings under construction, upgrading or holding inputs, and per message key the posts and the messages they added.
    /// </summary>
    static void PrintScriptSummary(Sadk.Engine.Simulation.World world)
    {
        // the stores' stocks at the end
        var ids = new List<Sadk.Engine.Simulation.EntityId>();
        world.Query(Sadk.Engine.Simulation.EntityKind.Building, new Sadk.Engine.Simulation.GridRect(0, 0, 4096, 4096), ids);
        foreach (var id in ids)
            if (world.TryGet<Sadk.Engine.Simulation.IBuildingView>(id, out var b) && b.Type?.Definition is Sadk.Engine.Content.BuildingDef { Depot: true })
                Console.WriteLine($"  building {id} ({b.Type.Key}) of player {b.Owner}: " +
                                  string.Join(", ", b.OutputStock.Where(kv => kv.Value > 0).Select(kv => $"{kv.Key.Key} {kv.Value}")));
        if (world.View<Sadk.Engine.Simulation.IStreetNetView>() is { } net)
            for (int p = 0; p < 8; p++)
                if (net.FlagsOf(p).Count > 0 || net.StreetsOf(p).Count > 0)
                    Console.WriteLine($"  player {p}: {net.FlagsOf(p).Count} flags, {net.StreetsOf(p).Count(s => s.Attached)} streets" +
                                      string.Concat(net.StreetsOf(p).Where(s => s.Attached).Select(s => $"; street {s.Id}: {s.Path[0]} to {s.Path[^1]}, {s.Path.Count} cells, length {s.Length}" +
                                          (s.StreetType == Sadk.Engine.Simulation.StreetType.Land ? "" : $", {s.StreetType}") +
                                          (s.SecondCarrier.IsValid ? $", second carrier {s.SecondCarrier}" : ""))));
        // the buildings still under construction or upgrading, or holding inputs: their fractions, site stock and input stock
        if (world.Map is { } map)
        {
            var sites = new List<Sadk.Engine.Simulation.EntityId>();
            world.Query(Sadk.Engine.Simulation.EntityKind.Building, new Sadk.Engine.Simulation.GridRect(0, 0, map.Width - 1, map.Height - 1), sites);
            static string Goods(IEnumerable<KeyValuePair<Sadk.Engine.Registry.RegistryEntry, int>> s) => string.Join(" ", s.Select(e => $"{e.Key.Key} {e.Value}"));
            foreach (var id in sites)
                if (world.TryGet<Sadk.Engine.Simulation.IBuildingView>(id, out var b) && (b.UnderConstruction || b.Upgrading || b.InputStock.Any()))
                    Console.WriteLine($"  building {id} ({b.Type?.Key}): " + (b.Upgrading
                        ? $"upgrading to {b.UpgradeTarget?.Key}, {b.UpgradeRemainingA}/{b.UpgradeRemainingB}"
                        : b.UnderConstruction ? $"site {b.RemainingA}/{b.RemainingB}" : "finished") +
                        $"{(b.Paused ? ", paused" : "")}; site stock [{Goods(b.SiteStock)}], input [{Goods(b.InputStock)}], hit points {b.HitpointRatio}");
        }
        // the player messages: posted, and added to the message lists (the rest refreshed a listed one)
        foreach (var (key, posted, added) in Messages.Counts)
            Console.WriteLine($"  messages {key}: {posted} posted, {added} added to the lists");
    }

    /// <summary>
    /// Per player after a run: the buildings by type (finished and sites), the flags and attached streets, and the goods of its
    /// depots (the stock a computer player plans with).
    /// </summary>
    static void PrintPlayerSummary(Sadk.Engine.Simulation.World world)
    {
        if (world.Map is not { } map) return;
        var ids = new List<Sadk.Engine.Simulation.EntityId>();
        world.Query(Sadk.Engine.Simulation.EntityKind.Building, new Sadk.Engine.Simulation.GridRect(0, 0, map.Width - 1, map.Height - 1), ids);
        var buildings = new List<Sadk.Engine.Simulation.IBuildingView>();
        foreach (var id in ids)
            if (world.TryGet<Sadk.Engine.Simulation.IBuildingView>(id, out var b)) buildings.Add(b);
        var net = world.View<Sadk.Engine.Simulation.IStreetNetView>();
        foreach (int owner in buildings.Select(b => b.Owner).Distinct().Order())
        {
            var own = buildings.Where(b => b.Owner == owner).ToList();
            Console.WriteLine($"player {owner}: {own.Count} buildings, {own.Count(b => b.UnderConstruction)} sites" +
                              (net is null ? "" : $", {net.FlagsOf(owner).Count} flags, {net.StreetsOf(owner).Count(s => s.Attached)} streets" +
                                                  $" ({net.StreetsOf(owner).Count(s => s.Attached && s.StreetType == Sadk.Engine.Simulation.StreetType.Upgraded)} upgraded," +
                                                  $" {net.StreetsOf(owner).Count(s => s.Attached && s.SecondCarrier.IsValid)} with a second carrier)"));
            foreach (var g in own.GroupBy(b => b.Type?.Key ?? "?").OrderBy(g => g.Key, StringComparer.Ordinal))
                Console.WriteLine($"  {g.Key}: {g.Count(b => !b.UnderConstruction)} finished, {g.Count(b => b.UnderConstruction)} sites");
            var stock = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var b in own.Where(b => b.Type?.Definition is Sadk.Engine.Content.BuildingDef { Depot: true }))
                foreach (var kv in b.OutputStock)
                    if (kv.Value > 0) stock[kv.Key.Key] = stock.GetValueOrDefault(kv.Key.Key) + kv.Value;
            Console.WriteLine($"  depot stock: {string.Join(", ", stock.Select(kv => $"{kv.Key} {kv.Value}"))}");
        }
    }

    static int ReferenceCommand(Dictionary<string, string> opts)
    {
        var install = Installation.Open(opts.GetValueOrDefault("install") ?? throw new InvalidOperationException("--install=<original installation> needed"));
        var name = opts.GetValueOrDefault("name") ?? throw new InvalidOperationException("--name=<id> needed (e.g. de-retail-9212)");
        var output = opts.GetValueOrDefault("out") ?? throw new InvalidOperationException("--out=<file.json.gz> needed");
        var exes = new List<(string, string)>();
        var own = Path.Combine(install.Root, "bin", "SADK.exe");
        if (File.Exists(own)) exes.Add((opts.GetValueOrDefault("exe-kind") ?? "retail", own));
        if (opts.GetValueOrDefault("drm-free") is { Length: > 0 } drmFree) exes.Add(("drm-free", drmFree));
        var edition = Sadk.Convert.Reference.ReferenceEdition.Create(install, name,
            opts.GetValueOrDefault("description") ?? $"original installation, patch level {install.Identity.PatchLevel}, language {install.Identity.Language}", exes);
        File.WriteAllBytes(output, edition.Write());
        Console.WriteLine($"{name}: {edition.Files.Count} files, {edition.Executables.Count} executables, patch level {edition.PatchLevel}, language {edition.Language} → {output}");
        return 0;
    }

    static int CompareCommand(string a, string b)
    {
        var ra = ConversionRecord.Load(a) ?? throw new DirectoryNotFoundException($"no conversion in {a}");
        var rb = ConversionRecord.Load(b) ?? throw new DirectoryNotFoundException($"no conversion in {b}");
        var oa = ra.Jobs.SelectMany(j => j.Outputs).ToDictionary(o => o.Path, o => o.Sha256);
        var ob = rb.Jobs.SelectMany(j => j.Outputs).ToDictionary(o => o.Path, o => o.Sha256);
        int differ = 0;
        foreach (var (path, hash) in oa.OrderBy(k => k.Key, StringComparer.Ordinal))
            if (!ob.TryGetValue(path, out var other) || other != hash) { differ++; if (differ <= 20) Console.WriteLine($"differs: {path}"); }
        foreach (var path in ob.Keys.Where(p => !oa.ContainsKey(p)))
        {
            differ++;
            if (differ <= 20) Console.WriteLine($"only in b: {path}");
        }
        Console.WriteLine($"{oa.Count} outputs in a, {ob.Count} in b, {differ} differ");
        return differ == 0 ? 0 : 1;
    }
}

/// <summary>
/// Reports on the reporting thread, one at a time (<c>Progress&lt;T&gt;</c> posts to the thread pool, out of order).
/// </summary>
sealed class SyncProgress : IProgress<ConversionProgress>
{
    readonly Action<ConversionProgress> report;
    readonly object gate = new();
    public SyncProgress(Action<ConversionProgress> report) => this.report = report;
    public void Report(ConversionProgress value) { lock (gate) report(value); }
}

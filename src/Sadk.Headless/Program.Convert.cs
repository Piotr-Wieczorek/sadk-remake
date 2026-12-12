using System.Diagnostics;
using Sadk.Convert;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;

namespace Sadk.Headless;

static partial class Program
{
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
        int jobs = IntOption(opts, "jobs", 0);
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
        if (opts.GetValueOrDefault("map") is { Length: > 0 } one) return VerifyMap(opts, one);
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
        failed += VerifyMapWorlds(opts, output);
        return failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// Every map package's world part parsed to its last byte with the base game's registry, and every type id it names
    /// (patterns, deposits, animals, doodads, spawn points) found there; the number of packages that fail. The registry
    /// is needed for the parse: a doodad record carries a lifetime when its type's <c>LifeTime</c> is at least 0, which
    /// the property scripts set when they run (<see cref="Sadk.Engine.Simulation.MatchMaps.Parse"/>).
    /// </summary>
    static int VerifyMapWorlds(Dictionary<string, string> opts, string output)
    {
        if (LoadModSet(opts, output, Array.Empty<string>()) is not { } loaded) return 1;
        var (set, vfs) = loaded;
        var registry = set.Registry;
        int ok = 0, bad = 0;
        var clock = Stopwatch.StartNew();
        foreach (var e in vfs.Enumerate(AssetKinds.Map))
        {
            try
            {
                var map = Sadk.Engine.Simulation.MatchMaps.Load(vfs, registry, e.Path).Map;
                var unknown = new[]
                {
                    ("pattern", BaseKinds.Pattern, map.Patterns.Distinct()),
                    ("deposit", BaseKinds.Deposit, map.Deposits.Select(d => d.PropertyId)),
                    ("animal", BaseKinds.Animal, map.Animals.Select(a => a.PropertyId)),
                    ("doodad", BaseKinds.Doodad, map.Doodads.SelectMany(l => l).Select(d => d.PropertyId)),
                    ("spawn point", BaseKinds.SpawnPointType, map.Spawns.Select(s => s.PropertyId)),
                }.Where(k => k.Item3.Any(id => !registry.TryGetById(k.Item2, id, out _))).Select(k => k.Item1).ToList();
                if (unknown.Count > 0) throw new InvalidDataException($"{e.Path}: unknown {string.Join(", ", unknown)} ids");
                ok++;
            }
            catch (InvalidDataException x) { bad++; if (bad <= 10) Console.WriteLine($"  BAD {x.Message}"); }
        }
        Console.WriteLine($"{"map world",-14} {ok,5} parsed, {bad} failed ({clock.ElapsedMilliseconds} ms)");
        set.Unload();
        vfs.Dispose();
        return bad;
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

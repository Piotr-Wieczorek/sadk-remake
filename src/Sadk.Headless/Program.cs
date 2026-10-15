using System.Diagnostics;
using Sadk.Convert;
using Sadk.Engine;
using Sadk.Engine.Assets;

namespace Sadk.Headless;

/// Command-line runner without Godot (docs/remake/sim-boundary.md §3).
///
///   convert [--install=<game folder>] [--out=<folder>] [--full] [--jobs=<n>]
///       start check, then the conversion of what is stale (everything with --full)
///   check   [--install=...] [--out=...]      the start check alone
///   verify  [--install=...] [--out=...]      loads every converted asset through the virtual file system
///   compare <folder a> <folder b>            compares two conversions output by output (determinism)
///   reference --install=<original> --name=<id> [--drm-free=<exe>] --out=<file.json.gz>
///       the fingerprint of an unmodified installation (every file's hash), for Sadk.Convert/Reference
///
/// `convert` and `check` compare the installation with the original and list the differences; `--accept-differences`
/// records that the player accepts them (the game asks instead).
///
/// Without --out the conversion goes to the game's default folder (`UserData.DefaultConversionFolder/<install id>`);
/// a game that was told another folder at its first start keeps it in its `settings.xml`.
static class Program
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
        Console.Error.WriteLine("usage: Sadk.Headless convert|check|verify [--install=<game folder>] [--out=<folder>] [--full] [--jobs=<n>]");
        Console.Error.WriteLine("       Sadk.Headless compare <conversion a> <conversion b>");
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
        failed += HeadlessProbes.VerifyMaps(Path.Combine(output, "maps"));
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

/// Reports on the reporting thread, one at a time (`Progress<T>` posts to the thread pool, out of order).
sealed class SyncProgress : IProgress<ConversionProgress>
{
    readonly Action<ConversionProgress> report;
    readonly object gate = new();
    public SyncProgress(Action<ConversionProgress> report) => this.report = report;
    public void Report(ConversionProgress value) { lock (gate) report(value); }
}

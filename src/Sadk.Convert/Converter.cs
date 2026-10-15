using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;

namespace Sadk.Convert;

public sealed record ConversionProgress(int Done, int Total, int Failed, string Current);

public sealed record ConversionResult(int Ran, int Failed, int Removed, TimeSpan Elapsed, ConversionReport Report);

/// The first-start conversion (docs/remake/assets.md §4.2): plans one job per source file and kind, runs the jobs
/// that the start check found stale in parallel, records sources and outputs, writes the report.
public static class Converter
{
    /// The factories in claim order: groups first (maps take their companions), then one per format.
    public static List<IJobFactory> Factories { get; } = BuiltInJobs.Factories();

    /// Files nobody converts on purpose (docs/remake/assets.md §6.1, last row): returns the reason, or null.
    public static List<Func<string, string?>> Ignored { get; } = BuiltInJobs.Ignored();

    /// Every job of a full conversion, in a fixed order. Planning reads only the file list.
    public static IReadOnlyList<ConversionJob> Plan(Installation install, ConversionReport? report = null)
    {
        var unclaimed = new SortedSet<string>(install.Files.Select(f => f.Path), StringComparer.Ordinal);
        foreach (var path in unclaimed.ToList())
            if (Ignored.Select(r => r(path)).FirstOrDefault(r => r is not null) is { } reason)
            {
                unclaimed.Remove(path);
                report?.Add("not converted: ignored", $"{path} ({reason})");
            }
        var jobs = new List<ConversionJob>();
        foreach (var f in Factories)
            foreach (var job in f.Claim(install, unclaimed).ToList())
            {
                foreach (var s in job.Sources) unclaimed.Remove(s);
                jobs.Add(job);
            }
        foreach (var path in unclaimed) report?.Add("not converted: no converter", path);
        var dup = jobs.GroupBy(j => j.Name).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) throw new InvalidOperationException($"two jobs named {dup.Key}");
        return jobs;
    }

    /// Runs the conversion into `outputRoot`. `only` names the jobs to run (from the start check); null runs all.
    /// Jobs that no longer exist lose their outputs.
    public static async Task<ConversionResult> RunAsync(Installation install, string outputRoot, IReadOnlySet<string>? only = null,
        IProgress<ConversionProgress>? progress = null, CancellationToken cancel = default, int parallelism = 0)
    {
        var clock = Stopwatch.StartNew();
        var report = new ConversionReport();
        var jobs = Plan(install, report);
        var record = ConversionRecord.Load(outputRoot) ?? new ConversionRecord();
        if (only is null) record.Jobs.Clear();
        var ctx = new ConversionContext(install, outputRoot, report);

        // Outputs of jobs that are gone, and the old outputs of every job about to run.
        var planned = jobs.Select(j => j.Name).ToHashSet();
        var toRun = jobs.Where(j => only is null || only.Contains(j.Name)).OrderByDescending(j => j.Weight).ThenBy(j => j.Name, StringComparer.Ordinal).ToList();
        int removed = 0;
        foreach (var old in record.Jobs.Where(j => !planned.Contains(j.Name)).ToList())
        {
            DeleteOutputs(outputRoot, old);
            record.Jobs.Remove(old);
            removed++;
        }
        foreach (var j in toRun)
            if (record.Jobs.Find(r => r.Name == j.Name) is { } old) DeleteOutputs(outputRoot, old);

        int done = 0, failed = 0;
        using (var journal = new ConversionRecord.Journal(outputRoot))
        {
            await Parallel.ForEachAsync(toRun, new ParallelOptions
            {
                MaxDegreeOfParallelism = parallelism > 0 ? parallelism : Environment.ProcessorCount,
                CancellationToken = cancel,
            }, (job, ct) =>
            {
                string? error = null;
                try { job.Run(ctx); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // a failed job leaves nothing behind: half a font is worse than none
                    ctx.DiscardOutputs(job);
                    error = e is InvalidDataException or NotSupportedException ? e.Message : e.ToString();
                    report.Add("failed jobs", $"{job.Name}: {e.Message}");
                    Interlocked.Increment(ref failed);
                }
                var jr = new JobRecord
                {
                    Name = job.Name, Kind = job.Kind, Version = JobKinds.Version(job.Kind),
                    Sources = job.Sources.ToList(),
                    Dependencies = job.Dependencies.Count > 0 ? job.Dependencies.ToList() : null,
                    Outputs = ctx.OutputsOf(job).OrderBy(o => o.Path, StringComparer.Ordinal).ToList(),
                    Error = error,
                };
                journal.Append(jr);
                lock (record) record.Put(jr);
                int n = Interlocked.Increment(ref done);
                progress?.Report(new ConversionProgress(n, toRun.Count, failed, job.Name));
                return ValueTask.CompletedTask;
            });
        }

        record.InstallRoot = install.Root;
        record.Build = install.Identity.Build;
        record.PatchLevel = install.Identity.PatchLevel;
        record.Language = install.Identity.Language;
        record.KindVersions = new Dictionary<string, int>(JobKinds.Versions);
        foreach (var (path, crc) in ctx.CompatCrcs) record.CompatCrcs[path] = crc;
        foreach (var path in record.CompatCrcs.Keys.Where(p => install.Get(p) is null).ToList()) record.CompatCrcs.Remove(path);
        CheckBuildChecksum(install, record, report);
        record.Sources = HashSources(install, record.Sources);
        record.Save(outputRoot);
        File.WriteAllText(Path.Combine(outputRoot, "report.md"), FormatReport(install, toRun.Count, failed, clock.Elapsed, report));
        return new ConversionResult(toRun.Count, failed, removed, clock.Elapsed, report);
    }

    /// The source list with hashes; a file whose size and time match its old entry keeps the old hash.
    static List<SourceRecord> HashSources(Installation install, List<SourceRecord> old)
    {
        var known = old.ToDictionary(s => s.Path, StringComparer.Ordinal);
        var result = new ConcurrentBag<SourceRecord>();
        Parallel.ForEach(install.Files, f =>
        {
            long ticks = f.ModifiedUtc.Ticks;
            if (known.TryGetValue(f.Path, out var k) && k.Size == f.Size && k.ModifiedTicks == ticks) { result.Add(k); return; }
            using var s = File.OpenRead(install.FullPath(f.Path));
            result.Add(new SourceRecord(f.Path, f.Size, ticks, Hashing.Sha256Hex(s)));
        });
        return result.OrderBy(s => s.Path, StringComparer.Ordinal).ToList();
    }

    /// The original's build checksum over the kept CRCs (`GameData_ComputeBuildChecksum` S 005ab800, data-loading.md
    /// §3): the XOR of the plain CRC of every `scripts/**/*.lua` and `settings/**/*.xml`. The reference installation's
    /// 171 files give 0x555bfa51; a known build with another value means a file differs from the retail data.
    public const uint KnownBuildChecksum = 0x555bfa51;

    public static uint BuildChecksum(ConversionRecord record) => record.CompatCrcs.Values.Aggregate(0u, (a, c) => a ^ c);

    static void CheckBuildChecksum(Installation install, ConversionRecord record, ConversionReport report)
    {
        uint sum = BuildChecksum(record);
        string line = $"{record.CompatCrcs.Count} files, checksum 0x{sum:x8}";
        if (install.Identity.IsKnown && sum != KnownBuildChecksum)
            report.Add("compatibility: build checksum differs from the retail data", $"{line}, retail 0x{KnownBuildChecksum:x8}: compatibility-mode matches with original clients will fail");
        else report.Add("compatibility: build checksum", line);
    }

    static void DeleteOutputs(string outputRoot, JobRecord job)
    {
        foreach (var o in job.Outputs)
        {
            var p = Path.Combine(outputRoot, o.Path);
            if (File.Exists(p)) File.Delete(p);
        }
    }

    static string FormatReport(Installation install, int ran, int failed, TimeSpan elapsed, ConversionReport report) =>
        $"# Conversion report\n\nInstallation: {install.Root}\nBuild {install.Identity.Build}, patch level {install.Identity.PatchLevel}, " +
        $"language {install.Identity.Language}{(install.Identity.IsKnown ? "" : " (unknown build: no compatibility mode)")}\n" +
        $"Jobs run: {ran}, failed: {failed}, time: {elapsed.TotalSeconds:F1} s\n\n" + report.Format();
}

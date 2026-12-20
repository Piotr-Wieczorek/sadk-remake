using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using Sadk.Engine;

namespace Sadk.Convert;

/// <summary>
/// The conversion's progress after a job (<see cref="Converter.RunAsync"/>): <c>Done</c> of <c>Total</c> jobs, <c>Failed</c> of
/// them failed, <c>Current</c> the job that just ended and, when it failed, <c>Failure</c> its name and why.
/// </summary>
public sealed record ConversionProgress(int Done, int Total, int Failed, string Current, string? Failure = null);

public sealed record ConversionResult(int Ran, int Failed, int Removed, TimeSpan Elapsed, ConversionReport Report, VerificationResult? Verification = null);

/// <summary>
/// The first-start conversion (docs/remake/assets.md §4.2): plans one job per source file and kind, runs the jobs
/// that the start check found stale in parallel, records sources and outputs, writes the report.
/// </summary>
public static class Converter
{
    /// <summary>
    /// Every job of a full conversion, in a fixed order. Planning reads only the file list. The jobs are those of
    /// <paramref name="registry"/>'s kinds (the engine's alone without it), in its two rounds (<see cref="ConversionRegistry"/>).
    /// </summary>
    public static IReadOnlyList<ConversionJob> Plan(Installation install, ConversionReport? report = null, ConversionRegistry? registry = null)
    {
        registry ??= ConversionRegistry.Base;
        var unclaimed = new SortedSet<string>(install.Files.Select(f => f.Path), StringComparer.Ordinal);
        // round 1: the engine's rules and kinds
        var ignored = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in unclaimed.ToList())
            if (registry.Ignored.FirstOrDefault(r => r.Owner == EngineIds.Owner && r.Rule.Matches(path)) is { } rule)
            {
                unclaimed.Remove(path);
                ignored[path] = rule.Rule.Reason;
            }
        var jobs = new List<ConversionJob>();
        void Claim(RegisteredConversionKind kind, ISet<string> files)
        {
            foreach (var job in kind.Kind.Factory.Claim(install, files).ToList())
            {
                if (job.Kind != kind.Kind.Name)
                    throw new InvalidOperationException($"conversion kind {kind.Kind.Name} of {kind.Owner} made the job {job.Name} of the kind {job.Kind}");
                job.Owner = kind.Owner;
                foreach (var s in job.Sources) files.Remove(s);
                jobs.Add(job);
            }
        }
        foreach (var kind in registry.Kinds.Where(k => k.Owner == EngineIds.Owner)) Claim(kind, unclaimed);
        // round 2: the mods' kinds over what is left and what the engine's rules took out, less what the mods' rules take
        if (registry.Kinds.Any(k => k.Owner != EngineIds.Owner) || registry.Ignored.Any(r => r.Owner != EngineIds.Owner))
        {
            var offered = new SortedSet<string>(unclaimed.Concat(ignored.Keys), StringComparer.Ordinal);
            foreach (var path in offered.ToList())
                if (registry.Ignored.FirstOrDefault(r => r.Owner != EngineIds.Owner && r.Rule.Matches(path)) is { } rule)
                {
                    offered.Remove(path);
                    unclaimed.Remove(path);
                    ignored[path] = $"{rule.Rule.Reason}; {rule.Owner}";
                }
            foreach (var kind in registry.Kinds.Where(k => k.Owner != EngineIds.Owner)) Claim(kind, offered);
            foreach (var job in jobs.Where(j => j.Owner != EngineIds.Owner))
                foreach (var s in job.Sources)
                {
                    unclaimed.Remove(s);
                    ignored.Remove(s);
                }
        }
        if (report is not null)
        {
            foreach (var (path, reason) in ignored) report.Add("not converted: ignored", $"{path} ({reason})");
            foreach (var path in unclaimed) report.Add("not converted: no converter", path);
        }
        var dup = jobs.GroupBy(j => j.Name).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) throw new InvalidOperationException($"two jobs named {dup.Key}");
        return jobs;
    }

    /// <summary>
    /// Runs the conversion into <c>outputRoot</c>. <c>only</c> names the jobs to run (from the start check); null runs all.
    /// Jobs that no longer exist lose their outputs. <paramref name="registry"/> says what is converted (the engine's kinds
    /// alone without it); the record's jobs of owners it does not plan are kept as they are (<see cref="ConversionRegistry"/>).
    /// </summary>
    public static async Task<ConversionResult> RunAsync(Installation install, string outputRoot, IReadOnlySet<string>? only = null,
        IProgress<ConversionProgress>? progress = null, CancellationToken cancel = default, int parallelism = 0,
        ConversionRegistry? registry = null)
    {
        registry ??= ConversionRegistry.Base;
        var clock = Stopwatch.StartNew();
        var report = new ConversionReport();
        var jobs = Plan(install, report, registry);
        var record = ConversionRecord.Load(outputRoot) ?? new ConversionRecord();
        if (only is null) record.Jobs.RemoveAll(j => registry.Plans(j.OwnerOrEngine));
        var ctx = new ConversionContext(install, outputRoot, report);

        // Outputs of jobs that are gone, and the old outputs of every job about to run.
        var planned = jobs.Select(j => j.Name).ToHashSet();
        var toRun = jobs.Where(j => only is null || only.Contains(j.Name)).OrderByDescending(j => j.Weight).ThenBy(j => j.Name, StringComparer.Ordinal).ToList();
        int removed = 0;
        foreach (var old in record.Jobs.Where(j => registry.Plans(j.OwnerOrEngine) && !planned.Contains(j.Name)).ToList())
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
                string? error = null, failure = null;
                try { job.Run(ctx); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // a failed job leaves nothing behind: half a font is worse than none
                    ctx.DiscardOutputs(job);
                    error = e is InvalidDataException or NotSupportedException ? e.Message : e.ToString();
                    failure = $"{job.Name}: {e.Message}";
                    report.Add("failed jobs", failure);
                    Interlocked.Increment(ref failed);
                }
                var jr = new JobRecord
                {
                    Name = job.Name, Kind = job.Kind, Version = registry.Version(job.Kind),
                    Owner = job.Owner == EngineIds.Owner ? null : job.Owner,
                    Sources = job.Sources.ToList(),
                    Dependencies = job.Dependencies.Count > 0 ? job.Dependencies.ToList() : null,
                    Outputs = ctx.OutputsOf(job).OrderBy(o => o.Path, StringComparer.Ordinal).ToList(),
                    Error = error,
                };
                journal.Append(jr);
                lock (record) record.Put(jr);
                int n = Interlocked.Increment(ref done);
                progress?.Report(new ConversionProgress(n, toRun.Count, failed, job.Name, failure));
                return ValueTask.CompletedTask;
            });
        }

        record.InstallRoot = install.Root;
        record.Build = install.Identity.Build;
        record.Executable = install.Identity.Executable;
        record.PatchLevel = install.Identity.PatchLevel;
        record.Language = install.Identity.Language;
        record.KindVersions = KindVersions(record, registry);
        record.Sources = HashSources(install, record.Sources);
        var verification = InstallVerification.Run(install, record.Sources.ToDictionary(s => s.Path, s => s.Sha256, StringComparer.Ordinal));
        record.Verification = verification;
        ReportDifferences(record, verification, report);
        record.Save(outputRoot);
        File.WriteAllText(Path.Combine(outputRoot, "report.md"), FormatReport(install, toRun.Count, failed, clock.Elapsed, report));
        return new ConversionResult(toRun.Count, failed, removed, clock.Elapsed, report, verification);
    }

    /// <summary>
    /// The versions of the kinds the registry has, in its claim order, then those of the record's kinds whose jobs it keeps
    /// (another owner's).
    /// </summary>
    static Dictionary<string, int> KindVersions(ConversionRecord record, ConversionRegistry registry)
    {
        var versions = new Dictionary<string, int>(registry.Versions);
        foreach (var j in record.Jobs)
            if (!registry.Plans(j.OwnerOrEngine) && record.KindVersions.TryGetValue(j.Kind, out int v)) versions.TryAdd(j.Kind, v);
        return versions;
    }

    /// <summary>
    /// The source list with hashes; a file whose size and time match its old entry keeps the old hash.
    /// </summary>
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

    /// <summary>
    /// Compares the installation with the original again from the record's hashes (milliseconds, nothing is read), so
    /// a newer reference edition applies to an existing conversion; saves the record when the result changed.
    /// </summary>
    public static ConversionRecord? Reverify(Installation install, string outputRoot)
    {
        var record = ConversionRecord.Load(outputRoot);
        if (record is null || record.Sources.Count == 0) return record;
        var v = InstallVerification.Run(install, record.Sources.ToDictionary(s => s.Path, s => s.Sha256, StringComparer.Ordinal));
        if (record.Verification is null || record.Verification.DifferenceHash != v.DifferenceHash || record.Verification.ContentHash != v.ContentHash)
        {
            record.Verification = v;
            record.Save(outputRoot);
        }
        return record;
    }

    /// <summary>
    /// The player accepts the installation's differences from the original (assets.md §4.1).
    /// </summary>
    public static void AcceptDifferences(string outputRoot)
    {
        var record = ConversionRecord.Load(outputRoot);
        if (record?.Verification is null) return;
        record.AcceptedDifferences = record.Verification.DifferenceHash;
        record.Save(outputRoot);
    }

    /// <summary>
    /// Every difference from the original as a warning (assets.md §4.1): a changed or added file that parses was
    /// converted and goes into the base game; one that does not is a failed job as well.
    /// </summary>
    static void ReportDifferences(ConversionRecord record, VerificationResult v, ConversionReport report)
    {
        if (v.Edition is null)
        {
            report.Add("installation: no reference edition", "the converter knows no original installation of this language and patch level; its files could not be compared");
            return;
        }
        var failedSources = record.Jobs.Where(j => j.Error is not null).SelectMany(j => j.Sources).ToHashSet(StringComparer.Ordinal);
        foreach (var d in v.Differences)
        {
            var topic = d.Kind switch
            {
                DifferenceKind.Missing => "installation: missing from the original",
                _ when failedSources.Contains(d.Path) => "installation: differs from the original and does not convert",
                _ => "installation: differs from the original, converted",
            };
            report.Add(topic, d.ToString());
        }
        report.Add("installation: base game", $"compared with {v.Edition}: {v.Differences.Count} differences; content hash {v.ContentHash[..16]}"
                   + (v.ContentIsOriginal ? " (original)" : "") + $", simulation hash {v.SimulationHash[..16]}" + (v.SimulationIsOriginal ? " (original)" : ""));
    }

    /// <summary>
    /// Deletes a job's outputs and the folders that became empty, up to the conversion folder.
    /// </summary>
    static void DeleteOutputs(string outputRoot, JobRecord job)
    {
        var root = Path.GetFullPath(outputRoot);
        foreach (var o in job.Outputs)
        {
            var p = Path.Combine(root, o.Path);
            if (File.Exists(p)) File.Delete(p);
            for (var dir = Path.GetDirectoryName(p); dir is not null && dir.Length > root.Length && dir.StartsWith(root, StringComparison.Ordinal); dir = Path.GetDirectoryName(dir))
            {
                if (!Directory.Exists(dir) || Directory.EnumerateFileSystemEntries(dir).Any()) break;
                Directory.Delete(dir);
            }
        }
    }

    static string FormatReport(Installation install, int ran, int failed, TimeSpan elapsed, ConversionReport report) =>
        $"# Conversion report\n\nInstallation: {install.Root}\n{install.Identity}{(install.Identity.IsKnown ? "" : " (not the known build: no compatibility mode)")}\n" +
        $"Jobs run: {ran}, failed: {failed}, time: {elapsed.TotalSeconds:F1} s\n\n" + report.Format();
}

using System.Security.Cryptography;

namespace Sadk.Convert;

public enum CheckState
{
    /// <summary>
    /// The conversion matches the installation: start.
    /// </summary>
    UpToDate,
    /// <summary>
    /// No conversion yet for this installation.
    /// </summary>
    FirstStart,
    /// <summary>
    /// Some jobs must run again (changed sources, new converter versions, missing outputs).
    /// </summary>
    Stale,
}

public sealed record CheckResult(CheckState State, IReadOnlySet<string> JobsToRun, IReadOnlyList<string> Reasons)
{
    public bool NeedsConversion => State != CheckState.UpToDate;
}

/// <summary>
/// The check at every start (docs/remake/assets.md §4.1 step 2): the recorded source list against the disk by
/// size and modification time; a file that differs is hashed, and only a changed hash makes its jobs stale, so a
/// copied or moved installation stays valid. Also stale: jobs that are new, whose kind version changed, that failed
/// last time (a transient failure does not leave a lasting hole), or whose outputs are gone. The check covers the jobs of
/// the owners a registry plans (the engine's alone without one, <see cref="ConversionRegistry"/>): a mod's recorded jobs are
/// neither stale nor gone for a check without it.
/// </summary>
public static class StartCheck
{
    static readonly IReadOnlyList<string> NoConversionYet = ["no conversion yet"];

    public static CheckResult Run(Installation install, string outputRoot, ConversionRegistry? registry = null)
    {
        registry ??= ConversionRegistry.Base;
        var record = ConversionRecord.Load(outputRoot);
        var jobs = Converter.Plan(install, registry: registry);
        if (record is null || !record.Jobs.Any(j => j.OwnerOrEngine == Sadk.Engine.EngineIds.Owner))
            return new CheckResult(CheckState.FirstStart, jobs.Select(j => j.Name).ToHashSet(), NoConversionYet);

        var reasons = new List<string>();
        var stale = new HashSet<string>(StringComparer.Ordinal);
        var recordedJobs = record.Jobs.ToDictionary(j => j.Name, StringComparer.Ordinal);
        var recordedSources = record.Sources.ToDictionary(s => s.Path, StringComparer.Ordinal);

        var changed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in install.Files)
        {
            if (!recordedSources.TryGetValue(f.Path, out var s)) { changed.Add(f.Path); continue; }
            if (s.Size == f.Size && s.ModifiedTicks == f.ModifiedUtc.Ticks) continue;
            using var stream = File.OpenRead(install.FullPath(f.Path));
            if (Hashing.Sha256Hex(stream) != s.Sha256) changed.Add(f.Path);
        }
        foreach (var s in record.Sources)
            if (install.Get(s.Path) is null) changed.Add(s.Path);

        foreach (var j in jobs)
        {
            string? why = null;
            if (!recordedJobs.TryGetValue(j.Name, out var r)) why = "new";
            else if (r.Version != registry.Version(j.Kind)) why = $"{j.Kind} converter version {r.Version} → {registry.Version(j.Kind)}";
            // a job that failed recorded no outputs, so nothing of it is missing: it runs again at every start until it succeeds
            else if (r.Error is { } error) why = $"failed last time: {error}";
            else if (j.Sources.Concat(j.Dependencies).FirstOrDefault(changed.Contains) is { } src) why = $"source changed: {src}";
            else if (r.Outputs.FirstOrDefault(o => !File.Exists(Path.Combine(outputRoot, o.Path))) is { } gone) why = $"output missing: {gone.Path}";
            if (why is null) continue;
            stale.Add(j.Name);
            if (reasons.Count < 50) reasons.Add($"{j.Name}: {why}");
        }
        if (stale.Count > 50) reasons.Add($"... {stale.Count - 50} more");
        // Jobs that vanished (a source deleted) count as a change too: the run removes their outputs.
        var planned = jobs.Select(j => j.Name).ToHashSet(StringComparer.Ordinal);
        bool vanished = record.Jobs.Any(r => registry.Plans(r.OwnerOrEngine) && !planned.Contains(r.Name));
        if (vanished) reasons.Add("jobs without sources: their outputs are removed");
        return new CheckResult(stale.Count > 0 || vanished ? CheckState.Stale : CheckState.UpToDate, stale, reasons);
    }
}

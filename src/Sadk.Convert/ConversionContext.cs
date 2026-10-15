using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Sadk.Convert;

/// What a job sees: the installation to read from, the output tree to write to, and the report. Shared by all
/// jobs of a run; thread-safe.
public sealed class ConversionContext
{
    public Installation Install { get; }

    /// `<converted>/<install id>/`: holds `data/` (the virtual file system's bottom layer), `maps/` (map
    /// packages), the record and the report.
    public string OutputRoot { get; }
    public string DataRoot => Path.Combine(OutputRoot, "data");
    public string MapsRoot => Path.Combine(OutputRoot, "maps");

    public ConversionReport Report { get; }

    /// The original's bare-name lookup over the installation (assets.md §5.4), for the references of the
    /// shipped data.
    public Sadk.Formats.Install.BareNameIndex Names { get; }

    readonly ConcurrentDictionary<string, uint> compat = new(StringComparer.Ordinal);

    public ConversionContext(Installation install, string outputRoot, ConversionReport report)
    {
        Install = install;
        OutputRoot = Path.GetFullPath(outputRoot);
        Report = report;
        Names = new Sadk.Formats.Install.BareNameIndex(install.Files.Select(f => f.Path));
    }

    /// The plain bytes of a source file. The container's plain CRC of every script and settings file is kept for
    /// the compatibility checksum (assets.md §4.2).
    public byte[] Read(string path)
    {
        var bytes = Install.Read(path, out var crc);
        if (crc is { } c && CompatRecord.Applies(path)) compat[path] = c;
        return bytes;
    }

    public IReadOnlyDictionary<string, uint> CompatCrcs => compat;

    readonly ConcurrentDictionary<string, Lazy<object>> shared = new();

    /// A value made once per run and shared by all jobs (the property scripts the map self-check needs).
    public T Shared<T>(string key, Func<T> make) where T : class =>
        (T)shared.GetOrAdd(key, _ => new Lazy<object>(() => make(), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    /// Writes a file of the converted tree at a logical path (`game/buildings/x.glb`). Written to a temporary
    /// file and renamed, so an interrupted run never leaves a half file under the real name.
    public void Write(ConversionJob job, string logicalPath, ReadOnlySpan<byte> data) =>
        WriteFile(job, "data/" + logicalPath, Path.Combine(DataRoot, logicalPath), data);

    /// Writes a map package into `maps/`.
    public void WriteMap(ConversionJob job, string fileName, ReadOnlySpan<byte> data) =>
        WriteFile(job, "maps/" + fileName, Path.Combine(MapsRoot, fileName), data);

    readonly ConcurrentDictionary<ConversionJob, List<OutputRecord>> outputs = new();

    public IReadOnlyList<OutputRecord> OutputsOf(ConversionJob job) =>
        outputs.TryGetValue(job, out var l) ? l : Array.Empty<OutputRecord>();

    /// Deletes what a job wrote before it failed.
    public void DiscardOutputs(ConversionJob job)
    {
        if (!outputs.TryRemove(job, out var list)) return;
        lock (list)
            foreach (var o in list)
            {
                var p = Path.Combine(OutputRoot, o.Path);
                if (File.Exists(p)) File.Delete(p);
            }
    }

    void WriteFile(ConversionJob job, string recordPath, string fullPath, ReadOnlySpan<byte> data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var tmp = fullPath + ".tmp";
        using (var f = File.Create(tmp)) f.Write(data);
        File.Move(tmp, fullPath, overwrite: true);
        var list = outputs.GetOrAdd(job, _ => new List<OutputRecord>());
        lock (list) list.Add(new OutputRecord(recordPath, Hashing.Sha256Hex(data)));
    }
}

/// Which files enter the original's build checksum, whose CRCs the remake must keep (assets.md §4.2).
public static class CompatRecord
{
    public static bool Applies(string path)
    {
        var p = path.ToLowerInvariant();
        return (p.StartsWith("game/scripts/") && p.EndsWith(".lua")) || (p.StartsWith("game/settings/") && p.EndsWith(".xml"));
    }
}

/// Warnings and notes of a run, grouped by topic, for the report file and the log.
public sealed class ConversionReport
{
    readonly ConcurrentDictionary<string, ConcurrentBag<string>> lines = new();

    public void Add(string topic, string line) => lines.GetOrAdd(topic, _ => new()).Add(line);

    readonly ConcurrentDictionary<string, ConcurrentDictionary<string, int>> tallies = new();

    /// Counts instead of a line each: the topic shows one line `key: count` per key (the model converter's missing
    /// textures of a whole folder).
    public void Tally(string topic, string key, int n = 1) =>
        tallies.GetOrAdd(topic, _ => new()).AddOrUpdate(key, n, (_, c) => c + n);

    public IEnumerable<(string Topic, IReadOnlyList<string> Lines)> Topics =>
        lines.Keys.Union(tallies.Keys).Order(StringComparer.Ordinal).Select(t => (t, Lines(t)));

    IReadOnlyList<string> Lines(string topic)
    {
        var l = lines.TryGetValue(topic, out var b) ? b.ToList() : new List<string>();
        if (tallies.TryGetValue(topic, out var c)) l.AddRange(c.Select(kv => $"{kv.Key}: {kv.Value}"));
        return l.Order(StringComparer.Ordinal).ToList();
    }

    /// Lines plus tallied counts.
    public int Count(string topic) =>
        (lines.TryGetValue(topic, out var b) ? b.Count : 0) + (tallies.TryGetValue(topic, out var c) ? c.Values.Sum() : 0);

    public string Format()
    {
        var w = new System.Text.StringBuilder();
        foreach (var (topic, ls) in Topics)
        {
            w.Append("## ").Append(topic).Append(" (").Append(ls.Count).AppendLine(")");
            foreach (var l in ls) w.Append("- ").AppendLine(l);
            w.AppendLine();
        }
        return w.ToString();
    }
}

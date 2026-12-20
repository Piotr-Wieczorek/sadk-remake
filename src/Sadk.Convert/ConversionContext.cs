using System.Collections.Concurrent;
using System.Security.Cryptography;
using Sadk.Engine.Assets;

namespace Sadk.Convert;

/// <summary>
/// What a job sees: the installation to read from, the output tree to write to, and the report. Shared by all
/// jobs of a run; thread-safe.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class ConversionContext
{
    public Installation Install { get; }

    /// <summary>
    /// <c>&lt;conversion folder&gt;/&lt;install id&gt;/</c>: holds <c>data/</c> (the virtual file system's bottom layer, map packages
    /// included as <c>maps/&lt;name&gt;.sadkmap</c>), the record and the report.
    /// </summary>
    public string OutputRoot { get; }
    public string DataRoot => Path.Combine(OutputRoot, "data");

    public ConversionReport Report { get; }

    /// <summary>
    /// The original's bare-name lookup over the installation (assets.md §5.4), for the references of the
    /// shipped data.
    /// </summary>
    public Sadk.Formats.Install.BareNameIndex Names { get; }

    public ConversionContext(Installation install, string outputRoot, ConversionReport report)
    {
        Install = install;
        OutputRoot = Path.GetFullPath(outputRoot);
        Report = report;
        Names = new Sadk.Formats.Install.BareNameIndex(install.Files.Select(f => f.Path));
    }

    /// <summary>
    /// The plain bytes of a source file.
    /// </summary>
    public byte[] Read(string path) => Install.Read(path);

    /// <summary>
    /// A source file as an importer gets it (<see cref="IAssetImporter"/>): its plain bytes, the installation's other files
    /// by logical path (ignoring case) and the original's bare-name lookup over the installation (<see cref="Names"/>).
    /// </summary>
    public ImportSource Source(string path, IReadOnlyDictionary<string, string>? options = null) =>
        new(path, Read(path), p => Install.Get(p) is { } f ? (f.Path, Read(f.Path)) : null, () => Names, options);

    /// <summary>
    /// Runs an importer over a source file and writes what it made (<see cref="Write(ConversionJob, ImportResult)"/>): the step
    /// the conversion shares with a mod's raw files.
    /// </summary>
    public void Import(ConversionJob job, IAssetImporter importer, string path, IReadOnlyDictionary<string, string>? options = null) =>
        Write(job, importer.Import(Source(path, options)));

    /// <summary>
    /// Writes an import's files (<see cref="Write(ConversionJob, string, ReadOnlySpan{byte})"/>) and puts its notes into the report.
    /// </summary>
    public void Write(ConversionJob job, ImportResult result)
    {
        foreach (var f in result.Files) Write(job, f.Path, f.Bytes);
        foreach (var n in result.Notes)
            if (n.Tally) Report.Tally(n.Topic, n.Line);
            else Report.Add(n.Topic, n.Line);
    }

    readonly ConcurrentDictionary<string, Lazy<object>> shared = new();

    /// <summary>
    /// A value made once per run and shared by all jobs (the property scripts the map self-check needs).
    /// </summary>
    public T Shared<T>(string key, Func<T> make) where T : class =>
        (T)shared.GetOrAdd(key, _ => new Lazy<object>(() => make(), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    /// <summary>
    /// Writes a file of the converted tree at a logical path (<c>game/buildings/x.glb</c>): the engine's jobs into
    /// <c>data/</c>, a mod's into its own folder (<see cref="ConversionRegistry.OwnerFolder"/>). Written to a temporary file and
    /// renamed, so an interrupted run never leaves a half file under the real name.
    /// </summary>
    public void Write(ConversionJob job, string logicalPath, ReadOnlySpan<byte> data) =>
        WriteFile(job, ConversionRegistry.OwnerPrefix(job.Owner) + logicalPath,
            Path.Combine(ConversionRegistry.OwnerFolder(OutputRoot, job.Owner), logicalPath), data);

    readonly ConcurrentDictionary<ConversionJob, List<OutputRecord>> outputs = new();

    public IReadOnlyList<OutputRecord> OutputsOf(ConversionJob job) =>
        outputs.TryGetValue(job, out var l) ? l : Array.Empty<OutputRecord>();

    /// <summary>
    /// Deletes what a job wrote before it failed.
    /// </summary>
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

/// <summary>
/// The files that decide simulation results: the scripts and the settings, the files the original's build checksum covers
/// (<c>GameData_ComputeBuildChecksum</c> S 005ab800). The install check names a difference in one of them as a simulation
/// difference (<see cref="InstallVerification"/>).
/// </summary>
public static class CompatRecord
{
    public static bool Applies(string path)
    {
        var p = path.ToLowerInvariant();
        return (p.StartsWith("game/scripts/") && p.EndsWith(".lua")) || (p.StartsWith("game/settings/") && p.EndsWith(".xml"));
    }
}

/// <summary>
/// Warnings and notes of a run, grouped by topic, for the report file and the log.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class ConversionReport
{
    readonly ConcurrentDictionary<string, ConcurrentBag<string>> lines = new();

    public void Add(string topic, string line) => lines.GetOrAdd(topic, _ => new()).Add(line);

    readonly ConcurrentDictionary<string, ConcurrentDictionary<string, int>> tallies = new();

    /// <summary>
    /// Counts instead of a line each: the topic shows one line <c>key: count</c> per key (the model converter's missing
    /// textures of a whole folder).
    /// </summary>
    public void Tally(string topic, string key, int n = 1) =>
        tallies.GetOrAdd(topic, _ => new()).AddOrUpdate(key, n, (_, c) => c + n);

    public IEnumerable<(string Topic, IReadOnlyList<string> Lines)> Topics =>
        lines.Keys.Union(tallies.Keys).Order(StringComparer.Ordinal).Select(t => (t, (IReadOnlyList<string>)Lines(t)));

    List<string> Lines(string topic)
    {
        var l = lines.TryGetValue(topic, out var b) ? b.ToList() : new List<string>();
        if (tallies.TryGetValue(topic, out var c)) l.AddRange(c.Select(kv => $"{kv.Key}: {kv.Value}"));
        return l.Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Lines plus tallied counts.
    /// </summary>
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

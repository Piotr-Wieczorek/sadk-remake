using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sadk.Convert;

/// <summary>
/// A file a job wrote: its path in the conversion folder (<c>data/…</c>, <c>mods/&lt;owner&gt;/…</c>) and the SHA-256 of its bytes.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record OutputRecord(string Path, string Sha256);

public sealed record SourceRecord(string Path, long Size, long ModifiedTicks, string Sha256);

public sealed class JobRecord
{
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";

    /// <summary>
    /// The mod whose kind made the job; null for the engine's (<see cref="OwnerOrEngine"/>), so the base game's record has no
    /// such field.
    /// </summary>
    public string? Owner { get; set; }
    public int Version { get; set; }
    public List<string> Sources { get; set; } = new();
    public List<string>? Dependencies { get; set; }
    public List<OutputRecord> Outputs { get; set; } = new();
    public string? Error { get; set; }

    /// <summary>
    /// <see cref="Owner"/>, or <see cref="Sadk.Engine.EngineIds.Owner"/> for the engine's jobs.
    /// </summary>
    [JsonIgnore]
    public string OwnerOrEngine => Owner ?? Sadk.Engine.EngineIds.Owner;
}

/// <summary>
/// <c>conversion.json</c>: what the conversion was made from and what it made (docs/remake/assets.md §3, §4.1). The
/// start check compares its source list with the disk; every job knows its sources and outputs, so a changed
/// source converts exactly the jobs that read it.
/// <para>
/// Finished jobs are appended to <c>conversion.journal</c> while a run is going, one line each, so an interrupted run
/// resumes where it stopped; the run's end folds the journal into the record.
/// </para>
/// </summary>
public sealed class ConversionRecord
{
    public const int CurrentFormat = 1;

    public int Format { get; set; } = CurrentFormat;
    public string InstallRoot { get; set; } = "";
    public string Build { get; set; } = "";
    public string Executable { get; set; } = "";

    /// <summary>
    /// The comparison with the original after this conversion (<c>InstallVerification</c>), with the base game's hashes.
    /// </summary>
    public VerificationResult? Verification { get; set; }

    /// <summary>
    /// The <c>DifferenceHash</c> of differences the player has accepted; the same differences are not asked about again.
    /// </summary>
    public string? AcceptedDifferences { get; set; }

    /// <summary>
    /// True when the installation matches the original, or its differences were accepted.
    /// </summary>
    [JsonIgnore]
    public bool DifferencesSettled => Verification is null || !Verification.HasWarnings || AcceptedDifferences == Verification.DifferenceHash;
    public string PatchLevel { get; set; } = "";
    public string Language { get; set; } = "";
    public Dictionary<string, int> KindVersions { get; set; } = new();
    public List<SourceRecord> Sources { get; set; } = new();
    public List<JobRecord> Jobs { get; set; } = new();

    public const string FileName = "conversion.json";
    public const string JournalName = "conversion.journal";

    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    static readonly JsonSerializerOptions LineOptions = new(Options) { WriteIndented = false };

    /// <summary>
    /// The record in a conversion folder with its journal folded in, or null when there is none.
    /// </summary>
    public static ConversionRecord? Load(string outputRoot)
    {
        var path = Path.Combine(outputRoot, FileName);
        ConversionRecord? record = null;
        if (File.Exists(path))
        {
            try { record = JsonSerializer.Deserialize<ConversionRecord>(File.ReadAllText(path), Options); }
            catch (JsonException) { record = null; }
            if (record is not null && record.Format != CurrentFormat) record = null;
        }
        var journal = Path.Combine(outputRoot, JournalName);
        if (File.Exists(journal))
        {
            record ??= new ConversionRecord();
            foreach (var line in File.ReadLines(journal))
            {
                if (line.Length == 0) continue;
                JobRecord? j;
                try { j = JsonSerializer.Deserialize<JobRecord>(line, LineOptions); }
                catch (JsonException) { continue; }   // the last line of a killed run may be cut off
                if (j is not null) record.Put(j);
            }
        }
        return record;
    }

    public void Put(JobRecord job)
    {
        int i = Jobs.FindIndex(j => j.Name == job.Name);
        if (i >= 0) Jobs[i] = job; else Jobs.Add(job);
    }

    public void Save(string outputRoot)
    {
        Directory.CreateDirectory(outputRoot);
        Jobs.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        Sources.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        var path = Path.Combine(outputRoot, FileName);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this, Options));
        File.Move(path + ".tmp", path, overwrite: true);
        File.Delete(Path.Combine(outputRoot, JournalName));
    }

    /// <summary>
    /// Appends one finished job to the journal; safe to call from several threads through one writer.
    /// </summary>
    public sealed class Journal : IDisposable
    {
        readonly StreamWriter writer;
        readonly object gate = new();

        public Journal(string outputRoot)
        {
            Directory.CreateDirectory(outputRoot);
            writer = new StreamWriter(new FileStream(Path.Combine(outputRoot, JournalName), FileMode.Append, FileAccess.Write, FileShare.Read));
        }

        public void Append(JobRecord job)
        {
            var line = JsonSerializer.Serialize(job, LineOptions);
            lock (gate) { writer.WriteLine(line); writer.Flush(); }
        }

        public void Dispose() { lock (gate) writer.Dispose(); }
    }
}

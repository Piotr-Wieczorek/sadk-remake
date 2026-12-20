using System.Collections.Concurrent;
using System.Security.Cryptography;
using Sadk.Formats.Install;

namespace Sadk.Engine.Assets;

/// <summary>
/// Turns a file in one of the original's formats into the files the remake reads (docs/remake/assets.md §5.2, §6.1): the
/// pure step of a conversion job, shared by the first-start conversion and by the asset cache, which applies it to a file in
/// the original's format a mod ships (a raw <c>.tga</c>, <c>.kex</c>, <c>.dds</c> with one-bit alpha), so both get the same
/// bytes. An importer is registered by the extensions it takes (<see cref="AssetLoaders.RegisterImporter"/>,
/// <c>ModContext.AddAssetImporter</c>); its result goes on to the loader of its main file's extension.
/// <para>
/// An importer is a function of its source: the bytes, the logical path (the converter's rules go by folder and name), the
/// options its caller gives and the files and names it asks for through <see cref="ImportSource"/>. The asset cache keeps
/// its results by the content's hash, so a file is imported once however often it is loaded.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
public interface IAssetImporter
{
    /// <summary>
    /// The importer's name: the conversion kind whose jobs run it (<c>texture</c>, <c>image</c>, ...), or a mod's
    /// <c>&lt;mod id&gt;.…</c>.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// The version of its output (the conversion kind's): part of the key its results are kept by.
    /// </summary>
    int Version { get; }

    /// <summary>
    /// The extensions it takes (<c>.tga</c>, <c>.bmp</c>), lower case, with the dot.
    /// </summary>
    IReadOnlyList<string> Extensions { get; }

    /// <summary>
    /// Whether a file is in the original's form, for an extension the remake's formats share (<c>.dds</c>, <c>.wav</c>,
    /// <c>.fnt</c>, <c>.txt</c>): a file it does not apply to goes to the loader of its own extension unchanged. The
    /// conversion knows its files are the original's and does not ask.
    /// </summary>
    bool Applies(ImportSource source) => true;

    /// <summary>
    /// The files the source becomes, the asset's own first; throws <see cref="InvalidDataException"/> when the source does
    /// not read.
    /// </summary>
    ImportResult Import(ImportSource source);
}

/// <summary>
/// One file an importer made: its logical path (with the extension of its format) and its bytes.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record ImportedFile(string Path, byte[] Bytes);

/// <summary>
/// A note of an import for the conversion's report: a line under a topic, or with <see cref="Tally"/> a key whose count the
/// topic shows (<c>ConversionReport.Tally</c>).
/// </summary>
[ModApi(Since = "0.4")]
public sealed record ImportNote(string Topic, string Line, bool Tally = false);

/// <summary>
/// What an import made: its files, the asset's own first (<see cref="Main"/>), and its notes.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ImportResult
{
    public IReadOnlyList<ImportedFile> Files { get; }
    public IReadOnlyList<ImportNote> Notes { get; }

    public ImportResult(IReadOnlyList<ImportedFile> files, IReadOnlyList<ImportNote>? notes = null)
    {
        if (files.Count == 0) throw new ArgumentException("an import makes at least one file", nameof(files));
        Files = files;
        Notes = notes ?? Array.Empty<ImportNote>();
    }

    /// <summary>
    /// One file and its notes.
    /// </summary>
    public ImportResult(string path, byte[] bytes, IReadOnlyList<ImportNote>? notes = null) : this(new[] { new ImportedFile(path, bytes) }, notes) { }

    /// <summary>
    /// The asset's own file: the one the loader of its extension reads.
    /// </summary>
    public ImportedFile Main => Files[0];
}

/// <summary>
/// The file an importer works on: its logical path as spelled, its plain bytes, the caller's options, and the other files
/// and original references it may ask for. What it asks for is recorded, so a kept result is used again only while those
/// answers stay the same.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ImportSource
{
    readonly Func<string, (string Path, byte[] Bytes)?> open;
    readonly Func<BareNameIndex?> names;
    readonly List<(string Question, string? Answer)> asked = new();

    /// <summary>
    /// The logical path, as the file's layer spells it.
    /// </summary>
    public string Path { get; }

    /// <summary>
    /// The file's plain bytes.
    /// </summary>
    public byte[] Bytes { get; }

    /// <summary>
    /// What the caller knows about the file beyond its bytes (the conversion: <c>normalMap</c>, how the settings bind a
    /// texture); none for a mod's raw file.
    /// </summary>
    public IReadOnlyDictionary<string, string> Options { get; }

    /// <param name="path">the logical path as spelled</param>
    /// <param name="bytes">the plain bytes</param>
    /// <param name="open">another file by logical path, found ignoring case: its path as spelled and its bytes, or null</param>
    /// <param name="names">the original's bare-name lookup over the files the source's references resolve against</param>
    /// <param name="options">the caller's options</param>
    public ImportSource(string path, byte[] bytes, Func<string, (string Path, byte[] Bytes)?>? open = null,
                        Func<BareNameIndex?>? names = null, IReadOnlyDictionary<string, string>? options = null)
    {
        Path = path;
        Bytes = bytes;
        this.open = open ?? (_ => null);
        this.names = names ?? (() => null);
        Options = options ?? new Dictionary<string, string>();
    }

    /// <summary>
    /// The option of a name, or null.
    /// </summary>
    public string? Option(string name) => Options.TryGetValue(name, out var v) ? v : null;

    /// <summary>
    /// Another file by logical path (a font's page), found ignoring case: its path as spelled and its bytes, or null.
    /// </summary>
    public (string Path, byte[] Bytes)? Open(string logicalPath)
    {
        var found = open(logicalPath);
        lock (asked) asked.Add(("open:" + logicalPath, found is { } f ? f.Path + "|" + Hash(f.Bytes) : null));
        return found;
    }

    /// <summary>
    /// The file an original reference names by the original's bare-name rule (docs/remake/assets.md §5.4,
    /// <see cref="BareNameIndex.Resolve"/>), with the number of files of that name; null when it names none or nothing to
    /// resolve against was given.
    /// </summary>
    public string? Resolve(string request, out int candidates)
    {
        candidates = 0;
        var found = names()?.Resolve(request, out candidates);
        lock (asked) asked.Add(("name:" + request, found is null ? null : found + "|" + candidates));
        return found;
    }

    /// <summary>
    /// The questions asked and their answers, in order: what a kept result depends on beside the bytes.
    /// </summary>
    internal IReadOnlyList<(string Question, string? Answer)> Asked
    {
        get { lock (asked) return asked.ToList(); }
    }

    /// <summary>
    /// The answer a question gets now (<see cref="Asked"/>), to check a kept result against.
    /// </summary>
    internal string? AskAgain(string question)
    {
        if (question.StartsWith("open:", StringComparison.Ordinal))
            return open(question[5..]) is { } f ? f.Path + "|" + Hash(f.Bytes) : null;
        if (question.StartsWith("name:", StringComparison.Ordinal))
            return names()?.Resolve(question[5..], out int n) is { } found ? found + "|" + n : null;
        return null;
    }

    internal static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}

/// <summary>
/// The results of imports by what they were made from (<see cref="AssetCache"/>): the importer and its version, the path,
/// the options and the hash of the bytes; a kept result is handed out again while what its import asked for still gets
/// the same answers. Thread-safe.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ImportCache
{
    sealed record Kept(ImportResult Result, IReadOnlyList<(string Question, string? Answer)> Asked);

    readonly ConcurrentDictionary<string, Kept> kept = new(StringComparer.Ordinal);

    /// <summary>
    /// How many imports ran (not counting the results handed out again).
    /// </summary>
    public int Imports => imports;
    int imports;

    public int Count => kept.Count;

    /// <summary>
    /// The result of importing a source: a kept one when it was made from the same bytes, path and options and its questions
    /// still get the same answers, else a new import, kept.
    /// </summary>
    public ImportResult Import(IAssetImporter importer, ImportSource source)
    {
        var key = string.Join("\n", importer.Name, importer.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
            LogicalPath.Key(source.Path), ImportSource.Hash(source.Bytes),
            string.Join(";", source.Options.OrderBy(o => o.Key, StringComparer.Ordinal).Select(o => o.Key + "=" + o.Value)));
        if (kept.TryGetValue(key, out var k) && k.Asked.All(a => source.AskAgain(a.Question) == a.Answer)) return k.Result;
        var result = importer.Import(source);
        Interlocked.Increment(ref imports);
        kept[key] = new Kept(result, source.Asked);
        return result;
    }

    public void Clear() => kept.Clear();
}

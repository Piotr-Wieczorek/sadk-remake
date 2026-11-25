namespace Sadk.Convert;

/// <summary>
/// One unit of the conversion: one source file of one kind, or a group that belongs together (a map with its
/// companions). Jobs run in parallel and must not share state; everything they write goes through the context
/// (docs/remake/assets.md §4.2).
/// </summary>
public abstract class ConversionJob
{
    /// <summary>
    /// The job kind (<c>texture</c>, <c>model</c>, ...). Its version is part of the record: raising a kind's version in
    /// <c>JobKinds</c> converts every output of that kind again at the next start.
    /// </summary>
    public abstract string Kind { get; }

    /// <summary>
    /// The source files, relative to the installation's <c>data</c> folder as the installation spells them.
    /// </summary>
    public IReadOnlyList<string> Sources { get; }

    /// <summary>
    /// Files the job reads without converting them (a map reads the text tables for its own keys). A change to one
    /// makes the job stale like a change to a source; other jobs may claim them.
    /// </summary>
    public IReadOnlyList<string> Dependencies { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Unique per conversion; the record knows jobs by it.
    /// </summary>
    public string Name { get; }

    protected ConversionJob(string name, IReadOnlyList<string> sources)
    {
        Name = name;
        Sources = sources;
    }

    /// <summary>
    /// Work estimate used to start the big jobs first.
    /// </summary>
    public long Weight { get; set; } = 1;

    public abstract void Run(ConversionContext ctx);

    public override string ToString() => Name;
}

/// <summary>
/// Hands source files to jobs. Factories run in a fixed order; a file claimed by one is not offered to the next, so
/// the map factory takes a map's companions before the per-extension factories see them.
/// </summary>
public interface IJobFactory
{
    IEnumerable<ConversionJob> Claim(Installation install, ISet<string> unclaimed);
}

/// <summary>
/// The kinds and their versions. A version goes up whenever a kind's output changes.
/// </summary>
public static class JobKinds
{
    public static readonly IReadOnlyDictionary<string, int> Versions = new Dictionary<string, int>
    {
        ["texture"] = 3,   // 2: BC1 with alpha → BC7 (was BC3), uncompressed normal maps → BC5 where the rules allow
                           // 3: terrain-only normal maps → BC5 regardless of their stored z, BC7 chains completed with the alpha weight
        ["image"] = 1,
        ["model"] = 1,
        ["sound"] = 1,
        ["font"] = 2,   // 2: pages with the wrapped border for glyphs past the edge (BmFont.WrapBorder)
        ["text"] = 1,
        ["effect"] = 1,
        ["npc"] = 1,
        ["xml"] = 1,
        ["lua"] = 1,
        ["map"] = 3,   // 2: packages inside the converted tree (maps/<name>.sadkmap), not beside it
                       // 3: the environment, script and cutscenes found by the map's internal name, as the original finds them
        ["copy"] = 1,
        ["selfcheck"] = 1,
    };

    public static int Version(string kind) => Versions.TryGetValue(kind, out var v) ? v : 0;
}

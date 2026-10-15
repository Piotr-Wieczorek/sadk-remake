namespace Sadk.Convert;

/// One unit of the conversion: one source file of one kind, or a group that belongs together (a map with its
/// companions). Jobs run in parallel and must not share state; everything they write goes through the context
/// (docs/remake/assets.md §4.2).
public abstract class ConversionJob
{
    /// The job kind (`texture`, `model`, ...). Its version is part of the record: raising a kind's version in
    /// `JobKinds` converts every output of that kind again at the next start.
    public abstract string Kind { get; }

    /// The source files, relative to the installation's `data` folder as the installation spells them.
    public IReadOnlyList<string> Sources { get; }

    /// Files the job reads without converting them (a map reads the text tables for its own keys). A change to one
    /// makes the job stale like a change to a source; other jobs may claim them.
    public IReadOnlyList<string> Dependencies { get; init; } = Array.Empty<string>();

    /// Unique per conversion; the record knows jobs by it.
    public string Name { get; }

    protected ConversionJob(string name, IReadOnlyList<string> sources)
    {
        Name = name;
        Sources = sources;
    }

    /// Work estimate used to start the big jobs first.
    public long Weight { get; set; } = 1;

    public abstract void Run(ConversionContext ctx);

    public override string ToString() => Name;
}

/// Hands source files to jobs. Factories run in a fixed order; a file claimed by one is not offered to the next, so
/// the map factory takes a map's companions before the per-extension factories see them.
public interface IJobFactory
{
    IEnumerable<ConversionJob> Claim(Installation install, ISet<string> unclaimed);
}

/// The kinds and their versions. A version goes up whenever a kind's output changes.
public static class JobKinds
{
    public static readonly Dictionary<string, int> Versions = new()
    {
        ["texture"] = 1,
        ["image"] = 1,
        ["model"] = 1,
        ["sound"] = 1,
        ["font"] = 1,
        ["text"] = 1,
        ["effect"] = 1,
        ["xml"] = 1,
        ["lua"] = 1,
        ["map"] = 2,   // 2: packages inside the converted tree (maps/<name>.sadkmap), not beside it
        ["copy"] = 1,
        ["selfcheck"] = 1,
    };

    public static int Version(string kind) => Versions.TryGetValue(kind, out var v) ? v : 0;
}

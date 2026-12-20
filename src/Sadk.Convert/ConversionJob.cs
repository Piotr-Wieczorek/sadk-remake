namespace Sadk.Convert;

/// <summary>
/// One unit of the conversion: one source file of one kind, or a group that belongs together (a map with its
/// companions). Jobs run in parallel and must not share state; everything they write goes through the context
/// (docs/remake/assets.md §4.2).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public abstract class ConversionJob
{
    /// <summary>
    /// The job kind (<c>texture</c>, <c>model</c>, ...): the name of the <see cref="ConversionKind"/> whose factory made it.
    /// Its version is part of the record: raising a kind's version converts every output of that kind again at the next start.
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
    /// Unique per conversion; the record knows jobs by it. A mod's jobs are named after its kind (<c>mymod.presets:…</c>).
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The mod whose kind made the job (<see cref="Sadk.Engine.EngineIds.Owner"/> for the engine's): set when the conversion is
    /// planned. Its outputs go to the owner's folder (<see cref="ConversionRegistry.OwnerFolder"/>).
    /// </summary>
    public string Owner { get; internal set; } = Sadk.Engine.EngineIds.Owner;

    protected ConversionJob(string name, IReadOnlyList<string> sources)
    {
        Name = name;
        Sources = sources;
    }

    /// <summary>
    /// Work estimate used to start the big jobs first.
    /// </summary>
    public long Weight { get; set; } = 1;

    /// <summary>
    /// Converts the sources and writes the outputs through the context (<see cref="ConversionContext.Write"/>). A failure
    /// throws: the job leaves no output behind, and the report names it with the message.
    /// </summary>
    public abstract void Run(ConversionContext ctx);

    public override string ToString() => Name;
}

/// <summary>
/// Hands source files to jobs (<see cref="ConversionKind.Factory"/>). The kinds' factories run in claim order; a file claimed
/// by one is not offered to the next, so the map factory takes a map's companions before the per-extension factories see
/// them.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public interface IJobFactory
{
    /// <summary>
    /// The jobs for files of <paramref name="unclaimed"/> (logical paths as the installation spells them); planning reads only
    /// the file list, so a factory reads no file's content here. The files of the jobs it returns are taken out of the set
    /// by the caller.
    /// </summary>
    IEnumerable<ConversionJob> Claim(Installation install, ISet<string> unclaimed);
}

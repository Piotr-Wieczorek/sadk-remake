namespace Sadk.Convert.Jobs;

/// <summary>
/// Files the converted tree carries as they are: the original's ini files (<c>engine.ini</c>, <c>network.ini</c>,
/// <c>LobbySettings.ini</c>) and the lobby's <c>;</c>-separated tables (<c>lobby/config/*.txt</c>, formats-inventory.md §3.10).
/// </summary>
sealed class CopyJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(
        p => PerFileFactory.HasExtension(p, ".ini") || p.StartsWith("lobby/config/", StringComparison.OrdinalIgnoreCase) && PerFileFactory.HasExtension(p, ".txt"),
        (install, p) => new CopyJob(p) { Weight = install.Get(p)!.Size });

    CopyJob(string path) : base("copy:" + path, new[] { path }) { }

    public override string Kind => "copy";

    public override void Run(ConversionContext ctx) => ctx.Write(this, Sources[0], ctx.Read(Sources[0]));
}

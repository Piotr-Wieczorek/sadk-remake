using System.Text;
using Sadk.Formats.Effects;

namespace Sadk.Convert.Jobs;

/// <summary>
/// Particle effects (<c>scripts/effects/*.pfx</c>) as <c>.pfx.json</c>: every field of the binary file under its name
/// (assets.md §6.1). The reader is the self-check: every file must parse to its last byte (particles.md §3.1).
/// </summary>
sealed class EffectJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(
        p => PerFileFactory.HasExtension(p, ".pfx"),
        (install, p) => new EffectJob(p) { Weight = install.Get(p)!.Size });

    EffectJob(string path) : base("effect:" + path, new[] { path }) { }

    public override string Kind => "effect";

    public override void Run(ConversionContext ctx)
    {
        var pfx = PfxFile.Parse(ctx.Read(Sources[0]), applyLoadFixups: false);
        ctx.Write(this, Sources[0] + ".json", new UTF8Encoding(false).GetBytes(PfxJson.Write(pfx)));
    }
}

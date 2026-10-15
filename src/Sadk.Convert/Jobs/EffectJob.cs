namespace Sadk.Convert.Jobs;

/// [stub] Converts .pfx files.
sealed class EffectJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(
        p => PerFileFactory.HasExtension(p, ".pfx"),
        (install, p) => new EffectJob(p) { Weight = install.Get(p)!.Size });

    EffectJob(string path) : base("effect:" + path, new[] { path }) { }

    public override string Kind => "effect";

    public override void Run(ConversionContext ctx) => throw new NotImplementedException();
}

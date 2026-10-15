namespace Sadk.Convert.Jobs;

/// [stub] Converts .kex files.
sealed class ModelJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(
        p => PerFileFactory.HasExtension(p, ".kex"),
        (install, p) => new ModelJob(p) { Weight = install.Get(p)!.Size });

    ModelJob(string path) : base("model:" + path, new[] { path }) { }

    public override string Kind => "model";

    public override void Run(ConversionContext ctx) => throw new NotImplementedException();
}

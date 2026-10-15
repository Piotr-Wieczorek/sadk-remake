namespace Sadk.Convert.Jobs;

/// [stub] Converts .txt files.
sealed class TextJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(
        p => PerFileFactory.HasExtension(p, ".txt"),
        (install, p) => new TextJob(p) { Weight = install.Get(p)!.Size });

    TextJob(string path) : base("text:" + path, new[] { path }) { }

    public override string Kind => "text";

    public override void Run(ConversionContext ctx) => throw new NotImplementedException();
}

namespace Sadk.Convert.Jobs;

/// [stub] Converts .tga, .bmp files.
sealed class ImageJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(
        p => PerFileFactory.HasExtension(p, ".tga", ".bmp"),
        (install, p) => new ImageJob(p) { Weight = install.Get(p)!.Size });

    ImageJob(string path) : base("image:" + path, new[] { path }) { }

    public override string Kind => "image";

    public override void Run(ConversionContext ctx) => throw new NotImplementedException();
}

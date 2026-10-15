namespace Sadk.Convert.Jobs;

/// [stub] Converts .dds files.
sealed class TextureJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(
        p => PerFileFactory.HasExtension(p, ".dds"),
        (install, p) => new TextureJob(p) { Weight = install.Get(p)!.Size });

    TextureJob(string path) : base("texture:" + path, new[] { path }) { }

    public override string Kind => "texture";

    public override void Run(ConversionContext ctx) => throw new NotImplementedException();
}

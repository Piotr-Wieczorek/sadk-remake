namespace Sadk.Convert.Jobs;

/// [stub] A bitmap font: the .fnt with its page.
sealed class FontJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(_ => false, (_, _) => null);

    FontJob(string path) : base("font:" + path, new[] { path }) { }

    public override string Kind => "font";

    public override void Run(ConversionContext ctx) => throw new NotImplementedException();
}

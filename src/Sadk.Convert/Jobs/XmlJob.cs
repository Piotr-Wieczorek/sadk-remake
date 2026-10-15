namespace Sadk.Convert.Jobs;

/// [stub] Converts .xml files.
sealed class XmlJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(
        p => PerFileFactory.HasExtension(p, ".xml"),
        (install, p) => new XmlJob(p) { Weight = install.Get(p)!.Size });

    XmlJob(string path) : base("xml:" + path, new[] { path }) { }

    public override string Kind => "xml";

    public override void Run(ConversionContext ctx) => throw new NotImplementedException();
}

namespace Sadk.Convert.Jobs;

/// <summary>
/// Settings XML, layouts and lobby data: decrypted, otherwise unchanged (assets.md §6.1); the presentation merges
/// and patches them at start (mods.md §6.6). A file that is not well-formed is reported and copied all the same:
/// it is the original's data, and whether a reader copes is the reader's question.
/// </summary>
sealed class XmlJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(
        p => PerFileFactory.HasExtension(p, ".xml"),
        (install, p) => new XmlJob(p) { Weight = install.Get(p)!.Size });

    XmlJob(string path) : base("xml:" + path, new[] { path }) { }

    public override string Kind => "xml";

    public override void Run(ConversionContext ctx)
    {
        var bytes = ctx.Read(Sources[0]);
        try
        {
            using var reader = System.Xml.XmlReader.Create(new MemoryStream(bytes), new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Ignore });
            while (reader.Read()) { }
        }
        catch (System.Xml.XmlException e) { ctx.Report.Add("xml: not well-formed", $"{Sources[0]}: {e.Message}"); }
        ctx.Write(this, Sources[0], bytes);
    }
}

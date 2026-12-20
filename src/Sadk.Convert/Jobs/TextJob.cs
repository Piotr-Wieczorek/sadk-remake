using Sadk.Engine.Assets;

namespace Sadk.Convert.Jobs;

/// <summary>
/// The language text tables (<c>game/language/&lt;lang&gt;/*.txt</c>, formats-inventory.md §3.9) from Windows-1252 to UTF-8.
/// Nothing else changes: the original's syntax (key, TAB, value; <c>\n</c>; later wins), line ends and keys are kept, so
/// the loader applies the original's rules (assets.md §6.1, <see cref="TextTableImporter"/>).
/// </summary>
sealed class TextJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(TextTableImporter.IsTextTable, (install, p) => new TextJob(p) { Weight = install.Get(p)!.Size });

    TextJob(string path) : base("text:" + path, new[] { path }) { }

    public override string Kind => "text";

    public override void Run(ConversionContext ctx) => ctx.Import(this, BaseImporters.TextTable, Sources[0]);
}

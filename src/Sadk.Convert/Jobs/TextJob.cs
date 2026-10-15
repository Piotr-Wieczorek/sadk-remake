using System.Text;
using Sadk.Formats.Text;

namespace Sadk.Convert.Jobs;

/// <summary>
/// The language text tables (<c>game/language/&lt;lang&gt;/*.txt</c>, formats-inventory.md §3.9) from Windows-1252 to UTF-8.
/// Nothing else changes: the original's syntax (key, TAB, value; <c>\n</c>; later wins), line ends and keys are kept, so
/// the loader applies the original's rules (assets.md §6.1).
/// </summary>
sealed class TextJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(IsTextTable, (install, p) => new TextJob(p) { Weight = install.Get(p)!.Size });

    static bool IsTextTable(string path)
    {
        var parts = path.Split('/');
        return parts.Length == 4 && parts[0].Equals("game", StringComparison.OrdinalIgnoreCase)
               && parts[1].Equals("language", StringComparison.OrdinalIgnoreCase)
               && parts[3].EndsWith(".txt", StringComparison.OrdinalIgnoreCase);
    }

    TextJob(string path) : base("text:" + path, new[] { path }) { }

    public override string Kind => "text";

    public override void Run(ConversionContext ctx)
    {
        var text = Cp1252.Decode(ctx.Read(Sources[0]));
        ctx.Write(this, Sources[0], new UTF8Encoding(false).GetBytes(text));
    }
}

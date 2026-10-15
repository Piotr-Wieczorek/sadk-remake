using System.Text;
using Sadk.Formats.Fonts;
using Sadk.Formats.Text;

namespace Sadk.Convert.Jobs;

/// <summary>
/// A bitmap font (<c>game/language/&lt;lang&gt;/fonts/&lt;name&gt;.fnt</c>, formats-inventory.md §3.6) with its page. The original
/// loads the page as <c>&lt;name&gt;_00.tga</c>, lower-cased, whatever the <c>page</c> line says; the converted font names its
/// page (<c>&lt;name&gt;_00.png</c>) on a <c>page</c> line, has Unicode glyph ids, and has the original's padding arithmetic applied
/// (assets.md §6.1), so a standard BMFont reader draws it as the original does.
/// </summary>
sealed class FontJob : ConversionJob
{
    public static readonly IJobFactory Factory = new FontFactory();

    readonly string font, page;

    FontJob(string font, string page) : base("font:" + font, new[] { font, page })
    {
        this.font = font;
        this.page = page;
    }

    public override string Kind => "font";

    public override void Run(ConversionContext ctx)
    {
        var bmf = BmFont.Parse(Cp1252.Decode(ctx.Read(font)));
        var pagePng = Path.ChangeExtension(page, ".png");
        ctx.Write(this, font, new UTF8Encoding(false).GetBytes(bmf.WriteConverted(Path.GetFileName(pagePng))));
        ctx.Write(this, pagePng, Bridges.TgaToPng(ctx.Read(page)));
    }

    sealed class FontFactory : IJobFactory
    {
        public IEnumerable<ConversionJob> Claim(Installation install, ISet<string> unclaimed)
        {
            foreach (var fnt in unclaimed.Where(p => p.EndsWith(".fnt", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                var stem = fnt[..^4];
                var page = unclaimed.FirstOrDefault(p => p.Equals(stem + "_00.tga", StringComparison.OrdinalIgnoreCase));
                if (page is null) continue;   // left unclaimed: the report lists it
                yield return new FontJob(fnt, page) { Weight = install.Get(page)!.Size };
            }
        }
    }
}

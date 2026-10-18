using System.Text;
using Sadk.Formats.Fonts;
using Sadk.Formats.Images;
using Sadk.Formats.Text;

namespace Sadk.Convert.Jobs;

/// <summary>
/// A bitmap font (<c>game/language/&lt;lang&gt;/fonts/&lt;name&gt;.fnt</c>, formats-inventory.md §3.6) with its page. The original
/// loads the page as <c>&lt;name&gt;_00.tga</c>, lower-cased, whatever the <c>page</c> line says; the converted font names its
/// page (<c>&lt;name&gt;_00.png</c>) on a <c>page</c> line, has Unicode glyph ids, and has the original's padding arithmetic applied
/// (assets.md §6.1), so a standard BMFont reader draws it as the original does. Where the padding moves a glyph past the
/// page's edge, the page gets a border holding what the original's wrapping sampler reads there (<see cref="BmFont.WrapBorder"/>)
/// and the glyphs move by its width.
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
        var tga = TgaImage.Parse(ctx.Read(page));
        // glyphs the padding moves past the page's edge sample the opposite edge in the original (its font pass wraps,
        // BmFont.WrapBorder); the converted page carries that border, as wide as the farthest overhang
        int margin = bmf.PageOverhang();
        if (margin > 0 && (tga.Width != bmf.ScaleW || tga.Height != bmf.ScaleH))
        {
            // [TODO] S 004e2770: a page whose size differs from scaleW × scaleH is sampled scaled by the original (its texture
            // coordinates are divided by scaleW, scaleH); no shipped font has one, and the border is left out for it
            ctx.Report.Add("font", $"{font}: page {tga.Width} x {tga.Height} differs from scaleW {bmf.ScaleW} x scaleH {bmf.ScaleH}; edge glyphs not wrapped");
            margin = 0;
        }
        var texels = margin > 0 ? BmFont.WrapBorder(tga.Argb, tga.Width, tga.Height, margin) : tga.Argb;
        var type = tga.Greyscale ? PngColorType.Grey : tga.PixelDepth == 32 ? PngColorType.Rgba : PngColorType.Rgb;
        ctx.Write(this, font, new UTF8Encoding(false).GetBytes(bmf.WriteConverted(Path.GetFileName(pagePng), margin)));
        ctx.Write(this, pagePng, PngWriter.EncodeArgb(tga.Width + 2 * margin, tga.Height + 2 * margin, texels, type));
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

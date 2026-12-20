using Sadk.Engine.Assets;
using Sadk.Formats.Fonts;

namespace Sadk.Convert.Jobs;

/// <summary>
/// A bitmap font (<c>game/language/&lt;lang&gt;/fonts/&lt;name&gt;.fnt</c>, formats-inventory.md §3.6) with its page, through
/// <see cref="FontImporter"/>. The original
/// loads the page as <c>&lt;name&gt;_00.tga</c>, lower-cased, whatever the <c>page</c> line says; the converted font names its
/// page (<c>&lt;name&gt;_00.png</c>) on a <c>page</c> line, has Unicode glyph ids, and has the original's padding arithmetic applied
/// (assets.md §6.1), so a standard BMFont reader draws it as the original does. Where the padding moves a glyph past the
/// page's edge, the page gets a border holding what the original's wrapping sampler reads there (<see cref="BmFont.WrapBorder"/>)
/// and the glyphs move by its width.
/// </summary>
sealed class FontJob : ConversionJob
{
    public static readonly IJobFactory Factory = new FontFactory();

    readonly string font;

    FontJob(string font, string page) : base("font:" + font, new[] { font, page }) => this.font = font;

    public override string Kind => "font";

    public override void Run(ConversionContext ctx) => ctx.Import(this, BaseImporters.Font, font);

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

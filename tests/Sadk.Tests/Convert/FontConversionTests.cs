using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Sadk.Convert;
using Sadk.Formats.Fonts;
using Sadk.Formats.Images;
using Sadk.Formats.Text;
using Sadk.Tests.Images;

namespace Sadk.Tests.Convert;

/// <summary>
/// The converted bitmap fonts against the original's: every glyph's rectangle, offsets and advance as
/// <c>BitmapFontGlyph::ParseCharLine</c> S 004e28b0 computes them, and the texels a standard reader draws from the converted
/// page equal to the ones the original's font pass samples (<c>ui_shader.fx</c>, <c>RenderFont</c>: wrap addressing).
/// </summary>
public sealed class FontConversionTests
{
    // one char line of the original file, read here on its own (not through BmFont) after S 004e28b0
    sealed record OriginalGlyph(int Id, int X, int Y, int Width, int Height, int XOffset, int YOffset, int XAdvance);

    static (int[] Pad, int[] Spacing, int ScaleW, int ScaleH, List<OriginalGlyph> Glyphs) ReadOriginal(string text)
    {
        int[] pad = new int[4], spacing = new int[2];
        int scaleW = 0, scaleH = 0;
        var glyphs = new List<OriginalGlyph>();
        foreach (var line in text.Split('\n'))
        {
            var kv = Regex.Matches(line, @"(\w+)=(-?\d+(?:,-?\d+)*)").ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
            int I(string k) => int.Parse(kv[k], CultureInfo.InvariantCulture);
            int[] Ints(string k) => kv[k].Split(',').Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            if (line.StartsWith("info"))
            {
                if (kv.ContainsKey("padding")) pad = Ints("padding");
                if (kv.ContainsKey("spacing")) spacing = Ints("spacing");
            }
            else if (line.StartsWith("common")) { scaleW = I("scaleW"); scaleH = I("scaleH"); }
            else if (line.StartsWith("char ") && kv.ContainsKey("id"))
                // x − left, y − up, width + down + up, height + left + right, xoffset − left, yoffset − up, xadvance + spacing x
                glyphs.Add(new OriginalGlyph(I("id"), I("x") - pad[3], I("y") - pad[0], I("width") + pad[2] + pad[0],
                    I("height") + pad[3] + pad[1], I("xoffset") - pad[3], I("yoffset") - pad[0], I("xadvance") + spacing[0]));
        }
        return (pad, spacing, scaleW, scaleH, glyphs);
    }

    [Heavy]
    [InstallFact]
    public void EveryShippedFontDrawsTheOriginalsGlyphs()
    {
        var install = Installation.Open(InstallFactAttribute.Root!);
        var root = Path.Combine(AppContext.BaseDirectory, "font-conversion");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        try
        {
            var report = new ConversionReport();
            var jobs = Converter.Plan(install, report).Where(j => j.Kind == "font").ToList();
            var ctx = new ConversionContext(install, root, report);
            foreach (var job in jobs) job.Run(ctx);
            Assert.Equal(15, jobs.Count);
            int edgeGlyphs = 0;
            foreach (var job in jobs)
            {
                string fnt = job.Sources[0], tga = job.Sources[1];
                var original = ReadOriginal(Cp1252.Decode(install.Read(fnt)));
                var page = TgaImage.Parse(install.Read(tga));
                Assert.Equal((original.ScaleW, original.ScaleH), (page.Width, page.Height));
                var converted = BmFont.Parse(Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(root, "data", fnt))));
                var png = PngTestDecoder.Decode(File.ReadAllBytes(Path.Combine(root, "data", Path.ChangeExtension(tga, ".png"))));
                // RGBA for the 32-bit pages, RGB for the 24-bit one (title_00.tga)
                Assert.Equal(page.PixelDepth == 32 ? 6 : 2, png.ColorType);
                int channels = png.ColorType == 6 ? 4 : 3;
                int margin = (png.Width - page.Width) / 2;
                Assert.Equal((page.Width + 2 * margin, page.Height + 2 * margin), (png.Width, png.Height));
                Assert.Equal((png.Width, png.Height), (converted.ScaleW, converted.ScaleH));
                Assert.Equal(new[] { 0, 0, 0, 0 }, converted.Padding);
                Assert.Equal(new[] { 0, 0 }, converted.Spacing);

                var byId = converted.Glyphs.ToDictionary(g => g.Id);
                Assert.Equal(original.Glyphs.Count, byId.Count);
                foreach (var o in original.Glyphs)
                {
                    var c = byId[o.Id is >= 0 and <= 255 ? Cp1252.ToChar((byte)o.Id) : o.Id];
                    string at = $"{fnt} glyph {o.Id}";
                    Assert.True((o.Width, o.Height, o.XOffset, o.YOffset, o.XAdvance) == (c.Width, c.Height, c.XOffset, c.YOffset, c.XAdvance),
                        $"{at}: {c} against {o}");
                    Assert.True((o.X + margin, o.Y + margin) == (c.X, c.Y), $"{at}: at {c.X},{c.Y}, the original at {o.X},{o.Y} + {margin}");
                    if (o.Width <= 0 || o.Height <= 0) continue;
                    Assert.True(c.X >= 0 && c.Y >= 0 && c.X + c.Width <= png.Width && c.Y + c.Height <= png.Height, $"{at}: outside the page");
                    if (o.X < 0 || o.Y < 0 || o.X + o.Width > page.Width || o.Y + o.Height > page.Height) edgeGlyphs++;
                    // every texel of the rectangle: the converted page's against what the original's wrapping sampler reads
                    for (int j = 0; j < o.Height; j++)
                        for (int i = 0; i < o.Width; i++)
                        {
                            uint argb = page[((o.X + i) % page.Width + page.Width) % page.Width, ((o.Y + j) % page.Height + page.Height) % page.Height];
                            int k = ((c.Y + j) * png.Width + c.X + i) * channels;
                            var got = (channels == 4 ? png.Samples[k + 3] : (byte)255, png.Samples[k], png.Samples[k + 1], png.Samples[k + 2]);
                            Assert.True(got == ((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb), $"{at}: texel {i},{j}");
                        }
                }
            }
            // the padding moves glyphs past the page's edges in 13 of the 15 fonts (mini and title have none)
            Assert.Equal(430, edgeGlyphs);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void AGlyphPastTheEdgeSamplesTheOppositeEdge()
    {
        var f = BmFont.Parse("info face=\"T\" size=8 padding=2,2,2,2 spacing=1,1\ncommon lineHeight=8 base=6 scaleW=4 scaleH=4 pages=1\n" +
                             "char id=101 x=0 y=1 width=2 height=1 xoffset=0 yoffset=0 xadvance=3 page=0\n");
        Assert.Equal(2, f.PageOverhang());
        var page = Enumerable.Range(0, 16).Select(i => (uint)i).ToArray();   // texel (x, y) = y * 4 + x
        var bordered = BmFont.WrapBorder(page, 4, 4, 2);
        // the 8 × 8 page: row 0 is the source's row 2 (−2 wraps to 2), column 0 its column 2
        Assert.Equal(64, bordered.Length);
        Assert.Equal(page[2 * 4 + 2], bordered[0]);
        Assert.Equal(page[0], bordered[2 * 8 + 2]);
        Assert.Equal(page[1 * 4 + 1], bordered[7 * 8 + 7]);   // 7 − 2 = 5 wraps to 1
        var g = BmFont.Parse(f.WriteConverted("t.png", 2)).Glyphs.Single();
        // x 0 − 2 + 2, y 1 − 2 + 2, the rectangle 2 + 4 by 1 + 4, the offsets − 2, the advance + 1
        Assert.Equal(new BmGlyph('e', 0, 1, 6, 5, -2, -2, 4), g);
        Assert.Contains("scaleW=8 scaleH=8", f.WriteConverted("t.png", 2));
    }
}

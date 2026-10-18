using System.Globalization;
using System.Text;
using Sadk.Formats.Text;

namespace Sadk.Formats.Fonts;

public sealed record BmGlyph(int Id, int X, int Y, int Width, int Height, int XOffset, int YOffset, int XAdvance);

/// <summary>
/// An AngelCode BMFont in its text form, as the original's fonts are (formats-inventory.md §3.6): <c>info</c>,
/// <c>common</c>, <c>page</c>, <c>char</c> and <c>kerning</c> lines of <c>key=value</c> tokens.
/// </summary>
public sealed class BmFont
{
    public string Face = "";
    public int Size, LineHeight, Base, ScaleW, ScaleH;
    public bool Bold, Italic;
    public int[] Padding = new int[4];    // up, right, down, left
    public int[] Spacing = new int[2];    // x, y
    public string? PageFile;
    public List<BmGlyph> Glyphs { get; } = new();
    public List<(int First, int Second, int Amount)> Kernings { get; } = new();

    public static BmFont Parse(string text)
    {
        var f = new BmFont();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r', ' ', '\t');
            var tokens = Tokenize(line);
            if (tokens.Count == 0) continue;
            var tag = tokens[0].Key;
            var kv = tokens.Skip(1).GroupBy(t => t.Key).ToDictionary(g => g.Key, g => g.Last().Value);
            int I(string k) => kv.TryGetValue(k, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
            switch (tag)
            {
                case "info":
                    f.Face = kv.GetValueOrDefault("face", "");
                    f.Size = I("size"); f.Bold = I("bold") != 0; f.Italic = I("italic") != 0;
                    if (kv.TryGetValue("padding", out var pad)) f.Padding = Ints(pad, 4);
                    if (kv.TryGetValue("spacing", out var sp)) f.Spacing = Ints(sp, 2);
                    break;
                case "common":
                    f.LineHeight = I("lineHeight"); f.Base = I("base"); f.ScaleW = I("scaleW"); f.ScaleH = I("scaleH");
                    break;
                case "page":
                    f.PageFile = kv.GetValueOrDefault("file");
                    break;
                case "char":
                    f.Glyphs.Add(new BmGlyph(I("id"), I("x"), I("y"), I("width"), I("height"), I("xoffset"), I("yoffset"), I("xadvance")));
                    break;
                case "kerning":
                    f.Kernings.Add((I("first"), I("second"), I("amount")));
                    break;
            }
        }
        if (f.Glyphs.Count == 0) throw new InvalidDataException("font without a char line");   // the original fails too
        return f;
    }

    /// <summary>
    /// The glyphs as the original computes them from the file (<c>ParseCharLine</c> S 004e28b0), padding and spacing
    /// applied the original's way, so that a font written with these glyphs and zero padding draws the same: the
    /// rectangle grows by the padding on every side (the width by down + up, the height by left + right, as coded; the
    /// shipped paddings are equal on all sides), the offsets move by it, and <c>BuildGlyphQuads</c> S 004e2c60 draws that
    /// whole rectangle (formats-inventory.md §3.6, ui-toolkit.md §3.1). [known] <c>ParseCharLine</c> S 004e28b0 (called by
    /// <c>LoadFromFnt</c> S 004e3860) pads again as here: <c>Subline_Garamond.fnt</c> (padding 2,2,2,2, spacing 1,1) has
    /// <c>n</c> at x 126 y 155 w 12 h 12 xoffset −2 yoffset 4 xadvance 7, in memory x 124 y 153 w 16 h 16 xoffset −4 yoffset 2
    /// xadvance 8; so these glyphs equal the original's in-memory ones.
    /// </summary>
    public IEnumerable<BmGlyph> EffectiveGlyphs() => Glyphs.Select(g => new BmGlyph(g.Id,
        g.X - Padding[3], g.Y - Padding[0], g.Width + Padding[2] + Padding[0], g.Height + Padding[3] + Padding[1],
        g.XOffset - Padding[3], g.YOffset - Padding[0], g.XAdvance + Spacing[0]));

    /// <summary>
    /// How far the glyph rectangles of <see cref="EffectiveGlyphs"/> reach past the edges of the page
    /// (<c>scaleW</c> × <c>scaleH</c>, the size the original's texture coordinates are divided by, <c>ParseCommonLine</c>
    /// S 004e2770), in texels; 0 when every one lies inside. The padding moves a glyph at the page's edge partly outside
    /// it: in the shipped fonts by up to their padding, e.g. <c>Subline_Garamond</c>'s <c>e</c> at x 0 starts at x −2.
    /// </summary>
    public int PageOverhang()
    {
        int m = 0;
        foreach (var g in EffectiveGlyphs())
        {
            if (g.Width <= 0 || g.Height <= 0) continue;
            m = Math.Max(m, Math.Max(Math.Max(-g.X, -g.Y), Math.Max(g.X + g.Width - ScaleW, g.Y + g.Height - ScaleH)));
        }
        return m;
    }

    /// <summary>
    /// The page with a border of <paramref name="margin"/> texels on every side holding what the original samples
    /// there: its font pass addresses the page with <c>Wrap</c> (<c>gfx/fx_20/ui_shader.fx</c>, pass <c>RenderFont</c>:
    /// <c>addressU[0] = Wrap</c>, <c>addressV[0] = Wrap</c>, linear filtering; drawn by <c>UIRenderer::DrawGlyphQuads</c>
    /// S 004e1350), so a glyph rectangle reaching past an edge continues on the opposite side. A reader that clamps
    /// (Godot's <c>draw_rect_region</c> repeats the edge texels) draws such glyphs as the original does from the bordered
    /// page with the coordinates moved by the margin (<see cref="WriteConverted"/>); with the plain page it draws the edge
    /// texels where the original draws the transparent ones of the opposite edge.
    /// </summary>
    /// <param name="page">the page's texels, row 0 the top row (<c>TgaImage.Argb</c>)</param>
    /// <param name="width">its width</param>
    /// <param name="height">its height</param>
    /// <param name="margin">the border (<see cref="PageOverhang"/>)</param>
    public static uint[] WrapBorder(ReadOnlySpan<uint> page, int width, int height, int margin)
    {
        int w = width + 2 * margin, h = height + 2 * margin;
        var r = new uint[w * h];
        for (int y = 0; y < h; y++)
        {
            int sy = ((y - margin) % height + height) % height;
            for (int x = 0; x < w; x++)
                r[y * w + x] = page[sy * width + ((x - margin) % width + width) % width];
        }
        return r;
    }

    /// <summary>
    /// The converted form (assets.md §6.1): glyph ids from Windows-1252 bytes to Unicode code points, the
    /// original's glyph arithmetic applied (padding and spacing then 0), one <c>page</c> line naming the given file.
    /// With a <paramref name="pageMargin"/> the page is the one <see cref="WrapBorder"/> made: every glyph rectangle moves
    /// by the margin and the page's size grows by twice it.
    /// </summary>
    public string WriteConverted(string pageFile, int pageMargin = 0)
    {
        var w = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        w.Append(inv, $"info face=\"{Face}\" size={Size} bold={(Bold ? 1 : 0)} italic={(Italic ? 1 : 0)} charset=\"\" unicode=1 stretchH=100 smooth=1 aa=1 padding=0,0,0,0 spacing=0,0\n");
        w.Append(inv, $"common lineHeight={LineHeight} base={Base} scaleW={ScaleW + 2 * pageMargin} scaleH={ScaleH + 2 * pageMargin} pages=1 packed=0\n");
        w.Append(inv, $"page id=0 file=\"{pageFile}\"\n");
        var glyphs = EffectiveGlyphs().Select(g => g with { Id = Unicode(g.Id), X = g.X + pageMargin, Y = g.Y + pageMargin })
            .OrderBy(g => g.Id).ToList();
        w.Append(inv, $"chars count={glyphs.Count}\n");
        foreach (var g in glyphs)
            w.Append(inv, $"char id={g.Id} x={g.X} y={g.Y} width={g.Width} height={g.Height} xoffset={g.XOffset} yoffset={g.YOffset} xadvance={g.XAdvance} page=0 chnl=15\n");
        if (Kernings.Count > 0)
        {
            w.Append(inv, $"kernings count={Kernings.Count}\n");
            foreach (var (a, b, n) in Kernings) w.Append(inv, $"kerning first={Unicode(a)} second={Unicode(b)} amount={n}\n");
        }
        return w.ToString();
    }

    static int Unicode(int id) => id is >= 0 and <= 255 ? Cp1252.ToChar((byte)id) : id;

    static int[] Ints(string v, int n)
    {
        var parts = v.Split(',');
        var r = new int[n];
        for (int i = 0; i < n && i < parts.Length; i++) int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out r[i]);
        return r;
    }

    /// <summary>
    /// <c>tag key=value key="quoted value" ...</c>; the tag has no value.
    /// </summary>
    static List<(string Key, string Value)> Tokenize(string line)
    {
        var r = new List<(string, string)>();
        int i = 0;
        while (i < line.Length)
        {
            while (i < line.Length && line[i] is ' ' or '\t') i++;
            int start = i;
            while (i < line.Length && line[i] is not ' ' and not '\t' and not '=') i++;
            if (i == start) break;
            var key = line[start..i];
            if (i < line.Length && line[i] == '=')
            {
                i++;
                string value;
                if (i < line.Length && line[i] == '"')
                {
                    int end = line.IndexOf('"', i + 1);
                    if (end < 0) end = line.Length;
                    value = line[(i + 1)..end];
                    i = Math.Min(end + 1, line.Length);
                }
                else
                {
                    int vs = i;
                    while (i < line.Length && line[i] is not ' ' and not '\t') i++;
                    value = line[vs..i];
                }
                r.Add((key, value));
            }
            else r.Add((key, ""));
        }
        return r;
    }
}

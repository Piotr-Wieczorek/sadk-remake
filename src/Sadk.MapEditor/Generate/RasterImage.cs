using System.Buffers.Binary;
using System.IO.Compression;
using Sadk.Engine;

namespace Core.MapEditor.Generate;

/// <summary>
/// A picture the Generate menu reads (docs/remake/map-editor.md §3.2, the Infomap of §3.11 references): its pixels as four channels
/// of 16 bits (an 8-bit value <c>v</c> stored as <c>v · 257</c>, so it comes back exactly), red, green, blue, alpha, row by row from
/// the top, and the bits per channel the file had. Godot-free; a PNG is read by <see cref="PngDecoder"/> (8 and 16 bits), other
/// files by the editor through Godot's <c>Image</c>.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class RasterImage
{
    readonly ushort[] samples;

    /// <param name="width">pixels per row</param>
    /// <param name="height">rows</param>
    /// <param name="samples">red, green, blue, alpha per pixel, 16 bits each, row by row from the top</param>
    /// <param name="bitDepth">the bits per channel of the source (8 or 16)</param>
    public RasterImage(int width, int height, ushort[] samples, int bitDepth)
    {
        if (width < 1 || height < 1) throw new ArgumentException("an image needs at least one pixel");
        if (samples.Length != width * height * 4) throw new ArgumentException("four samples per pixel");
        Width = width;
        Height = height;
        this.samples = samples;
        BitDepth = bitDepth;
    }

    public int Width { get; }
    public int Height { get; }

    /// <summary>
    /// The bits per channel of the file the image was read from (8 or 16; less for low-depth PNGs, scaled up).
    /// </summary>
    public int BitDepth { get; }

    /// <summary>
    /// An image from 8-bit RGBA bytes (four per pixel, row by row).
    /// </summary>
    public static RasterImage FromRgba8(int width, int height, ReadOnlySpan<byte> rgba)
    {
        var s = new ushort[width * height * 4];
        for (int i = 0; i < s.Length; i++) s[i] = (ushort)(rgba[i] * 257);
        return new RasterImage(width, height, s, 8);
    }

    /// <summary>
    /// The four channels of a pixel, each 0 … 65535.
    /// </summary>
    public (ushort R, ushort G, ushort B, ushort A) Pixel(int x, int y)
    {
        int i = (y * Width + x) * 4;
        return (samples[i], samples[i + 1], samples[i + 2], samples[i + 3]);
    }

    /// <summary>
    /// A pixel as the original's locked <c>D3DFMT_A8R8G8B8</c> surface holds it, a 32-bit word <c>0xAARRGGBB</c> of the channels'
    /// high bytes (what the Infomap reads, S 006033d0, S 00603d60).
    /// </summary>
    public uint Argb(int x, int y)
    {
        var (r, g, b, a) = Pixel(x, y);
        return (uint)(a >> 8) << 24 | (uint)(r >> 8) << 16 | (uint)(g >> 8) << 8 | (uint)(b >> 8);
    }

    /// <summary>
    /// A pixel's gray value 0 … 1: a colour pixel by its luminance (Rec. 709's weights on the stored values, the remake's design
    /// value), a gray one as it is; alpha ignored.
    /// </summary>
    public double Gray(int x, int y)
    {
        var (r, g, b, _) = Pixel(x, y);
        if (r == g && g == b) return r / 65535.0;
        return (0.2126 * r + 0.7152 * g + 0.0722 * b) / 65535.0;
    }

    /// <summary>
    /// The gray value at a point between pixels (<paramref name="x"/>, <paramref name="y"/> in pixels, 0 the first pixel's centre),
    /// bilinear over the four pixels around it, clamped at the border.
    /// </summary>
    public double GrayAt(double x, double y)
    {
        x = Math.Clamp(x, 0, Width - 1);
        y = Math.Clamp(y, 0, Height - 1);
        int x0 = (int)x, y0 = (int)y;
        int x1 = Math.Min(x0 + 1, Width - 1), y1 = Math.Min(y0 + 1, Height - 1);
        double fx = x - x0, fy = y - y0;
        double top = Gray(x0, y0) * (1 - fx) + Gray(x1, y0) * fx;
        double bottom = Gray(x0, y1) * (1 - fx) + Gray(x1, y1) * fx;
        return top * (1 - fy) + bottom * fy;
    }

    /// <summary>
    /// The image scaled to fit <paramref name="side"/> × <paramref name="side"/> (nearest pixel), as 8-bit RGBA bytes with its size:
    /// a dialog's small picture.
    /// </summary>
    public (int Width, int Height, byte[] Rgba) Thumbnail(int side)
    {
        float scale = Math.Min(1f, side / (float)Math.Max(Width, Height));
        int w = Math.Max(1, (int)(Width * scale)), h = Math.Max(1, (int)(Height * scale));
        var bytes = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var (r, g, b, a) = Pixel(Math.Min(Width - 1, (int)(x / scale)), Math.Min(Height - 1, (int)(y / scale)));
                int i = (y * w + x) * 4;
                bytes[i] = (byte)(r >> 8);
                bytes[i + 1] = (byte)(g >> 8);
                bytes[i + 2] = (byte)(b >> 8);
                bytes[i + 3] = (byte)(a >> 8);
            }
        return (w, h, bytes);
    }
}

/// <summary>
/// A PNG reader for the Generate menu's pictures (ISO/IEC 15948): every colour type (gray, RGB, palette, gray with alpha, RGBA),
/// every bit depth (1, 2, 4, 8, 16), the five row filters, Adam7 interlacing and the <c>tRNS</c> transparency; the other ancillary
/// chunks are skipped and the CRCs not checked. It keeps 16-bit samples, which Godot's own PNG loader reduces to 8 bits, so a 16-bit
/// heightmap gives smooth slopes (map-editor.md §3.2). Godot-free.
/// </summary>
[ModApi(Since = "0.3")]
public static class PngDecoder
{
    static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];

    /// <summary>
    /// Whether the bytes start with the PNG signature.
    /// </summary>
    public static bool IsPng(ReadOnlySpan<byte> data) => data.Length >= 8 && data[..8].SequenceEqual(Signature);

    /// <summary>
    /// Reads a PNG file's pixels; <see cref="InvalidDataException"/> when the data is not a PNG it understands.
    /// </summary>
    public static RasterImage Decode(ReadOnlySpan<byte> data)
    {
        if (!IsPng(data)) throw new InvalidDataException("not a PNG file");
        int width = 0, height = 0, depth = 0, type = -1, interlace = 0;
        byte[]? palette = null, alphaTable = null;
        ushort[]? key = null;
        using var idat = new MemoryStream();
        int at = 8;
        while (at + 8 <= data.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(data[at..]);
            var name = System.Text.Encoding.ASCII.GetString(data.Slice(at + 4, 4));
            if (length < 0 || at + 12 + length > data.Length) throw new InvalidDataException($"PNG chunk {name} runs past the end");
            var body = data.Slice(at + 8, length);
            switch (name)
            {
                case "IHDR":
                    width = BinaryPrimitives.ReadInt32BigEndian(body);
                    height = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                    depth = body[8];
                    type = body[9];
                    interlace = body[12];
                    break;
                case "PLTE":
                    palette = body.ToArray();
                    break;
                case "tRNS":
                    if (type == 3) alphaTable = body.ToArray();
                    else if (type == 0 && length >= 2) key = [BinaryPrimitives.ReadUInt16BigEndian(body)];
                    else if (type == 2 && length >= 6)
                        key = [BinaryPrimitives.ReadUInt16BigEndian(body), BinaryPrimitives.ReadUInt16BigEndian(body[2..]), BinaryPrimitives.ReadUInt16BigEndian(body[4..])];
                    break;
                case "IDAT":
                    idat.Write(body);
                    break;
            }
            at += 12 + length;
            if (name == "IEND") break;
        }
        if (width < 1 || height < 1) throw new InvalidDataException("PNG without a valid IHDR");
        int channels = type switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new InvalidDataException($"PNG colour type {type}") };
        if (depth is not (1 or 2 or 4 or 8 or 16) || (type is 2 or 4 or 6 && depth < 8) || (type == 3 && depth == 16))
            throw new InvalidDataException($"PNG colour type {type} with {depth} bits");
        if (type == 3 && palette is null) throw new InvalidDataException("PNG palette image without PLTE");
        byte[] raw;
        idat.Position = 0;
        using (var z = new ZLibStream(idat, CompressionMode.Decompress))
        using (var o = new MemoryStream())
        {
            z.CopyTo(o);
            raw = o.ToArray();
        }
        var samples = new ushort[width * height * 4];
        int bitsPerPixel = channels * depth;
        int bpp = Math.Max(1, bitsPerPixel / 8);
        int pos = 0;
        void Pass(int x0, int y0, int dx, int dy)
        {
            int pw = (width - x0 + dx - 1) / dx, ph = (height - y0 + dy - 1) / dy;
            if (pw <= 0 || ph <= 0) return;
            int stride = (pw * bitsPerPixel + 7) / 8;
            var previous = new byte[stride];
            var row = new byte[stride];
            for (int r = 0; r < ph; r++)
            {
                if (pos + 1 + stride > raw.Length) throw new InvalidDataException("PNG image data ends early");
                int filter = raw[pos];
                Array.Copy(raw, pos + 1, row, 0, stride);
                pos += 1 + stride;
                Unfilter(filter, row, previous, bpp);
                for (int c = 0; c < pw; c++) Put(samples, (y0 + r * dy) * width + x0 + c * dx, row, c, type, depth, channels, palette, alphaTable, key);
                (previous, row) = (row, previous);
            }
        }
        if (interlace == 1)
        {
            Pass(0, 0, 8, 8);
            Pass(4, 0, 8, 8);
            Pass(0, 4, 4, 8);
            Pass(2, 0, 4, 4);
            Pass(0, 2, 2, 4);
            Pass(1, 0, 2, 2);
            Pass(0, 1, 1, 2);
        }
        else Pass(0, 0, 1, 1);
        return new RasterImage(width, height, samples, type == 3 ? 8 : depth);
    }

    static void Unfilter(int filter, byte[] row, byte[] previous, int bpp)
    {
        for (int i = 0; i < row.Length; i++)
        {
            int a = i >= bpp ? row[i - bpp] : 0, b = previous[i], c = i >= bpp ? previous[i - bpp] : 0;
            row[i] = filter switch
            {
                0 => row[i],
                1 => (byte)(row[i] + a),
                2 => (byte)(row[i] + b),
                3 => (byte)(row[i] + (a + b) / 2),
                4 => (byte)(row[i] + Paeth(a, b, c)),
                _ => throw new InvalidDataException($"PNG row filter {filter}"),
            };
        }
    }

    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    // sample s (0-based) of a row at a depth, as an unsigned value of `depth` bits
    static int Sample(byte[] row, int s, int depth) => depth switch
    {
        16 => row[2 * s] << 8 | row[2 * s + 1],
        8 => row[s],
        _ => row[s * depth / 8] >> (8 - depth - s * depth % 8) & ((1 << depth) - 1),
    };

    // a value of `depth` bits scaled to 16 bits (1 bit: 0 or 65535; 8 bits: v · 257)
    static ushort Scale(int v, int depth) => (ushort)(depth == 16 ? v : v * 65535 / ((1 << depth) - 1));

    static void Put(ushort[] samples, int pixel, byte[] row, int c, int type, int depth, int channels, byte[]? palette, byte[]? alphaTable,
        ushort[]? key)
    {
        int o = pixel * 4;
        switch (type)
        {
            case 0:
            {
                int v = Sample(row, c, depth);
                ushort g = Scale(v, depth);
                samples[o] = samples[o + 1] = samples[o + 2] = g;
                samples[o + 3] = key is { Length: 1 } && key[0] == v ? (ushort)0 : ushort.MaxValue;
                break;
            }
            case 2:
            {
                int r = Sample(row, c * 3, depth), g = Sample(row, c * 3 + 1, depth), b = Sample(row, c * 3 + 2, depth);
                samples[o] = Scale(r, depth);
                samples[o + 1] = Scale(g, depth);
                samples[o + 2] = Scale(b, depth);
                samples[o + 3] = key is { Length: 3 } && key[0] == r && key[1] == g && key[2] == b ? (ushort)0 : ushort.MaxValue;
                break;
            }
            case 3:
            {
                int i = Sample(row, c, depth);
                if (3 * i + 2 >= palette!.Length) throw new InvalidDataException($"PNG palette index {i} past the palette");
                samples[o] = (ushort)(palette[3 * i] * 257);
                samples[o + 1] = (ushort)(palette[3 * i + 1] * 257);
                samples[o + 2] = (ushort)(palette[3 * i + 2] * 257);
                samples[o + 3] = (ushort)((alphaTable is not null && i < alphaTable.Length ? alphaTable[i] : 255) * 257);
                break;
            }
            default:
            {
                for (int k = 0; k < channels; k++)
                {
                    ushort v = Scale(Sample(row, c * channels + k, depth), depth);
                    if (type == 4) { if (k == 0) samples[o] = samples[o + 1] = samples[o + 2] = v; else samples[o + 3] = v; }
                    else samples[o + k] = v;
                }
                break;
            }
        }
    }
}

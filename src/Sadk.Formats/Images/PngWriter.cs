using System.Buffers.Binary;
using System.IO.Compression;
using Sadk.Formats.Container;

namespace Sadk.Formats.Images;

/// <summary>
/// PNG colour types the converter writes: 8 bits per sample, no palette.
/// </summary>
public enum PngColorType : byte
{
    Grey = 0,
    Rgb = 2,
    Rgba = 6,
}

/// <summary>
/// A deterministic PNG encoder for the converted pictures (docs/remake/assets.md §6.1: <c>.tga</c>, <c>.bmp</c> → <c>.png</c>):
/// IHDR, IDAT and IEND only (no gamma, time or text chunks), 8-bit samples, no interlace. Each row takes the filter
/// whose output has the smallest sum of absolute values as signed bytes (None, Sub, Up, Average, Paeth; the lower
/// type on a tie), the zlib stream is <c>ZLibStream</c> at <c>CompressionLevel.Optimal</c>, IDAT chunks hold 256 KiB each.
/// The same pixels give the same bytes on the same runtime.
/// </summary>
public static class PngWriter
{
    static readonly byte[] Signature = { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0d, 0x0a, 0x1a, 0x0a };
    const int IdatChunk = 256 * 1024;

    public static int Channels(PngColorType type) => type switch
    {
        PngColorType.Grey => 1,
        PngColorType.Rgb => 3,
        PngColorType.Rgba => 4,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    /// <summary>
    /// <c>samples</c> holds the rows top to bottom in the colour type's layout (<c>Channels(type)</c> bytes per pixel).
    /// </summary>
    public static byte[] Encode(int width, int height, PngColorType type, ReadOnlySpan<byte> samples)
    {
        if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width), $"{width} x {height}");
        int bpp = Channels(type), stride = width * bpp;
        if (samples.Length != stride * height) throw new ArgumentException($"{samples.Length} bytes for {width} x {height} x {bpp}", nameof(samples));

        var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
        {
            var cand = new byte[5][];
            for (int f = 0; f < 5; f++) cand[f] = new byte[stride + 1];
            for (int y = 0; y < height; y++)
            {
                var row = samples.Slice(y * stride, stride);
                var prev = y > 0 ? samples.Slice((y - 1) * stride, stride) : ReadOnlySpan<byte>.Empty;
                int best = 0;
                long bestSum = long.MaxValue;
                for (int f = 0; f < 5; f++)
                {
                    var c = cand[f];
                    c[0] = (byte)f;
                    long sum = 0;
                    for (int i = 0; i < stride; i++)
                    {
                        int a = i >= bpp ? row[i - bpp] : 0, b = y > 0 ? prev[i] : 0, cc = i >= bpp && y > 0 ? prev[i - bpp] : 0;
                        int pred = f switch { 0 => 0, 1 => a, 2 => b, 3 => (a + b) >> 1, _ => Paeth(a, b, cc) };
                        byte v = (byte)(row[i] - pred);
                        c[i + 1] = v;
                        sum += Math.Abs((int)(sbyte)v);
                    }
                    if (sum < bestSum) { bestSum = sum; best = f; }
                }
                z.Write(cand[best]);
            }
        }

        var data = raw.ToArray();
        var o = new MemoryStream(data.Length + 64);
        o.Write(Signature);
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr, (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr[4..], (uint)height);
        ihdr[8] = 8;
        ihdr[9] = (byte)type;
        ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
        Chunk(o, "IHDR", ihdr);
        for (int at = 0; at < data.Length; at += IdatChunk)
            Chunk(o, "IDAT", data.AsSpan(at, Math.Min(IdatChunk, data.Length - at)));
        Chunk(o, "IEND", ReadOnlySpan<byte>.Empty);
        return o.ToArray();
    }

    /// <summary>
    /// From RGBA texels: grey takes the red channel, RGB drops alpha.
    /// </summary>
    public static byte[] Encode(RgbaImage img, PngColorType type)
    {
        int n = img.Width * img.Height, bpp = Channels(type);
        if (type == PngColorType.Rgba) return Encode(img.Width, img.Height, type, img.Pixels);
        var s = new byte[n * bpp];
        var p = img.Pixels;
        for (int i = 0; i < n; i++)
            for (int k = 0; k < bpp; k++) s[i * bpp + k] = p[i * 4 + k];
        return Encode(img.Width, img.Height, type, s);
    }

    /// <summary>
    /// From 32-bit ARGB values (<c>TgaImage.Argb</c>, <c>BmpImage.Argb</c>), row 0 = top.
    /// </summary>
    public static byte[] EncodeArgb(int width, int height, ReadOnlySpan<uint> argb, PngColorType type) =>
        Encode(RgbaImage.FromArgb(width, height, argb), type);

    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    static void Chunk(Stream o, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> head = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(head, (uint)data.Length);
        for (int i = 0; i < 4; i++) head[4 + i] = (byte)type[i];
        o.Write(head);
        o.Write(data);
        var crcInput = new byte[4 + data.Length];
        head[4..].CopyTo(crcInput);
        data.CopyTo(crcInput.AsSpan(4));
        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32.Compute(crcInput));
        o.Write(crc);
    }
}

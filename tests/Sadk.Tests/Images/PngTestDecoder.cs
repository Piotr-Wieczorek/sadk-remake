using System.Buffers.Binary;
using System.IO.Compression;
using Sadk.Formats.Container;

namespace Sadk.Tests.Images;

/// <summary>
/// A minimal PNG reader for the tests: 8-bit grey, RGB and RGBA, no interlace; checks every chunk CRC, inflates the
/// joined IDAT data and undoes the five row filters.
/// </summary>
static class PngTestDecoder
{
    public sealed record Png(int Width, int Height, int ColorType, byte[] Samples, List<string> Chunks);

    public static Png Decode(byte[] png)
    {
        byte[] sig = { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a };
        Assert.True(png.AsSpan(0, 8).SequenceEqual(sig), "PNG signature");
        int at = 8, w = 0, h = 0, type = -1;
        var idat = new MemoryStream();
        var chunks = new List<string>();
        while (at < png.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            string name = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
            var body = png.AsSpan(at + 8, len);
            uint crc = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at + 8 + len));
            Assert.Equal(Crc32.Compute(png.AsSpan(at + 4, len + 4)), crc);
            chunks.Add(name);
            if (name == "IHDR")
            {
                w = BinaryPrimitives.ReadInt32BigEndian(body);
                h = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                Assert.Equal(8, body[8]);
                type = body[9];
                Assert.Equal(0, body[12]);
            }
            else if (name == "IDAT") idat.Write(body);
            at += 12 + len;
        }
        int bpp = type switch { 0 => 1, 2 => 3, 6 => 4, _ => throw new InvalidDataException($"colour type {type}") };
        idat.Position = 0;
        var raw = new MemoryStream();
        using (var z = new ZLibStream(idat, CompressionMode.Decompress)) z.CopyTo(raw);
        var f = raw.ToArray();
        int stride = w * bpp;
        Assert.Equal((stride + 1) * h, f.Length);
        var o = new byte[stride * h];
        for (int y = 0; y < h; y++)
        {
            int filter = f[y * (stride + 1)];
            for (int i = 0; i < stride; i++)
            {
                int x = f[y * (stride + 1) + 1 + i];
                int a = i >= bpp ? o[y * stride + i - bpp] : 0, b = y > 0 ? o[(y - 1) * stride + i] : 0;
                int c = i >= bpp && y > 0 ? o[(y - 1) * stride + i - bpp] : 0;
                int pred = filter switch
                {
                    0 => 0, 1 => a, 2 => b, 3 => (a + b) >> 1,
                    4 => Paeth(a, b, c),
                    _ => throw new InvalidDataException($"filter {filter}"),
                };
                o[y * stride + i] = (byte)(x + pred);
            }
        }
        return new Png(w, h, type, o, chunks);
    }

    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}

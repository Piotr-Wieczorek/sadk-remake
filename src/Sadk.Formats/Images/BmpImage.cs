using System.Buffers.Binary;

namespace Sadk.Formats.Images;

/// <summary>
/// A Windows bitmap as 32-bit ARGB, row 0 = the top row as displayed: uncompressed (BI_RGB) 24 or 32 bits per pixel,
/// bottom-up (positive height) or top-down (negative height), rows padded to 4 bytes. That covers the installation's
/// map previews (128 x 128, 32-bit), the lobby's <c>Tree01color.BMP</c> / <c>Tree01normal.BMP</c> (1024 x 1024, 24-bit) and
/// the BMP inside <c>animals/pig.dds</c> (formats-inventory.md §3.13). BI_RGB's fourth byte is unused: alpha is 255.
/// </summary>
public sealed class BmpImage
{
    public int Width, Height, BitsPerPixel;
    public uint[] Argb = Array.Empty<uint>();

    public uint this[int x, int y] => Argb[y * Width + x];

    public static bool IsBmp(ReadOnlySpan<byte> d) => d.Length >= 2 && d[0] == (byte)'B' && d[1] == (byte)'M';

    public static BmpImage Parse(ReadOnlySpan<byte> d)
    {
        if (d.Length < 54 || !IsBmp(d)) throw new InvalidDataException("not a BMP file");
        int offset = BinaryPrimitives.ReadInt32LittleEndian(d[10..]);
        int headerSize = BinaryPrimitives.ReadInt32LittleEndian(d[14..]);
        if (headerSize < 40) throw new NotSupportedException($"BMP header of {headerSize} bytes");
        int w = BinaryPrimitives.ReadInt32LittleEndian(d[18..]), h = BinaryPrimitives.ReadInt32LittleEndian(d[22..]);
        int bpp = BinaryPrimitives.ReadUInt16LittleEndian(d[28..]);
        uint compression = BinaryPrimitives.ReadUInt32LittleEndian(d[30..]);
        if (compression != 0) throw new NotSupportedException($"BMP compression {compression}");
        if (bpp != 24 && bpp != 32) throw new NotSupportedException($"BMP with {bpp} bits per pixel");
        bool topDown = h < 0;
        h = Math.Abs(h);
        if (w < 1 || h < 1) throw new InvalidDataException($"BMP size {w} x {h}");
        int bytes = bpp / 8, stride = (w * bytes + 3) & ~3;
        if (offset < 0 || offset + (long)stride * (h - 1) + w * bytes > d.Length) throw new InvalidDataException("BMP truncated");
        var img = new BmpImage { Width = w, Height = h, BitsPerPixel = bpp, Argb = new uint[w * h] };
        for (int y = 0; y < h; y++)
        {
            var row = d.Slice(offset + (topDown ? y : h - 1 - y) * stride);
            for (int x = 0; x < w; x++)
            {
                int at = x * bytes;
                img.Argb[y * w + x] = 0xff000000u | (uint)row[at + 2] << 16 | (uint)row[at + 1] << 8 | row[at];
            }
        }
        return img;
    }
}

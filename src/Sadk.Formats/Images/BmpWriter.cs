using System.Buffers.Binary;

namespace Sadk.Formats.Images;

/// <summary>
/// Writes a map's preview <c>&lt;name&gt;.bmp</c> in the form every shipped preview has (measured on the 31 previews of the
/// reference installation, frontend-screens.md §3.4, §5): a 54-byte header (<c>BITMAPFILEHEADER</c> + <c>BITMAPINFOHEADER</c>),
/// 32 bits per pixel uncompressed (<c>BI_RGB</c>), bottom-up (positive height), <c>biSizeImage</c> 0, 2834 pixels per metre
/// (72 dpi) both ways, the pixels as B, G, R and a fourth byte 0, then two bytes 0 at the end, which <c>bfSize</c> counts
/// (65,592 bytes at 128 × 128). <see cref="BmpImage.Parse"/> reads it back.
/// </summary>
public static class BmpWriter
{
    /// <summary>
    /// The resolution the shipped previews record, in pixels per metre.
    /// </summary>
    public const int PixelsPerMetre = 2834;

    /// <summary>
    /// The bytes of a preview from RGBA pixels (row 0 = the top row as displayed, 4 bytes a pixel; alpha is dropped).
    /// </summary>
    public static byte[] WritePreview(int width, int height, ReadOnlySpan<byte> rgba)
    {
        if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width), $"{width} x {height}");
        if (rgba.Length != width * height * 4) throw new ArgumentException($"{rgba.Length} bytes for {width} x {height}", nameof(rgba));
        const int header = 54, trailer = 2;
        int pixels = width * height * 4;
        var b = new byte[header + pixels + trailer];
        b[0] = (byte)'B';
        b[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(2), b.Length);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(10), header);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(18), width);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(22), height);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(26), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(28), 32);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(38), PixelsPerMetre);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(42), PixelsPerMetre);
        for (int y = 0; y < height; y++)
        {
            int row = header + (height - 1 - y) * width * 4;
            for (int x = 0; x < width; x++)
            {
                int from = (y * width + x) * 4, to = row + x * 4;
                b[to] = rgba[from + 2];
                b[to + 1] = rgba[from + 1];
                b[to + 2] = rgba[from];
            }
        }
        return b;
    }
}

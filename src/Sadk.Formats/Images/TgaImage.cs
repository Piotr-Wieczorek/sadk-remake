namespace Sadk.Formats.Images;

/// <summary>
/// A Truevision TGA picture as 32-bit ARGB, row 0 = the top row as displayed (the image descriptor's origin bit is
/// honoured, as D3DX does). Uncompressed (type 2) and run-length (type 10) true colour, 24 or 32 bits per pixel:
/// what the game's ramp tables and <c>colors.tga</c> use; uncompressed (type 3) and run-length (type 11) greyscale,
/// 8 bits per pixel, read as grey with alpha 255 (<c>lobby/heightmap/heightmap1.tga</c>; formats-inventory.md §3.13).
/// </summary>
public sealed class TgaImage
{
    public int Width, Height;
    public uint[] Argb = Array.Empty<uint>();

    /// <summary>
    /// Bits per pixel as stored: 24 or 32, or 8 for greyscale.
    /// </summary>
    public int PixelDepth;
    public bool Greyscale;

    public uint this[int x, int y] => Argb[y * Width + x];

    public static TgaImage Parse(byte[] d)
    {
        if (d.Length < 18) throw new InvalidDataException("TGA header truncated");
        int idLength = d[0], colorMapType = d[1], type = d[2];
        bool grey = type is 3 or 11;
        if (colorMapType != 0 || (type != 2 && type != 10 && !grey)) throw new InvalidDataException($"TGA type {type} not supported");
        int w = d[12] | d[13] << 8, h = d[14] | d[15] << 8, bpp = d[16], desc = d[17];
        if (grey ? bpp != 8 : bpp != 24 && bpp != 32) throw new InvalidDataException($"TGA type {type} with {bpp} bits per pixel not supported");
        int bytes = bpp / 8, at = 18 + idLength;
        bool rle = type is 10 or 11;
        // the pixels must fit the data before they are allocated: raw, each takes its bytes; run-length, a packet of one byte and
        // at least one pixel gives at most 128
        long pixels = (long)w * h, left = d.Length - at;
        if (pixels > (rle ? left / (1 + bytes) * 128 : left / bytes)) throw new InvalidDataException($"TGA of {w} x {h} truncated");
        var px = new uint[pixels];
        uint Read()
        {
            if (at + bytes > d.Length) throw new InvalidDataException("TGA truncated");
            uint v;
            if (bytes == 1) v = 0xff000000u | d[at] * 0x010101u;
            else
            {
                uint b = d[at], g = d[at + 1], r = d[at + 2], a = bytes == 4 ? d[at + 3] : 255u;
                v = a << 24 | r << 16 | g << 8 | b;
            }
            at += bytes;
            return v;
        }
        for (int i = 0; i < px.Length;)
        {
            if (!rle) { px[i++] = Read(); continue; }
            if (at >= d.Length) throw new InvalidDataException("TGA truncated");
            int head = d[at++], n = (head & 0x7f) + 1;
            if ((head & 0x80) != 0) { uint v = Read(); for (int k = 0; k < n && i < px.Length; k++) px[i++] = v; }
            else for (int k = 0; k < n && i < px.Length; k++) px[i++] = Read();
        }
        var img = new TgaImage { Width = w, Height = h, Argb = new uint[pixels], PixelDepth = bpp, Greyscale = grey };
        bool topDown = (desc & 0x20) != 0, rightToLeft = (desc & 0x10) != 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int sy = topDown ? y : h - 1 - y, sx = rightToLeft ? w - 1 - x : x;
                img.Argb[y * w + x] = px[sy * w + sx];
            }
        return img;
    }
}

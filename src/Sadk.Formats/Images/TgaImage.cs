namespace Sadk.Formats.Images;

/// A Truevision TGA picture as 32-bit ARGB, row 0 = the top row as displayed (the image descriptor's origin bit is
/// honoured, as D3DX does). Uncompressed (type 2) and run-length (type 10) true colour, 24 or 32 bits per pixel:
/// what the game's ramp tables and `colors.tga` use.
public sealed class TgaImage
{
    public int Width, Height;
    public uint[] Argb = Array.Empty<uint>();

    public uint this[int x, int y] => Argb[y * Width + x];

    public static TgaImage Parse(byte[] d)
    {
        int idLength = d[0], colorMapType = d[1], type = d[2];
        if (colorMapType != 0 || (type != 2 && type != 10)) throw new InvalidDataException($"TGA type {type} not supported");
        int w = d[12] | d[13] << 8, h = d[14] | d[15] << 8, bpp = d[16], desc = d[17];
        if (bpp != 24 && bpp != 32) throw new InvalidDataException($"TGA with {bpp} bits per pixel not supported");
        int bytes = bpp / 8, at = 18 + idLength;
        var px = new uint[w * h];
        uint Read()
        {
            uint b = d[at], g = d[at + 1], r = d[at + 2], a = bytes == 4 ? d[at + 3] : 255u;
            at += bytes;
            return a << 24 | r << 16 | g << 8 | b;
        }
        for (int i = 0; i < px.Length;)
        {
            if (type == 2) { px[i++] = Read(); continue; }
            int head = d[at++], n = (head & 0x7f) + 1;
            if ((head & 0x80) != 0) { uint v = Read(); for (int k = 0; k < n && i < px.Length; k++) px[i++] = v; }
            else for (int k = 0; k < n && i < px.Length; k++) px[i++] = Read();
        }
        var img = new TgaImage { Width = w, Height = h, Argb = new uint[w * h] };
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

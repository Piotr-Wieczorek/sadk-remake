namespace Sadk.Formats.Images;

/// A decoded picture: 8 bits per channel in the order R, G, B, A, row 0 = the top row. The working form of the
/// texture conversion (docs/remake/assets.md §6.2): decoders produce it, the mip filter and the encoders take it.
public sealed class RgbaImage
{
    public int Width { get; }
    public int Height { get; }

    /// `Width * Height * 4` bytes.
    public byte[] Pixels { get; }

    public RgbaImage(int width, int height) : this(width, height, new byte[checked(width * height * 4)]) { }

    public RgbaImage(int width, int height, byte[] pixels)
    {
        if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width), $"{width} x {height}");
        if (pixels.Length != width * height * 4) throw new ArgumentException($"{pixels.Length} bytes for {width} x {height}", nameof(pixels));
        Width = width;
        Height = height;
        Pixels = pixels;
    }

    /// From 32-bit ARGB values (`TgaImage.Argb`, `BmpImage.Argb`).
    public static RgbaImage FromArgb(int width, int height, ReadOnlySpan<uint> argb)
    {
        var img = new RgbaImage(width, height);
        var p = img.Pixels;
        for (int i = 0; i < argb.Length && i < width * height; i++)
        {
            uint v = argb[i];
            p[i * 4] = (byte)(v >> 16);
            p[i * 4 + 1] = (byte)(v >> 8);
            p[i * 4 + 2] = (byte)v;
            p[i * 4 + 3] = (byte)(v >> 24);
        }
        return img;
    }
}

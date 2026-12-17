using BCnEncoder.Decoder;
using BCnEncoder.Shared.ImageFiles;
using StbImageSharp;
using StbImageWriteSharp;

namespace Pbr.Core;

/// <summary>An image as 32-bit float planes, 0..1 per channel, straight (never premultiplied) alpha.</summary>
public sealed class FloatImage
{
    public int Width { get; }
    public int Height { get; }
    public int Channels { get; }
    /// <summary>Base colour and emissive are sRGB; every other map is linear.</summary>
    public bool Srgb { get; set; }
    public float[][] Planes { get; }

    public FloatImage(int width, int height, int channels, bool srgb = false)
    {
        Width = width; Height = height; Channels = channels; Srgb = srgb;
        Planes = new float[channels][];
        for (int c = 0; c < channels; c++) Planes[c] = new float[width * height];
    }

    public static FloatImage Plane(int w, int h, float fill = 0)
    {
        var img = new FloatImage(w, h, 1);
        if (fill != 0) Array.Fill(img.Planes[0], fill);
        return img;
    }

    public static FloatImage Load(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext == ".dds" ? LoadDds(path) : LoadStb(path);
    }

    static FloatImage LoadDds(string path)
    {
        using var fs = File.OpenRead(path);
        var dds = DdsFile.Load(fs);
        var px = new BcDecoder().Decode(dds); // mip 0 of the first surface
        int w = (int)dds.header.dwWidth, h = (int)dds.header.dwHeight;
        var img = new FloatImage(w, h, 4, srgb: true);
        for (int i = 0; i < w * h; i++)
        {
            img.Planes[0][i] = px[i].r / 255f; img.Planes[1][i] = px[i].g / 255f;
            img.Planes[2][i] = px[i].b / 255f; img.Planes[3][i] = px[i].a / 255f;
        }
        return img;
    }

    static FloatImage LoadStb(string path)
    {
        using var fs = File.OpenRead(path);
        var r = ImageResult.FromStream(fs, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
        var img = new FloatImage(r.Width, r.Height, 4, srgb: true);
        for (int i = 0; i < r.Width * r.Height; i++)
            for (int c = 0; c < 4; c++) img.Planes[c][i] = r.Data[i * 4 + c] / 255f;
        return img;
    }

    /// <summary>Writes an 8-bit PNG. One channel is written as grey, three or four as RGB(A).</summary>
    public void SavePng(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var fs = File.Create(path);
        WritePng(fs);
    }

    public byte[] EncodePng()
    {
        using var ms = new MemoryStream();
        WritePng(ms);
        return ms.ToArray();
    }

    void WritePng(Stream fs)
    {
        int n = Width * Height;
        var data = new byte[n * 4];
        for (int i = 0; i < n; i++)
        {
            for (int c = 0; c < 3; c++)
                data[i * 4 + c] = ToByte(Planes[Channels == 1 ? 0 : Math.Min(c, Channels - 1)][i]);
            data[i * 4 + 3] = Channels == 4 ? ToByte(Planes[3][i]) : (byte)255;
        }
        new ImageWriter().WritePng(data, Width, Height, StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, fs);
    }

    static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

    public FloatImage Crop(int x0, int y0, int w, int h)
    {
        var o = new FloatImage(w, h, Channels, Srgb);
        for (int c = 0; c < Channels; c++)
            for (int y = 0; y < h; y++)
                Array.Copy(Planes[c], (y0 + y) * Width + x0, o.Planes[c], y * w, w);
        return o;
    }
}

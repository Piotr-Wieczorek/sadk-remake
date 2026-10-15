using Sadk.Formats.Images;

namespace Sadk.Tests.Images;

/// <summary>
/// TGA and BMP orientation, and the PNG writer.
/// </summary>
public class PictureTests
{
    const uint TopLeft = 0xff102030, TopRight = 0xff405060, BottomLeft = 0x80708090, BottomRight = 0x00a0b0c0;

    /// <summary>
    /// A 2 x 2 type-2 TGA; rows in file order follow the origin bit.
    /// </summary>
    static byte[] Tga(int bpp, bool topLeftOrigin, bool rle = false)
    {
        var px = topLeftOrigin ? new[] { TopLeft, TopRight, BottomLeft, BottomRight } : new[] { BottomLeft, BottomRight, TopLeft, TopRight };
        var o = new List<byte> { 0, 0, (byte)(rle ? 10 : 2), 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 2, 0, (byte)bpp, (byte)((bpp == 32 ? 8 : 0) | (topLeftOrigin ? 0x20 : 0)) };
        if (rle) o.Add(0x03); // one raw packet of 4 pixels
        foreach (var p in px)
        {
            o.Add((byte)p); o.Add((byte)(p >> 8)); o.Add((byte)(p >> 16));
            if (bpp == 32) o.Add((byte)(p >> 24));
        }
        return o.ToArray();
    }

    [Theory]
    [InlineData(24, false, false)]
    [InlineData(32, false, false)]
    [InlineData(32, true, false)]
    [InlineData(24, false, true)]
    [InlineData(32, true, true)]
    public void TgaRowZeroIsTheTopRow(int bpp, bool topLeftOrigin, bool rle)
    {
        var tga = TgaImage.Parse(Tga(bpp, topLeftOrigin, rle));
        uint Expect(uint v) => bpp == 24 ? v | 0xff000000 : v;
        Assert.Equal(new[] { Expect(TopLeft), Expect(TopRight), Expect(BottomLeft), Expect(BottomRight) }, tga.Argb);
        Assert.Equal(bpp, tga.PixelDepth);
        Assert.False(tga.Greyscale);
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(3, false)]
    [InlineData(11, false)]
    public void GreyscaleTga(int type, bool topLeftOrigin)
    {
        byte[] head = { 0, 0, (byte)type, 0, 0, 0, 0, 0, 0, 0, 0, 0, 3, 0, 2, 0, 8, (byte)(topLeftOrigin ? 0x20 : 0) };
        byte[] first = { 1, 2, 3 }, second = { 4, 5, 6 };
        var rows = topLeftOrigin ? first.Concat(second) : second.Concat(first);
        var body = type == 11 ? new byte[] { 0x02, 1, 2, 3, 0x82, 9 } : rows.ToArray();
        var tga = TgaImage.Parse(head.Concat(body).ToArray());
        Assert.True(tga.Greyscale);
        Assert.Equal(8, tga.PixelDepth);
        if (type == 11)
            Assert.Equal(new uint[] { 0xff090909, 0xff090909, 0xff090909, 0xff010101, 0xff020202, 0xff030303 }, tga.Argb);
        else
            Assert.Equal(new uint[] { 0xff010101, 0xff020202, 0xff030303, 0xff040404, 0xff050505, 0xff060606 }, tga.Argb);
    }

    /// <summary>
    /// A 3 x 2 BMP (rows padded to 4 bytes); positive height = bottom-up.
    /// </summary>
    static byte[] Bmp(int bpp, bool topDown)
    {
        int w = 3, h = 2, bytes = bpp / 8, stride = (w * bytes + 3) & ~3;
        var o = new byte[54 + stride * h];
        o[0] = (byte)'B'; o[1] = (byte)'M';
        BitConverter.GetBytes(o.Length).CopyTo(o, 2);
        BitConverter.GetBytes(54).CopyTo(o, 10);
        BitConverter.GetBytes(40).CopyTo(o, 14);
        BitConverter.GetBytes(w).CopyTo(o, 18);
        BitConverter.GetBytes(topDown ? -h : h).CopyTo(o, 22);
        BitConverter.GetBytes((ushort)1).CopyTo(o, 26);
        BitConverter.GetBytes((ushort)bpp).CopyTo(o, 28);
        for (int y = 0; y < h; y++)
        {
            int displayRow = topDown ? y : h - 1 - y;
            for (int x = 0; x < w; x++)
            {
                int at = 54 + y * stride + x * bytes;
                o[at] = (byte)(x + 1); o[at + 1] = (byte)(displayRow + 10); o[at + 2] = 0x77;
                if (bpp == 32) o[at + 3] = 0x12; // unused byte
            }
        }
        return o;
    }

    [Theory]
    [InlineData(24, false)]
    [InlineData(24, true)]
    [InlineData(32, false)]
    [InlineData(32, true)]
    public void BmpRowZeroIsTheTopRow(int bpp, bool topDown)
    {
        var bmp = BmpImage.Parse(Bmp(bpp, topDown));
        Assert.Equal((3, 2, bpp), (bmp.Width, bmp.Height, bmp.BitsPerPixel));
        for (int y = 0; y < 2; y++)
            for (int x = 0; x < 3; x++)
                Assert.Equal(0xff770000u | (uint)(y + 10) << 8 | (uint)(x + 1), bmp[x, y]);
    }

    [Theory]
    [InlineData(PngColorType.Grey, 1, 1)]
    [InlineData(PngColorType.Rgb, 17, 9)]
    [InlineData(PngColorType.Rgba, 64, 33)]
    [InlineData(PngColorType.Rgba, 700, 520)]
    public void PngRoundTrip(PngColorType type, int w, int h)
    {
        var rng = new Random(w * 31 + h);
        int bpp = PngWriter.Channels(type);
        var samples = new byte[w * h * bpp];
        // half noise, half gradients, so several filters win somewhere
        for (int y = 0; y < h; y++)
            for (int i = 0; i < w * bpp; i++)
                samples[y * w * bpp + i] = y % 2 == 0 ? (byte)rng.Next(256) : (byte)(i + y * 3);
        var png = PngWriter.Encode(w, h, type, samples);
        var back = PngTestDecoder.Decode(png);
        Assert.Equal((w, h, (int)type), (back.Width, back.Height, back.ColorType));
        Assert.Equal(samples, back.Samples);
        Assert.Equal("IHDR", back.Chunks[0]);
        Assert.Equal("IEND", back.Chunks[^1]);
        Assert.All(back.Chunks.Skip(1).SkipLast(1), c => Assert.Equal("IDAT", c));
        Assert.Equal(png, PngWriter.Encode(w, h, type, samples));
    }

    [Fact]
    public void PngFromTgaKeepsTexelsAndOrientation()
    {
        var tga = TgaImage.Parse(Tga(32, topLeftOrigin: false));
        var back = PngTestDecoder.Decode(PngWriter.EncodeArgb(2, 2, tga.Argb, PngColorType.Rgba));
        Assert.Equal(new byte[] { 0x10, 0x20, 0x30, 0xff, 0x40, 0x50, 0x60, 0xff, 0x70, 0x80, 0x90, 0x80, 0xa0, 0xb0, 0xc0, 0x00 }, back.Samples);
        var rgb = PngTestDecoder.Decode(PngWriter.EncodeArgb(2, 2, tga.Argb, PngColorType.Rgb));
        Assert.Equal(new byte[] { 0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, 0x80, 0x90, 0xa0, 0xb0, 0xc0 }, rgb.Samples);
        var grey = PngTestDecoder.Decode(PngWriter.EncodeArgb(2, 2, tga.Argb, PngColorType.Grey));
        Assert.Equal(new byte[] { 0x10, 0x40, 0x70, 0xa0 }, grey.Samples);
    }
}

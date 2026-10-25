using System.Buffers.Binary;
using Sadk.Formats.Images;

namespace Sadk.Tests.Images;

public class BlockCompressionTests
{
    /// <summary>
    /// A colour that R5G6B5 holds exactly (the expansion of a 5-6-5 value).
    /// </summary>
    static (byte R, byte G, byte B) Exact565(int r5, int g6, int b5) =>
        ((byte)((r5 * 255 + 15) / 31), (byte)((g6 * 255 + 31) / 63), (byte)((b5 * 255 + 15) / 31));

    /// <summary>
    /// An image whose blocks each hold two 565-exact colours, so every encoder must reproduce it exactly.
    /// </summary>
    static RgbaImage TwoColourBlocks(int w, int h, int seed, bool alpha)
    {
        var rng = new Random(seed);
        var img = new RgbaImage(w, h);
        for (int by = 0; by < (h + 3) / 4; by++)
            for (int bx = 0; bx < (w + 3) / 4; bx++)
            {
                var c0 = Exact565(rng.Next(32), rng.Next(64), rng.Next(32));
                var c1 = Exact565(rng.Next(32), rng.Next(64), rng.Next(32));
                for (int y = by * 4; y < Math.Min(h, by * 4 + 4); y++)
                    for (int x = bx * 4; x < Math.Min(w, bx * 4 + 4); x++)
                    {
                        var c = rng.Next(2) == 0 ? c0 : c1;
                        int o = (y * w + x) * 4;
                        img.Pixels[o] = c.R; img.Pixels[o + 1] = c.G; img.Pixels[o + 2] = c.B;
                        img.Pixels[o + 3] = alpha ? (byte)(rng.Next(16) * 17) : (byte)255;
                    }
            }
        return img;
    }

    static RgbaImage Noise(int w, int h, int seed)
    {
        var rng = new Random(seed);
        var img = new RgbaImage(w, h);
        rng.NextBytes(img.Pixels);
        return img;
    }

    static int MaxDiff(RgbaImage a, RgbaImage b, int channels = 4)
    {
        int m = 0;
        for (int i = 0; i < a.Pixels.Length; i++)
            if (i % 4 < channels) m = Math.Max(m, Math.Abs(a.Pixels[i] - b.Pixels[i]));
        return m;
    }

    [Theory]
    [InlineData(16, 16)]
    [InlineData(12, 8)]
    [InlineData(2, 2)]
    [InlineData(1, 1)]
    [InlineData(6, 3)]
    public void ExactColoursRoundTrip(int w, int h)
    {
        var opaque = TwoColourBlocks(w, h, 1, alpha: false);
        var bc1 = BlockCompression.DecodeBc1(BlockCompression.EncodeBc1(opaque), w, h);
        Assert.Equal(opaque.Pixels, bc1.Pixels);

        var withAlpha = TwoColourBlocks(w, h, 2, alpha: true);
        Assert.Equal(withAlpha.Pixels, BlockCompression.DecodeBc2(BlockCompression.EncodeBc2(withAlpha), w, h).Pixels);
        var bc3 = BlockCompression.DecodeBc3(BlockCompression.EncodeBc3(withAlpha), w, h);
        Assert.Equal(0, MaxDiff(withAlpha, bc3, 3));
    }

    [Fact]
    public void EncodedBc1IsAlwaysOpaque()
    {
        var img = Noise(64, 64, 3);
        var data = BlockCompression.EncodeBc1(img);
        Assert.False(BlockCompression.Bc1HasTransparentTexels(data, 64, 64));
        for (int b = 0; b < data.Length; b += 8)
        {
            ushort c0 = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(b)), c1 = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(b + 2));
            Assert.True(c0 > c1 || (c0 == c1 && BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(b + 4)) == 0));
        }
        var back = BlockCompression.DecodeBc1(data, 64, 64);
        Assert.All(Enumerable.Range(0, 64 * 64), i => Assert.Equal(255, back.Pixels[i * 4 + 3]));
    }

    [Fact]
    public void SmoothGradientsStayClose()
    {
        var img = new RgbaImage(32, 32);
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++)
            {
                int o = (y * 32 + x) * 4;
                img.Pixels[o] = (byte)(x * 8); img.Pixels[o + 1] = (byte)(y * 8); img.Pixels[o + 2] = (byte)(128 + x * 2); img.Pixels[o + 3] = (byte)(x * 8);
            }
        Assert.InRange(MaxDiff(img, BlockCompression.DecodeBc1(BlockCompression.EncodeBc1(img), 32, 32), 3), 0, 16);
        var bc3 = BlockCompression.DecodeBc3(BlockCompression.EncodeBc3(img), 32, 32);
        Assert.InRange(MaxDiff(img, bc3, 3), 0, 16);
        Assert.InRange(Enumerable.Range(0, 32 * 32).Max(i => Math.Abs(img.Pixels[i * 4 + 3] - bc3.Pixels[i * 4 + 3])), 0, 4);
        var bc2 = BlockCompression.DecodeBc2(BlockCompression.EncodeBc2(img), 32, 32);
        Assert.InRange(Enumerable.Range(0, 32 * 32).Max(i => Math.Abs(img.Pixels[i * 4 + 3] - bc2.Pixels[i * 4 + 3])), 0, 8);
    }

    /// <summary>
    /// A BC1 block from its parts.
    /// </summary>
    static byte[] Bc1Block(ushort c0, ushort c1, uint indices)
    {
        var b = new byte[8];
        BinaryPrimitives.WriteUInt16LittleEndian(b, c0);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2), c1);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), indices);
        return b;
    }

    [Fact]
    public void ThreeColourBlockDecodesIndexThreeAsTransparentBlack()
    {
        // c0 <= c1: three-colour mode; texel 0 uses index 3
        var blk = Bc1Block(0x1234, 0xf800, 3);
        Assert.True(BlockCompression.Bc1HasTransparentTexels(blk, 4, 4));
        var img = BlockCompression.DecodeBc1(blk, 4, 4);
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, img.Pixels[..4]);
        Assert.Equal(255, img.Pixels[7]);

        // the same indices in four-colour mode are opaque
        Assert.False(BlockCompression.Bc1HasTransparentTexels(Bc1Block(0xf800, 0x1234, 3), 4, 4));
        // index 3 only on a padding texel of a 1 x 1 level does not count
        Assert.False(BlockCompression.Bc1HasTransparentTexels(Bc1Block(0x1234, 0xf800, 3u << 2), 1, 1));
        Assert.True(BlockCompression.Bc1HasTransparentTexels(Bc1Block(0x1234, 0xf800, 3u << 2), 2, 1));
    }
}

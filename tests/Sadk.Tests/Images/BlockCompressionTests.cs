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

    /// <summary>
    /// Random BC1 surfaces with four- and three-colour blocks: the BC3 transcode keeps alpha exactly, copies
    /// four-colour blocks, and reports the largest colour error it made.
    /// </summary>
    [Theory]
    [InlineData(64, 64, 5)]
    [InlineData(8, 4, 6)]
    [InlineData(2, 2, 7)]
    [InlineData(1, 1, 8)]
    public void Bc1ToBc3KeepsAlphaExactly(int w, int h, int seed)
    {
        var rng = new Random(seed);
        int blocks = Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4);
        var bc1 = new byte[blocks * 8];
        for (int b = 0; b < blocks; b++)
        {
            ushort a = (ushort)rng.Next(65536), c = (ushort)rng.Next(65536);
            bool three = rng.Next(2) == 0;
            var blk = Bc1Block(three ? Math.Min(a, c) : Math.Max(a, c), three ? Math.Max(a, c) : Math.Min(a, c), (uint)rng.Next() ^ (uint)rng.Next() << 16);
            blk.CopyTo(bc1, b * 8);
        }
        var bc3 = BlockCompression.TranscodeBc1ToBc3(bc1, w, h, out int opaque, out int transparent);
        var src = BlockCompression.DecodeBc1(bc1, w, h);
        var dst = BlockCompression.DecodeBc3(bc3, w, h);
        int o = 0, t = 0;
        for (int i = 0; i < w * h; i++)
        {
            Assert.Equal(src.Pixels[i * 4 + 3], dst.Pixels[i * 4 + 3]);
            for (int k = 0; k < 3; k++)
                if (src.Pixels[i * 4 + 3] != 0) o = Math.Max(o, Math.Abs(src.Pixels[i * 4 + k] - dst.Pixels[i * 4 + k]));
                else t = Math.Max(t, dst.Pixels[i * 4 + k]);
        }
        Assert.Equal((o, t), (opaque, transparent));
        // the midpoint of a three-colour block costs at most a sixth of the end points' distance
        Assert.InRange(opaque, 0, 43);
        for (int b = 0; b < blocks; b++)
            if (BinaryPrimitives.ReadUInt16LittleEndian(bc1.AsSpan(b * 8)) > BinaryPrimitives.ReadUInt16LittleEndian(bc1.AsSpan(b * 8 + 2)))
                Assert.True(bc1.AsSpan(b * 8, 8).SequenceEqual(bc3.AsSpan(b * 16 + 8, 8)));
    }

    [Theory]
    [InlineData(2, 20, 2, 10, 50, 6)]     // a cut-out leaf: two greens, their midpoint, transparent texels
    [InlineData(0, 0, 0, 31, 63, 31)]     // black to white
    [InlineData(20, 10, 3, 4, 40, 30)]
    public void Bc1ToBc3KeepsTheOpaqueColoursOfThreeColourBlocks(int r0, int g0, int b0, int r1, int g1, int b1)
    {
        ushort a = (ushort)(r0 << 11 | g0 << 5 | b0), c = (ushort)(r1 << 11 | g1 << 5 | b1);
        uint idx = 0;
        for (int i = 0; i < 16; i++) idx |= (uint)(i % 4) << 2 * i;
        var bc1 = Bc1Block(Math.Min(a, c), Math.Max(a, c), idx);
        var bc3 = BlockCompression.TranscodeBc1ToBc3(bc1, 4, 4, out int opaque, out int transparent);
        var src = BlockCompression.DecodeBc1(bc1, 4, 4);
        var dst = BlockCompression.DecodeBc3(bc3, 4, 4);
        Assert.Equal(src.Pixels.Where((_, i) => i % 4 == 3), dst.Pixels.Where((_, i) => i % 4 == 3));
        // c0, the midpoint and c1 fit a four-colour palette when the end points' distance allows the extension
        int span = Enumerable.Range(0, 3).Max(k => Math.Abs(src.Pixels[k] - src.Pixels[4 + k]));
        Assert.InRange(opaque, 0, span <= 170 ? 6 : 43);
        Assert.InRange(transparent, 0, 255);
    }
}

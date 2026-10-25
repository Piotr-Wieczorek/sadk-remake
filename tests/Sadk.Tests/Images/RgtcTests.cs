using Sadk.Formats.Images;

namespace Sadk.Tests.Images;

/// <summary>
/// BC5: the decoder against bcdec's decode of fixed blocks, round-trip error bounds, exact extremes, determinism, and
/// the converter's rules for normal maps.
/// </summary>
public class RgtcTests
{
    /// <summary>
    /// Blocks of pseudo-random bits, red with eight values (end point 0 above end point 1), green with six and the
    /// extremes 0 and 255, and their texels (16 x red, green) as bcdec v0.985 (github.com/iOrange/bcdec, MIT /
    /// Unlicense; its default integer interpolation) decodes them.
    /// </summary>
    [Theory]
    [InlineData("CB0DB377156A6A3A68BA8EDB7408469E", "940043BA430094A928A9AFBA5EA9CB88AF685EBA0D685E884399799943FF0D99")]
    [InlineData("F3CEB30AF8D0DD68BBF85FFA24F2D2FC", "E8FFD8D3EDF8DDEBF3FFF3F8D8F8D3F8F3C7ED00D3D3D8F8DDEBCEF8EDFFE8FF")]
    public void DecodesAsTheReferenceDecoder(string block, string texels)
    {
        var expected = System.Convert.FromHexString(texels);
        var decoded = RgtcCompression.DecodeBc5(System.Convert.FromHexString(block), 4, 4).Pixels;
        for (int i = 0; i < 16; i++)
            Assert.Equal((expected[i * 2], expected[i * 2 + 1], (byte)0, (byte)255), (decoded[i * 4], decoded[i * 4 + 1], decoded[i * 4 + 2], decoded[i * 4 + 3]));
    }

    static RgbaImage Normals(int w, int h, double tilt)
    {
        var img = new RgbaImage(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double nx = Math.Sin(x * 0.4) * tilt, ny = Math.Cos(y * 0.3 + x * 0.1) * tilt;
                double nz = Math.Sqrt(1 - nx * nx - ny * ny);
                int i = (y * w + x) * 4;
                img.Pixels[i] = (byte)Math.Round((nx * 0.5 + 0.5) * 255);
                img.Pixels[i + 1] = (byte)Math.Round((ny * 0.5 + 0.5) * 255);
                img.Pixels[i + 2] = (byte)Math.Round((nz * 0.5 + 0.5) * 255);
                img.Pixels[i + 3] = 255;
            }
        return img;
    }

    [Theory]
    [InlineData(32, 32)]
    [InlineData(13, 6)]
    [InlineData(1, 1)]
    public void Bc5KeepsXAndYCloseAndFillsBlueWithZeroAndAlphaWithFull(int w, int h)
    {
        var img = Normals(w, h, 0.6);
        var data = RgtcCompression.EncodeBc5(img);
        Assert.Equal(Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * 16, data.Length);
        var back = RgtcCompression.DecodeBc5(data, w, h);
        for (int i = 0; i < w * h; i++)
        {
            Assert.InRange(Math.Abs(img.Pixels[i * 4] - back.Pixels[i * 4]), 0, 6);
            Assert.InRange(Math.Abs(img.Pixels[i * 4 + 1] - back.Pixels[i * 4 + 1]), 0, 6);
            Assert.Equal((0, 255), (back.Pixels[i * 4 + 2], back.Pixels[i * 4 + 3]));
        }
    }

    [Fact]
    public void KeepsTheExtremesAndTheConstants()
    {
        foreach (int v in new[] { 0, 255, 77 })
        {
            var img = new RgbaImage(4, 4);
            for (int i = 0; i < 16; i++) img.Pixels[i * 4] = img.Pixels[i * 4 + 1] = (byte)v;
            var back = RgtcCompression.DecodeBc5(RgtcCompression.EncodeBc5(img), 4, 4);
            for (int i = 0; i < 16; i++) Assert.Equal((v, v), (back.Pixels[i * 4], back.Pixels[i * 4 + 1]));
        }
        // a block with exact 0 and 255 next to inner values
        var mixed = new RgbaImage(4, 4);
        int[] vals = { 0, 255, 100, 130, 0, 255, 110, 120, 0, 255, 90, 140, 0, 255, 105, 125 };
        for (int i = 0; i < 16; i++) mixed.Pixels[i * 4 + 1] = (byte)vals[i];
        var d = RgtcCompression.DecodeBc5(RgtcCompression.EncodeBc5(mixed), 4, 4);
        for (int i = 0; i < 16; i++) Assert.InRange(Math.Abs(vals[i] - d.Pixels[i * 4 + 1]), 0, 10);
    }

    [Fact]
    public void EncodingTwiceGivesTheSameBytes()
    {
        var img = Normals(256, 64, 0.8);
        Assert.Equal(RgtcCompression.EncodeBc5(img), RgtcCompression.EncodeBc5(img));
    }

    static byte[] Uncompressed(RgbaImage level0)
    {
        var levels = new List<byte[]>();
        for (var cur = level0; ; cur = MipChain.Downsample(cur))
        {
            levels.Add(UncompressedPixels.EncodeA8R8G8B8(cur));
            if (cur.Width == 1 && cur.Height == 1) break;
        }
        return DdsFile.Create(DdsFormat.A8R8G8B8, level0.Width, level0.Height, levels).ToArray();
    }

    [Fact]
    public void NormalMapWithConstantAlphaAndUnitLengthBecomesBc5()
    {
        var src = Uncompressed(Normals(16, 16, 0.5));
        var r = DdsConversion.Convert(src, completeChain: true, colourIndexMap: false, normalMap: NormalMapUse.StoredZ);
        Assert.Equal(DdsFormat.Bc5, r.OutputFormat);
        Assert.True(r.NormalMap!.Bc5);
        Assert.InRange(r.NormalMap.MeanZDeviation, 0, DdsConversion.Bc5MaxMeanZDeviation);
        Assert.Equal(DdsFormat.Bc5, DdsFile.Parse(r.Bytes).Format);
        // the same texture, not a normal map: expanded as before (here: unchanged)
        Assert.Equal(DdsFormat.A8R8G8B8, DdsConversion.Convert(src, completeChain: true, colourIndexMap: false).OutputFormat);
    }

    [Fact]
    public void NormalMapWithAlphaDataOrAStoredZThatDoesNotRebuildStaysA8R8G8B8()
    {
        var withAlpha = Normals(16, 16, 0.5);
        withAlpha.Pixels[3] = 100;
        foreach (var use in new[] { NormalMapUse.StoredZ, NormalMapUse.RebuiltZ })
        {
            var r = DdsConversion.Convert(Uncompressed(withAlpha), completeChain: true, colourIndexMap: false, normalMap: use);
            Assert.False(r.NormalMap!.Bc5);
            Assert.Equal(DdsFormat.A8R8G8B8, r.OutputFormat);
        }

        var flat = Normals(16, 16, 0.5);
        for (int i = 0; i < 256; i++) flat.Pixels[i * 4 + 2] = 128; // z of 0 everywhere
        var stored = DdsConversion.Convert(Uncompressed(flat), completeChain: true, colourIndexMap: false, normalMap: NormalMapUse.StoredZ);
        Assert.False(stored.NormalMap!.Bc5);
        // a reader that rebuilds z never sees the stored one
        var rebuilt = DdsConversion.Convert(Uncompressed(flat), completeChain: true, colourIndexMap: false, normalMap: NormalMapUse.RebuiltZ);
        Assert.Equal(DdsFormat.Bc5, rebuilt.OutputFormat);
    }

    [Fact]
    public void CompressedNormalMapsAreNeverReEncoded()
    {
        var level = new byte[DdsFile.LevelByteCount(DdsFormat.Dxt1, 8, 8)];
        var src = DdsFile.Create(DdsFormat.Dxt1, 8, 8, new[] { level }).ToArray();
        var r = DdsConversion.Convert(src, completeChain: false, colourIndexMap: false, normalMap: NormalMapUse.RebuiltZ);
        Assert.False(r.Changed);
        Assert.Null(r.NormalMap);
    }
}

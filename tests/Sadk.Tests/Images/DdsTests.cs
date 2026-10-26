using System.Buffers.Binary;
using Sadk.Formats.Images;

namespace Sadk.Tests.Images;

public class DdsTests
{
    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(2, 1, 2)]
    [InlineData(256, 256, 9)]
    [InlineData(2048, 1024, 12)]
    [InlineData(1024, 768, 11)]
    [InlineData(720, 576, 10)]
    [InlineData(552, 552, 10)]
    [InlineData(1, 64, 7)]
    public void FullChainLength(int w, int h, int levels)
    {
        Assert.Equal(levels, MipChain.FullLength(w, h));
        Assert.Equal((1, 1), MipChain.LevelSize(w, h, levels - 1));
        if (levels > 1) Assert.NotEqual((1, 1), MipChain.LevelSize(w, h, levels - 2));
    }

    [Fact]
    public void ChainBelowEndsAtOneByOne()
    {
        var sizes = MipChain.Below(new RgbaImage(720, 576)).Select(i => (i.Width, i.Height)).ToList();
        Assert.Equal(new[] { (360, 288), (180, 144), (90, 72), (45, 36), (22, 18), (11, 9), (5, 4), (2, 2), (1, 1) }, sizes);
        Assert.Equal(new[] { (2, 1), (1, 1) }, MipChain.Below(new RgbaImage(4, 2)).Select(i => (i.Width, i.Height)));
        Assert.Empty(MipChain.Below(new RgbaImage(1, 1)));
    }

    [Fact]
    public void BoxFilterAveragesAndClamps()
    {
        var img = new RgbaImage(2, 2, new byte[] { 0, 10, 255, 255, 1, 20, 255, 0, 2, 30, 255, 0, 4, 40, 254, 0 });
        Assert.Equal(new byte[] { 2, 25, 255, 64 }, MipChain.Downsample(img).Pixels);
        // a side of 1 pairs the texel with itself
        var column = new RgbaImage(1, 2, new byte[] { 10, 10, 10, 10, 21, 21, 21, 21 });
        Assert.Equal(new byte[] { 16, 16, 16, 16 }, MipChain.Downsample(column).Pixels);
    }

    static byte[] Surface(DdsFormat f, int w, int h, int seed)
    {
        var b = new byte[DdsFile.LevelByteCount(f, w, h)];
        new Random(seed).NextBytes(b);
        return b;
    }

    [Theory]
    [InlineData(DdsFormat.Dxt1, 64, 32, 7)]
    [InlineData(DdsFormat.Dxt5, 16, 16, 1)]
    [InlineData(DdsFormat.A8R8G8B8, 8, 4, 4)]
    [InlineData(DdsFormat.R8G8B8, 6, 5, 1)]
    [InlineData(DdsFormat.A4R4G4B4, 4, 4, 3)]
    public void HeaderRoundTrip(DdsFormat f, int w, int h, int levels)
    {
        var dds = DdsFile.Create(f, w, h, Enumerable.Range(0, levels).Select(i => Surface(f, Math.Max(1, w >> i), Math.Max(1, h >> i), i)));
        dds.Reserved1[0] = 0x12345678;
        dds.Caps3 = 7;
        var bytes = dds.ToArray();
        var back = DdsFile.Parse(bytes);
        Assert.Equal(f, back.Format);
        Assert.Equal((w, h, levels), (back.Width, back.Height, back.LevelCount));
        Assert.Equal(levels > 1 ? (uint)levels : 0, back.MipMapCount);
        Assert.Equal(levels > 1, (back.Flags & DdsFile.FlagMipMapCount) != 0);
        Assert.Equal(levels > 1, (back.Caps & DdsFile.CapsMipMap) != 0);
        Assert.Equal(0x12345678u, back.Reserved1[0]);
        Assert.Equal(bytes, back.ToArray());
        uint pitch = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(20));
        Assert.Equal(f is DdsFormat.Dxt1 or DdsFormat.Dxt5 ? (uint)DdsFile.LevelByteCount(f, w, h) : (uint)(w * back.PixelFormat.BitCount / 8), pitch);
    }

    [Fact]
    public void CubeMapFacesRoundTrip()
    {
        var dds = DdsFile.Create(DdsFormat.Dxt1, 8, 8, new[] { Surface(DdsFormat.Dxt1, 8, 8, 0), Surface(DdsFormat.Dxt1, 4, 4, 1) });
        dds.Caps2 = DdsFile.Caps2CubeMap | DdsFile.Caps2CubeFaces;
        dds.Faces = Enumerable.Range(0, 6).Select(f => new List<byte[]> { Surface(DdsFormat.Dxt1, 8, 8, 10 + f), Surface(DdsFormat.Dxt1, 4, 4, 20 + f) }).ToArray();
        var bytes = dds.ToArray();
        Assert.Equal(128 + 6 * (32 + 8), bytes.Length);
        var back = DdsFile.Parse(bytes);
        Assert.True(back.IsCubeMap);
        Assert.Equal(6, back.Faces.Length);
        Assert.Equal(dds.Faces[5][1], back.Faces[5][1]);
        var r = DdsConversion.Convert(bytes, completeChain: true, colourIndexMap: false);
        Assert.False(r.Changed);
        Assert.True(r.CubeMap);
        Assert.Same(bytes, r.Bytes);
    }

    [Fact]
    public void Dx10CubeMapIsReadFaceByFace()
    {
        var dds = DdsFile.Create(DdsFormat.Bc7, 8, 8, new[] { Surface(DdsFormat.Bc7, 8, 8, 0) });
        dds.Caps2 = DdsFile.Caps2CubeMap | DdsFile.Caps2CubeFaces;
        dds.Faces = Enumerable.Range(0, 6).Select(f => new List<byte[]> { Surface(DdsFormat.Bc7, 8, 8, 10 + f) }).ToArray();
        var bytes = dds.ToArray();
        Assert.True(DdsFile.PeekIsCubeMap(bytes));
        var back = DdsFile.Parse(bytes);
        Assert.Equal((DdsFormat.Bc7, 6), (back.Format, back.Faces.Length));
        Assert.Equal(dds.Faces[3][0], back.Faces[3][0]);
        Assert.False(DdsFile.PeekIsCubeMap(DdsFile.Create(DdsFormat.Bc7, 8, 8, new[] { Surface(DdsFormat.Bc7, 8, 8, 0) }).ToArray()));
    }

    static byte[] Pixels16(params ushort[] v) => v.SelectMany(x => new[] { (byte)x, (byte)(x >> 8) }).ToArray();

    [Fact]
    public void UncompressedFormatsExpandExactly()
    {
        // A4R4G4B4: v · 17
        var a4 = UncompressedPixels.Decode(DdsPixelFormat.Of(DdsFormat.A4R4G4B4), Pixels16(0x8f31), 1, 1);
        Assert.Equal(new byte[] { 0xff, 0x33, 0x11, 0x88 }, a4.Pixels);
        // R5G6B5: round(v · 255 / 31), round(v · 255 / 63); no alpha → 255
        var r5 = UncompressedPixels.Decode(DdsPixelFormat.Of(DdsFormat.R5G6B5), Pixels16(3 << 11 | 11 << 5 | 31), 1, 1);
        Assert.Equal(new byte[] { 25, 45, 255, 255 }, r5.Pixels);
        // A1R5G5B5
        var a1 = UncompressedPixels.Decode(DdsPixelFormat.Of(DdsFormat.A1R5G5B5), Pixels16(0x7c00, 0x801f), 2, 1);
        Assert.Equal(new byte[] { 255, 0, 0, 0, 0, 0, 255, 255 }, a1.Pixels);
        // R8G8B8 is stored B, G, R
        var r8 = UncompressedPixels.Decode(DdsPixelFormat.Of(DdsFormat.R8G8B8), new byte[] { 1, 2, 3 }, 1, 1);
        Assert.Equal(new byte[] { 3, 2, 1, 255 }, r8.Pixels);
        // A8: colour 0, as D3D9 samples it
        var alpha = UncompressedPixels.Decode(DdsPixelFormat.Of(DdsFormat.A8), new byte[] { 77 }, 1, 1);
        Assert.Equal(new byte[] { 0, 0, 0, 77 }, alpha.Pixels);
        // A8R8G8B8 round trip
        var argb = new byte[] { 10, 20, 30, 40 };
        var img = UncompressedPixels.Decode(DdsPixelFormat.Of(DdsFormat.A8R8G8B8), argb, 1, 1);
        Assert.Equal(new byte[] { 30, 20, 10, 40 }, img.Pixels);
        Assert.Equal(argb, UncompressedPixels.EncodeA8R8G8B8(img));
    }

    [Fact]
    public void ConversionCompletesChainsInTheOutputFormat()
    {
        var src = DdsFile.Create(DdsFormat.Dxt3, 32, 16, new[] { Surface(DdsFormat.Dxt3, 32, 16, 1), Surface(DdsFormat.Dxt3, 16, 8, 2) }).ToArray();
        var r = DdsConversion.Convert(src, completeChain: true, colourIndexMap: false);
        Assert.True(r.Changed);
        Assert.Equal((DdsFormat.Dxt3, 2, 6), (r.OutputFormat, r.SourceLevels, r.OutputLevels));
        var o = DdsFile.Parse(r.Bytes);
        Assert.Equal(6u, o.MipMapCount);
        // the header changes only in its mip count, the levels present keep their bytes
        for (int i = 0; i < 128; i++)
            if (i is < 28 or >= 32) Assert.Equal(src[i], r.Bytes[i]);
        Assert.Equal(src[128..], r.Bytes[128..src.Length]);

        // kept as it is without completion, or when the chain is already full
        Assert.False(DdsConversion.Convert(src, completeChain: false, colourIndexMap: false).Changed);
        Assert.False(DdsConversion.Convert(r.Bytes, completeChain: true, colourIndexMap: false).Changed);
    }

    [Fact]
    public void Dxt1WithAlphaBecomesBc7WithCompletedChain()
    {
        // one three-colour block using index 3, the rest four-colour
        var level = new byte[DdsFile.LevelByteCount(DdsFormat.Dxt1, 8, 8)];
        for (int b = 0; b < 4; b++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(level.AsSpan(b * 8), b == 2 ? (ushort)0x0010 : (ushort)0xf800);
            BinaryPrimitives.WriteUInt16LittleEndian(level.AsSpan(b * 8 + 2), b == 2 ? (ushort)0x07e0 : (ushort)0x001f);
            BinaryPrimitives.WriteUInt32LittleEndian(level.AsSpan(b * 8 + 4), 0xe4e4e4e4);
        }
        var src = DdsFile.Create(DdsFormat.Dxt1, 8, 8, new[] { level }).ToArray();
        var r = DdsConversion.Convert(src, completeChain: true, colourIndexMap: false);
        Assert.Equal((DdsFormat.Bc7, 1, 4), (r.OutputFormat, r.SourceLevels, r.OutputLevels));
        Assert.NotNull(r.TranscodeMaxColourError);
        var o = DdsFile.Parse(r.Bytes);
        var top = o.DecodeLevel(0);
        var orig = BlockCompression.DecodeBc1(level, 8, 8);
        Assert.Equal(orig.Pixels.Where((_, i) => i % 4 == 3), top.Pixels.Where((_, i) => i % 4 == 3));
        // the new levels average the one-bit alpha
        Assert.Contains(o.DecodeLevel(1).Pixels.Where((_, i) => i % 4 == 3), a => a is > 0 and < 255);

        // without completion (a UI texture) the levels stay as they were
        Assert.Equal(1, DdsConversion.Convert(src, completeChain: false, colourIndexMap: false).OutputLevels);
    }

    [Fact]
    public void ColourIndexMapsAreNeverReMipped()
    {
        var levels = Enumerable.Range(0, 3).Select(i => Surface(DdsFormat.R8G8B8, 16 >> i, 16 >> i, i)).ToList();
        var src = DdsFile.Create(DdsFormat.R8G8B8, 16, 16, levels).ToArray();
        var r = DdsConversion.Convert(src, completeChain: true, colourIndexMap: true);
        Assert.Equal((DdsFormat.A8R8G8B8, 3, 3), (r.OutputFormat, r.SourceLevels, r.OutputLevels));
        var o = DdsFile.Parse(r.Bytes);
        for (int i = 0; i < 3; i++)
            Assert.Equal(UncompressedPixels.Decode(DdsPixelFormat.Of(DdsFormat.R8G8B8), levels[i], 16 >> i, 16 >> i).Pixels, o.DecodeLevel(i).Pixels);

        var argb = DdsFile.Create(DdsFormat.A8R8G8B8, 16, 16, new[] { Surface(DdsFormat.A8R8G8B8, 16, 16, 9) }).ToArray();
        Assert.Same(argb, DdsConversion.Convert(argb, completeChain: true, colourIndexMap: true).Bytes);
    }
}

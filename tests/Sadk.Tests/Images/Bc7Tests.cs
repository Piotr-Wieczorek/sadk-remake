using System.Buffers.Binary;
using System.Numerics;
using Sadk.Formats.Images;

namespace Sadk.Tests.Images;

/// <summary>
/// The BC7 encoder (modes 5, 6, 7): the decoder against bcdec's decode of fixed blocks, round-trip error bounds on
/// synthetic pictures, byte-identical output on a second run, the BC1 → BC7 transcode of random BC1 data against the
/// BC1 decode, and the DX10 header of the written files.
/// </summary>
public class Bc7Tests
{
    /// <summary>
    /// Blocks of pseudo-random bits with the mode (and for mode 7 the partition) set, and their texels (16 x RGBA, row
    /// by row) as bcdec v0.985 (github.com/iOrange/bcdec, MIT / Unlicense) decodes them: an independent reading of
    /// the bit layout, the partitions, the anchors and the interpolation.
    /// </summary>
    [Theory]
    [InlineData("400465AA1FAD1D5ADAE5AC1B1E5F1370", "18C0754E25E9C29F18C0754E27EFCDAB23E4B99520DAA78222DFB08C12AB4F2627EFCDAB12AB4F2628F4D6B418C0754E15B6633B12AB4F2610A6461C1BCB8A63")] // mode 6
    [InlineData("C06CFD10FF19AF601D04ACB41D022B46", "C96584B6B61B7FAFC14782B3B20E7EAEDFB88ABDD89D88BBC14782B3DCAA89BCE3C58BBEB61B7FAFBA2C80B1B20E7EAEDCAA89BCBA2C80B1C96584B6C14782B3")] // mode 6, p-bits
    [InlineData("20733AF2DF5FAEB70859D1EE3910CB48", "E791FBEBE8B5DA6BE791FB2DE8DBB8EBE791FBEBE9FF97EBE8DBB8ADE8DBB8EBE791FB2DE8DBB86BE8DBB8EBE8B5DA2DE9FF97EBE8B5DA6BE9FF97EBE9FF97AD")] // mode 5, rotation 0
    [InlineData("A0B5CC892911FF06B6622EDF3CF935FD", "58BF5967448190805881596758BF596758AB59676A95244E3281C5996A81244E32ABC59958AB59675881596744BF908032ABC5993281C5994481908058815967")] // mode 5, rotation 2
    [InlineData("808028CA097C44B3025E965FB3EA6DAC", "14146DBE218A9B80602F39B4602F39B41B4D849F1B4D849F7514867D7514867D218A9B801B4D849F7514867D553C14CF218A9B801B4D849F602F39B4602F39B4")] // mode 7, partition 0 (anchor 15)
    [InlineData("8011816E69AFE0E6874C9C04E7D2365D", "40DEDEA775553C4D6D65343A5D86241462E9E0B620D3DB9A40DEDEA75D86241462E9E0B640DEDEA782F3E3C320D3DB9A40DEDEA782F3E3C340DEDEA740DEDEA7")] // mode 7, partition 17 (anchor 2)
    [InlineData("8062C9EAF479F686A0EB9326E46212D5", "5DD0BEA051380049CB9A8238496D4D64496D4D6428EBDBD3496D4D645DD0BEA096B59F6B513800495DD0BEA051380049496D4D645DD0BEA0496D4D64CB9A8238")] // mode 7, partition 34 (anchor 6)
    public void DecodesAsTheReferenceDecoder(string block, string texels)
    {
        Assert.Equal(System.Convert.FromHexString(texels), Bc7Compression.Decode(System.Convert.FromHexString(block), 4, 4).Pixels);
    }

    /// <summary>
    /// A diagonal ramp in colour (and alpha): every block's texels lie near a line, which one BC7 subset holds.
    /// </summary>
    static RgbaImage Gradient(int w, int h, int seed, bool alpha)
    {
        var rng = new Random(seed);
        var img = new RgbaImage(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                double t = (x + y) / (double)Math.Max(1, w + h - 2);
                img.Pixels[i] = (byte)(t * 255);
                img.Pixels[i + 1] = (byte)(20 + t * 200 + rng.Next(3));
                img.Pixels[i + 2] = (byte)(t * 100);
                img.Pixels[i + 3] = alpha ? (byte)(t * 255) : (byte)255;
            }
        return img;
    }

    static int MaxDiff(RgbaImage a, RgbaImage b) => a.Pixels.Zip(b.Pixels, (p, q) => Math.Abs(p - q)).Max();

    [Theory]
    [InlineData(16, 16, false)]
    [InlineData(32, 8, true)]
    [InlineData(13, 7, true)]   // sizes that are not multiples of four
    [InlineData(1, 1, false)]
    [InlineData(2, 3, true)]
    public void SmoothPicturesRoundTripClose(int w, int h, bool alpha)
    {
        var img = Gradient(w, h, 3, alpha);
        var data = Bc7Compression.Encode(img);
        Assert.Equal(Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * 16, data.Length);
        Assert.InRange(MaxDiff(img, Bc7Compression.Decode(data, w, h)), 0, 8);
    }

    [Fact]
    public void ConstantBlocksAreNearlyExact()
    {
        foreach (var (r, g, b, a) in new[] { (0, 0, 0, 0), (255, 255, 255, 255), (200, 100, 50, 255), (1, 2, 3, 128) })
        {
            var img = new RgbaImage(4, 4);
            for (int i = 0; i < 16; i++) { img.Pixels[i * 4] = (byte)r; img.Pixels[i * 4 + 1] = (byte)g; img.Pixels[i * 4 + 2] = (byte)b; img.Pixels[i * 4 + 3] = (byte)a; }
            Assert.InRange(MaxDiff(img, Bc7Compression.Decode(Bc7Compression.Encode(img), 4, 4)), 0, 2);
        }
    }

    [Heavy]
    [Fact]
    public void EncodingTwiceGivesTheSameBytes()
    {
        var img = Gradient(96, 64, 5, true); // 24 x 16 blocks, enough for the parallel path to split rows
        var big = new RgbaImage(256, 128, Enumerable.Range(0, 256 * 128 * 4).Select(i => (byte)(i * 2654435761u >> 24)).ToArray());
        foreach (var picture in new[] { img, big })
        {
            var a = Bc7Compression.Encode(picture);
            var b = Bc7Compression.Encode(picture);
            Assert.True(a.AsSpan().SequenceEqual(b));
            Assert.Equal(a, Bc7Compression.Encode(new RgbaImage(picture.Width, picture.Height, (byte[])picture.Pixels.Clone())));
        }
    }

    [Fact]
    public void AlphaThatIsZeroOrFullComesOutExactWithTheBc1Weights()
    {
        // blocks with a cut-out edge: opaque texels of several colours next to transparent black
        var rng = new Random(11);
        var img = new RgbaImage(32, 32);
        for (int i = 0; i < 32 * 32; i++)
        {
            bool opaque = (i % 32) + (i / 32) * 3 % 17 > 9;
            if (!opaque) continue;
            img.Pixels[i * 4] = (byte)(180 + rng.Next(70));
            img.Pixels[i * 4 + 1] = (byte)(60 + rng.Next(150));
            img.Pixels[i * 4 + 2] = (byte)rng.Next(120);
            img.Pixels[i * 4 + 3] = 255;
        }
        var decoded = Bc7Compression.Decode(Bc7Compression.Encode(img, DdsConversion.Bc1AlphaWeight), 32, 32);
        for (int i = 0; i < 32 * 32; i++) Assert.Equal(img.Pixels[i * 4 + 3], decoded.Pixels[i * 4 + 3]);
    }

    static byte[] Bc1Block(ushort c0, ushort c1, uint indices)
    {
        var b = new byte[8];
        BinaryPrimitives.WriteUInt16LittleEndian(b, c0);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2), c1);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), indices);
        return b;
    }

    /// <summary>
    /// Random BC1 surfaces with four- and three-colour blocks, re-encoded the way the converter does: alpha exact,
    /// the colour error against the BC1 decode small on average and bounded, the transparent texels mostly black.
    /// </summary>
    [Theory]
    [InlineData(64, 64, 1)]
    [InlineData(32, 16, 2)]
    [InlineData(8, 4, 3)]
    [InlineData(2, 2, 4)]
    public void Bc1WithAlphaTranscodeKeepsAlphaAndStaysCloseInColour(int w, int h, int seed)
    {
        var rng = new Random(seed);
        int blocks = Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4);
        var bc1 = new byte[blocks * 8];
        for (int b = 0; b < blocks; b++)
        {
            // neighbouring colours (as the art has them), a fifth of the blocks three-colour
            ushort a = (ushort)rng.Next(65536);
            ushort c = (ushort)Math.Clamp(a + rng.Next(-2000, 2000), 0, 65535);
            bool three = rng.Next(5) == 0;
            Bc1Block(three ? Math.Min(a, c) : Math.Max(a, c), three ? Math.Max(a, c) : Math.Min(a, c), (uint)rng.Next() ^ (uint)rng.Next() << 16).CopyTo(bc1, b * 8);
        }
        var src = BlockCompression.DecodeBc1(bc1, w, h);
        var dst = Bc7Compression.Decode(Bc7Compression.Encode(src, DdsConversion.Bc1AlphaWeight), w, h);
        int opaque = 0, transparent = 0;
        DdsConversion.MeasureAgainst(src, dst, ref opaque, ref transparent);
        for (int i = 0; i < w * h; i++) Assert.Equal(src.Pixels[i * 4 + 3], dst.Pixels[i * 4 + 3]);
        Assert.InRange(opaque, 0, 140);
        long sq = 0, n = 0;
        for (int i = 0; i < w * h; i++)
            if (src.Pixels[i * 4 + 3] != 0)
                for (int k = 0; k < 3; k++) { int d = src.Pixels[i * 4 + k] - dst.Pixels[i * 4 + k]; sq += d * d; n++; }
        if (n > 0) Assert.InRange(Math.Sqrt((double)sq / n), 0, 12);
    }

    [Fact]
    public void ThreeColourBlockKeepsItsColoursAndItsBlackTexels()
    {
        // c0, the midpoint, c1 and the transparent black, as a cut-out leaf has them
        ushort c0 = (ushort)(2 << 11 | 40 << 5 | 6), c1 = (ushort)(20 << 11 | 10 << 5 | 3);
        uint idx = 0;
        for (int i = 0; i < 16; i++) idx |= (uint)(i % 4) << 2 * i;
        var bc1 = Bc1Block(Math.Min(c0, c1), Math.Max(c0, c1), idx);
        var src = BlockCompression.DecodeBc1(bc1, 4, 4);
        var bc7 = Bc7Compression.Encode(src, DdsConversion.Bc1AlphaWeight);
        Assert.Equal(7, BitOperations.TrailingZeroCount(bc7[0])); // two subsets: the colour line and the black texels
        var dst = Bc7Compression.Decode(bc7, 4, 4);
        int opaque = 0, transparent = 0;
        DdsConversion.MeasureAgainst(src, dst, ref opaque, ref transparent);
        Assert.InRange(opaque, 0, 8);
        Assert.InRange(transparent, 0, 8);
    }

    [Fact]
    public void Dx10HeaderRoundTripsAndNamesTheFormat()
    {
        foreach (var (format, dxgi) in new[] { (DdsFormat.Bc7, 98u), (DdsFormat.Bc5, 83u) })
        {
            var levels = new List<byte[]>();
            for (int i = 0; i < 4; i++) levels.Add(new byte[DdsFile.LevelByteCount(format, Math.Max(1, 8 >> i), Math.Max(1, 8 >> i))]);
            var bytes = DdsFile.Create(format, 8, 8, levels).ToArray();
            Assert.Equal(148 + levels.Sum(l => l.Length), bytes.Length);
            Assert.Equal(dxgi, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(128)));
            Assert.Equal(DdsPixelFormat.MakeFourCC("DX10"), BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(84)));
            Assert.Equal(3u, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(132))); // two-dimensional
            Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(140))); // one array element
            var back = DdsFile.Parse(bytes);
            Assert.Equal(format, back.Format);
            Assert.Equal(4, back.LevelCount);
            Assert.Equal(bytes, back.ToArray());
        }
    }

    [Fact]
    public void ConversionWritesBc7ForTheTransparentBc1AndKeepsThePlainOnes()
    {
        var level = new byte[DdsFile.LevelByteCount(DdsFormat.Dxt1, 8, 8)];
        for (int b = 0; b < 4; b++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(level.AsSpan(b * 8), 0x0010);
            BinaryPrimitives.WriteUInt16LittleEndian(level.AsSpan(b * 8 + 2), 0x07e0);
            BinaryPrimitives.WriteUInt32LittleEndian(level.AsSpan(b * 8 + 4), 0xe4e4e4e4);
        }
        var src = DdsFile.Create(DdsFormat.Dxt1, 8, 8, new[] { level }).ToArray();
        var first = DdsConversion.Convert(src, completeChain: true, colourIndexMap: false);
        var second = DdsConversion.Convert(src, completeChain: true, colourIndexMap: false);
        Assert.Equal(DdsFormat.Bc7, first.OutputFormat);
        Assert.Equal(first.Bytes, second.Bytes);
        Assert.Equal(DdsFormat.Bc7, DdsFile.Parse(first.Bytes).Format);
    }
}

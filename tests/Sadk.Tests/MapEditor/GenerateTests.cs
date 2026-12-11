using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor.Dialogs;
using Core.MapEditor.Generate;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The Generate menu (docs/remake/map-editor.md §3, Generate, §3.2): the original's noise (<see cref="OriginalNoise"/>) against an
/// independent float32 model of the disassembly, the terrain generator's output for fixed parameters and seed, the PNG reader,
/// Apply heightmap's exact heights, and the generators on a map as one undo step that gives the map part back to the byte.
/// </summary>
public sealed class GenerateTests(ITestOutputHelper output)
{
    static World Open(string name) => EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(name));

    static float Bits(uint u) => BitConverter.UInt32BitsToSingle(u);

    /// <summary>
    /// The original's noise as the remake runs it (S 006b0f20, S 006b11c0, S 006b14f0, S 006b16b0, S 006b1760, S 006b1800): the
    /// FBM lattice (S 006b11c0) to the bit of a float32 model written separately from the disassembly; the Perlin lattice with the
    /// classic hash constant and mask ([original-bug] S 006b0f20: the original's keep it between 0.875 and 1), so it spans
    /// negative and positive values; Perlin's octaves at <c>2^i</c>; FBM's and multifractal's terms at a point doubled after each
    /// term ([original-bug] S 006b1760, S 006b1800: the original samples every term at the same point).
    /// </summary>
    [Fact]
    public void TheNoiseIsTheOriginalsWithItsBugsFixed()
    {
        Assert.Equal(Bits(1035387826), OriginalNoise.Smooth11(-5, 9));

        // the classic value noise's lattice, written out here: n = x + 57·y, n ^= n << 13, 1 − ((n·(n²·15731 + 789221) + 1376312589)
        // & 0x7fffffff) / 2^30, smoothed with the centre ¼, the sides ⅛ and the corners 1⁄16 in the original's order
        static float Classic(int n)
        {
            unchecked
            {
                n = (n << 13) ^ n;
                return 1f - ((n * (n * n * 15731 + 789221) + 1376312589) & 0x7fffffff) / 1073741824f;
            }
        }
        static float Smooth(int x, int y)
        {
            int n = y * 57 + x;
            float sides = Classic(n + 1) + Classic(n - 1);
            sides += Classic(n - 57);
            sides += Classic(n + 57);
            sides *= 0.125f;
            float corners = Classic(n - 56) + Classic(n - 58);
            corners += Classic(n + 56);
            corners += Classic(n + 58);
            corners *= 0.0625f;
            return sides + corners + Classic(n) * 0.25f;
        }
        float min = float.MaxValue, max = float.MinValue;
        for (int y = -40; y < 40; y++)
            for (int x = -40; x < 40; x++)
            {
                float v = OriginalNoise.Smooth01(x, y);
                Assert.Equal(Smooth(x, y), v);
                min = MathF.Min(min, v);
                max = MathF.Max(max, v);
            }
        Assert.True(min < -0.3f && max > 0.3f, $"the Perlin lattice spans {min} .. {max}");

        var p = new NoiseParameters(17, -3, 5, 0.5f, 2f, 0.75f, 0.6f, -0.25f);
        foreach (var (x, y) in new[] { (1.5f, 2.25f), (10.125f, 0.5f), (-2.25f, 5.5f) })
        {
            float perlin = 0f;
            for (int i = 0; i < p.Octaves; i++)
                perlin = OriginalNoise.Pow(p.Persistence, i) * OriginalNoise.Interpolated(OriginalNoise.Lattice.Generator01, p.SeedX, p.SeedY, (1 << i) * x, (1 << i) * y) + perlin;
            Assert.Equal(p.Gain * perlin + p.Bias, OriginalNoise.Perlin(p, x, y));

            float fbm = 0f, product = 1f, weight = p.Amplitude, sx = x * p.Frequency, sy = y * p.Frequency;
            for (int i = 0; i < p.Octaves - 1; i++)
            {
                float n = OriginalNoise.Interpolated(OriginalNoise.Lattice.Generator11, p.SeedX, p.SeedY, sx, sy);
                fbm = n * weight + fbm;
                product = n * p.Bias * weight * product;
                weight *= p.Gain;
                sx *= 2f;
                sy *= 2f;
            }
            Assert.Equal(p.Gain * fbm + p.Bias, OriginalNoise.Fbm(p, x, y));
            Assert.Equal(product, OriginalNoise.MultiFractal(p, x, y));
        }
        // the square-and-multiply power, a negative exponent as its reciprocal (S 006b1460)
        Assert.Equal(1f, OriginalNoise.Pow(0.5f, 0));
        Assert.Equal(0.125f, OriginalNoise.Pow(0.5f, 3));
        Assert.Equal(8f, OriginalNoise.Pow(0.5f, -3));
    }

    static string Hash(int[] heights)
    {
        var bytes = new byte[heights.Length * 4];
        for (int i = 0; i < heights.Length; i++) BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i * 4), heights[i]);
        return System.Convert.ToHexString(SHA256.HashData(bytes))[..16];
    }

    static readonly VertexFrame Frame = VertexFrame.For((0.5f, 0.0025f, 0.4330127f), 65, 49);

    /// <summary>
    /// Every mode of the terrain generator (S 006b24f0) gives the same heights for the same parameters and seed: Perlin sets each
    /// height to <c>trunc(amplitude · noise + 0.5)</c> at <c>x · scaleX / w</c>, its last row and column included (the original
    /// leaves them, [original-bug]); FBM and multifractal add to the heights; fault lines draw their faults from the seed.
    /// </summary>
    [Fact]
    public void TheTerrainGeneratorIsFixedByItsParametersAndSeed()
    {
        const int vw = 65, vh = 49;
        var hashes = new List<string>();
        foreach (var mode in new[] { TerrainMode.Perlin, TerrainMode.FaultLines, TerrainMode.Fbm, TerrainMode.MultiFractal })
        {
            var s = TerrainSettings.Defaults with
            {
                Mode = mode, Noise = new NoiseParameters(3, 7, 6, 0.55f, 3f, 1.5f, 0.7f, mode == TerrainMode.Perlin ? -8f : 1.2f),
                ScaleX = 6f, ScaleY = 4.5f, Amplitude = 900,
            };
            var field = new ArrayHeightField(vw, vh, Enumerable.Range(0, vw * vh).Select(i => 100 + i % 37).ToArray());
            TerrainGenerator.Run(field, s, Frame);
            var again = new ArrayHeightField(vw, vh, Enumerable.Range(0, vw * vh).Select(i => 100 + i % 37).ToArray());
            TerrainGenerator.Run(again, s, Frame);
            Assert.Equal(field.Heights, again.Heights);
            hashes.Add(Hash(field.Heights));
            if (mode == TerrainMode.Perlin)
            {
                float sx = s.ScaleX / (vw - 1), sy = s.ScaleY / (vh - 1);
                foreach (var (x, y) in new[] { (0, 0), (17, 30), (vw - 1, vh - 1), (vw - 1, 3) })
                    Assert.Equal((int)((float)(900 * OriginalNoise.Perlin(s.Noise, x * sx, y * sy)) + 0.5f), field.Get(x, y));
            }
        }
        output.WriteLine(string.Join(" ", hashes));
        Assert.Equal(["59B4A76B6CA64D72", "990FF8AFBE7C7646", "34DCE231EB668D6E", "8C43AD04A98EF771"], hashes);
        // another seed draws other faults
        var f1 = new ArrayHeightField(vw, vh, new int[vw * vh]);
        var f2 = new ArrayHeightField(vw, vh, new int[vw * vh]);
        TerrainGenerator.Run(f1, TerrainSettings.Defaults with { Mode = TerrainMode.FaultLines }, Frame);
        TerrainGenerator.Run(f2, TerrainSettings.Defaults with { Mode = TerrainMode.FaultLines, Seed = 7 }, Frame);
        Assert.NotEqual(f1.Heights, f2.Heights);
    }

    // ── PNG ──

    static byte[] Png(int width, int height, byte colourType, byte depth, Func<int, byte[]> row, byte[]? palette = null)
    {
        var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = depth;
        ihdr[9] = colourType;
        Chunk(ms, "IHDR", ihdr);
        if (palette is not null) Chunk(ms, "PLTE", palette);
        var raw = new MemoryStream();
        for (int y = 0; y < height; y++)
        {
            var r = row(y);
            // the filter of a row: Sub on odd rows, None on even ones
            if ((y & 1) == 1)
            {
                int bpp = Math.Max(1, r.Length / width);
                var f = new byte[r.Length];
                for (int i = 0; i < r.Length; i++) f[i] = (byte)(r[i] - (i >= bpp ? r[i - bpp] : 0));
                raw.WriteByte(1);
                raw.Write(f);
            }
            else
            {
                raw.WriteByte(0);
                raw.Write(r);
            }
        }
        var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Optimal, leaveOpen: true)) zs.Write(raw.ToArray());
        Chunk(ms, "IDAT", z.ToArray());
        Chunk(ms, "IEND", []);
        return ms.ToArray();
    }

    static void Chunk(Stream s, string type, byte[] data)
    {
        var head = new byte[8];
        BinaryPrimitives.WriteInt32BigEndian(head, data.Length);
        for (int i = 0; i < 4; i++) head[4 + i] = (byte)type[i];
        s.Write(head);
        s.Write(data);
        uint crc = Crc(head.AsSpan(4).ToArray().Concat(data));
        var c = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(c, crc);
        s.Write(c);
    }

    static uint Crc(IEnumerable<byte> bytes)
    {
        uint c = 0xFFFFFFFF;
        foreach (var b in bytes)
        {
            c ^= b;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        }
        return c ^ 0xFFFFFFFF;
    }

    /// <summary>
    /// The PNG reader keeps a 16-bit gray picture's 16 bits, reads 8-bit gray, palette and RGBA pictures and undoes the row filters.
    /// </summary>
    [Fact]
    public void ThePngReaderKeepsSixteenBits()
    {
        var g16 = PngDecoder.Decode(Png(3, 2, 0, 16, y => y == 0 ? [0x00, 0x00, 0x80, 0x01, 0xFF, 0xFF] : [0x12, 0x34, 0x00, 0x10, 0xAB, 0xCD]));
        Assert.Equal((3, 2, 16), (g16.Width, g16.Height, g16.BitDepth));
        Assert.Equal(0x8001, g16.Pixel(1, 0).R);
        Assert.Equal(0xABCD, g16.Pixel(2, 1).B);
        Assert.Equal(0x0010 / 65535.0, g16.Gray(1, 1), 12);
        Assert.Equal(1.0, g16.Gray(2, 0), 12);

        var g8 = PngDecoder.Decode(Png(4, 2, 0, 8, y => [(byte)(10 * y), 20, 200, 255]));
        Assert.Equal(8, g8.BitDepth);
        Assert.Equal(200 / 255.0, g8.Gray(2, 1), 12);
        Assert.Equal(10 / 255.0, g8.Gray(0, 1), 12);

        var rgba = PngDecoder.Decode(Png(2, 2, 6, 8, y => [255, 0, 0, 255, 0, 0, (byte)(255 - y), 255]));
        Assert.Equal(0xFFFF0000u, rgba.Argb(0, 1));
        Assert.Equal(0xFF0000FEu, rgba.Argb(1, 1));

        var pal = PngDecoder.Decode(Png(4, 1, 3, 2, _ => [0b00_01_10_11], [0, 0, 0, 255, 255, 255, 0, 255, 0, 0, 0, 255]));
        Assert.Equal(0xFF000000u, pal.Argb(0, 0));
        Assert.Equal(0xFFFFFFFFu, pal.Argb(1, 0));
        Assert.Equal(0xFF00FF00u, pal.Argb(2, 0));
        Assert.Equal(0xFF0000FFu, pal.Argb(3, 0));
    }

    static RasterImage Gray8(int width, int height, Func<int, int, int> value)
    {
        var rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                rgba[i] = rgba[i + 1] = rgba[i + 2] = (byte)value(x, y);
                rgba[i + 3] = 255;
            }
        return RasterImage.FromRgba8(width, height, rgba);
    }

    /// <summary>
    /// A picture of the grid's size gives each vertex its pixel's gray between the heights of black and white, rounded; another size
    /// is sampled bilinearly with the corners on the corners.
    /// </summary>
    [Fact]
    public void AHeightmapGivesExactHeights()
    {
        var image = Gray8(5, 3, (x, y) => (x * 51 + y * 100) % 256);
        Assert.Equal(-1000, Heightmap.HeightAt(image, 0, 0, 5, 3, -1000, 4100));
        Assert.Equal(-1000 + 51 * 20, Heightmap.HeightAt(image, 1, 0, 5, 3, -1000, 4100));
        Assert.Equal(-1000 + 204 * 20, Heightmap.HeightAt(image, 4, 0, 5, 3, -1000, 4100));
        Assert.Equal(4100, Heightmap.HeightAt(Gray8(1, 1, (_, _) => 255), 0, 0, 1, 1, -1000, 4100));
        Assert.Equal(-1000 + (2 * 51 + 200) % 256 * 20, Heightmap.HeightAt(image, 2, 2, 5, 3, -1000, 4100));
        // white below black turns the picture over; half steps round away from zero
        Assert.Equal(1, Heightmap.HeightOf(0.5, 0, 1));
        Assert.Equal(-1, Heightmap.HeightOf(0.5, 0, -1));
        Assert.Equal(300, Heightmap.HeightOf(0.0, 300, -300));
        // a 2 × 2 picture over a 3 × 3 grid: the corners exact, the middle the mean
        var small = Gray8(2, 2, (x, y) => x == 1 && y == 1 ? 255 : 0);
        Assert.Equal(0, Heightmap.HeightAt(small, 0, 0, 3, 3, 0, 1000));
        Assert.Equal(1000, Heightmap.HeightAt(small, 2, 2, 3, 3, 0, 1000));
        Assert.Equal(250, Heightmap.HeightAt(small, 1, 1, 3, 3, 0, 1000));
        Assert.Equal(500, Heightmap.HeightAt(small, 2, 1, 3, 3, 0, 1000));
    }

    static byte[] Export(World world)
    {
        var m = world.ExportMapPart(world.StartClock);
        m.UidCounter = 0;
        return S2mWriter.Write(m);
    }

    /// <summary>
    /// Apply heightmap sets every vertex in Where to its height, and only those; Collect names exactly the vertices that change; the
    /// edit undone gives the map part back to the byte, redone the heights again.
    /// </summary>
    [Fact]
    public void ApplyHeightmapIsOneUndoStep()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var before = Export(world);
        int vw = map.VertexWidth, vh = map.VertexHeight;
        var image = Gray8(vw, vh, (x, y) => (x * 3 + y * 5) % 256);
        var where = EditScope.WholeMap(map.Width, map.Height);
        var changes = Heightmap.Changes(map, where, image, 0, 25500);
        int heightsBefore = map.HeightAt(new FinePos(7, 9));

        edit.Begin("heightmap");
        int changed = Heightmap.Apply(edit, where, image, 0, 25500);
        var record = edit.End();
        Assert.Equal(changes.Count, changed);
        Assert.True(changed > vw * vh / 2, $"{changed} vertices");
        for (int y = 0; y < vh; y += 7)
            for (int x = 0; x < vw; x += 5)
                Assert.Equal((x * 3 + y * 5) % 256 * 100, map.HeightAt(new FinePos(x, y)));
        var after = Export(world);
        world.TakeEvents();

        edit.Undo(record);
        Assert.Equal(heightsBefore, map.HeightAt(new FinePos(7, 9)));
        Assert.Equal(before, Export(world));
        edit.Redo(record);
        Assert.Equal(after, Export(world));
    }

    /// <summary>
    /// The noise generator on a map with its default parameters (the original's constructor, S 006b0e60) is Perlin noise of 8 octaves
    /// times 1000 on every vertex: fixed by its parameters, and one undo step.
    /// </summary>
    [Fact]
    public void TheNoiseGeneratorRunsOnAMap()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var before = Export(world);
        var g = new NoiseGenerator();
        var values = new GeneratorValues(g.Parameters);
        values.Set("octaves", 4L);
        values.Set("scalex", 5.0);
        values.Set("scaley", 5.0);
        values.Set("height", 3000L);
        values.Set("bias", -0.6);
        var frame = VertexFrame.For((0.5f, 0.0025f, 0.4330127f), map.VertexWidth, map.VertexHeight);
        edit.Begin("noise");
        Assert.Null(g.Generate(new GeneratorRun(edit, EditScope.WholeMap(map.Width, map.Height), values, MatchKit.Registry, frame, _ => throw new IOException())));
        var record = edit.End();
        Assert.True(record.Changed > 1000);
        var s = NoiseGenerator.Settings(values);
        int w = map.VertexWidth - 1, h = map.VertexHeight - 1;
        Assert.Equal((int)((float)(3000 * OriginalNoise.Perlin(s.Noise, 12 * (5f / w), 40 * (5f / h))) + 0.5f), map.HeightAt(new FinePos(12, 40)));
        edit.Undo(record);
        Assert.Equal(before, Export(world));
    }

    static RasterImage Rgba(int width, int height, Func<int, int, uint> argb)
    {
        var rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                uint c = argb(x, y);
                int i = (y * width + x) * 4;
                rgba[i] = (byte)(c >> 16);
                rgba[i + 1] = (byte)(c >> 8);
                rgba[i + 2] = (byte)c;
                rgba[i + 3] = (byte)(c >> 24);
            }
        return RasterImage.FromRgba8(width, height, rgba);
    }

    /// <summary>
    /// The Infomap (S 006033d0, S 00603d60) from two pictures: the blue channel's heights, the bands' patterns (snow on the top, sea
    /// ground at the water), coal under red, one start position per cell under white (the original adds one per pixel), the same map
    /// for the same seed; one undo step that gives the map part back to the byte.
    /// </summary>
    [Fact]
    public void TheInfomapMakesAMapFromTwoPictures()
    {
        if (!MatchKit.Available) return;
        byte[] Run(out World world, out EditRecord record, out MapEditing edit, out byte[] before)
        {
            world = Open("MP_2P_steinfjord");
            edit = new MapEditing(world);
            before = Export(world);
            int size = 97;
            // blue from 0 to 255 across, the top rows white-blue (snow)
            var info = Rgba(size, size, (x, y) => 0xFF000000u | (uint)(y < 8 ? 255 : x * 255 / (size - 1)));
            var land = Rgba(size, size, (x, y) => y is >= 40 and < 56 ? x switch
            {
                >= 60 and < 68 => 0xFFFF0000u,
                >= 68 and < 76 => 0xFFFFFFFFu,
                >= 76 and < 84 => 0xFF00FF00u,
                >= 84 and < 92 => 0xFF0000FFu,
                _ => 0xFF000000u,
            } : 0xFF000000u);
            var g = new InfomapGenerator();
            var values = new GeneratorValues(g.Parameters);
            values.Set("infomap", "info");
            values.Set("landmap", "land");
            var map = world.System<MapSystem>();
            var run = new GeneratorRun(edit, EditScope.WholeMap(map.Width, map.Height), values, MatchKit.Registry,
                VertexFrame.For((0.5f, 0.0025f, 0.4330127f), map.VertexWidth, map.VertexHeight), p => p == "info" ? info : land);
            int starts = edit.StartPositions.Count;
            edit.Begin("infomap");
            Assert.Null(g.Generate(run));
            record = edit.End();
            foreach (var n in run.Notes) output.WriteLine(n);
            // a start position per cell under white, not one per pixel as in the original
            var white = new HashSet<MapPos>();
            for (int y = 40; y < 56; y++)
                for (int x = 68; x < 76; x++)
                    white.Add(HexGrid.CellOfVertex(new FinePos(x, y)));
            Assert.Equal(starts + white.Count, edit.StartPositions.Count);
            // pixel (x, y) is vertex (x, y): blue 255 at the right edge of the gradient, the top rows snow
            int hx = map.HeightAt(new FinePos(96, 50));
            Assert.InRange(hx, (int)((255 - 90) / 255f * 30000f) - 200, (int)((255 - 90) / 255f * 30000f) + 200);
            int PatternAt(FinePos v) => map.Patterns[HexGrid.CellOfVertex(v).Y * map.Width + HexGrid.CellOfVertex(v).X];
            Assert.Equal(0x0FADE0FF, PatternAt(new FinePos(48, 2)));
            Assert.Equal(unchecked((int)0xCAFECAFF), PatternAt(new FinePos(62, 46)));
            return Export(world);
        }
        var first = Run(out var world, out var record, out var edit, out var before);
        var second = Run(out _, out _, out _, out _);
        Assert.Equal(first, second);
        Assert.NotEqual(before, first);
        world.TakeEvents();
        edit.Undo(record);
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// A generator's values keep as a preset's content and come back from it; the presets of a generator are of kind
    /// <c>generator.&lt;id&gt;</c>.
    /// </summary>
    [Fact]
    public void GeneratorValuesKeepAsPresets()
    {
        var g = new NoiseGenerator();
        var v = new GeneratorValues(g.Parameters);
        v.Set("mode", 2L);
        v.Set("gain", 0.625);
        v.Set("seed", 123456789L);
        var x = v.Save(NoiseGenerator.Id);
        var back = new GeneratorValues(g.Parameters);
        back.Load(XElement.Parse(x.ToString()));
        Assert.Equal(2, back.Integer("mode"));
        Assert.Equal(0.625f, back.Number("gain"));
        Assert.Equal(123456789u, back.Seed("seed"));
        Assert.Equal(TerrainMode.Fbm, NoiseGenerator.Settings(back).Mode);
        Assert.Equal("generator.core.mapeditor.noise", MapGenerators.PresetKind(NoiseGenerator.Id));
        Assert.Equal(TerrainSettings.Defaults, NoiseGenerator.Settings(new GeneratorValues(g.Parameters)));
    }
}

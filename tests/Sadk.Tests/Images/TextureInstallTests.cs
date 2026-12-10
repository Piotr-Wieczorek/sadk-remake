using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Sadk.Convert;
using Sadk.Formats.Images;
using Xunit.Abstractions;

namespace Sadk.Tests.Images;

/// <summary>
/// A fact that needs the original installation (<c>SADK_INSTALL</c>, the retail folders or <c>~/sadk_game</c>).
/// </summary>
public sealed class InstallFactAttribute : FactAttribute
{
    public static string? Root => Installation.KnownLocations().FirstOrDefault(Installation.LooksLikeInstall);

    public InstallFactAttribute()
    {
        if (Root is null) Skip = "no installation of the original (SADK_INSTALL or ~/sadk_game)";
    }
}

/// <summary>
/// Runs every texture and image job over the installation and checks the outputs against their sources: unchanged
/// textures byte for byte, expansions texel for texel, BC1 → BC7 alpha exactly, normal maps to BC5 within 40 steps,
/// chains complete except for UI textures and colour-index maps, PNGs texel for texel. The converted tree goes to <c>SADK_TEST_OUTPUT</c> (kept) or to
/// the test's own folder (deleted afterwards).
/// </summary>
public class TextureInstallTests
{
    readonly ITestOutputHelper output;

    public TextureInstallTests(ITestOutputHelper output) => this.output = output;

    [Heavy]
    [InstallFact]
    public void ConvertsEveryTextureAndImage()
    {
        var install = Installation.Open(InstallFactAttribute.Root!);
        var keep = Environment.GetEnvironmentVariable("SADK_TEST_OUTPUT");
        var root = keep ?? Path.Combine(AppContext.BaseDirectory, "texture-conversion");
        if (Directory.Exists(Path.Combine(root, "data"))) Directory.Delete(Path.Combine(root, "data"), true);
        try
        {
            Run(install, root);
        }
        finally
        {
            if (keep is null && Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    void Run(Installation install, string root)
    {
        var report = new ConversionReport();
        var jobs = Converter.Plan(install, report).Where(j => j.Kind is "texture" or "image").ToList();
        var ctx = new ConversionContext(install, root, report);
        var failures = new ConcurrentBag<string>();
        var clock = Stopwatch.StartNew();
        Parallel.ForEach(jobs.OrderByDescending(j => j.Weight), job =>
        {
            try { job.Run(ctx); }
            catch (Exception e) { failures.Add($"{job.Name}: {e.Message}"); }
        });
        var convertTime = clock.Elapsed;

        // every output checked against its source
        var formats = new ConcurrentDictionary<string, (int Count, long Bytes)>();
        var problems = new ConcurrentBag<string>();
        var errors = new ConcurrentDictionary<string, (int Opaque, int Transparent)>();
        Parallel.ForEach(jobs, job =>
        {
            var src = job.Sources[0];
            foreach (var o in ctx.OutputsOf(job))
            {
                var bytes = File.ReadAllBytes(Path.Combine(root, o.Path));
                string key = Path.GetExtension(o.Path).Equals(".dds", StringComparison.OrdinalIgnoreCase) ? "dds " + DdsFile.Parse(bytes).Format : "png";
                if (key == "png") key += " " + (PngTestDecoder.Decode(bytes).ColorType switch { 0 => "grey", 2 => "RGB", _ => "RGBA" });
                formats.AddOrUpdate(key, (1, bytes.Length), (_, v) => (v.Count + 1, v.Bytes + bytes.Length));
                try
                {
                    if (job.Kind == "texture") CheckTexture(install.Read(src), src, bytes, errors);
                    else CheckImage(install.Read(src), src, bytes);
                }
                catch (Exception e) { problems.Add($"{o.Path}: {e.Message}"); }
            }
        });

        var outputs = jobs.SelectMany(j => ctx.OutputsOf(j)).Select(o => o.Path).ToList();
        var collisions = outputs.GroupBy(p => p, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        long total = formats.Values.Sum(v => v.Bytes);

        var w = new StringBuilder();
        w.AppendLine($"jobs: {jobs.Count(j => j.Kind == "texture")} texture, {jobs.Count(j => j.Kind == "image")} image; outputs {outputs.Count}, {total / 1048576.0:F1} MiB; conversion {convertTime.TotalSeconds:F1} s on {Environment.ProcessorCount} threads");
        foreach (var (k, v) in formats.OrderBy(f => f.Key, StringComparer.Ordinal)) w.AppendLine($"  {k}: {v.Count} ({v.Bytes / 1048576.0:F1} MiB)");
        foreach (var topic in new[] { "texture: BC1 with alpha → BC7", "texture: normal map → BC5", "texture: normal map kept as A8R8G8B8", "texture: mip chain completed", "texture: expanded to A8R8G8B8", "texture: cube map kept", "texture: BMP inside a .dds → .png" })
            w.AppendLine($"{topic}: {report.Count(topic)}");
        foreach (var (label, pick) in new (string, Func<(int Opaque, int Transparent), int>)[]
                 { ("on opaque texels", e => e.Opaque), ("of transparent texels from black", e => e.Transparent) })
        {
            var errs = errors.Values.Select(pick).Order().ToList();
            if (errs.Count == 0) continue;
            w.AppendLine($"BC7 largest colour error {label}, per texture: max {errs[^1]}, median {errs[errs.Count / 2]}; " +
                         string.Join(", ", errs.GroupBy(e => e switch { 0 => "0", <= 4 => "1-4", <= 8 => "5-8", <= 16 => "9-16", <= 32 => "17-32", <= 64 => "33-64", _ => ">64" })
                             .Select(g => $"{g.Key}: {g.Count()}")));
        }
        foreach (var (p, e) in errors.OrderByDescending(e => e.Value.Opaque).ThenBy(e => e.Key, StringComparer.Ordinal).Take(8))
            w.AppendLine($"  {e.Opaque,3} / {e.Transparent,3}  {p}");
        foreach (var (topic, lines) in report.Topics.Where(t => t.Topic.StartsWith("texture: mip")))
            foreach (var g in lines.GroupBy(l => l[(l.IndexOf(": ") + 2)..l.IndexOf(',', l.IndexOf(": "))]))
                w.AppendLine($"  completed in {g.Key}: {g.Count()}");
        w.AppendLine($"failures: {failures.Count}, check problems: {problems.Count}, path collisions: {collisions.Count}");
        foreach (var f in failures.Concat(problems).Concat(collisions).Order().Take(40)) w.AppendLine("  " + f);
        output.WriteLine(w.ToString());
        File.WriteAllText(Path.Combine(root, "texture-summary.txt"), w.ToString());

        Assert.Empty(failures);
        Assert.Empty(problems);
        Assert.Empty(collisions);
        Assert.Equal(1050, jobs.Count(j => j.Kind == "texture"));
        Assert.Equal(234, report.Count("texture: BC1 with alpha → BC7"));
        Assert.Equal(6, report.Count("texture: normal map → BC5"));   // five terrain patterns' maps (z rebuilt by Godot) and simple_crossing_n
        Assert.Equal(25, report.Count("texture: normal map kept as A8R8G8B8"));
        Assert.Equal(2, report.Count("texture: cube map kept"));
        Assert.All(formats.Keys.Where(k => k.StartsWith("dds")), k => Assert.Contains(k, new[] { "dds Dxt1", "dds Dxt3", "dds Dxt5", "dds A8R8G8B8", "dds Bc7", "dds Bc5" }));
    }

    static void CheckTexture(byte[] source, string path, byte[] output, ConcurrentDictionary<string, (int, int)> errors)
    {
        if (BmpImage.IsBmp(source))
        {
            var bmp = BmpImage.Parse(source);
            var png = PngTestDecoder.Decode(output);
            Assert.Equal(PngWriter.Encode(RgbaImage.FromArgb(bmp.Width, bmp.Height, bmp.Argb), PngColorType.Rgb), output);
            Assert.Equal((bmp.Width, bmp.Height, 2), (png.Width, png.Height, png.ColorType));
            return;
        }
        var s = DdsFile.Parse(source);
        var o = DdsFile.Parse(output);
        if (s.IsCubeMap) { Assert.Equal(source, output); return; }
        bool ui = Sadk.Convert.Jobs.TextureJobRules.IsUiTexture(path), index = Sadk.Convert.Jobs.TextureJobRules.IsColourIndexMap(path);
        int full = MipChain.FullLength(s.Width, s.Height);
        Assert.Equal(ui || index ? s.LevelCount : full, o.LevelCount);
        Assert.Equal((s.Width, s.Height), (o.Width, o.Height));
        if (index) Assert.Equal(DdsFormat.A8R8G8B8, o.Format);
        if (o.Format == s.Format && o.LevelCount == s.LevelCount) Assert.Equal(source, output);
        int err = 0, transparent = 0;
        for (int i = 0; i < s.LevelCount; i++)
        {
            if (o.Format == s.Format) { Assert.Equal(s.Levels[i], o.Levels[i]); continue; }
            var a = s.DecodeLevel(i);
            var b = o.DecodeLevel(i);
            if (s.Format == DdsFormat.Dxt1)
            {
                Assert.Equal(DdsFormat.Bc7, o.Format);
                for (int t = 0; t < a.Pixels.Length; t += 4)
                {
                    if (a.Pixels[t + 3] != b.Pixels[t + 3]) throw new Exception($"level {i}: alpha differs at texel {t / 4}");
                    for (int k = 0; k < 3; k++)
                        if (a.Pixels[t + 3] != 0) err = Math.Max(err, Math.Abs(a.Pixels[t + k] - b.Pixels[t + k]));
                        else transparent = Math.Max(transparent, b.Pixels[t + k]);
                }
            }
            else if (o.Format == DdsFormat.Bc5)
            {
                for (int t = 0; t < a.Pixels.Length; t += 4)
                {
                    if (a.Pixels[t + 3] != 255) throw new Exception($"level {i}: BC5 over a texel with alpha {a.Pixels[t + 3]}");
                    for (int k = 0; k < 2; k++)
                        if (Math.Abs(a.Pixels[t + k] - b.Pixels[t + k]) > 40) throw new Exception($"level {i}: BC5 differs by more than 40 at texel {t / 4}");
                }
            }
            else
            {
                Assert.Equal(DdsFormat.A8R8G8B8, o.Format);
                Assert.True(a.Pixels.AsSpan().SequenceEqual(b.Pixels), $"level {i}: expansion differs");
            }
        }
        if (s.Format == DdsFormat.Dxt1 && o.Format == DdsFormat.Bc7) errors[path] = (err, transparent);
    }

    static void CheckImage(byte[] source, string path, byte[] output)
    {
        if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) { Assert.Equal(source, output); PngTestDecoder.Decode(output); return; }
        var png = PngTestDecoder.Decode(output);
        RgbaImage img;
        int type;
        if (path.EndsWith(".tga", StringComparison.OrdinalIgnoreCase))
        {
            var tga = TgaImage.Parse(source);
            img = RgbaImage.FromArgb(tga.Width, tga.Height, tga.Argb);
            type = tga.Greyscale ? 0 : tga.PixelDepth == 32 ? 6 : 2;
        }
        else
        {
            var bmp = BmpImage.Parse(source);
            img = RgbaImage.FromArgb(bmp.Width, bmp.Height, bmp.Argb);
            type = 2;
        }
        Assert.Equal((img.Width, img.Height, type), (png.Width, png.Height, png.ColorType));
        int bpp = type == 0 ? 1 : type == 2 ? 3 : 4;
        for (int t = 0; t < img.Width * img.Height; t++)
            for (int k = 0; k < bpp; k++)
                if (img.Pixels[t * 4 + k] != png.Samples[t * bpp + k]) throw new Exception($"texel {t} differs");
    }
}

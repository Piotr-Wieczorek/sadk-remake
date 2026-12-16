using System.Diagnostics;
using Pbr.Core;
using Sadk.Formats.Images;
using Pbr.Upscale;
using Microsoft.ML.OnnxRuntime;

// Prototype runner: generates PBR maps for a few textures and upscales a few icons, writing PNGs to out/.
// usage: Pbr.Proto <converted data\game folder> <out folder>
// The converted install's game folder: the argument, or the first conversion in the remake's user folder
// (%LOCALAPPDATA%\sadk-remake on Windows, ~/.local/share/sadk-remake on Linux).
string data = args.Length > 0 && args[0] != "" ? args[0] : FindConverted();
string outDir = args.Length > 1 ? args[1] : Path.GetFullPath("out");

if (Environment.GetEnvironmentVariable("PBR_BENCH") is string refDir)
{
    // Per-stage timings (best of 3) on a 512² building atlas, a 1024² ground texture and the same tiled to 4096², and the
    // maps compared with a saved reference (PBR_BENCH_SAVE=1 saves them): the largest difference in 8-bit steps.
    var rock = FloatImage.Load(Path.Combine(data, "map", "textures", "z_rock_00.dds"));
    var big = new FloatImage(rock.Width * 4, rock.Height * 4, rock.Channels, rock.Srgb);
    for (int c = 0; c < rock.Channels; c++)
        for (int y = 0; y < big.Height; y++)
            Array.Copy(rock.Planes[c], (y % rock.Height) * rock.Width, big.Planes[c], y * big.Width + 0, rock.Width);
    for (int c = 0; c < rock.Channels; c++)
        for (int y = 0; y < big.Height; y++)
            for (int k = 1; k < 4; k++) Array.Copy(big.Planes[c], y * big.Width, big.Planes[c], y * big.Width + k * rock.Width, rock.Width);
    var cases = new (string Name, FloatImage Img, bool Wrap)[]
    {
        ("bakery512", FloatImage.Load(Path.Combine(data, "buildings", "PB_B_Bakery01.dds")), false),
        ("rock1024", rock, true),
        ("rock4096", big, true),
    };
    bool save = Environment.GetEnvironmentVariable("PBR_BENCH_SAVE") == "1";
    Directory.CreateDirectory(refDir);
    Console.WriteLine($"Vector<float>: {System.Numerics.Vector<float>.Count} lanes, accelerated {System.Numerics.Vector.IsHardwareAccelerated}, {Environment.ProcessorCount} logical cores");
    foreach (var (name, img, wrap) in cases)
    {
        FloatImage? b = null, h = null, n = null, ao = null, r = null;
        var times = new Dictionary<string, long>();
        void Time(string stage, Action a)
        {
            long best = long.MaxValue;
            for (int i = 0; i < 3; i++) { var t = Stopwatch.StartNew(); a(); best = Math.Min(best, t.ElapsedMilliseconds); }
            times[stage] = best;
        }
        Time("luminance", () => Filters.Luminance(img));
        Time("delight", () => b = Generators.Delight(img, new(), wrap));
        Time("height", () => h = Generators.Height(b!, new(), wrap));
        Time("normal", () => n = Generators.Normal(h!, new(), wrap));
        Time("ao", () => ao = Generators.AmbientOcclusion(h!, new(), wrap));
        Time("roughness", () => r = Generators.Roughness(b!, new(), wrap));
        long total = times["delight"] + times["height"] + times["normal"] + times["ao"] + times["roughness"];
        Console.WriteLine($"{name}: total {total} ms  (" + string.Join(", ", times.Select(kv => $"{kv.Key} {kv.Value}")) + ")");
        foreach (var (map, f) in new[] { ("base", b!), ("height", h!), ("normal", n!), ("ao", ao!), ("roughness", r!) })
        {
            string file = Path.Combine(refDir, $"{name}_{map}.bin");
            var flat = f.Planes.Take(Math.Min(3, f.Channels)).SelectMany(p => p).ToArray();
            if (save) { var bytes = new byte[flat.Length * 4]; Buffer.BlockCopy(flat, 0, bytes, 0, bytes.Length); File.WriteAllBytes(file, bytes); continue; }
            if (!File.Exists(file)) continue;
            var refBytes = File.ReadAllBytes(file); var refv = new float[refBytes.Length / 4]; Buffer.BlockCopy(refBytes, 0, refv, 0, refBytes.Length);
            float max = 0; double sum = 0; int over = 0;
            for (int i = 0; i < flat.Length; i++) { float d = Math.Abs(flat[i] - refv[i]) * 255; max = Math.Max(max, d); sum += d; if (d > 1) over++; }
            Console.WriteLine($"   {map}: max {max:F3} / mean {sum / flat.Length:F4} 8-bit steps, {over} values over 1 step");
        }
    }
    return;
}

if (Environment.GetEnvironmentVariable("PBR_MONTAGE") is string montSpec)
{
    // name,x,y,w,h (1x pixels) -> a 2-column grid of the same 4x crop: original (nearest), lanczos, then each model in models.json order.
    var a = montSpec.Split(',');
    string mname = a[0]; int mx = int.Parse(a[1]), my = int.Parse(a[2]), mw = int.Parse(a[3]), mh = int.Parse(a[4]);
    string bake = Path.Combine(outDir, Environment.GetEnvironmentVariable("PBR_BAKE_SET") == "textures" ? "texbake" : Path.Combine("ui", "bake"));
    var slugs = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(bake, "models.json"))).RootElement.EnumerateArray().Select(e => e.GetProperty("slug").GetString()!).ToList();
    var panels = new List<FloatImage> { Filters.ResizeNearest(FloatImage.Load(Path.Combine(bake, "orig", mname + ".png")).Crop(mx, my, mw, mh), mw * 4, mh * 4) };
    panels.AddRange(slugs.Select(sl => FloatImage.Load(Path.Combine(bake, sl, mname + "_x4.png")).Crop(mx * 4, my * 4, mw * 4, mh * 4)));
    int pw = mw * 4, ph = mh * 4, gap = 6, rows = (panels.Count + 1) / 2;
    var grid = new FloatImage(2 * pw + gap, rows * (ph + gap), 3);
    for (int k = 0; k < panels.Count; k++)
    {
        int ox = (k % 2) * (pw + gap), oy = (k / 2) * (ph + gap);
        var pn = panels[k];
        for (int y = 0; y < ph; y++) for (int x = 0; x < pw; x++)
        {
            int i = y * pw + x; float al = pn.Channels == 4 ? pn.Planes[3][i] : 1;
            for (int c = 0; c < 3; c++) grid.Planes[c][(oy + y) * grid.Width + ox + x] = pn.Planes[c][i] * al + 0.12f * (1 - al);
        }
    }
    grid.SavePng(Path.Combine(bake, $"montage_{mname}_{mx}_{my}.png"));
    Console.WriteLine("order: original (nearest), " + string.Join(", ", slugs));
    return;
}

if (Environment.GetEnvironmentVariable("PBR_BAKE") is string bakeSpec)
{
    // Bake-off: "slug=label=path;..." (.pth converted in code, .onnx run as it is) over a fixed set of UI textures.
    string[] names = ["ui_mouse", "ui_menus", "ui_buildings2008", "ui_buffs", "ui_ingame", "ui_ingame2", "ui_ingame3", "ui_ingame4", "ui_ingame5", "ui_ingame6"];
    string gfx = Path.Combine(data, "gfx");
    // PBR_BAKE_SET=textures: the demo textures (their originals as the first comparison loaded them), tileable ones wrap-padded.
    bool texSet = Environment.GetEnvironmentVariable("PBR_BAKE_SET") == "textures";
    if (texSet) names = ["bakery", "stone_wall", "door", "rock_ground", "pavement_ground"];
    var imgs = names.Select(n => (Name: n, Img: texSet ? FloatImage.Load(Path.Combine(outDir, n, "original.png"))
        : FloatImage.Load(Directory.GetFiles(gfx, n + ".*").First()))).ToList();
    string bakeOut = Path.Combine(outDir, texSet ? "texbake" : Path.Combine("ui", "bake"));
    foreach (var (n, img) in imgs) img.SavePng(Path.Combine(bakeOut, "orig", n + ".png"));
    var specs = bakeSpec.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(e => e.Split('=', 3)).ToList();
    double totalPx = specs.Count * imgs.Sum(i => (double)i.Img.Width * i.Img.Height), donePx = 0;
    var all = Stopwatch.StartNew();
    var meta = new List<string>();
    foreach (var sp in specs)
    {
        string slug = sp[0], label = sp[1], path = sp[2];
        byte[] onnx = path.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase) ? File.ReadAllBytes(path) : EsrganOnnx.Build(PthReader.Read(path));
        using var up = new Upscaler(onnx, Runtime());
        Console.WriteLine($"--- {label}: input {up.InputName} [{string.Join(",", up.InputShape)}]");
        var mw = Stopwatch.StartNew();
        foreach (var (n, img) in imgs)
        {
            var x4 = up.Upscale(img, texSet && n.EndsWith("_ground"));
            x4.SavePng(Path.Combine(bakeOut, slug, n + "_x4.png"));
            Filters.ResizeLanczos(x4, img.Width * 2, img.Height * 2).SavePng(Path.Combine(bakeOut, slug, n + "_x2.png"));
            donePx += (double)img.Width * img.Height;
            double eta = all.Elapsed.TotalSeconds / donePx * (totalPx - donePx);
            Console.WriteLine($"{donePx / totalPx * 100,5:F1} %  {label} {n}  elapsed {all.Elapsed:mm\\:ss}  left ~{TimeSpan.FromSeconds(eta):mm\\:ss}");
        }
        meta.Add($"{{\"slug\":\"{slug}\",\"label\":\"{label}\",\"seconds\":{mw.Elapsed.TotalSeconds:F0}}}");
    }
    // Lanczos as the classic baseline.
    foreach (var (n, img) in imgs)
    {
        Filters.ResizeLanczos(img, img.Width * 4, img.Height * 4).SavePng(Path.Combine(bakeOut, "lanczos", n + "_x4.png"));
        Filters.ResizeLanczos(img, img.Width * 2, img.Height * 2).SavePng(Path.Combine(bakeOut, "lanczos", n + "_x2.png"));
    }
    meta.Insert(0, "{\"slug\":\"lanczos\",\"label\":\"Lanczos-3 (no AI)\",\"seconds\":0}");
    string earlier = Environment.GetEnvironmentVariable("PBR_BAKE_KEEP") ?? "";
    foreach (var keep in earlier.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(e => e.Split('=')))
        meta.Insert(1, $"{{\"slug\":\"{keep[0]}\",\"label\":\"{keep[1]}\",\"seconds\":{keep[2]}}}");
    File.WriteAllText(Path.Combine(bakeOut, "models.json"), "[" + string.Join(",", meta) + "]");
    File.WriteAllText(Path.Combine(bakeOut, "images.json"), "[" + string.Join(",", imgs.Select(i => $"{{\"name\":\"{i.Name}\",\"w\":{i.Img.Width},\"h\":{i.Img.Height}}}")) + "]");
    Console.WriteLine($"done in {all.Elapsed:mm\\:ss}");
    return;
}

if (Environment.GetEnvironmentVariable("PBR_UI_MODEL") is string uiModel)
{
    // Batch: every UI image of the install (atlases, icons, cursors, dialogs) through the model, with progress and a time estimate.
    string gfx = Path.Combine(data, "gfx");
    string[] skip = ["ui_briefing_screen", "uiloading", "ui_loadingscreen", "ui_background", "ui_mask", "uishipmask", "logo",
                     "particles_texture", "sphere_normal", "decals", "extro", "ubisoft", "funatics", "uitip"];
    var files = Directory.GetFiles(gfx).Where(f => f.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        .Where(f => !skip.Any(k => Path.GetFileName(f).ToLowerInvariant().Contains(k))).OrderBy(f => f).ToList();
    // PBR_UI_ONLY=ui_mouse,ui_ingame: only the files whose names start with one of these (case ignored)
    if (Environment.GetEnvironmentVariable("PBR_UI_ONLY") is string only)
    {
        var prefixes = only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        files = files.Where(f => prefixes.Any(p => Path.GetFileName(f).StartsWith(p, StringComparison.OrdinalIgnoreCase))).ToList();
    }
    var imgs = files.Select(f => (File: f, Img: FloatImage.Load(f))).ToList();
    double totalPx = imgs.Sum(i => (double)i.Img.Width * i.Img.Height), donePx = 0;
    string uiOut = Path.Combine(outDir, "ui");
    Directory.CreateDirectory(uiOut);
    using var up = new Upscaler(LoadModel(uiModel), Runtime());
    if (int.TryParse(Environment.GetEnvironmentVariable("PBR_TILE"), out int tileSize)) up.TileSize = tileSize;
    Console.WriteLine($"model: {Path.GetFileName(uiModel)}; {imgs.Count} images, {totalPx / 1e6:F1} M source pixels; tiles {up.TileSize} px");
    var all = Stopwatch.StartNew();
    var list = new List<string>();
    foreach (var (file, img) in imgs)
    {
        string name = Path.GetFileNameWithoutExtension(file);
        var x4 = up.Upscale(img);
        img.SavePng(Path.Combine(uiOut, name + ".png"));
        x4.SavePng(Path.Combine(uiOut, name + "_x4.png"));
        Filters.ResizeLanczos(x4, img.Width * 2, img.Height * 2).SavePng(Path.Combine(uiOut, name + "_x2.png"));
        string kind = name.StartsWith("Mousecursors") ? "Cursors" : img.Width <= 64 ? "Icons" : "Atlases and dialogs";
        list.Add($"{{\"name\":\"{name}\",\"file\":\"{Path.GetFileName(file)}\",\"w\":{img.Width},\"h\":{img.Height},\"kind\":\"{kind}\"}}");
        donePx += (double)img.Width * img.Height;
        double eta = all.Elapsed.TotalSeconds / donePx * (totalPx - donePx);
        Console.WriteLine($"[{list.Count}/{imgs.Count}] {donePx / totalPx * 100,5:F1} %  {name} {img.Width}x{img.Height}  elapsed {all.Elapsed:hh\\:mm\\:ss}  left ~{TimeSpan.FromSeconds(eta):hh\\:mm\\:ss}");
    }
    string viewer = Path.Combine(AppContext.BaseDirectory, "viewer", "ui.html");
    if (File.Exists(viewer)) File.Copy(viewer, Path.Combine(outDir, "ui.html"), true);
    File.WriteAllText(Path.Combine(uiOut, "list.json"), "[" + string.Join(",\n", list) + "]");
    Console.WriteLine($"done: {imgs.Count} images in {all.Elapsed:hh\\:mm\\:ss}, {totalPx / all.Elapsed.TotalSeconds / 1000:F1} k source pixels/s; open {Path.Combine(outDir, "ui.html")} through a local web server");
    return;
}

if (Environment.GetEnvironmentVariable("PBR_TUNE") is not null)
{
    // Blur accuracy and speed.
    var probe = Filters.Luminance(FloatImage.Load(Path.Combine(outDir, "bakery", "original.png")));
    foreach (float sg in new[] { 6f, 12f, 36f })
    {
        var ex = Filters.ExactGaussian(probe, 512, 512, sg, true); var bx = Filters.BoxGaussian(probe, 512, 512, sg, true);
        float md = 0; for (int i = 0; i < ex.Length; i++) md = Math.Max(md, Math.Abs(ex[i] - bx[i]));
        Console.WriteLine($"box vs exact, sigma {sg}: max difference {md * 255:F2} 8-bit steps");
    }
    var big = new float[4096 * 4096]; new Random(1).NextBytes(new byte[1]); for (int i = 0; i < big.Length; i++) big[i] = (i * 2654435761u % 1000) / 1000f;
    var tw = Stopwatch.StartNew(); Filters.Gaussian(big, 4096, 4096, 0.07f * 4096, true); Console.WriteLine($"4096² blur, sigma {0.07f * 4096:F0}: {tw.ElapsedMilliseconds} ms");

    static float Tilt(FloatImage n)
    {
        double s = 0; int len = n.Planes[0].Length;
        for (int i = 0; i < len; i++) { float x = n.Planes[0][i] * 2 - 1, y = n.Planes[1][i] * 2 - 1; s += Math.Sqrt(x * x + y * y); }
        return (float)(s / len);
    }
    float[] fines = [0f, 0.04f, 0.08f, 0.12f, 0.25f];
    Console.WriteLine("mean normal tilt, 4x / 1x, by fine weight: " + string.Join("  ", fines));
    foreach (var name in new[] { "bakery", "stone_wall", "door", "rock_ground", "pavement_ground" })
    {
        bool wrap = name.EndsWith("_ground");
        var one = FloatImage.Load(Path.Combine(outDir, name, "original.png"));
        var four = FloatImage.Load(Path.Combine(outDir, name, "x4", "original.png"));
        var b1 = Generators.Delight(one, new(), wrap); var b4 = Generators.Delight(four, new(), wrap);
        var line = new List<string>();
        foreach (float f in fines)
        {
            float t1 = Tilt(Generators.Normal(Generators.Height(b1, new(FineWeight: f), wrap), new(), wrap));
            tw.Restart();
            float t4 = Tilt(Generators.Normal(Generators.Height(b4, new(FineWeight: f), wrap), new(), wrap));
            line.Add($"{t4 / t1:F2} ({t1:F3}→{t4:F3}, {tw.ElapsedMilliseconds} ms)");
        }
        Console.WriteLine($"{name}: " + string.Join("  ", line));
    }
    return;
}

// (name, path relative to data, tileable, the original's own normal map if there is one)
(string Name, string Path, bool Wrap, string? GivenNormal)[] textures =
[
    ("bakery", @"buildings\PB_B_Bakery01.dds", false, null),
    ("stone_wall", @"buildings\PB_R_Stone01.png", false, null),
    ("door", @"buildings\PB_R_Wood01.png", false, null),
    ("rock_ground", @"map\textures\z_rock_00.dds", true, @"map\textures\z_rock_00_n.dds"),
    ("pavement_ground", @"map\textures\z_pavement_00.dds", true, @"map\textures\z_pavement_00_n.dds"),
];

var done = new List<(string, string, string, long)>();
foreach (var t in textures)
{
    var sw = Stopwatch.StartNew();
    var src = FloatImage.Load(Path.Combine(data, t.Path));
    if (t.Name == "door") src = src.Crop(384, 0, 256, 256); // the sheet is mostly empty; the door is its interesting part
    string dir = Path.Combine(outDir, t.Name);
    src.SavePng(Path.Combine(dir, "original.png"));

    var baseColour = Generators.Delight(src, new(), t.Wrap);
    var height = Generators.Height(baseColour, new(), t.Wrap);
    var normal = Generators.Normal(height, new(), t.Wrap);
    var ao = Generators.AmbientOcclusion(height, new(), t.Wrap);
    var rough = Generators.Roughness(baseColour, new(), t.Wrap);
    long ms = sw.ElapsedMilliseconds;
    baseColour.SavePng(Path.Combine(dir, "base.png"));
    height.SavePng(Path.Combine(dir, "height.png"));
    normal.SavePng(Path.Combine(dir, "normal.png"));
    ao.SavePng(Path.Combine(dir, "ao.png"));
    rough.SavePng(Path.Combine(dir, "roughness.png"));

    // Baseline: the remake's current generator (Sadk.Formats ReliefMaps: luminance high-passed, central differences, strength 8).
    if (ReliefMaps.IsPowerOfTwo(src.Width) && ReliefMaps.IsPowerOfTwo(src.Height))
    {
        var rgba = ToRgba(src);
        var remake = ReliefMaps.Normals(ReliefMaps.HeightFromPicture(rgba), src.Width, src.Height, 8);
        FromRgba(remake).SavePng(Path.Combine(dir, "remake_normal.png"));
    }
    if (t.GivenNormal is not null)
    {
        var given = FloatImage.Load(Path.Combine(data, t.GivenNormal));
        given.Srgb = false;
        if (given.Width != src.Width) given = Filters.ResizeLanczos(given, src.Width, src.Height, t.Wrap);
        given.SavePng(Path.Combine(dir, "given_normal.png"));
    }
    Console.WriteLine($"{t.Name}: {src.Width}x{src.Height}, maps in {ms} ms");
    done.Add((t.Name, Label(t.Name), t.Name == "door" ? $"{t.Path} @ 384,0 (256×256)" : $"{t.Path} ({src.Width}×{src.Height})", ms));
}

// Icons: dump the atlases (to pick crops), then upscale x4 by nearest and Lanczos.
(string Name, string Path, int X, int Y, int W, int H)[] icons =
[
    ("icon_military", @"gfx\uiIconMilitary.dds", 0, 0, 0, 0),
    ("icon_building", @"gfx\uiBuildings0.dds", 160, 0, 80, 80),
    ("icon_button_idea", @"gfx\uiGame.dds", 150, 294, 50, 50),
    ("icon_medallion", @"gfx\uiElements0.dds", 932, 512, 80, 80),
    ("icon_portrait", @"gfx\uiElements0.dds", 556, 710, 52, 58),
    ("icon_soldier", @"gfx\uiElements0.dds", 176, 508, 64, 88),
];
foreach (var a in new[] { @"gfx\uiBuildings0.dds", @"gfx\uiGame.dds", @"gfx\uiElements0.dds" })
    FloatImage.Load(Path.Combine(data, a)).SavePng(Path.Combine(outDir, "_atlas", Path.GetFileNameWithoutExtension(a) + ".png"));
foreach (var ic in icons)
{
    var img = FloatImage.Load(Path.Combine(data, ic.Path));
    if (ic.W > 0) img = img.Crop(ic.X, ic.Y, ic.W, ic.H);
    string dir = Path.Combine(outDir, ic.Name);
    img.SavePng(Path.Combine(dir, "original.png"));
    Filters.ResizeNearest(img, img.Width * 4, img.Height * 4).SavePng(Path.Combine(dir, "nearest4x.png"));
    Filters.ResizeLanczos(img, img.Width * 4, img.Height * 4).SavePng(Path.Combine(dir, "lanczos4x.png"));
    Console.WriteLine($"{ic.Name}: {img.Width}x{img.Height}");
}

// AI upscaling: an ESRGAN .pth converted to ONNX in code, run on DirectML (GPU) with a CPU check.
var upscaled = new List<(string Name, string Label, string Source)>();
var models = new List<(string Slug, string Label)>();
var chained = new List<(string Name, string Label, string Source)>();
// PBR_MODEL: "label=path;label=path", each an old-layout 4x ESRGAN .pth
string? spec = Environment.GetEnvironmentVariable("PBR_MODEL");
var modelSpecs = (spec ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Select(e => e.Split('=', 2)).ToList();
foreach (var dirName in icons.Select(i => i.Name).Append("up_door").Append("up_pavement_ground"))
    if (Directory.Exists(Path.Combine(outDir, dirName)))
        foreach (var f in Directory.GetFiles(Path.Combine(outDir, dirName), "ai4x*.png")) File.Delete(f);
bool first = true;
foreach (var m in modelSpecs)
{
    string label = m[0], pth = m[1];
    string slug = new string(label.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    models.Add((slug, label));
    Console.WriteLine($"--- {label}");
    var sw = Stopwatch.StartNew();
    var weights = PthReader.Read(pth);
    byte[] onnx = EsrganOnnx.Build(weights);
    Console.WriteLine($"model: {weights.Count} tensors read, ONNX {onnx.Length / 1e6:F1} MB built in {sw.ElapsedMilliseconds} ms");

    using var gpu = new Upscaler(onnx, Runtime());
    gpu.Upscale(Rgb(FloatImage.Plane(32, 32, 0.5f))); // warm-up
    foreach (var ic in icons)
    {
        string dir = Path.Combine(outDir, ic.Name);
        var img = FloatImage.Load(Path.Combine(dir, "original.png"));
        sw.Restart();
        var ai = gpu.Upscale(img);
        ai.SavePng(Path.Combine(dir, $"ai4x_{slug}.png"));
        Console.WriteLine($"{ic.Name}: AI 4x in {sw.ElapsedMilliseconds} ms (GPU), back-down difference {BackDown(ai, img):F4}");
    }

    // Textures: the door (clamped edges) and the pavement ground (tileable, wrap-padded).
    foreach (var (name, file, wrap, crop) in new[] { ("door", "door/original.png", false, 96), ("pavement_ground", "pavement_ground/original.png", true, 128) })
    {
        var img = Rgb(FloatImage.Load(Path.Combine(outDir, file)));
        sw.Restart();
        var ai = gpu.Upscale(img, wrap);
        long gms = sw.ElapsedMilliseconds;
        string dir = Path.Combine(outDir, "up_" + name);
        FloatImage Show(FloatImage f, int s) => crop > 0 ? f.Crop(0, 0, crop * s, crop * s) : f;
        if (first)
        {
            Show(img, 1).SavePng(Path.Combine(dir, "original.png"));
            Show(Filters.ResizeNearest(img, img.Width * 4, img.Height * 4), 4).SavePng(Path.Combine(dir, "nearest4x.png"));
            Show(Filters.ResizeLanczos(img, img.Width * 4, img.Height * 4, wrap), 4).SavePng(Path.Combine(dir, "lanczos4x.png"));
            upscaled.Add(("up_" + name, Label(name) + " (texture)", crop > 0 ? $"{file}, top-left {crop}×{crop} of the {img.Width}×{img.Height} result" : file));
        }
        Show(ai, 4).SavePng(Path.Combine(dir, $"ai4x_{slug}.png"));
        ai.SavePng(Path.Combine(dir, $"ai4xfull_{slug}.png"));
        string tile = wrap ? $", seam step {SeamStep(ai):F4} vs interior {InteriorStep(ai):F4}" : "";
        Console.WriteLine($"{name}: {img.Width}x{img.Height} -> {ai.Width}x{ai.Height} in {gms} ms (GPU), back-down difference {BackDown(ai, img):F4}{tile}");
    }

    if (first)
    {
        // Tiled vs single pass on the door, and a CPU run.
        var door = Rgb(FloatImage.Load(Path.Combine(outDir, "door/original.png")));
        gpu.TileSize = 512; var single = gpu.Upscale(door);
        gpu.TileSize = 96; var tiled = gpu.Upscale(door);
        float maxDiff = 0, meanDiff = 0;
        for (int c = 0; c < 3; c++)
            for (int i = 0; i < single.Planes[c].Length; i++)
            {
                float d = Math.Abs(single.Planes[c][i] - tiled.Planes[c][i]); maxDiff = Math.Max(maxDiff, d); meanDiff += d;
            }
        Console.WriteLine($"tiled (96 px, 32 overlap) vs single pass: max {maxDiff * 255:F1} / mean {meanDiff / (3 * single.Planes[0].Length) * 255:F3} 8-bit steps");
        using var cpu = new Upscaler(onnx);
        var probe = FloatImage.Load(Path.Combine(outDir, "icon_building", "original.png"));
        sw.Restart(); var cpuOut = cpu.Upscale(probe);
        float cg = 0; var gpuOut = FloatImage.Load(Path.Combine(outDir, "icon_building", $"ai4x_{slug}.png"));
        for (int i = 0; i < cpuOut.Planes[0].Length; i++) cg = Math.Max(cg, Math.Abs(cpuOut.Planes[0][i] - gpuOut.Planes[0][i]));
        Console.WriteLine($"CPU: icon_building in {sw.ElapsedMilliseconds} ms, max difference to GPU {cg * 255:F1} 8-bit steps");
    }
    if (slug == "ultrasharp")
    {
        // The chain: UltraSharp 4x first, then the PBR generators on the 4x result. The generators' parameters are relative to the
        // image size, so the same defaults apply. For the page: a 128 px crop of the source, shown at 4x, both ways.
        var crops = new Dictionary<string, (int X, int Y)>
        {
            ["bakery"] = (250, 250), ["stone_wall"] = (448, 448), ["door"] = (0, 0), ["rock_ground"] = (200, 390), ["pavement_ground"] = (0, 0),
        };
        foreach (var t in textures)
        {
            string dir = Path.Combine(outDir, t.Name);
            var src = FloatImage.Load(Path.Combine(dir, "original.png"));
            sw.Restart();
            var up = gpu.Upscale(src, t.Wrap);
            long ums = sw.ElapsedMilliseconds; sw.Restart();
            var b4 = Generators.Delight(up, new(), t.Wrap);
            var h4 = Generators.Height(b4, new(), t.Wrap);
            var n4 = Generators.Normal(h4, new(), t.Wrap);
            var ao4 = Generators.AmbientOcclusion(h4, new(), t.Wrap);
            var r4 = Generators.Roughness(b4, new(), t.Wrap);
            long gms = sw.ElapsedMilliseconds;
            string x4 = Path.Combine(dir, "x4");
            up.SavePng(Path.Combine(x4, "original.png")); b4.SavePng(Path.Combine(x4, "base.png")); h4.SavePng(Path.Combine(x4, "height.png"));
            n4.SavePng(Path.Combine(x4, "normal.png")); ao4.SavePng(Path.Combine(x4, "ao.png")); r4.SavePng(Path.Combine(x4, "roughness.png"));

            var (cx, cy) = crops[t.Name];
            const int cs = 128;
            string cdir = Path.Combine(outDir, "chain_" + t.Name);
            foreach (var map in new[] { "original", "base", "height", "normal", "ao", "roughness" })
            {
                var one = FloatImage.Load(Path.Combine(dir, map + ".png"));
                if (map != "original" && map != "base") one.Srgb = false;
                Filters.ResizeLanczos(one.Crop(cx, cy, cs, cs), cs * 4, cs * 4).SavePng(Path.Combine(cdir, "before_" + map + ".png"));
                FloatImage.Load(Path.Combine(x4, map + ".png")).Crop(cx * 4, cy * 4, cs * 4, cs * 4).SavePng(Path.Combine(cdir, "after_" + map + ".png"));
            }
            chained.Add(("chain_" + t.Name, Label(t.Name), $"{src.Width}×{src.Height} → {up.Width}×{up.Height}: upscale {ums} ms (GPU), maps {gms} ms (CPU); crop {cs}×{cs} at {cx},{cy}"));
            Console.WriteLine($"chain {t.Name}: {src.Width}x{src.Height} -> {up.Width}x{up.Height}, upscale {ums} ms, maps {gms} ms");
        }
    }
    first = false;
}

Report.Build(outDir, done, icons.Select(i => (i.Name, Label(i.Name), i.W > 0 ? $"{i.Path} @ {i.X},{i.Y} ({i.W}×{i.H})" : i.Path)).Concat(upscaled), models, chained);
Console.WriteLine(Path.Combine(outDir, "comparison.html"));

static FloatImage Rgb(FloatImage f)
{
    var o = new FloatImage(f.Width, f.Height, 3, f.Srgb);
    for (int c = 0; c < 3; c++) o.Planes[c] = f.Planes[Math.Min(c, f.Channels - 1)];
    return o;
}

// Mean absolute difference between the result box-filtered back down by 4 and the input (opaque RGB only): small when the
// weights were loaded right, since the model preserves the low frequencies.
static float BackDown(FloatImage up, FloatImage src)
{
    double sum = 0; long n = 0;
    for (int y = 0; y < src.Height; y++)
        for (int x = 0; x < src.Width; x++)
        {
            int i = y * src.Width + x;
            if (src.Channels == 4 && src.Planes[3][i] < 0.99f) continue;
            for (int c = 0; c < 3; c++)
            {
                float a = 0;
                for (int dy = 0; dy < 4; dy++) for (int dx = 0; dx < 4; dx++) a += up.Planes[c][(y * 4 + dy) * up.Width + x * 4 + dx];
                sum += Math.Abs(a / 16 - src.Planes[c][i]); n++;
            }
        }
    return (float)(sum / Math.Max(1, n));
}

// Mean step across the wrap seam (last column to first, last row to first) and between neighbouring interior columns.
static float SeamStep(FloatImage f)
{
    double s = 0; int w = f.Width, h = f.Height;
    for (int c = 0; c < 3; c++)
    {
        for (int y = 0; y < h; y++) s += Math.Abs(f.Planes[c][y * w + w - 1] - f.Planes[c][y * w]);
        for (int x = 0; x < w; x++) s += Math.Abs(f.Planes[c][(h - 1) * w + x] - f.Planes[c][x]);
    }
    return (float)(s / (3.0 * (w + h)));
}

static float InteriorStep(FloatImage f)
{
    double s = 0; int w = f.Width, h = f.Height;
    for (int c = 0; c < 3; c++)
    {
        for (int y = 0; y < h; y++) s += Math.Abs(f.Planes[c][y * w + w / 2 - 1] - f.Planes[c][y * w + w / 2]);
        for (int x = 0; x < w; x++) s += Math.Abs(f.Planes[c][(h / 2 - 1) * w + x] - f.Planes[c][(h / 2) * w + x]);
    }
    return (float)(s / (3.0 * (w + h)));
}

static string FindConverted()
{
    string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "sadk-remake", "converted");
    var found = Directory.Exists(root) ? Directory.GetDirectories(root).Select(d => Path.Combine(d, "data", "game")).FirstOrDefault(Directory.Exists) : null;
    return found ?? throw new DirectoryNotFoundException($"no converted install under {root}; pass the data/game folder as the first argument");
}

// The ONNX Runtime execution provider: PBR_EP=dml (DirectML, any GPU, Windows) or cpu; DirectML by default on Windows.
static Action<Microsoft.ML.OnnxRuntime.SessionOptions> Runtime()
{
    string ep = Environment.GetEnvironmentVariable("PBR_EP") ?? (OperatingSystem.IsWindows() ? "dml" : "cpu");
    Console.WriteLine($"runtime: {ep} ({Environment.ProcessorCount} logical cores)");
    return ep switch
    {
        "dml" => o => { o.EnableMemoryPattern = false; o.ExecutionMode = ExecutionMode.ORT_SEQUENTIAL; o.AppendExecutionProvider_DML(0); },
        "cpu" => o => { },
        _ => throw new ArgumentException($"PBR_EP={ep}: dml or cpu"),
    };
}

static byte[] LoadModel(string path) =>
    path.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase) ? File.ReadAllBytes(path) : EsrganOnnx.Build(PthReader.Read(path));

static string Label(string n) => char.ToUpper(n[0]) + n[1..].Replace('_', ' ');

static RgbaImage ToRgba(FloatImage f)
{
    var r = new RgbaImage(f.Width, f.Height);
    for (int i = 0; i < f.Width * f.Height; i++)
        for (int c = 0; c < 4; c++) r.Pixels[i * 4 + c] = (byte)Math.Clamp((int)MathF.Round(f.Planes[Math.Min(c, f.Channels - 1)][i] * 255), 0, 255);
    return r;
}

static FloatImage FromRgba(RgbaImage r)
{
    var f = new FloatImage(r.Width, r.Height, 3);
    for (int i = 0; i < r.Width * r.Height; i++)
        for (int c = 0; c < 3; c++) f.Planes[c][i] = r.Pixels[i * 4 + c] / 255f;
    return f;
}

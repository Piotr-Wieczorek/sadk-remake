using System.Diagnostics;
using System.Text;
using Godot;
using Sadk.Engine.Assets;

namespace Sadk.Game.Screens;

/// Loads every asset the virtual file system holds with the game's own loaders, kind by kind, and every map
/// package as a mounted layer; writes `user://asset-check.txt`. Decoding runs on worker threads, the main-thread
/// step (GPU resources) on the main thread, in batches so the screen stays alive (docs/remake/assets.md §5.5).
public partial class AssetCheckScreen : PanelContainer
{
    readonly Label title = new() { Text = "Loading every asset …", HorizontalAlignment = HorizontalAlignment.Center };
    readonly ProgressBar bar = new() { CustomMinimumSize = new Vector2(700, 24) };
    readonly RichTextLabel log = new() { CustomMinimumSize = new Vector2(1000, 600), ScrollFollowing = true, SelectionEnabled = true };

    public AssetCheckScreen()
    {
        var box = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        box.AddChild(title);
        box.AddChild(bar);
        box.AddChild(log);
        var center = new CenterContainer();
        center.AddChild(box);
        AddChild(center);
    }

    void Line(string text)
    {
        GD.Print(text);
        log.AppendText(text + "\n");
    }

    /// True when everything loaded.
    public async Task<bool> Run(Node owner)
    {
        var cache = GameAssets.Cache;
        var vfs = GameAssets.Vfs;
        var report = new StringBuilder();
        int failedTotal = 0, loadedTotal = 0;
        var clockAll = Stopwatch.StartNew();
        var kinds = AssetKinds.All.Select(k => (Kind: k, Entries: vfs.Enumerate(k).ToList())).Where(k => k.Entries.Count > 0).ToList();
        bar.MaxValue = kinds.Sum(k => k.Entries.Count);
        foreach (var (kind, entries) in kinds)
        {
            int loaded = 0, noLoader = 0;
            var errors = new List<string>();
            var clock = Stopwatch.StartNew();
            foreach (var chunk in entries.Chunk(64))
            {
                var decoded = await Task.Run(() => chunk.AsParallel().AsOrdered().Select(e =>
                {
                    try { return (e, loader: (IAssetLoader?)cache.LoaderFor(e, kind), value: (object?)null, error: (string?)null); }
                    catch (AssetLoadException x) { return (e, loader: (IAssetLoader?)null, value: null, error: x.Message); }
                }).Select(t =>
                {
                    if (t.loader is null) return t;
                    try { return (t.e, t.loader, value: cache.Decode(t.loader, t.e, kind), error: (string?)null); }
                    catch (AssetLoadException x) { return (t.e, t.loader, value: null, error: x.Message); }
                }).ToList());
                foreach (var (e, loader, value, error) in decoded)
                {
                    if (loader is null) { noLoader++; continue; }
                    if (error is not null) { errors.Add(error); continue; }
                    try { loader.Finish(value!); loaded++; }
                    catch (Exception x) { errors.Add($"{kind} {e}: {x.Message}"); }
                }
                bar.Value += chunk.Length;
                await ToSignal(owner.GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            loadedTotal += loaded;
            failedTotal += errors.Count;
            var line = $"{kind.Name,-14} {loaded,5} loaded, {errors.Count} failed" + (noLoader > 0 ? $", {noLoader} without a loader" : "") + $"  ({clock.Elapsed.TotalSeconds:F1} s)";
            Line(line);
            report.AppendLine(line);
            foreach (var x in errors) { report.AppendLine("  " + x); if (errors.IndexOf(x) < 5) Line("  " + x); }
        }
        var (mapsOk, mapErrors) = await CheckMaps(owner);
        failedTotal += mapErrors.Count;
        var mapLine = $"{"map package",-14} {mapsOk,5} loaded, {mapErrors.Count} failed";
        Line(mapLine);
        report.AppendLine(mapLine);
        foreach (var x in mapErrors) { report.AppendLine("  " + x); Line("  " + x); }

        var summary = $"{loadedTotal + mapsOk} assets loaded, {failedTotal} failed, {clockAll.Elapsed.TotalSeconds:F1} s";
        title.Text = summary;
        Line(summary);
        report.AppendLine(summary);
        File.WriteAllText(Path.Combine(OS.GetUserDataDir(), "asset-check.txt"), report.ToString());
        return failedTotal == 0;
    }

    /// Each map package mounted on top of the file system as a match would mount it (assets.md §5.1 layer 5): its
    /// manifest, environment, script, texts and preview load through the lookup; then it is unmounted and its cache
    /// entries released.
    async Task<(int ok, List<string> errors)> CheckMaps(Node owner)
    {
        int ok = 0;
        var errors = new List<string>();
        foreach (var path in GameAssets.MapPackages(Boot.ConversionFolder))
        {
            var layer = new ZipLayer("map:" + Path.GetFileNameWithoutExtension(path), path);
            GameAssets.Vfs.Mount(layer);
            try
            {
                var cache = GameAssets.Cache;
                var manifest = cache.Load<System.Xml.Linq.XDocument>("map.xml", AssetKinds.Xml);
                var name = (string)manifest.Root!.Attribute("name")!;
                if (GameAssets.Vfs.Find($"world/{name}.s2m") is null) throw new InvalidDataException("no world map");
                if (GameAssets.Vfs.Find("world/environment.xml") is not null) cache.Load<System.Xml.Linq.XDocument>("world/environment.xml", AssetKinds.Xml);
                if (GameAssets.Vfs.Find($"script/{name}.lua") is not null) cache.Load<LuaSource>($"script/{name}.lua", AssetKinds.Lua);
                if (GameAssets.Vfs.Find("preview.png") is not null) cache.Load<Texture2D>("preview.png", AssetKinds.Texture);
                foreach (var e in layer.Entries.Where(e => e.Path.StartsWith("locale/", StringComparison.OrdinalIgnoreCase)))
                    cache.Load<TextTableAsset>(e.Path, AssetKinds.TextTable);
                ok++;
            }
            catch (Exception x) { errors.Add($"{Path.GetFileName(path)}: {x.Message}"); }
            finally { GameAssets.Vfs.Unmount(layer); }
            await ToSignal(owner.GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        return (ok, errors);
    }
}

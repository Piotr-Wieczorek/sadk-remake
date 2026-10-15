using System.Diagnostics;
using System.Text;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Tools.AssetBrowser;

/// <summary>
/// <c>tools.assetbrowser.check {quit?}</c>: the check of every asset as an overlay over the current mode (modal: the menu
/// below waits). Closing it stops the check. With <c>quit=true</c> the game ends when the check is done, with exit code 0
/// when everything loaded and 1 otherwise (<c>--emit=tools.assetbrowser.check?quit=true --quit</c> for unattended runs).
/// </summary>
[Overlay("tools.assetbrowser.check", Modal = true)]
public sealed class CheckOverlay : Overlay<CheckParams>
{
    readonly AssetCache cache;
    AssetCheckView? view;

    public CheckOverlay(ModContext ctx) => cache = ctx.Assets ?? throw new InvalidOperationException("the asset check needs the game's asset cache");

    protected override object? Open(CheckParams p)
    {
        view = new AssetCheckView { Cache = cache };
        view.CloseRequested += Close;
        view.Finished += ok =>
        {
            if (p.Quit) Intents.Emit("engine.quit", ("code", ok ? 0 : 1));
        };
        return view;
    }

    public override void Closed() => view?.Stop();
}

public sealed record CheckParams(bool Quit = false);

/// <summary>
/// Loads every asset the virtual file system holds with the game's own loaders, kind by kind, and every map
/// package as a mounted layer; writes <c>user://asset-check.txt</c>. Decoding runs on worker threads, the main-thread
/// step (GPU resources) on the main thread, in batches so the screen stays alive (docs/remake/assets.md §5.5).
/// </summary>
public partial class AssetCheckView : CenterContainer
{
    readonly Label title = new() { Text = "!tools.assetbrowser.loading", HorizontalAlignment = HorizontalAlignment.Center };
    readonly ProgressBar bar = new() { CustomMinimumSize = new Vector2(700, 24) };
    readonly RichTextLabel log = new() { CustomMinimumSize = new Vector2(1000, 560), ScrollFollowing = true, SelectionEnabled = true };
    readonly Button close = new() { Text = "!tools.assetbrowser.close", SizeFlagsHorizontal = SizeFlags.ShrinkEnd };
    bool stopped;

    public AssetCache Cache { get; set; } = null!;
    public event Action? CloseRequested;
    public event Action<bool>? Finished;

    public void Stop() => stopped = true;

    public override async void _Ready()
    {
        // the whole screen, the panel in its middle; clicks beside the panel go to the shade below (modal). Anchors and
        // offsets both: the view is already in the tree here, where changing the anchors alone keeps the old offsets
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        var box = new VBoxContainer { ThemeTypeVariation = ThemeVariations.ListColumn };
        box.AddChild(title);
        box.AddChild(bar);
        box.AddChild(log);
        close.Pressed += () => CloseRequested?.Invoke();
        box.AddChild(close);
        var panel = new PanelContainer { ThemeTypeVariation = ThemeVariations.Dialog };
        panel.AddChild(box);
        AddChild(panel);
        var ok = await Run();
        if (!stopped) Finished?.Invoke(ok);
    }

    void Line(string text)
    {
        GD.Print(text);
        log.AppendText(text + "\n");
    }

    /// <summary>
    /// True when everything loaded; false as well when the check was stopped.
    /// </summary>
    async Task<bool> Run()
    {
        var cache = Cache;
        var vfs = cache.Vfs;
        var report = new StringBuilder();
        int failedTotal = 0, loadedTotal = 0;
        var clockAll = Stopwatch.StartNew();
        var kinds = AssetKinds.All.Where(k => k != AssetKinds.Map)
            .Select(k => (Kind: k, Entries: vfs.Enumerate(k).ToList())).Where(k => k.Entries.Count > 0).ToList();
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
                if (stopped) return false;
                foreach (var (e, loader, value, error) in decoded)
                {
                    if (loader is null) { noLoader++; continue; }
                    if (error is not null) { errors.Add(error); continue; }
                    try { loader.Finish(value!); loaded++; }
                    catch (Exception x) { errors.Add($"{kind} {e}: {x.Message}"); }
                }
                bar.Value += chunk.Length;
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (stopped) return false;
            }
            loadedTotal += loaded;
            failedTotal += errors.Count;
            var line = $"{kind.Name,-14} {loaded,5} loaded, {errors.Count} failed" + (noLoader > 0 ? $", {noLoader} without a loader" : "") + $"  ({clock.Elapsed.TotalSeconds:F1} s)";
            Line(line);
            report.AppendLine(line);
            foreach (var x in errors) { report.AppendLine("  " + x); if (errors.IndexOf(x) < 5) Line("  " + x); }
        }
        var (mapsOk, mapErrors) = await CheckMaps();
        if (stopped) return false;
        failedTotal += mapErrors.Count;
        var mapLine = $"{"map package",-14} {mapsOk,5} loaded, {mapErrors.Count} failed";
        Line(mapLine);
        report.AppendLine(mapLine);
        foreach (var x in mapErrors) { report.AppendLine("  " + x); Line("  " + x); }

        // the report stays in English, like its other lines; the title is the player's language
        var summary = $"{loadedTotal + mapsOk} assets loaded, {failedTotal} failed, {clockAll.Elapsed.TotalSeconds:F1} s";
        title.Text = Locale.Format("!tools.assetbrowser.summary", loadedTotal + mapsOk, failedTotal, clockAll.Elapsed.TotalSeconds);
        Line(summary);
        report.AppendLine(summary);
        File.WriteAllText(Path.Combine(OS.GetUserDataDir(), "asset-check.txt"), report.ToString());
        return failedTotal == 0;
    }

    /// <summary>
    /// Every map package opened as a match opens it (assets.md §5.6, §7): its contents with the overlay folders of
    /// all layers, its <c>assets/</c> folder mounted on top of the game's file system; the manifest, environment, script,
    /// texts and preview load through the game's loaders; then the layer goes and its cache entries with it.
    /// </summary>
    async Task<(int ok, List<string> errors)> CheckMaps()
    {
        int ok = 0;
        var errors = new List<string>();
        var vfs = Cache.Vfs;
        foreach (var entry in vfs.Enumerate(AssetKinds.Map).ToList())
        {
            VfsLayer? assets = null;
            try
            {
                using var map = MapPackage.Open(vfs, entry);
                var files = new AssetCache(map.Files, Cache.Loaders);
                if (map.Files.Find($"world/{map.Name}.s2m") is null) throw new InvalidDataException("no world map");
                if (map.Files.Find("world/environment.xml") is not null) files.Load<System.Xml.Linq.XDocument>("world/environment.xml", AssetKinds.Xml);
                if (map.Files.Find($"script/{map.Name}.lua") is not null) files.Load<LuaSource>($"script/{map.Name}.lua", AssetKinds.Lua);
                if (map.Files.Find("preview.png") is not null) files.Load<Texture2D>("preview.png", AssetKinds.Texture);
                foreach (var e in map.Files.EnumerateFiles().Where(e => e.Path.StartsWith("locale/", StringComparison.OrdinalIgnoreCase)))
                    files.Load<TextTableAsset>(e.Path, AssetKinds.TextTable);
                assets = map.AssetsLayer();
                vfs.Mount(assets);
                ok++;
            }
            catch (Exception x) { errors.Add($"{entry.Path}: {x.Message}"); }
            finally { if (assets is not null) vfs.Unmount(assets); }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (stopped) break;
        }
        return (ok, errors);
    }
}

using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Text;
using Sadk.Formats.Effects;

namespace Tools.AssetBrowser;

/// <summary>
/// <c>tools.assetbrowser.browse {kind?, path?, compare?, lod?, wire?, height?, zoom?, pixels?, yaw?, angle?}</c>: the asset
/// browser as a mode of its own, opened on a kind and an asset when given; "← Main menu" goes back
/// (<c>core.mainmenu.main</c>). With <c>compare</c> a model opens in the comparison of its levels of detail
/// (<see cref="LodCompareView"/>, <see cref="LodCompareSetup"/> for the other parameters), for example
/// <code><![CDATA[
/// --emit=tools.assetbrowser.browse?kind=model&path=game/character/meshes/egypt_carpenter_mesh.glb&compare=true&lod=3&wire=true&height=0.9&zoom=5
/// ]]></code>
/// </summary>
[Mode("tools.assetbrowser.browse")]
public sealed class BrowseMode : Mode<BrowseParams>
{
    readonly AssetCache cache;

    public BrowseMode(ModContext ctx) => cache = ctx.Assets ?? throw new InvalidOperationException("the asset browser needs the game's asset cache");

    protected override object? Enter(BrowseParams p) => new AssetBrowserView(cache, Intents, p.Kind, p.Path,
        p.Compare == true ? p.Setup : null);
}

public sealed record BrowseParams(string? Kind = null, string? Path = null, bool? Compare = null, int? Lod = null,
    bool? Wire = null, float? Height = null, float? Zoom = null, float? Pixels = null, float? Yaw = null, float? Angle = null)
{
    /// <summary>
    /// The comparison's start from the parameters; Godot's import default for the merge angle (60 degrees).
    /// </summary>
    public LodCompareSetup Setup => new(Lod, Wire ?? true, Height ?? 0.5f, Zoom ?? 1, Pixels, Yaw ?? 30, Angle ?? 60);
}

/// <summary>
/// Every asset of the virtual file system by kind, loaded through the asset cache and shown: textures, fonts,
/// sounds, texts, documents and scripts; models as a node tree (meshes and bones as nodes one can inspect).
/// </summary>
public partial class AssetBrowserView : HSplitContainer
{
    readonly OptionButton kinds = new();
    readonly LineEdit filter = new() { PlaceholderText = "!tools.assetbrowser.filter" };
    readonly ItemList list = new() { SizeFlagsVertical = SizeFlags.ExpandFill };
    readonly Label info = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart };
    readonly MarginContainer view = new() { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
    readonly AssetCache cache;
    readonly IntentEmitter intents = null!;
    List<VfsEntry> entries = new();

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases; the browser is always made with its cache.
    /// </summary>
    public AssetBrowserView() => cache = null!;

    public AssetBrowserView(AssetCache cache, IntentEmitter intents, string? kind = null, string? select = null,
        LodCompareSetup? compare = null)
    {
        this.cache = cache;
        this.intents = intents;
        var left = new VBoxContainer { CustomMinimumSize = new Vector2(480, 0) };
        // a text key of the mod's own tables (assets/game/language/<lang>/tools.assetbrowser.txt); the button translates it
        var back = new Button { Text = "!tools.assetbrowser.back" };
        back.Pressed += () => intents.Emit("core.mainmenu.main");
        left.AddChild(back);
        foreach (var k in AssetKinds.All) kinds.AddItem(k.Name);
        left.AddChild(kinds);
        left.AddChild(filter);
        left.AddChild(list);
        AddChild(left);
        var right = new VBoxContainer();
        right.AddChild(info);
        right.AddChild(view);
        AddChild(right);
        kinds.ItemSelected += _ => Fill();
        filter.TextChanged += _ => Fill();
        list.ItemSelected += i => ShowEntry(entries[(int)i]);
        if (kind is not null && AssetKinds.ByName(kind) is { } wanted) kinds.Selected = AssetKinds.All.ToList().IndexOf(wanted);
        Fill();
        if (select is not null && cache.Vfs.Resolve(select, Kind) is { } entry)
        {
            int at = entries.FindIndex(e => e.Key == entry.Key);
            if (at >= 0) { list.Select(at); list.EnsureCurrentIsVisible(); }
            ShowEntry(entry);
            if (compare is not null && Kind == AssetKinds.Model) Compare(entry, compare);
        }
    }

    AssetKind Kind => AssetKinds.All[kinds.Selected];

    void Fill()
    {
        entries = cache.Vfs.Enumerate(Kind).Where(e => filter.Text.Length == 0 || e.Path.Contains(filter.Text, StringComparison.OrdinalIgnoreCase)).ToList();
        list.Clear();
        foreach (var e in entries.Take(5000)) list.AddItem(e.Path);
        info.Text = Locale.Format("!tools.assetbrowser.count", entries.Count, Kind.Name);
    }

    void ShowEntry(VfsEntry e)
    {
        foreach (var c in view.GetChildren()) c.QueueFree();
        object asset;
        try { asset = cache.Load<object>(e.Path, Kind); }
        catch (Exception x) { info.Text = $"{e}: {x.Message}"; return; }
        info.Text = Locale.Format("!tools.assetbrowser.info", e, e.Size, asset.GetType().Name);
        if (Kind == AssetKinds.Map)
        {
            view.AddChild(MapEntry(e, asset));
            return;
        }
        view.AddChild(asset switch
        {
            Texture2D t => new TextureRect { Texture = t, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize },
            Cubemap => new Label { Text = "!tools.assetbrowser.cubemap" },
            Sadk.Presentation.Assets.ModelAsset m => ModelEntry(e, m),
            FontFile f => new Label
            {
                // the browser's own sample: the alphabet, the Windows-1252 letters the fonts hold, digits
                Text = "ABCDEFGHIJKLMNOPQRSTUVWXYZ\nabcdefghijklmnopqrstuvwxyz\nÄÖÜ äöü ß € „“ 0123456789",
                AutoTranslateMode = AutoTranslateModeEnum.Disabled,
                LabelSettings = new LabelSettings { Font = f, FontSize = f.FixedSize > 0 ? f.FixedSize : 16 },
            },
            AudioStream s => Player(s),
            TextTableAsset t => Text(string.Join("\n", t.Entries.Take(500).Select(kv => $"{kv.Key}\t{kv.Value.Replace("\n", "\\n")}"))),
            System.Xml.Linq.XDocument d => Text(d.ToString()),
            LuaSource l => Text(l.Text),
            PfxFile p => Text(PfxJson.Write(p)),
            Shader s => Text(s.Code),
            string s => Text(s),
            _ => new Label { Text = asset.ToString() ?? "" },
        });
    }

    /// <summary>
    /// A model: its view, and a button that compares its levels of detail (the original's against Godot's).
    /// </summary>
    VBoxContainer ModelEntry(VfsEntry e, Sadk.Presentation.Assets.ModelAsset model)
    {
        var box = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var compare = new Button { Text = "!tools.assetbrowser.lods", SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        compare.Pressed += () => Compare(e, new BrowseParams().Setup);
        box.AddChild(compare);
        box.AddChild(ModelView(model));
        return box;
    }

    void Compare(VfsEntry e, LodCompareSetup setup)
    {
        foreach (var c in view.GetChildren()) c.QueueFree();
        try { view.AddChild(new LodCompareView(cache, e.Path, setup)); }
        catch (Exception x) when (x is AssetLoadException or InvalidCastException) { info.Text = $"{e}: {x.Message}"; }
    }

    /// <summary>
    /// The model as nodes in a small 3D view of its own: meshes and bones are named nodes (renderer.md §4.6), which the
    /// remote scene tree shows while the game runs.
    /// </summary>
    SubViewportContainer ModelView(Sadk.Presentation.Assets.ModelAsset model)
    {
        var container = new SubViewportContainer { Stretch = true, SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var viewport = new SubViewport { OwnWorld3D = true };
        container.AddChild(viewport);
        var node = Sadk.Presentation.Assets.ModelLoader.Instantiate(model, path =>
        {
            try { return cache.Load<Texture2D>(path, AssetKinds.Texture); }
            catch (AssetLoadException) { return null; }
        });
        viewport.AddChild(node);
        var box = new Aabb();
        bool first = true;
        foreach (var mesh in model.Meshes.Values)
        {
            box = first ? mesh.GetAabb() : box.Merge(mesh.GetAabb());
            first = false;
        }
        float radius = Mathf.Max(box.Size.Length() * 0.5f, 0.5f);
        var camera = new Camera3D();
        viewport.AddChild(camera);
        camera.LookAtFromPosition(box.GetCenter() + new Vector3(1, 0.8f, 1).Normalized() * radius * 2.5f, box.GetCenter(), Vector3.Up);
        viewport.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, 40, 0) });
        viewport.AddChild(new WorldEnvironment { Environment = new Godot.Environment { AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.6f, 0.6f, 0.6f), BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.25f, 0.28f, 0.32f) } });
        return container;
    }

    /// <summary>
    /// A map package: its manifest, and a button that shows the map through core.game's map view
    /// (<c>core.game.mapview</c>); its back button returns here.
    /// </summary>
    VBoxContainer MapEntry(VfsEntry e, object asset)
    {
        var box = new VBoxContainer();
        var show = new Button { Text = "!tools.assetbrowser.viewmap", SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        show.Pressed += () => intents.Emit("core.game.mapview", ("map", e.Path),
            ("back", $"tools.assetbrowser.browse?kind=map&path={Uri.EscapeDataString(e.Path)}"));
        box.AddChild(show);
        var manifest = asset is MapPackage p ? p.Manifest.ToString() : asset.ToString() ?? "";
        var text = Text(manifest);
        text.SizeFlagsVertical = SizeFlags.ExpandFill;
        box.AddChild(text);
        return box;
    }

    static TextEdit Text(string text) => new TextEdit { Text = text.Length > 200_000 ? text[..200_000] : text, Editable = false };

    static VBoxContainer Player(AudioStream stream)
    {
        var box = new VBoxContainer();
        var player = new AudioStreamPlayer { Stream = stream };
        var play = new Button { Text = Locale.Format("!tools.assetbrowser.play", stream.GetLength()) };
        play.Pressed += () => player.Play();
        box.AddChild(player);
        box.AddChild(play);
        return box;
    }
}

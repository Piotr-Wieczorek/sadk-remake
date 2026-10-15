using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Effects;

namespace Sadk.Game.Screens;

/// Every asset of the virtual file system by kind, loaded through the asset cache and shown: textures, fonts,
/// sounds, texts, documents and scripts; models as a node tree (meshes and bones as nodes one can inspect).
/// Development screen.
public partial class AssetBrowserScreen : HSplitContainer
{
    readonly OptionButton kinds = new();
    readonly LineEdit filter = new() { PlaceholderText = "filter" };
    readonly ItemList list = new() { SizeFlagsVertical = SizeFlags.ExpandFill };
    readonly Label info = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart };
    readonly MarginContainer view = new() { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
    List<VfsEntry> entries = new();

    public AssetBrowserScreen(Boot boot, string? kind = null, string? select = null)
    {
        var left = new VBoxContainer { CustomMinimumSize = new Vector2(480, 0) };
        var back = new Button { Text = "← Menu" };
        back.Pressed += () => boot.Show(new MenuScreen(boot));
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
        if (select is not null && GameAssets.Vfs.Resolve(select, Kind) is { } entry)
        {
            int at = entries.FindIndex(e => e.Key == entry.Key);
            if (at >= 0) { list.Select(at); list.EnsureCurrentIsVisible(); }
            ShowEntry(entry);
        }
    }

    AssetKind Kind => AssetKinds.All[kinds.Selected];

    void Fill()
    {
        entries = GameAssets.Vfs.Enumerate(Kind).Where(e => filter.Text.Length == 0 || e.Path.Contains(filter.Text, StringComparison.OrdinalIgnoreCase)).ToList();
        list.Clear();
        foreach (var e in entries.Take(5000)) list.AddItem(e.Path);
        info.Text = $"{entries.Count} {Kind.Name} assets";
    }

    void ShowEntry(VfsEntry e)
    {
        foreach (var c in view.GetChildren()) c.QueueFree();
        object asset;
        try { asset = GameAssets.Cache.Load<object>(e.Path, Kind); }
        catch (Exception x) { info.Text = $"{e}: {x.Message}"; return; }
        info.Text = $"{e}  ({e.Size:N0} bytes) → {asset.GetType().Name}";
        view.AddChild(asset switch
        {
            Texture2D t => new TextureRect { Texture = t, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize },
            Cubemap => new Label { Text = "cube map (six faces)" },
            Sadk.Presentation.Assets.ModelAsset m => ModelView(m),
            FontFile f => new Label
            {
                Text = "Die Siedler – Aufbruch der Kulturen\nÄÖÜ äöü ß € „Grüße“ 0123456789",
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

    /// The model as nodes in a small 3D view of its own: meshes and bones are named nodes (renderer.md §4.6), which the
    /// remote scene tree shows while the game runs.
    static Control ModelView(Sadk.Presentation.Assets.ModelAsset model)
    {
        var container = new SubViewportContainer { Stretch = true, SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var viewport = new SubViewport { OwnWorld3D = true };
        container.AddChild(viewport);
        var node = Sadk.Presentation.Assets.ModelLoader.Instantiate(model, path =>
        {
            try { return GameAssets.Cache.Load<Texture2D>(path, AssetKinds.Texture); }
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

    static Control Text(string text) => new TextEdit { Text = text.Length > 200_000 ? text[..200_000] : text, Editable = false };

    static Control Player(AudioStream stream)
    {
        var box = new VBoxContainer();
        var player = new AudioStreamPlayer { Stream = stream };
        var play = new Button { Text = $"Play ({stream.GetLength():F1} s)" };
        play.Pressed += () => player.Play();
        box.AddChild(player);
        box.AddChild(play);
        return box;
    }
}

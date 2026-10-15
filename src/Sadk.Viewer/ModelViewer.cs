using Godot;
using Sadk.Formats.Kex;

namespace Sadk.Viewer;

/// <summary>
/// Model viewer for the original's .KEX scenes: pick a file, see its meshes on their skeleton, play the
/// animations that fit that skeleton.
/// <para>
/// Arguments (after <c>--</c>, see App): for unattended checks <c>--model=&lt;path below data&gt;</c>,
/// <c>--anim=&lt;n&gt;</c>, <c>--time=&lt;seconds&gt;</c>, <c>--shot=&lt;png&gt;</c> (save one frame, then quit).
/// </para>
/// </summary>
public partial class ModelViewer : Node3D
{
    GameInstall? install;
    Dictionary<string, string> args => App.Args;

    ItemList files = null!;
    LineEdit filter = null!;
    OptionButton anims = null!;
    Label info = null!;

    Node3D? model;
    AnimationPlayer? player;
    KexSkeleton? skeleton;
    string? skeletonFile;
    string? modelRel;
    readonly List<GameInstall.AnimInfo> animList = new();
    int loadGeneration;

    Node3D pivot = null!;
    Camera3D camera = null!;
    float yaw = 0.6f, pitch = -0.35f, distance = 5f;

    public override void _Ready()
    {
        BuildWorld();
        BuildUi();

        install = App.Install;
        if (install is null)
        {
            info.Text = "No game installation found. Start with -- --install=<game folder> (the folder that holds data).";
            return;
        }
        FillFiles("");
        info.Text = $"{install.KexFiles.Count} KEX files in {install.Data}";
        LoadSettings();
        SetLight();
        if (args.TryGetValue("model", out var m)) LoadModel(m);
    }

    void BuildWorld()
    {
        AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color,
                BackgroundColor = new Color(0.22f, 0.24f, 0.27f),
                // the original's light model (OriginalLight) brings its own ambient
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new Color(0, 0, 0),
                ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled,
                TonemapMode = Godot.Environment.ToneMapper.Linear,
            },
        });
        sun = new DirectionalLight3D { ShadowEnabled = true, ShadowOpacity = 1 };
        AddChild(sun);
        sun.RotationDegrees = new Vector3(-50, 30, 0);
        pivot = new Node3D();
        AddChild(pivot);
        camera = new Camera3D { Near = 0.01f, Far = 1000f };
        pivot.AddChild(camera);
        UpdateCamera();
    }

    void BuildUi()
    {
        var layer = new CanvasLayer();
        AddChild(layer);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(380, 0) };
        panel.SetAnchorsPreset(Control.LayoutPreset.LeftWide);
        layer.AddChild(panel);
        var box = new VBoxContainer();
        panel.AddChild(box);
        box.AddChild(App.ModeSwitch(0));
        filter = new LineEdit { PlaceholderText = "Filter (part of the path)" };
        filter.TextChanged += FillFiles;
        box.AddChild(filter);
        files = new ItemList { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        files.ItemSelected += i => LoadModel(files.GetItemText((int)i));
        box.AddChild(files);
        box.AddChild(new Label { Text = "Animation" });
        anims = new OptionButton();
        anims.ItemSelected += i => PlayAnimation((int)i - 1);
        box.AddChild(anims);
        var pixel = new CheckBox { Text = "Per-pixel lighting (the original lights per vertex)", ButtonPressed = !args.ContainsKey("vertexlight") };
        pixel.Toggled += v => RenderingServer.GlobalShaderParameterSet("sadk_pixel_light", v);
        RenderingServer.GlobalShaderParameterSet("sadk_pixel_light", pixel.ButtonPressed);
        box.AddChild(pixel);
        extras = new VBoxContainer();
        box.AddChild(extras);
        info = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(360, 0) };
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(0, 220) };
        scroll.AddChild(info);
        box.AddChild(scroll);
        box.AddChild(new Label { Text = "Left drag: turn · right drag: move · wheel: zoom", Modulate = new Color(1, 1, 1, 0.6f) });
    }

    void FillFiles(string text)
    {
        if (install is null) return;
        files.Clear();
        foreach (var f in install.KexFiles)
            if (text.Length == 0 || f.Contains(text, StringComparison.OrdinalIgnoreCase)) files.AddItem(f);
    }

    void LoadModel(string rel)
    {
        if (install is null) return;
        int gen = ++loadGeneration;
        model?.QueueFree(); model = null; player = null;
        skeleton = null; skeletonFile = null; modelRel = rel;
        animList.Clear(); anims.Clear();
        var log = new List<string>();
        KexFile file;
        try { file = KexReader.Load(install.Full(rel)); }
        catch (Exception e) { info.Text = $"{rel}: {e.Message}"; ShotIfAsked(); return; }

        // The skeleton: the file's own, else the first neighbouring skeleton that has every bone the meshes name.
        if (file.Skeletons.Count > 0) { skeleton = file.Skeletons[0]; skeletonFile = rel; }
        else
        {
            var needed = file.Meshes.SelectMany(m => m.BoneNames).ToHashSet();
            if (needed.Count > 0)
                foreach (var n in install.Neighbours(rel))
                {
                    var sum = install.Summarize(n);
                    if (sum is null || !sum.Skeletons.Any(s => needed.IsSubsetOf(s))) continue;
                    var sf = KexReader.Load(install.Full(n));
                    skeleton = sf.Skeletons.First(s => needed.IsSubsetOf(s.Bones.Select(b => b.Name)));
                    skeletonFile = n;
                    break;
                }
        }

        var (hook, rigid) = PrepareSubject(rel, file, log);
        model = KexScene.Build(file, skeleton, install, log, 1f, hook, rigid);
        AddChild(model);
        FrameModel();

        var lines = new List<string>
        {
            rel,
            $"unit scale {file.UnitScale}; {file.Meshes.Count} meshes, {file.Skeletons.Count} skeletons, {file.Animations.Count} animations",
        };
        foreach (var m in file.Meshes)
            lines.Add($"  mesh {m.Name}: {m.VertexCount} vertices, {m.Indices.Length / 3} triangles, {m.BoneNames.Count} bones, "
                      + string.Join(", ", m.Materials.Select(x => x.TextureFile("DiffuseColor") ?? x.Name)));
        if (skeleton is not null) lines.Add($"skeleton {skeleton.Name} ({skeleton.Bones.Count} bones) from {skeletonFile}");
        SubjectBuilt(lines, log);
        lines.AddRange(log);
        info.Text = string.Join("\n", lines);

        anims.AddItem("(bind pose)");
        if (skeleton is null) { ShotIfAsked(); return; }
        player = new AnimationPlayer { Name = "Player" };
        model.AddChild(player);
        player.AddAnimationLibrary("", new AnimationLibrary());

        // Animations: the file's own first, then those of the neighbouring files that fit the skeleton
        // (most of their tracks name a bone of it). Collected in the background; big folders take a while.
        var skelBones = skeleton.Bones.Select(b => b.Name).ToHashSet();
        var neighbours = install.Neighbours(rel).ToList();
        if (skeletonFile is not null && !neighbours.Contains(skeletonFile)) neighbours.Insert(0, skeletonFile);
        neighbours.Remove(rel); neighbours.Insert(0, rel);
        var inst = install;
        Task.Run(() =>
        {
            var found = new List<GameInstall.AnimInfo>();
            foreach (var n in neighbours)
            {
                if (gen != loadGeneration) return;
                var sum = inst.Summarize(n);
                if (sum is null) continue;
                found.AddRange(sum.Animations.Where(a => a.Bones.Length > 0 && a.Bones.Count(skelBones.Contains) * 2 >= a.Bones.Length));
            }
            Callable.From(() => AnimationsFound(gen, found)).CallDeferred();
        });
    }

    void AnimationsFound(int gen, List<GameInstall.AnimInfo> found)
    {
        if (gen != loadGeneration) return;
        animList.AddRange(found);
        foreach (var a in found)
            anims.AddItem($"{a.Rel.Split('/')[^1]} · {a.Name} ({a.Length:0.##} s, {a.KeyCount} keys)");
        info.Text += $"\n{found.Count} fitting animations";
        if (args.TryGetValue("anim", out var s) && int.TryParse(s, out int n) && n >= 0 && n < found.Count)
        {
            anims.Select(n + 1);
            PlayAnimation(n);
        }
        ShotIfAsked();
    }

    void ShotIfAsked() { if (args.ContainsKey("shot")) TakeShot(); }

    void PlayAnimation(int index)
    {
        if (install is null || player is null || skeleton is null) return;
        player.Stop();
        var lib = player.GetAnimationLibrary("");
        foreach (var name in lib.GetAnimationList()) lib.RemoveAnimation(name);
        model!.GetNode<Skeleton3D>(KexScene.SkeletonNode).ResetBonePoses();
        if (index < 0) return;
        var a = animList[index];
        try
        {
            var f = KexReader.Load(install.Full(a.Rel));
            lib.AddAnimation("a", KexScene.BuildAnimation(f.Animations[a.Index], skeleton, KexScene.SkeletonNode));
            player.Play("a");
            if (args.TryGetValue("time", out var t) && float.TryParse(t, System.Globalization.CultureInfo.InvariantCulture, out float sec))
                player.Seek(sec, true);
        }
        catch (Exception e) { info.Text += $"\nanimation {a.Name}: {e.Message}"; }
    }

    async void TakeShot()
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng(args["shot"]);
        GD.Print(info.Text + "\nplaying: " + (anims.Selected >= 0 ? anims.GetItemText(anims.Selected) : "-"));
        GetTree().Quit();
    }

    // ── Camera ────────────────────────────────────────────────────────────────────────────────────────────────
    void FrameModel()
    {
        if (model is null) return;
        Aabb? box = null;
        foreach (var mi in AllMeshes(model))
        {
            var b = mi.GlobalTransform * mi.GetAabb();
            box = box is null ? b : box.Value.Merge(b);
        }
        var bb = box ?? new Aabb(Vector3.Zero, Vector3.One);
        pivot.Position = bb.GetCenter();
        distance = Mathf.Max(bb.Size.Length() * 1.2f, 0.5f);
        camera.Far = distance * 20;
        UpdateCamera();
    }

    static IEnumerable<MeshInstance3D> AllMeshes(Node n)
    {
        foreach (var c in n.GetChildren())
        {
            if (c is MeshInstance3D mi) yield return mi;
            foreach (var d in AllMeshes(c)) yield return d;
        }
    }

    void UpdateCamera()
    {
        pivot.Rotation = new Vector3(pitch, yaw, 0);
        camera.Position = new Vector3(0, 0, distance);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseMotion mm)
        {
            if ((mm.ButtonMask & MouseButtonMask.Left) != 0)
            {
                yaw -= mm.Relative.X * 0.008f;
                pitch = Mathf.Clamp(pitch - mm.Relative.Y * 0.008f, -1.5f, 1.5f);
                UpdateCamera();
            }
            else if ((mm.ButtonMask & MouseButtonMask.Right) != 0)
            {
                var b = camera.GlobalTransform.Basis;
                pivot.Position += (-b.X * mm.Relative.X + b.Y * mm.Relative.Y) * distance * 0.0015f;
            }
        }
        else if (e is InputEventMouseButton mb && mb.Pressed)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp) { distance *= 0.9f; UpdateCamera(); }
            if (mb.ButtonIndex == MouseButton.WheelDown) { distance *= 1.1f; UpdateCamera(); }
        }
    }
}

using System.Text.RegularExpressions;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Text;
using Sadk.Presentation.Assets;

namespace Tools.AssetBrowser;

/// <summary>
/// How the comparison starts (the browse intent's parameters, <see cref="BrowseParams"/>): the original's level to show
/// (<c>lod</c>; a model without original levels shows Godot's level of that number), the wireframe over the shaded
/// meshes, the camera (<c>height</c>: the point looked at, 0 the model's foot, 1 its top; <c>zoom</c>: 1 the whole
/// model; <c>pixels</c>: instead of <c>zoom</c>, the model's height on the screen; <c>yaw</c>: degrees around it), and
/// Godot's normal merge angle (<c>angle</c>).
/// </summary>
public sealed record LodCompareSetup(int? Lod, bool Wire, float Height, float Zoom, float? Pixels, float Yaw, float Angle);

/// <summary>
/// A model's levels of detail side by side: the original's (the <c>&lt;name&gt;_LoD&lt;n&gt;</c> or
/// <c>&lt;name&gt;LOD&lt;n&gt;</c> files next to the model, made by the original's tools) against Godot's own (<see cref="GodotLods"/>) with the nearest triangle count,
/// under the same camera, shaded and with the wireframe over it. A model without original levels shows the full model
/// against Godot's level. For judging whether the remake should draw the original's levels or Godot's.
/// </summary>
public sealed partial class LodCompareView : VBoxContainer
{
    // settlers, animals: <name>_LoD1..3; buildings and some trees: <name>LOD0 (a simpler variant of the model)
    [GeneratedRegex(@"^(?<stem>.+?)_?lod(?<n>\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex LodName();

    readonly AssetCache cache = null!;
    readonly ModelAsset full = null!;
    readonly SortedDictionary<int, ModelAsset> originals = new();
    readonly OptionButton levels = new() { AutoTranslateMode = AutoTranslateModeEnum.Disabled };
    readonly CheckBox wire = new() { Text = "!tools.assetbrowser.lod.wire" };
    readonly SpinBox angle = new() { MinValue = 0, MaxValue = 180, Step = 5 };
    readonly Label summary = new() { AutoTranslateMode = AutoTranslateModeEnum.Disabled, AutowrapMode = TextServer.AutowrapMode.WordSmart };
    readonly HBoxContainer panels = new() { SizeFlagsVertical = SizeFlags.ExpandFill };
    readonly LodCompareSetup setup = null!;
    IReadOnlyList<GodotLodLevel> godot = Array.Empty<GodotLodLevel>();
    // what the picker offers: an original level, or (without originals) a Godot level
    readonly List<(bool Original, int Level)> choices = new();

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public LodCompareView() { }

    /// <param name="cache">the game's asset cache</param>
    /// <param name="path">the model, or one of its original levels (<c>..._LoD2.glb</c>)</param>
    /// <param name="setup">the start: level, wireframe, camera, merge angle</param>
    public LodCompareView(AssetCache cache, string path, LodCompareSetup setup)
    {
        this.cache = cache;
        this.setup = setup;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        // the model the levels belong to, and the original levels next to it
        var dir = path.Contains('/') ? path[..(path.LastIndexOf('/') + 1)] : "";
        var stem = System.IO.Path.GetFileNameWithoutExtension(path);
        int? picked = setup.Lod;
        if (LodName().Match(stem) is { Success: true } m)
        {
            stem = m.Groups["stem"].Value;
            picked ??= int.Parse(m.Groups["n"].Value);
        }
        var basePath = cache.Vfs.Resolve(dir + stem + ".glb", AssetKinds.Model)?.Path ?? path;
        full = (ModelAsset)cache.Load<object>(basePath, AssetKinds.Model);
        foreach (var e in cache.Vfs.Enumerate(AssetKinds.Model))
        {
            if (!e.Path.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) continue;
            var name = System.IO.Path.GetFileNameWithoutExtension(e.Path);
            if (LodName().Match(name) is { Success: true } lm && lm.Groups["stem"].Value.Equals(stem, StringComparison.OrdinalIgnoreCase)
                && cache.Load<object>(e.Path, AssetKinds.Model) is ModelAsset lod)
                originals[int.Parse(lm.Groups["n"].Value)] = lod;
        }

        var bar = new HBoxContainer();
        bar.AddChild(new Label { Text = "!tools.assetbrowser.lod.level" });
        bar.AddChild(levels);
        wire.ButtonPressed = setup.Wire;
        bar.AddChild(wire);
        bar.AddChild(new Label { Text = "!tools.assetbrowser.lod.angle" });
        angle.Value = setup.Angle;
        bar.AddChild(angle);
        AddChild(bar);
        AddChild(summary);
        AddChild(panels);

        Generate();
        int first = picked is { } p ? Math.Max(0, choices.FindIndex(c => c.Level == p)) : 0;
        if (choices.Count > 0) levels.Select(first);
        ShowLevel();
        levels.ItemSelected += _ => ShowLevel();
        wire.Toggled += on => SetWire(on);
        angle.ValueChanged += _ => { Generate(); ShowLevel(); };
    }

    /// <summary>
    /// Godot's levels at the current merge angle, and the picker's entries.
    /// </summary>
    void Generate()
    {
        godot = GodotLods.Generate(full.Meshes, (float)angle.Value);
        int keep = levels.Selected;
        choices.Clear();
        levels.Clear();
        if (originals.Count > 0)
            foreach (var (n, model) in originals)
            {
                choices.Add((true, n));
                levels.AddItem(Locale.Format("!tools.assetbrowser.lod.pick.original", n, GodotLods.Triangles(model.Meshes.Values)));
            }
        else
            foreach (var g in godot)
            {
                choices.Add((false, g.Level));
                levels.AddItem(Locale.Format("!tools.assetbrowser.lod.pick.godot", g.Level, g.Triangles));
            }
        if (keep >= 0 && keep < choices.Count) levels.Select(keep);
        int fullTriangles = GodotLods.Triangles(full.Meshes.Values);
        summary.Text = godot.Count == 0
            ? Locale.Fetch("!tools.assetbrowser.lod.none")
            : Locale.Format("!tools.assetbrowser.lod.levels",
                string.Join(" → ", godot.Select(g => $"{g.Triangles:N0} ({g.Error:G3})").Prepend($"{fullTriangles:N0}")));
    }

    void ShowLevel()
    {
        foreach (var c in panels.GetChildren()) c.QueueFree();
        if (choices.Count == 0 || levels.Selected < 0) return;
        var (original, level) = choices[levels.Selected];
        var box = Box(full);
        if (original)
        {
            var o = originals[level];
            int count = GodotLods.Triangles(o.Meshes.Values);
            panels.AddChild(Panel(o, Locale.Format("!tools.assetbrowser.lod.original", level, count), box));
            // Godot's level with the nearest triangle count
            if (godot.Count > 0)
            {
                var g = godot.MinBy(g => Math.Abs(g.Triangles - count))!;
                panels.AddChild(Panel(new ModelAsset { Data = full.Data, Meshes = g.Meshes },
                    Locale.Format("!tools.assetbrowser.lod.godot", g.Level, g.Triangles, g.Error), box));
            }
        }
        else
        {
            panels.AddChild(Panel(full, Locale.Format("!tools.assetbrowser.lod.full", GodotLods.Triangles(full.Meshes.Values)), box));
            var g = godot.First(g => g.Level == level);
            panels.AddChild(Panel(new ModelAsset { Data = full.Data, Meshes = g.Meshes },
                Locale.Format("!tools.assetbrowser.lod.godot", g.Level, g.Triangles, g.Error), box));
        }
        SetWire(wire.ButtonPressed);
    }

    void SetWire(bool on)
    {
        foreach (var w in panels.FindChildren("Wire*", "MeshInstance3D", true, false)) ((MeshInstance3D)w).Visible = on;
    }

    static Aabb Box(ModelAsset model)
    {
        var box = new Aabb();
        bool first = true;
        foreach (var mesh in model.Meshes.Values)
        {
            box = first ? mesh.GetAabb() : box.Merge(mesh.GetAabb());
            first = false;
        }
        return box;
    }

    /// <summary>
    /// One side: the model shaded as the browser shows models (ModelLoader.Instantiate), the wireframe over it, the
    /// caption, all under the camera both sides share (framed on the full model's box).
    /// </summary>
    VBoxContainer Panel(ModelAsset model, string caption, Aabb box)
    {
        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        column.AddChild(new Label { Text = caption, AutoTranslateMode = AutoTranslateModeEnum.Disabled });
        var container = new SubViewportContainer { Stretch = true, SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var viewport = new SubViewport { OwnWorld3D = true, Msaa3D = Viewport.Msaa.Msaa4X };
        container.AddChild(viewport);
        viewport.AddChild(ModelLoader.Instantiate(model, path =>
        {
            try { return cache.Load<Texture2D>(path, AssetKinds.Texture); }
            catch (AssetLoadException) { return null; }
        }));
        Shader? lineShader = null;
        try { lineShader = cache.Load<Shader>("shaders/tools.assetbrowser/wire.gdshader", AssetKinds.Shader); }
        catch (AssetLoadException) { }
        var lineMaterial = new ShaderMaterial { Shader = lineShader };
        foreach (var (name, mesh) in model.Meshes)
            viewport.AddChild(new MeshInstance3D { Name = "Wire " + name, Mesh = GodotLods.Wireframe(mesh), MaterialOverride = lineMaterial });
        viewport.AddChild(new LodCamera(box, setup));
        viewport.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-40, 30 + setup.Yaw, 0) });
        viewport.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.55f, 0.55f, 0.55f),
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.25f, 0.28f, 0.32f),
            },
        });
        column.AddChild(container);
        return column;
    }
}

/// <summary>
/// The comparison's camera: on the model's box, at the setup's height and angle; with <c>pixels</c> set, as far away
/// as the model is that many pixels tall on its viewport (followed when the viewport's size changes).
/// </summary>
public sealed partial class LodCamera : Camera3D
{
    readonly Aabb box;
    readonly LodCompareSetup setup = null!;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public LodCamera() { }

    public LodCamera(Aabb box, LodCompareSetup setup)
    {
        this.box = box;
        this.setup = setup;
        Fov = 40;
    }

    public override void _Process(double delta)
    {
        var target = box.Position + box.Size * new Vector3(0.5f, setup.Height, 0.5f);
        float height = Mathf.Max(box.Size.Y, 0.01f);
        float viewHeight = GetViewport() is SubViewport v ? v.Size.Y : 600;
        float halfTan = Mathf.Tan(Mathf.DegToRad(Fov) / 2);
        float distance = setup.Pixels is { } px && px > 0
            ? height * viewHeight / (2 * halfTan * px)
            : Mathf.Max(box.Size.Length(), 0.5f) * 1.6f / Mathf.Max(setup.Zoom, 0.01f);
        var dir = new Vector3(0, 0.25f, 1).Normalized().Rotated(Vector3.Up, Mathf.DegToRad(setup.Yaw));
        var position = target + dir * distance;
        if (Position.IsEqualApprox(position)) return;
        Near = Mathf.Max(distance * 0.01f, 0.01f);
        LookAtFromPosition(position, target, Vector3.Up);
    }
}

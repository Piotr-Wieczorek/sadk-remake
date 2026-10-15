using Godot;
using Sadk.Formats.Map;

namespace Core.Game.Rendering;

/// <summary>
/// Render layers (<c>VisualInstance3D.Layers</c>, <c>Camera3D.CullMask</c>) of the map renderer: which view draws what.
/// A light's layers decide which cameras it lights.
/// </summary>
public static class RenderLayers
{
    public const uint Terrain = 1u << 0;
    public const uint Objects = 1u << 1;
    public const uint Water = 1u << 2;
    public const uint Border = 1u << 3;
    public const uint Particles = 1u << 4;
    public const uint Overlays = 1u << 5;

    /// <summary>
    /// The sun with its shadow map (the main view).
    /// </summary>
    public const uint Sun = 1u << 6;

    /// <summary>
    /// The sun's shadowless copy that lights the mirror view.
    /// </summary>
    public const uint MirrorSun = 1u << 7;

    /// <summary>
    /// A marker only the mirror camera has in its cull mask: shaders tell the mirror pass by it
    /// (<c>sadk_is_mirror_pass</c> in <c>shaders/sadk/mirror.gdshaderinc</c>, renderer.md §8.3).
    /// </summary>
    public const uint MirrorMarker = 1u << 19;

    /// <summary>
    /// What the main camera draws.
    /// </summary>
    public const uint MainView = 0xFFFFF & ~(MirrorSun | MirrorMarker);
}

/// <summary>
/// One part of a map's picture (terrain, water, environment, map objects, or anything a mod adds): made when a map is
/// shown, updated every frame, taken away before the next map. A layer adds its nodes under the renderer (or its
/// instances to <c>renderer.GetWorld3D().Scenario</c>) and asks for the mirror picture through
/// <see cref="MapRenderer.Mirror"/> where its materials read it.
/// </summary>
public interface IMapLayer
{
    /// <summary>
    /// The layer's name in reports.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Builds the layer's picture of a map.
    /// </summary>
    void Show(MapRenderer renderer, MapData map);

    /// <summary>
    /// Takes the layer's picture away (before the next map, or when the renderer goes).
    /// </summary>
    void Clear();

    /// <summary>
    /// Every frame while a map is shown.
    /// </summary>
    void Frame(double delta) { }

    /// <summary>
    /// The renderer's settings changed.
    /// </summary>
    void ApplySettings() { }

    /// <summary>
    /// Lines for the load report: what was drawn, and what was missing and left out.
    /// </summary>
    void Report(List<string> lines) { }
}

/// <summary>
/// The layers every map renderer is made with, in order. core.game registers its own (environment, terrain, water,
/// map objects) when it loads; any other mod may add one the same way (a grid for a map editor, a heat map) and must
/// dispose the registration in its <c>OnUnload</c>, so nothing keeps its code alive:
/// <code><![CDATA[
/// registration = MapLayers.Register("mymod.grid", 500, () => new GridLayer());
/// // OnUnload:
/// registration.Dispose();
/// ]]></code>
/// A renderer made before a registration does not get the layer; <see cref="MapRenderer.AddLayer"/> adds one to a
/// single renderer.
/// </summary>
public static class MapLayers
{
    sealed record Entry(string Name, int Order, Func<IMapLayer> Create) : IDisposable
    {
        public void Dispose() => entries.Remove(this);
    }

    static readonly List<Entry> entries = new();

    /// <summary>
    /// Registers a layer factory; lower <c>order</c> is shown first and drawn as built (core.game: environment 100,
    /// terrain 200, water 300, map objects 400).
    /// </summary>
    public static IDisposable Register(string name, int order, Func<IMapLayer> create)
    {
        var e = new Entry(name, order, create);
        entries.Add(e);
        return e;
    }

    /// <summary>
    /// A new layer of every registered kind, in order.
    /// </summary>
    public static IEnumerable<IMapLayer> CreateAll() =>
        entries.OrderBy(e => e.Order).ThenBy(e => e.Name, StringComparer.Ordinal).Select(e => e.Create()).ToList();
}

/// <summary>
/// Requests for the mirror picture (renderer.md §8.3): a layer whose material reads it — the water, a mirroring terrain
/// pattern, a mod's glass — states the world bounds where it does; the mirror view is drawn only while one of them is in
/// view, as the original draws its reflection scene only while water or ice is visible.
/// </summary>
public sealed class MirrorRequests
{
    readonly Dictionary<object, IReadOnlyList<Aabb>> requests = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Sets the bounds a requester needs the mirror over (replacing its earlier ones); an empty list withdraws.
    /// </summary>
    public void Set(object requester, IReadOnlyList<Aabb> bounds)
    {
        if (bounds.Count == 0) requests.Remove(requester);
        else requests[requester] = bounds;
        Changed?.Invoke();
    }

    /// <summary>
    /// Withdraws a requester's bounds.
    /// </summary>
    public void Remove(object requester)
    {
        if (requests.Remove(requester)) Changed?.Invoke();
    }

    /// <summary>
    /// Whether anyone needs the mirror anywhere.
    /// </summary>
    public bool Any => requests.Count > 0;

    /// <summary>
    /// The requesters, with their bounds.
    /// </summary>
    public IEnumerable<(object Requester, IReadOnlyList<Aabb> Bounds)> All => requests.Select(r => (r.Key, r.Value));

    /// <summary>
    /// How many requested boxes a frustum (<c>Camera3D.GetFrustum()</c>, planes facing out) touches; stops at
    /// <c>limit</c>.
    /// </summary>
    public int CountInView(IReadOnlyList<Plane> frustum, int limit = int.MaxValue)
    {
        int n = 0;
        foreach (var boxes in requests.Values)
            foreach (var b in boxes)
                if (InFrustum(frustum, b) && ++n >= limit) return n;
        return n;
    }

    /// <summary>
    /// Raised when a request is set or withdrawn.
    /// </summary>
    public event Action? Changed;

    internal void Clear() => requests.Clear();

    /// <summary>
    /// Whether a box is at least partly inside a frustum whose planes face out.
    /// </summary>
    public static bool InFrustum(IReadOnlyList<Plane> planes, Aabb b)
    {
        foreach (var p in planes)
        {
            bool allOut = true;
            for (int k = 0; k < 8 && allOut; k++) allOut = p.DistanceTo(b.GetEndpoint(k)) > 0;
            if (allOut) return false;
        }
        return true;
    }
}

/// <summary>
/// core.game's map renderer (docs/remake/renderer.md): a node that draws one map through a camera of its own. Its
/// picture is made by layers (<see cref="IMapLayer"/>): the ones registered in <see cref="MapLayers"/> when it is made,
/// plus any added to it. The map view mode uses it, and so may any other mod (a map editor): make it with a
/// <see cref="RenderContext"/>, add it to the tree, <see cref="Show"/> a map, and move <see cref="Camera"/> (a
/// <see cref="MapCamera"/> does that from the input actions) with <see cref="SetView"/> telling the renderer where the
/// camera looks.
/// </summary>
public sealed partial class MapRenderer : Node3D
{
    /// <summary>
    /// The original's farthest eye distance: zoom step <c>zoomMax</c> 4.0 (constructor S 007876e0) at 21 world units per step,
    /// measured live (camera-input-cutscenes.md §3.2; renderer.md §11.1).
    /// </summary>
    public const float OriginalEyeDistance = 84;

    readonly List<IMapLayer> layers = new();

    public RenderContext Context { get; } = null!;
    public RenderSettings Settings { get; } = null!;

    /// <summary>
    /// The map shown, or null.
    /// </summary>
    public MapData? Map { get; private set; }

    /// <summary>
    /// The renderer's layers, in the order they are shown.
    /// </summary>
    public IReadOnlyList<IMapLayer> Layers => layers;

    /// <summary>
    /// Who needs the mirror picture where.
    /// </summary>
    public MirrorRequests Mirror { get; } = new();

    /// <summary>
    /// The main camera, made current when the renderer enters the tree. Its far plane follows the fog
    /// (renderer.md §11.1); everything else about its pose belongs to whoever moves it.
    /// </summary>
    public Camera3D Camera { get; } = null!;

    /// <summary>
    /// The ground point the camera looks at (the environment spheres and the fog are measured from it).
    /// </summary>
    public Vector3 Focus { get; private set; }

    /// <summary>
    /// The camera's distance from <see cref="Focus"/>.
    /// </summary>
    public float EyeDistance { get; private set; } = OriginalEyeDistance;

    /// <summary>
    /// The presentation clock in seconds (global <c>sadk_time</c>): runs while <see cref="Paused"/> is false.
    /// </summary>
    public double Time { get; private set; }

    /// <summary>
    /// Real time since the renderer was made (global <c>sadk_real_time</c>).
    /// </summary>
    public double RealTime { get; private set; }

    /// <summary>
    /// Stops the presentation clock, and with it every animation in the shaders.
    /// </summary>
    public bool Paused { get; set; }

    /// <summary>
    /// Raised after a map is shown.
    /// </summary>
    public event Action<MapData>? MapShown;

    /// <summary>
    /// For Redot, which makes a node type's objects itself in some cases; a renderer is always made with its context.
    /// </summary>
    public MapRenderer() { }

    public MapRenderer(RenderContext context, RenderSettings settings)
    {
        Context = context;
        Settings = settings;
        Name = "MapRenderer";
        // the original's projection: a horizontal field of view of 50° at every aspect, near plane 1 (renderer.md §8.1)
        Camera = new Camera3D
        {
            Name = "Camera", Fov = 50, KeepAspect = Camera3D.KeepAspectEnum.Width, Near = 1, Far = 3000,
            CullMask = RenderLayers.MainView,
        };
        AddChild(Camera);
        layers.AddRange(MapLayers.CreateAll());
        settings.Changed += ApplySettings;
    }

    public override void _Ready()
    {
        Camera.MakeCurrent();
        GetViewport().AnisotropicFilteringLevel = Settings.Anisotropy switch
        {
            >= 16 => Viewport.AnisotropicFiltering.Anisotropy16X,
            >= 8 => Viewport.AnisotropicFiltering.Anisotropy8X,
            >= 4 => Viewport.AnisotropicFiltering.Anisotropy4X,
            >= 2 => Viewport.AnisotropicFiltering.Anisotropy2X,
            _ => Viewport.AnisotropicFiltering.Disabled,
        };
    }

    public override void _ExitTree()
    {
        Settings.Changed -= ApplySettings;
        Clear();
    }

    /// <summary>
    /// Adds a layer to this renderer only; it is shown at once when a map is shown already.
    /// </summary>
    public void AddLayer(IMapLayer layer)
    {
        layers.Add(layer);
        if (Map is { } map) layer.Show(this, map);
    }

    /// <summary>
    /// Takes a layer away from this renderer.
    /// </summary>
    public void RemoveLayer(IMapLayer layer)
    {
        if (!layers.Remove(layer)) return;
        if (Map is not null) layer.Clear();
        Mirror.Remove(layer);
    }

    /// <summary>
    /// The first layer of a type, or null.
    /// </summary>
    public T? Layer<T>() where T : class, IMapLayer => layers.OfType<T>().FirstOrDefault();

    /// <summary>
    /// Shows a map in place of the previous one. The renderer does not own the map: dispose it after <see cref="Clear"/>.
    /// </summary>
    public void Show(MapData map)
    {
        Clear();
        Map = map;
        var g = map.Geometry;
        var (x0, x1, z0, z1) = g.Extent;
        RenderGlobals.Set("sadk_water_level", g.WaterY);
        RenderGlobals.Set("sadk_height_scale", g.HeightScale);
        RenderGlobals.Set("sadk_map_rect", new Vector4(x0, x1, z0, z1));
        RenderGlobals.Set("sadk_pixel_light", Settings.PixelLight);
        Focus = new Vector3(0, MathF.Max(g.HeightAt(0, 0), g.WaterY), 0);
        foreach (var l in layers) l.Show(this, map);
        MapShown?.Invoke(map);
    }

    /// <summary>
    /// Takes the shown map's picture away.
    /// </summary>
    public void Clear()
    {
        if (Map is null) return;
        for (int i = layers.Count - 1; i >= 0; i--) layers[i].Clear();
        Mirror.Clear();
        Map = null;
    }

    /// <summary>
    /// Where the camera looks: the ground focus point and the eye's distance from it. A camera controller calls this
    /// whenever it moves the camera.
    /// </summary>
    public void SetView(Vector3 focus, float eyeDistance)
    {
        Focus = focus;
        EyeDistance = eyeDistance;
    }

    /// <summary>
    /// The terrain's height at a Godot (x, z); 0 without a map.
    /// </summary>
    public float HeightAt(float x, float z) => Map?.Geometry.HeightAt(x, z) ?? 0;

    /// <summary>
    /// The cell nearest to a Godot (x, z), or null.
    /// </summary>
    public Cell? CellAt(float x, float z) => Map?.Geometry.CellAt(x, z);

    /// <summary>
    /// The terrain or water point under a screen position, or null.
    /// </summary>
    public Vector3? Pick(Vector2 screen) =>
        Map?.Geometry.Raycast(Camera.ProjectRayOrigin(screen), Camera.ProjectRayNormal(screen), Camera.Far);

    /// <summary>
    /// The load report: what was drawn and what could not be (missing settings, patterns, textures, elements).
    /// </summary>
    public List<string> Report()
    {
        var lines = new List<string>();
        if (Map is { } m)
        {
            lines.Add($"{m.Map.Info.Name} ({m.Path}): {m.Map.Width} × {m.Map.Height} cells, water preset {m.Water?.Name ?? "none"}");
            foreach (var l in layers) l.Report(lines);
            lines.AddRange(m.Log);
        }
        lines.AddRange(Context.Log);
        return lines;
    }

    public override void _Process(double delta)
    {
        RealTime += delta;
        if (!Paused) Time += delta;
        // the shaders' clocks, kept short so float precision holds
        RenderGlobals.Set("sadk_time", (float)(Time % 3600));
        RenderGlobals.Set("sadk_real_time", (float)(RealTime % 3600));
        if (Map is null) return;
        foreach (var l in layers) l.Frame(delta);
    }

    void ApplySettings()
    {
        RenderGlobals.Set("sadk_pixel_light", Settings.PixelLight);
        foreach (var l in layers) l.ApplySettings();
    }
}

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
    /// (<c>is_mirror_pass</c> in <c>shaders/sadk/mirror.gdshaderinc</c>, renderer.md §8.3).
    /// </summary>
    public const uint MirrorMarker = 1u << 19;

    /// <summary>
    /// What the main camera draws.
    /// </summary>
    public const uint MainView = 0xFFFFF & ~(MirrorSun | MirrorMarker);
}

/// <summary>
/// core.game's map renderer (docs/remake/renderer.md): a node that draws one map — terrain, water, border, sky and
/// environment, map objects — through a camera of its own. The map view mode uses it, and so may any other mod
/// (a map editor): make it with a <see cref="RenderContext"/>, add it to the tree, <see cref="Show"/> a map, and move
/// <see cref="Camera"/> (a <see cref="MapCamera"/> does that from the mouse and keys) with <see cref="SetView"/> telling
/// the renderer where the camera looks.
/// <para>
/// Each part of the picture lives in a file of its own (<c>MapRenderer.Terrain.cs</c>, <c>MapRenderer.Water.cs</c>,
/// <c>MapRenderer.Objects.cs</c>, ...), joined through the partial methods below: <c>Show*</c> when a map is shown,
/// <c>Clear*</c> before it goes, <c>Frame*</c> every frame, <c>Apply*</c> when the settings change, <c>Report*</c> for the
/// load report.
/// </para>
/// </summary>
public sealed partial class MapRenderer : Node3D
{
    /// <summary>
    /// The original's farthest eye distance: zoom step <c>zoomMax</c> 4.0 (constructor S 007876e0) at 21 world units per step,
    /// measured live (camera-input-cutscenes.md §3.2; renderer.md §11.1).
    /// </summary>
    public const float OriginalEyeDistance = 84;

    public RenderContext Context { get; } = null!;
    public RenderSettings Settings { get; } = null!;

    /// <summary>
    /// The map shown, or null.
    /// </summary>
    public MapData? Map { get; private set; }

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

    public override void _ExitTree() => Settings.Changed -= ApplySettings;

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
        ShowEnvironment(map);
        ShowTerrain(map);
        ShowWater(map);
        ShowObjects(map);
        MapShown?.Invoke(map);
    }

    /// <summary>
    /// Takes the shown map's picture away.
    /// </summary>
    public void Clear()
    {
        if (Map is null) return;
        ClearObjects();
        ClearWater();
        ClearTerrain();
        ClearEnvironment();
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
    /// The load report: what was drawn and what could not be (missing patterns, textures, landscape elements).
    /// </summary>
    public List<string> Report()
    {
        var lines = new List<string>();
        if (Map is { } m)
        {
            lines.Add($"{m.Map.Info.Name} ({m.Path}): {m.Map.Width} × {m.Map.Height} cells, water preset {m.Water.Name}");
            ReportTerrain(lines);
            ReportWater(lines);
            ReportObjects(lines);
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
        FrameEnvironment(delta);
        FrameWater(delta);
        FrameObjects(delta);
    }

    void ApplySettings()
    {
        RenderGlobals.Set("sadk_pixel_light", Settings.PixelLight);
        ApplyEnvironmentSettings();
        ApplyWaterSettings();
        ApplyObjectSettings();
    }

    // Terrain (MapRenderer.Terrain.cs)
    partial void ShowTerrain(MapData map);
    partial void ClearTerrain();
    partial void ReportTerrain(List<string> lines);

    // Environment, sky, light, fog (MapRenderer.Environment.cs)
    partial void ShowEnvironment(MapData map);
    partial void ClearEnvironment();
    partial void FrameEnvironment(double delta);
    partial void ApplyEnvironmentSettings();

    // Water, border skirt, mirror view (MapRenderer.Water.cs)
    partial void ShowWater(MapData map);
    partial void ClearWater();
    partial void FrameWater(double delta);
    partial void ApplyWaterSettings();
    partial void ReportWater(List<string> lines);

    // Map objects (MapRenderer.Objects.cs)
    partial void ShowObjects(MapData map);
    partial void ClearObjects();
    partial void FrameObjects(double delta);
    partial void ApplyObjectSettings();
    partial void ReportObjects(List<string> lines);
}

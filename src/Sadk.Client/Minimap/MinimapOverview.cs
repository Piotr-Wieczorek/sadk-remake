using System.Diagnostics;
using Godot;
using Core.Game.Rendering.Objects;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Minimap;

/// <summary>
/// The camera of the minimap's overview picture (<c>MapCamera::ctor</c> S 0067f9a0, made by <c>Scene::RenderOverviewTexture</c>
/// S 00680d90 for the map's cell grid): the box spanned by the world positions of the cells (0, 0) and (W − 1, H − 1)
/// (<c>CellToWorldPos</c> S 00687790: the cell's sample vertex on the ground), an orthographic projection of the box's x and z
/// sizes (<c>OrthoLH</c> S 006e8e10) with near 0.1 (S 007e02a8) and far 200 (S 007dfe24), the eye above the box's centre at its
/// top plus 50 (the double S 007e5b30) looking straight down at the box's bottom; <c>LookAtLH_AutoUp</c> S 006e9c10 takes +z
/// for up when the view runs along y (S 00882870), so the picture's top is the map's far side (the largest y) and its right
/// the largest x. The box runs from cell centre to cell centre: the outer half cells are not in the picture.
/// <para>
/// [fixed] The original puts only the two corner cells' heights into the box, so ground higher than the top corner plus 49.9 is
/// cut by the near plane and ground lower than its top minus 150 by the far plane: on a map whose corners lie low, the
/// mountains are missing from the minimap (the maintainer's tester, 2026-12-13). The remake's box spans the ground's whole height
/// range (<see cref="Fit(Vector3, Vector3, float, float)"/>, the terrain blocks' bounds) and its far plane reaches the lowest
/// ground (<see cref="FarFor"/>), so the whole map is drawn.
/// </para>
/// </summary>
public static class MinimapOverviewCamera
{
    /// <summary>
    /// The near plane (S 007e02a8).
    /// </summary>
    public const float Near = 0.1f;

    /// <summary>
    /// The far plane (S 007dfe24).
    /// </summary>
    public const float Far = 200f;

    /// <summary>
    /// The eye's height over the box's top (the double S 007e5b30).
    /// </summary>
    public const double EyeAbove = 50.0;

    /// <summary>
    /// The camera for the box of two Godot points (the corner cells' centres): the eye, the point it looks at, and the box's
    /// sizes along x and z (the projection's width and height).
    /// </summary>
    public static (Vector3 Eye, Vector3 Target, float ExtentX, float ExtentZ) Fit(Vector3 a, Vector3 b) =>
        Fit(a, b, MathF.Min(a.Y, b.Y), MathF.Max(a.Y, b.Y));

    /// <summary>
    /// The camera for the box of two Godot points (the corner cells' centres) whose height spans at least the ground's, from
    /// <paramref name="lowest"/> to <paramref name="highest"/> (Godot's y): the eye <see cref="EyeAbove"/> over the highest of
    /// them, looking at the lowest.
    /// </summary>
    public static (Vector3 Eye, Vector3 Target, float ExtentX, float ExtentZ) Fit(Vector3 a, Vector3 b, float lowest, float highest)
    {
        var min = new Vector3(MathF.Min(a.X, b.X), MathF.Min(MathF.Min(a.Y, b.Y), lowest), MathF.Min(a.Z, b.Z));
        var max = new Vector3(MathF.Max(a.X, b.X), MathF.Max(MathF.Max(a.Y, b.Y), highest), MathF.Max(a.Z, b.Z));
        var centre = (min + max) * 0.5f;
        var eye = new Vector3(centre.X, (float)(max.Y + EyeAbove), centre.Z);
        return (eye, new Vector3(centre.X, min.Y, centre.Z), max.X - min.X, max.Z - min.Z);
    }

    /// <summary>
    /// The far plane for a camera of <see cref="Fit(Vector3, Vector3, float, float)"/>: the original's <see cref="Far"/>, or
    /// farther where the lowest ground lies deeper below the eye (with <see cref="EyeAbove"/> to spare for what stands below the
    /// sea, the water's floor).
    /// </summary>
    public static float FarFor(Vector3 eye, Vector3 target) => MathF.Max(Far, eye.Y - target.Y + (float)EyeAbove);

    /// <summary>
    /// The ground's height range in Godot's y, from the terrain blocks' bounds (<see cref="MapData.Blocks"/>); the corner cells'
    /// heights when the map has no blocks.
    /// </summary>
    public static (float Lowest, float Highest) GroundRange(MapData map)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (var block in map.Blocks)
        {
            lo = MathF.Min(lo, block.Bounds.Position.Y);
            hi = MathF.Max(hi, block.Bounds.End.Y);
        }
        if (lo > hi)
        {
            var g = map.Geometry;
            float a = g.CellCenter(new MapPos(0, 0)).Y, b = g.CellCenter(new MapPos(map.Map.Width - 1, map.Map.Height - 1)).Y;
            (lo, hi) = (MathF.Min(a, b), MathF.Max(a, b));
        }
        return (lo, hi);
    }

    /// <summary>
    /// The size in pixels of a render target that shows the box's sizes on a picture of <paramref name="side"/> pixels as the
    /// original's 512 × 512 target does: <c>OrthoLH</c> maps each size to the whole side, a square target stretches a
    /// box that is not square. Godot's orthographic camera keeps the target's aspect, so the remake renders into a target of the
    /// box's aspect with its shorter side <paramref name="side"/> pixels and the widget stretches it to the square, which gives
    /// the same picture. The camera's size runs along the shorter side (<c>KeepHeight</c> true: the height).
    /// </summary>
    public static (Vector2I Size, bool KeepHeight) Target(float extentX, float extentZ, int side)
    {
        if (!(extentX > 0) || !(extentZ > 0)) return (new Vector2I(side, side), true);
        return extentX >= extentZ
            ? (new Vector2I(Math.Clamp((int)MathF.Round(side * extentX / extentZ), side, 4 * side), side), true)
            : (new Vector2I(side, Math.Clamp((int)MathF.Round(side * extentZ / extentX), side, 4 * side)), false);
    }
}

/// <summary>
/// The minimap's map picture: the scene drawn from above into a picture of 512 pixels (<c>MiniMap::RefreshMapTexture</c>
/// S 005f1070 → <c>Scene::RenderOverviewTexture</c> S 00680d90, target <c>X8R8G8B8</c> with a depth buffer). The original draws
/// it once, on the minimap's first update (<c>Update_Face4</c> S 005f1980 fires vtable slot 34 when the countdown +0x28c is 0;
/// the constructor S 005f39b0 and <c>LoadFromXml</c> set it to 0) and again after a graphics device reset
/// (<c>OnDeviceReset</c> S 005f1170); a Godot <see cref="SubViewport"/> keeps its texture over a device loss, so the remake draws
/// it once. Later captures only mask the same picture again (<see cref="MinimapView"/>).
/// <para>
/// What it draws is <c>CMapRenderer::RenderWaterPass</c> S 00688f70 under the <see cref="MinimapOverviewCamera"/>: the terrain's
/// patterns (<c>RenderPatternsPlain</c> S 00689ea0, technique <c>NoShadow</c>: sun and ambient, no shadow map; no unexplored-cell
/// pass, no ground cover), the map objects of detail level 0 (<c>MapObjLayer::RenderEntries</c> S 0068d360,
/// <see cref="ObjectVisual.InOverview"/>) and the water (<c>RenderWaterNoMirror</c>), with every cell revealed
/// (<c>CLandscape::PrepareFullCellPass</c> S 0068a270) and the device fog off; no buildings, streets, borders, decals or
/// characters. In Godot: a viewport sharing the match's world whose camera sees <see cref="RenderLayers.Overview"/> (what the
/// layers put there), the shadowless sun <see cref="RenderLayers.MirrorSun"/> and the marker
/// <see cref="RenderLayers.OverviewMarker"/> by which the shaders drop the fog, the fog of war and the mirror
/// (<c>shaders/sadk/overview.gdshaderinc</c>). The map objects the main camera does not see are out of their batches
/// (renderer.md §4.7): the layer holds them all for the frame of the render (<see cref="ObjectLayer.HoldAll"/>). The clear
/// colour is the map's background (the device's, set by <c>MapEnvData::ApplyToDevice</c> S 006ae3a0; [inferred] that nothing
/// changes it before the render).
/// </para>
/// <para>
/// [TODO] S 00680d90: the original's <c>SetNearPlaneOffset(0, 0)</c> and the cull mode of <c>Scene.currentPass</c> are not
/// compared with the remake's materials; the water's quads are the remake's water layer (a quad per block below the water
/// level) rather than <c>AddWaterTileQuad</c> S 006a7de0 per cell at or below the sea level.
/// </para>
/// </summary>
public sealed partial class MinimapOverview : SubViewport
{
    readonly MapRenderer renderer = null!;
    readonly MapData map = null!;
    readonly Camera3D camera = null!;
    Stage stage;
    bool requested;
    long holdTicks;
    int measureFrames;
    double cpuMs, gpuMs, drawMs, baselineMs;
    // the rendering server's draw of the last frames in milliseconds (FramePreDraw to FramePostDraw), for the cost estimate
    readonly double[] draws = new double[8];
    int drawCount;
    long drawStart;

    enum Stage { Idle, Holding, Drawing, Measuring }

    public MinimapOverview() { }

    /// <param name="renderer">the match's map renderer: its world, its map objects and its environment</param>
    /// <param name="map">the shown map (its geometry)</param>
    public MinimapOverview(MapRenderer renderer, MapData map)
    {
        Name = "MinimapOverview";
        this.renderer = renderer;
        this.map = map;
        Size = new Vector2I(MinimapPixels.DefaultBaseSize, MinimapPixels.DefaultBaseSize);
        RenderTargetUpdateMode = UpdateMode.Disabled;
        RenderTargetClearMode = ClearMode.Always;
        TransparentBg = false;
        Msaa3D = Msaa.Disabled;
        ScreenSpaceAA = ScreenSpaceAAEnum.Disabled;
        PositionalShadowAtlasSize = 0;
        camera = new Camera3D
        {
            Name = "OverviewCamera", Projection = Camera3D.ProjectionType.Orthogonal, Near = MinimapOverviewCamera.Near,
            Far = MinimapOverviewCamera.Far, Current = true,
            CullMask = RenderLayers.Overview | RenderLayers.MirrorSun | RenderLayers.OverviewMarker,
        };
        AddChild(camera);
    }

    /// <summary>
    /// The picture has been drawn at least once.
    /// </summary>
    public bool Drawn { get; private set; }

    /// <summary>
    /// The last render's cost in milliseconds, for the report: the viewport's render time on the CPU and the GPU
    /// (<c>ViewportSetMeasureRenderTime</c>; 0 where the renderer does not measure, as the Compatibility one), the rendering
    /// server's draw of that frame over the mean of the eight before it (the whole frame's draw on the CPU, the main view
    /// included), and the time the map objects' hold and release took.
    /// </summary>
    public (double CpuMs, double GpuMs, double ExtraDrawMs, double HoldMs) Cost =>
        (cpuMs, gpuMs, drawMs - baselineMs, holdTicks * 1000.0 / Stopwatch.Frequency);

    public override void _EnterTree()
    {
        RenderingServer.FramePreDraw += PreDraw;
        RenderingServer.FramePostDraw += PostDraw;
    }

    public override void _ExitTree()
    {
        RenderingServer.FramePreDraw -= PreDraw;
        RenderingServer.FramePostDraw -= PostDraw;
    }

    void PreDraw() => drawStart = Stopwatch.GetTimestamp();

    void PostDraw()
    {
        if (drawStart == 0) return;
        draws[drawCount++ % draws.Length] = (Stopwatch.GetTimestamp() - drawStart) * 1000.0 / Stopwatch.Frequency;
    }

    double LastDraw => drawCount == 0 ? 0 : draws[(drawCount - 1) % draws.Length];

    double MeanDraw()
    {
        int n = Math.Min(drawCount, draws.Length);
        double sum = 0;
        for (int i = 0; i < n; i++) sum += draws[i];
        return n == 0 ? 0 : sum / n;
    }

    /// <summary>
    /// The picture was drawn (raised the frame after the render).
    /// </summary>
    public event Action? Rendered;

    /// <summary>
    /// Asks for one render (<c>RefreshMapTexture</c> S 005f1070); it runs over the next frames: the map objects are held in
    /// their batches, the frame after they are drawn, then released.
    /// </summary>
    public void Request() => requested = true;

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        switch (stage)
        {
            case Stage.Idle:
                if (!requested || !renderer.IsInsideTree() || !renderer.IsShowing) return;
                requested = false;
                Place();
                long t0 = Stopwatch.GetTimestamp();
                renderer.Services.Get<IObjectPlaces>()?.HoldAll();
                holdTicks = Stopwatch.GetTimestamp() - t0;
                // the batches upload the held objects in the layer's next frame, which runs before this frame's draw
                stage = Stage.Holding;
                break;
            case Stage.Holding:
                baselineMs = MeanDraw();
                RenderingServer.ViewportSetMeasureRenderTime(GetViewportRid(), true);
                RenderTargetUpdateMode = UpdateMode.Once;
                stage = Stage.Drawing;
                break;
            case Stage.Drawing:
                cpuMs = RenderingServer.ViewportGetMeasuredRenderTimeCpu(GetViewportRid());
                gpuMs = RenderingServer.ViewportGetMeasuredRenderTimeGpu(GetViewportRid());
                drawMs = LastDraw;
                long t1 = Stopwatch.GetTimestamp();
                renderer.Services.Get<IObjectPlaces>()?.ReleaseAll();
                holdTicks += Stopwatch.GetTimestamp() - t1;
                Drawn = true;
                measureFrames = 0;
                stage = Stage.Measuring;
                Rendered?.Invoke();
                break;
            case Stage.Measuring:
                // the GPU's time arrives some frames late; the largest of the next few is kept
                var rid = GetViewportRid();
                cpuMs = Math.Max(cpuMs, RenderingServer.ViewportGetMeasuredRenderTimeCpu(rid));
                gpuMs = Math.Max(gpuMs, RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid));
                if (++measureFrames < 4) return;
                RenderingServer.ViewportSetMeasureRenderTime(rid, false);
                var (cpu, gpu, extra, hold) = Cost;
                GD.Print($"core.game.minimap: overview {Size.X} x {Size.Y} drawn: viewport {cpu:0.00} ms CPU, {gpu:0.00} ms GPU"
                         + $" (0: not measured by this renderer); the frame's draw {drawMs:0.00} ms against {baselineMs:0.00} ms before"
                         + $" (+{extra:0.00} ms); map objects held and released in {hold:0.00} ms");
                stage = Stage.Idle;
                break;
        }
    }

    // the camera over the map (MapCamera::ctor S 0067f9a0), the target of the box's aspect, the environment without sky or fog
    void Place()
    {
        var g = map.Geometry;
        var (lowest, highest) = MinimapOverviewCamera.GroundRange(map);
        var (eye, target, ex, ez) = MinimapOverviewCamera.Fit(g.CellCenter(new MapPos(0, 0)),
            g.CellCenter(new MapPos(map.Map.Width - 1, map.Map.Height - 1)), lowest, highest);
        camera.Far = MinimapOverviewCamera.FarFor(eye, target);
        var (size, keepHeight) = MinimapOverviewCamera.Target(ex, ez, MinimapPixels.DefaultBaseSize);
        Size = size;
        World3D = renderer.GetWorld3D();
        camera.KeepAspect = keepHeight ? Camera3D.KeepAspectEnum.Height : Camera3D.KeepAspectEnum.Width;
        camera.Size = keepHeight ? ez : ex;
        // straight down; the original's up +z is Godot's -z (the far side of the map)
        camera.LookAtFromPosition(eye, target, Vector3.Forward);
        var env = (Godot.Environment)renderer.Environment.Environment.Duplicate();
        var bg = renderer.Environment.WorldsOwn.Background;
        env.BackgroundMode = Godot.Environment.BGMode.Color;
        env.BackgroundColor = new Color(bg.X, bg.Y, bg.Z);
        env.FogEnabled = false;
        env.VolumetricFogEnabled = false;
        env.SsaoEnabled = false;
        env.SsrEnabled = false;
        env.GlowEnabled = false;
        camera.Environment = env;
        GD.Print($"core.game.minimap: overview camera eye {eye}, at {target}, extent {ex:0.##} x {ez:0.##}, target {size.X} x {size.Y}");
    }
}

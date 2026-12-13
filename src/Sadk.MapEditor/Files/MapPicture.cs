using Core.Game.Rendering;
using Core.Game.Rendering.Minimap;
using Core.Game.Rendering.Objects;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Rendering;

namespace Core.MapEditor;

/// <summary>
/// A picture of the whole map from straight above (docs/remake/map-editor.md §3.1): the map's preview that Save writes and the
/// picture of File, Render map. Drawn as the minimap's overview picture is (<see cref="MinimapOverview"/>, the original's
/// <c>Scene::RenderOverviewTexture</c> S 00680d90): the orthographic camera over the box of the corner cells
/// (<see cref="MinimapOverviewCamera"/>), the map's own light and environment without fog, the terrain, the map objects of the
/// overview and the water; the editor's overlays only when asked (<see cref="RenderLayers.Overlays"/>, where the overlays of the View
/// menu are drawn). The target has the box's aspect, its longer side the asked size's, and the picture is scaled to the asked
/// size afterwards (the minimap stretches its square the same way). A node for the frames of one render; it frees itself.
/// <para>
/// [TODO] tiles: a picture larger than the graphics card renders in one target (§3.1, "rendered in tiles and joined") is
/// rendered at the largest size and scaled up.
/// </para>
/// </summary>
internal sealed partial class MapPicture : SubViewport
{
    /// <summary>
    /// The largest side of one render target ([inferred] what every Godot renderer takes: 16384).
    /// </summary>
    public const int MaxSide = 16384;

    /// <summary>
    /// The preview picture's size (the converted maps' <c>preview.png</c>, from the original's 128 × 128 <c>.bmp</c>).
    /// </summary>
    public const int PreviewSide = 128;

    readonly MapRenderer renderer = null!;
    readonly MapData map = null!;
    readonly Camera3D camera = null!;
    readonly Vector2I want;
    readonly Action<Image?> done = null!;
    int stage, waited;

    public MapPicture() { }

    MapPicture(MapRenderer renderer, MapData map, Vector2I want, bool overlays, Action<Image?> done)
    {
        Name = "MapPicture";
        this.renderer = renderer;
        this.map = map;
        this.want = want;
        this.done = done;
        RenderTargetUpdateMode = UpdateMode.Disabled;
        RenderTargetClearMode = ClearMode.Always;
        TransparentBg = false;
        Msaa3D = Msaa.Msaa4X;
        PositionalShadowAtlasSize = 0;
        camera = new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal, Near = MinimapOverviewCamera.Near, Far = MinimapOverviewCamera.Far,
            Current = true,
            CullMask = RenderLayers.Overview | RenderLayers.MirrorSun | RenderLayers.OverviewMarker | (overlays ? RenderLayers.Overlays : 0),
        };
        AddChild(camera);
    }

    /// <summary>
    /// Renders the shown map into a picture of <paramref name="width"/> × <paramref name="height"/> pixels over the next frames and
    /// hands it to <paramref name="done"/> (null when the map is not shown within a second).
    /// </summary>
    public static void Render(Node parent, EditorContext c, int width, int height, bool overlays, Action<Image?> done)
    {
        width = Math.Clamp(width, 1, MaxSide);
        height = Math.Clamp(height, 1, MaxSide);
        parent.AddChild(new MapPicture(c.Renderer, c.Shown, new Vector2I(width, height), overlays, done));
    }

    public override void _Process(double delta)
    {
        switch (stage)
        {
            case 0:
                if (!renderer.IsInsideTree() || !renderer.IsShowing)
                {
                    if (++waited > 60) Finish(null);
                    return;
                }
                Place();
                // the map objects out of the main camera's batches are held for the render (MinimapOverview)
                renderer.Services.Get<IObjectPlaces>()?.HoldAll();
                stage = 1;
                return;
            case 1:
                RenderTargetUpdateMode = UpdateMode.Once;
                stage = 2;
                return;
            default:
                renderer.Services.Get<IObjectPlaces>()?.ReleaseAll();
                var image = GetTexture().GetImage();
                if (image.IsCompressed()) image.Decompress();
                if (image.GetWidth() != want.X || image.GetHeight() != want.Y) image.Resize(want.X, want.Y, Image.Interpolation.Lanczos);
                Finish(image);
                return;
        }
    }

    void Finish(Image? image)
    {
        SetProcess(false);
        QueueFree();
        try { done(image); }
        catch (Exception e) when (e is not OutOfMemoryException) { GD.PushError($"core.mapeditor: the map picture's receiver failed: {e.Message}"); }
    }

    // the overview's camera (MinimapOverview.Place) with a target of the box's aspect whose longer side is the asked size's
    void Place()
    {
        var g = map.Geometry;
        var (lowest, highest) = MinimapOverviewCamera.GroundRange(map);
        var (eye, target, ex, ez) = MinimapOverviewCamera.Fit(g.CellCenter(new MapPos(0, 0)),
            g.CellCenter(new MapPos(map.Map.Width - 1, map.Map.Height - 1)), lowest, highest);
        camera.Far = MinimapOverviewCamera.FarFor(eye, target);
        int side = Math.Max(want.X, want.Y);
        Size = ex >= ez
            ? new Vector2I(side, Math.Clamp((int)MathF.Round(side * ez / MathF.Max(ex, 0.001f)), 1, MaxSide))
            : new Vector2I(Math.Clamp((int)MathF.Round(side * ex / MathF.Max(ez, 0.001f)), 1, MaxSide), side);
        World3D = renderer.GetWorld3D();
        camera.KeepAspect = ex >= ez ? Camera3D.KeepAspectEnum.Width : Camera3D.KeepAspectEnum.Height;
        camera.Size = MathF.Max(ex >= ez ? ex : ez, 0.001f);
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
    }
}

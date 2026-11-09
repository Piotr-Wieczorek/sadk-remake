using Godot;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Objects;
using Core.Game.Rendering.Selection;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The camera of the selection picture (<c>MapCamera::ctor</c> S 00680ef0, called by <c>S2CG::Scene::RenderPreviewTexture</c>
/// S 00681300): the game camera's field of view and view direction, the look-at point moved to the centre of the object's box,
/// the eye pulled back along the view direction by <c>max(size.x, size.y, size.z) × 1.725 / tan(fov)</c> (the constant the
/// double S 007f9030; <c>fov</c> the full horizontal angle, camera-input-cutscenes.md §3.1), near 0.1, far 200.
/// </summary>
public static class SelectionPreviewCamera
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
    /// The distance factor (the double S 007f9030).
    /// </summary>
    public const double DistanceFactor = 1.725;

    /// <summary>
    /// The picture's size in pixels (<c>MenuSelection +0x30 previewTextureSize</c>, 0x100 from the constructor S 00617c70); the
    /// layout draws it into the 244 × 244 <c>selectionPicture</c> (<c>Shape::BindTexture</c> S 004a86d0 maps the whole
    /// texture).
    /// </summary>
    public const int TextureSize = 0x100;

    /// <summary>
    /// The preview camera's eye and look-at point for a game camera at <paramref name="eye"/> looking along
    /// <paramref name="forward"/> with the horizontal field of view <paramref name="fovDegrees"/>, framing
    /// <paramref name="bounds"/> (S 00680ef0: the largest of the box's three sizes, the product with 1.725 in double, the
    /// tangent and the quotient in float).
    /// </summary>
    public static (Vector3 Eye, Vector3 Target) Fit(Vector3 eye, Vector3 forward, float fovDegrees, Aabb bounds)
    {
        var dir = forward.Normalized();
        var target = bounds.GetCenter();
        var size = bounds.Size;
        float extent = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
        float tan = (float)Math.Tan(Mathf.DegToRad(fovDegrees));
        float distance = (float)(extent * DistanceFactor / tan);
        return (target - distance * dir, target);
    }
}

/// <summary>
/// The selection picture's render (<c>MenuSelection::UpdatePreviewImage</c> S 00615990,
/// <c>ScreenPickHelper::RenderObjectPreview</c> S 0068cae0, <c>S2CG::Scene::RenderPreviewTexture</c> S 00681300): the scene
/// drawn once into a 256 × 256 picture by a camera framing the selected object (<see cref="SelectionPreviewCamera"/>), when
/// the selection is made (<c>LoadFromXml</c> S 006164f0 and <c>RefreshFromGameSelection</c> S 00617800 call it directly). The
/// original draws it again from <c>MenuSelection::Update</c> S 006163f0 only while <c>+0x2c</c> is set (every frame) or once
/// when <c>+0x49</c> is set (then cleared, 00616414); the constructor S 00617c70 sets both to 0. [known] <c>+0x49</c> is set only
/// by <c>Object_SetFlag49</c> S 00615640, called only from <c>Game::OnDeviceReset</c> (005eabbf), so the picture is drawn again
/// once after a graphics device reset; a Godot <see cref="SubViewport"/> keeps its texture over a device loss, so the remake
/// has no such redraw (presentation only). <c>+0x2c</c>: [inferred: no writer besides the constructor's 0 (00617ce9) was found by
/// an instruction search for constant stores; register-valued stores were not ruled out one by one]. The object is the building's render
/// instance for a building and the map object of its id for anything else (a flag); a street or a cell has none, and the
/// picture then shows the layout's <c>noSelectionTexture</c>. Godot-first: a <see cref="SubViewport"/> sharing the match's
/// world, with its own camera, updated once per selection.
/// </summary>
public sealed partial class SelectionPreview : SubViewport
{
    readonly MapRenderer renderer = null!;
    readonly Camera3D camera = null!;

    public SelectionPreview() { }

    /// <param name="renderer">the match's map renderer: its world, its game camera, the buildings' and map objects' boxes</param>
    /// <param name="selection">the selection whose object is drawn</param>
    public SelectionPreview(MapRenderer renderer, MenuSelection selection)
    {
        Name = "SelectionPreview";
        this.renderer = renderer;
        Size = new Vector2I(SelectionPreviewCamera.TextureSize, SelectionPreviewCamera.TextureSize);
        RenderTargetUpdateMode = UpdateMode.Disabled;
        camera = new Camera3D { Name = "PreviewCamera", Near = SelectionPreviewCamera.Near, Far = SelectionPreviewCamera.Far, Current = true };
        AddChild(camera);
        selection.PreviewRequested += Show;
    }

    /// <summary>
    /// Whether the picture shows an object (false: the layout's no-selection picture).
    /// </summary>
    public bool Showing { get; private set; }

    /// <summary>
    /// The box last framed (world space), null when none.
    /// </summary>
    public Aabb? Framed { get; private set; }

    /// <summary>
    /// The picture changed: true when it shows an object, false for the no-selection picture.
    /// </summary>
    public event Action<bool>? Changed;

    /// <summary>
    /// Draws the object of a selection once, or shows the no-selection picture when it has no render object.
    /// </summary>
    public void Show(SelectionTarget target)
    {
        var bounds = Bounds(target);
        Framed = bounds;
        Showing = bounds is not null;
        if (bounds is { } box && renderer.IsInsideTree())
        {
            var main = renderer.Camera;
            World3D = renderer.GetWorld3D();
            camera.Fov = main.Fov;
            camera.KeepAspect = main.KeepAspect;
            camera.CullMask = main.CullMask;
            camera.Environment = main.Environment;
            camera.Attributes = main.Attributes;
            var (eye, at) = SelectionPreviewCamera.Fit(main.GlobalPosition, -main.GlobalBasis.Z, main.Fov, box);
            camera.LookAtFromPosition(eye, at, Vector3.Up);
            RenderTargetUpdateMode = UpdateMode.Once;
            PreviewTiming.Measure(this, $"selection picture of {target.Kind} {target.Id}");
            GD.Print($"core.game.select: preview of {target.Kind} {target.Id}: box {box.Position} + {box.Size}, eye {eye}, at {at}");
        }
        Changed?.Invoke(Showing);
    }

    // the object's box: the building's render instance (BuildingRenderer::LookupInstanceIndexByUnique S 00615ee0), else the
    // map object of the id (MapObjLayer::GetInstanceByUnique S 0068e0f0)
    Aabb? Bounds(SelectionTarget target)
    {
        if (target.IsNone) return null;
        if (target.Kind == GameSelection.Building) return renderer.Services.Get<IBuildingPlaces>()?.WorldBounds(target.Id.Value);
        return renderer.Services.Get<IObjectPlaces>()?.WorldBounds(new ObjectId(target.Id.Value));
    }
}

/// <summary>
/// The render time of a picture drawn once through a viewport of its own (the selection picture, the ship and catapult
/// pictures; renderer.md §20), logged with the match's stats (<c>stats=true</c>, <see cref="BuildMode.UiFrameProfile"/>):
/// such a picture renders the whole world a second time in the frame after the click, inside Godot's drawing, where the
/// frame profiles do not see it. Over the next few drawings the largest measured CPU and GPU times are printed as
/// <c>PREVIEW &lt;what&gt;: cpu=… gpu=…</c>.
/// </summary>
public static class PreviewTiming
{
    /// <summary>
    /// The most drawings after the request over which the picture's times are awaited (the rendering device hands a
    /// frame's timestamps back when it comes round to that frame's slot again, two or three drawings later).
    /// </summary>
    public const int Frames = 16;

    // the viewports a measurement is under way for
    static readonly HashSet<ulong> measuring = new();

    /// <summary>
    /// Measures the viewport's render when the stats are on, printed as soon as its times arrive or as
    /// <c>not measured</c> after <see cref="Frames"/> drawings.
    /// <para>
    /// While it measures, the viewport is drawn with every drawing instead of once, and left disabled afterwards (as a
    /// viewport drawn once is): Godot's <c>RendererViewport::draw_viewports</c> clears its map of timestamp names to
    /// viewports with every drawing and <c>handle_timestamp</c> looks the name up in it when the results arrive, so only
    /// a viewport that is drawn again in that later drawing gets its times; one drawn once never does (0 on every click
    /// of the game PC). The server's frame profile, which lists the stamps by name, is not open to scripts.
    /// </para>
    /// </summary>
    public static void Measure(SubViewport viewport, string what)
    {
        if (!BuildMode.UiFrameProfile.Enabled || !viewport.IsInsideTree()) return;
        ulong key = viewport.GetInstanceId();
        if (!measuring.Add(key)) return;
        var rid = viewport.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(rid, true);
        // an earlier picture's times stay on the viewport until the new ones arrive
        double cpu0 = RenderingServer.ViewportGetMeasuredRenderTimeCpu(rid), gpu0 = RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid);
        int frames = 0;
        viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        void Read()
        {
            bool valid = GodotObject.IsInstanceValid(viewport);
            double cpu = valid ? RenderingServer.ViewportGetMeasuredRenderTimeCpu(rid) : 0, gpu = valid ? RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid) : 0;
            bool has = valid && (cpu != cpu0 || gpu != gpu0);
            if (valid && !has && ++frames < Frames)
            {
                // a picture asked for meanwhile set the mode to once
                viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
                return;
            }
            RenderingServer.FramePostDraw -= Read;
            measuring.Remove(key);
            if (!valid) return;
            viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            RenderingServer.ViewportSetMeasureRenderTime(rid, false);
            GD.Print(has ? $"PREVIEW {what}: cpu={cpu:0.00}ms gpu={gpu:0.00}ms" : $"PREVIEW {what}: not measured in {frames} drawings");
        }
        RenderingServer.FramePostDraw += Read;
    }
}

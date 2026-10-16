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
/// the selection is made; the original draws it again only while <c>MenuSelection +0x2c</c> (every frame, 0 from the
/// constructor) or <c>+0x49</c> (dirty) is set [inferred: no writer of either was found]. The object is the building's render
/// instance for a building and the map object of its id for anything else (a flag); a street or a cell has none, and the
/// picture then shows the layout's <c>noSelectionTexture</c>. Godot-first: a <see cref="SubViewport"/> sharing the match's
/// world, with its own camera, updated once per selection.
/// <para>
/// The picture shown is <see cref="Picture"/>, the render read back once after it was drawn, not the viewport's live texture:
/// the original binds its render target, which holds the frame's colours as drawn (<c>Shape::BindTexture</c> S 004a86d0),
/// and so does the read-back image, while the Compatibility renderer's viewport texture is sampled through the GPU's sRGB
/// decode and showed every colour one gamma step darker in the HUD (a dark building nearly black; measured: a pixel of 23
/// in the render showed as 2). The read-back costs one 256 × 256 copy per selection.
/// </para>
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
    /// The picture changed: true when it shows an object (<see cref="Picture"/> holds it), false for the no-selection picture.
    /// </summary>
    public event Action<bool>? Changed;

    /// <summary>
    /// The last object's picture, read back from the render (null before the first).
    /// </summary>
    public ImageTexture? Picture { get; private set; }

    int request;

    /// <summary>
    /// Draws the object of a selection once, or shows the no-selection picture when it has no render object.
    /// </summary>
    public void Show(SelectionTarget target)
    {
        var bounds = Bounds(target);
        Framed = bounds;
        Showing = bounds is not null;
        int asked = ++request;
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
            GD.Print($"core.game.select: preview of {target.Kind} {target.Id}: box {box.Position} + {box.Size}, eye {eye}, at {at}");
            _ = Capture(asked);
            return;
        }
        Changed?.Invoke(Showing);
    }

    // the render read back once it was drawn (the frame's draw ends with FramePostDraw); a later selection supersedes it
    async System.Threading.Tasks.Task Capture(int asked)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (asked != request || !IsInsideTree()) return;
        var image = GetTexture().GetImage();
        if (Picture is { } texture && texture.GetSize() == image.GetSize()) texture.Update(image);
        else Picture = ImageTexture.CreateFromImage(image);
        Changed?.Invoke(Showing);
    }

    // the object's box: the building's render instance (BuildingRenderer::LookupInstanceIndexByUnique S 00615ee0), else the
    // map object of the id (MapObjLayer::GetInstanceByUnique S 0068e0f0)
    Aabb? Bounds(SelectionTarget target)
    {
        if (target.IsNone) return null;
        if (target.Kind == GameSelection.Building) return renderer.Layer<BuildingLayer>()?.WorldBounds(target.Id.Value);
        if (renderer.Layer<ObjectLayer>()?.Get(new ObjectId(target.Id.Value)) is { Visual: { } visual } record)
            return record.Transform * visual.Bounds;
        return null;
    }
}

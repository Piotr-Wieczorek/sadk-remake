using Godot;

namespace Sadk.Presentation.Ui;

/// <summary>
/// The whole-pixel rectangle of an original UI shape (<c>UiSprite_RenderToOwnerRect</c> S 004aa310).
/// <para>
/// [known] The original lays a widget out in screen fractions (<c>Deployment</c>: position and size as floats) and turns each
/// of them into pixels on its own: <c>RelativeToPixelsX</c> S 004aab50 / <c>RelativeToPixelsY</c> S 004aab80 multiply the
/// fraction by the back buffer's width or height, and <c>__ftol2_sse</c> S 006f2af0 truncates toward zero (no +0.5) the
/// position's x and y and the size's width and height, four truncations, so the right edge is
/// <c>trunc(x) + trunc(w)</c>, not <c>trunc(x + w)</c>. <c>Shape::DrawSliced</c> S 004a8f70 draws its quads on that integer
/// rectangle (<c>DrawQuad</c> S 004a88a0 puts them at −0.5 px, the Direct3D 9 pixel centre, which is a whole pixel in Godot).
/// Every picture, icon, button background and frame goes through that function, text does not (its pen position is its own).
/// So a box whose top or left falls between two pixels lands higher or further left in the original than an unrounded
/// rectangle would. The original computes the rectangle anew from the owner's deployment every time it draws, so nothing
/// carries from one frame to the next; the remake's shapes (<see cref="SnappedNinePatch"/>, <see cref="SnappedTextureRect"/>)
/// likewise compute it from their owner's unsnapped rectangle (<see cref="Offsets"/>) whenever that rectangle changes.
/// </para>
/// [TODO] S 004aab50: the original multiplies the float32 fraction (position over the back buffer's size) by the size again,
/// which loses one pixel in rare cases (99.99999 truncates to 99); the remake's layout is in pixels from the start and does
/// not carry that rounding error. [TODO] S 004a8f70: the nine-slice's inner edges (<c>ftol</c> of x + border and of
/// x + w − border) are the NinePatchRect's own, not the original's; borders are whole pixels in the layouts, so they agree.
/// </summary>
public static class UiPixelSnap
{
    // the layout's float arithmetic can leave a whole pixel a few ulps short (99.99999), which a truncation would drop; the
    // original's fractions are exact in the cases the layouts use
    const float Tolerance = 1e-3f;

    /// <summary>
    /// The rectangle the original draws for a shape whose layout rectangle is <paramref name="rect"/> (in screen pixels): its
    /// position and size each truncated toward zero on their own (S 004aa310).
    /// </summary>
    public static Rect2 Snap(Rect2 rect) =>
        new(Truncate(rect.Position.X), Truncate(rect.Position.Y), Truncate(rect.Size.X), Truncate(rect.Size.Y));

    static float Truncate(float v) => MathF.Truncate(v + (v >= 0 ? Tolerance : -Tolerance));

    /// <summary>
    /// The offsets of a shape anchored to its owner's full rectangle that put it on the whole-pixel rectangle
    /// (<see cref="Snap"/>) of the owner's on-screen rectangle <paramref name="owner"/>: each edge's distance from the owner's
    /// edge. They depend on the owner's rectangle alone, never on where the shape was before.
    /// </summary>
    public static (float Left, float Top, float Right, float Bottom) Offsets(Rect2 owner)
    {
        var snapped = Snap(owner);
        return (snapped.Position.X - owner.Position.X, snapped.Position.Y - owner.Position.Y,
            snapped.End.X - owner.End.X, snapped.End.Y - owner.End.Y);
    }

    /// <summary>
    /// Puts <paramref name="shape"/>, which fills its owner (the parent control, the widget the shape belongs to), on the
    /// whole-pixel rectangle of the owner's on-screen rectangle (<see cref="Offsets"/>). Under a scaled or rotated ancestor the
    /// shape fills the owner unsnapped (the original's deployments are screen fractions with no such transforms; flashes
    /// scale themselves, UiFlash). Setting the same offsets again changes nothing, so the notifications the change raises on
    /// the shape end after one more call.
    /// <para>
    /// The shape's own global transform is read at the end: Godot passes a transform change down only to items whose global
    /// transform is valid (an item already marked out of date is skipped with its children), and nothing else reads a shape's,
    /// so without the read only the owner's first move after the shape was fitted would reach it (a bar's tip moving with
    /// its value kept the place of its first value). [inferred: the kept boxes' check, docs/development.md "Game"]
    /// </para>
    /// </summary>
    public static void FitOwner(Control shape)
    {
        if (!shape.IsInsideTree() || shape.GetParentControl() is not { } owner) return;
        var transform = owner.GetGlobalTransform();
        var (left, top, right, bottom) = transform.X.IsEqualApprox(Vector2.Right) && transform.Y.IsEqualApprox(Vector2.Down)
            ? Offsets(owner.GetGlobalRect())
            : (0f, 0f, 0f, 0f);
        shape.OffsetLeft = left;
        shape.OffsetTop = top;
        shape.OffsetRight = right;
        shape.OffsetBottom = bottom;
        shape.GetGlobalTransform();
    }

    /// <summary>
    /// Makes <paramref name="shape"/> fill its owner and follow its owner's on-screen rectangle (<see cref="FitOwner"/>): its
    /// anchors on the owner's full rectangle, and the transform notification on, because an ancestor's move changes the
    /// rectangle without resizing the shape. It costs nothing while nothing moves.
    /// </summary>
    public static void Follow(Control shape)
    {
        shape.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        shape.SetNotifyTransform(true);
    }

    /// <summary>
    /// The notifications after which a shape fits its owner again: the owner resized (so the shape did), an ancestor moved,
    /// or the shape entered the tree.
    /// </summary>
    public static bool Refits(int what) => what == (int)Control.NotificationResized || what == (int)CanvasItem.NotificationTransformChanged
        || what == (int)Node.NotificationEnterTree;
}

/// <summary>
/// A nine-slice frame filling its owner, on the original's whole-pixel rectangle of the owner (<see cref="UiPixelSnap"/>).
/// </summary>
public sealed partial class SnappedNinePatch : NinePatchRect
{
    public SnappedNinePatch() => UiPixelSnap.Follow(this);

    public override void _Notification(int what)
    {
        if (UiPixelSnap.Refits(what)) UiPixelSnap.FitOwner(this);
    }
}

/// <summary>
/// A picture filling its owner, on the original's whole-pixel rectangle of the owner (<see cref="UiPixelSnap"/>).
/// </summary>
public sealed partial class SnappedTextureRect : TextureRect
{
    public SnappedTextureRect() => UiPixelSnap.Follow(this);

    public override void _Notification(int what)
    {
        if (UiPixelSnap.Refits(what)) UiPixelSnap.FitOwner(this);
    }
}

namespace Core.Game.Rendering.Minimap;

/// <summary>
/// The part of the minimap's picture that the widget shows: the original's source rectangle, the mapping of the minimap's
/// shape (<c>nMenu::MiniMap</c> +0x1b0 .. +0x1c8, hud-panels.md §3.7), here in fractions of the picture (the original keeps
/// texels of its 512 × 512 capture; both overlays follow the same fraction, <c>Update_Face4</c> S 005f1980 halves the
/// rectangle for their 256 × 256 textures). The whole picture is <c>(0, 0, 1, 1)</c>; that is also the zoom's lower limit.
/// <para>
/// Zoom and pan are the only state: <see cref="ZoomAround"/> is <c>MiniMap::ZoomAroundPoint</c> S 005f1af0 (called by the wheel
/// handler S 005f2390), <see cref="Pan"/> the middle-button branch of <c>OnMouseMove_Face8</c> S 005f2130, <see cref="ToTexture"/>
/// the picture point under a cursor (<c>FocusCameraOnCursor</c> S 005f1520) and <see cref="ToView"/> its inverse
/// (<c>TextureToViewCoords</c> S 005f13f0, used by the symbols and the view frame).
/// </para>
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class MinimapSource
{
    /// <summary>
    /// The wheel's divisor: one notch zooms by <c>(15 − notches) / 15</c> (the double at S 007e2aa8, <c>OnMouseWheel_Face8</c>
    /// S 005f2390).
    /// </summary>
    public const double WheelDivisor = 15.0;

    /// <summary>
    /// A zoom-in step is refused once the rectangle is narrower or lower than the picture over this (the double 10.0 at
    /// S 007e2508, <c>ZoomAroundPoint</c> S 005f1af0).
    /// </summary>
    public const double ZoomLimit = 10.0;

    /// <summary>
    /// The rectangle's left edge, 0..1.
    /// </summary>
    public float X { get; private set; }

    /// <summary>
    /// The rectangle's top edge, 0..1 (the picture's rows run top-down: the far side of the map, larger y, is row 0).
    /// </summary>
    public float Y { get; private set; }

    /// <summary>
    /// The rectangle's width, 0..1.
    /// </summary>
    public float W { get; private set; } = 1f;

    /// <summary>
    /// The rectangle's height, 0..1.
    /// </summary>
    public float H { get; private set; } = 1f;

    /// <summary>
    /// The wheel's factor for <paramref name="notches"/> (forward positive): <c>(15 − notches) / 15</c>.
    /// </summary>
    public static float WheelFactor(int notches) => (float)((15 - notches) / WheelDivisor);

    /// <summary>
    /// <c>MiniMap::ZoomAroundPoint</c> S 005f1af0: scales the rectangle by <paramref name="factor"/> about the point
    /// <paramref name="ax"/>, <paramref name="ay"/> of the widget (0..1 across and down, the cursor): a factor below 1 zooms
    /// in and is refused when the rectangle is already narrower than the picture over ten or lower than that (a zoom out is never
    /// refused). The corners scale about the anchor, then x and y are clamped to 0, the size to the picture, and the far edges
    /// back inside the picture, in that order (so near an edge the rectangle slides instead of keeping its anchor).
    /// </summary>
    /// <returns>false when the step was refused</returns>
    public bool ZoomAround(float factor, float ax, float ay)
    {
        if (factor < 1f && (W < 1.0 / ZoomLimit || H < 1.0 / ZoomLimit)) return false;
        float anchorX = X + ax * W, anchorY = Y + ay * H;
        float x = anchorX + factor * (X - anchorX), y = anchorY + factor * (Y - anchorY);
        W = anchorX + factor * (X + W - anchorX) - x;
        H = anchorY + factor * (Y + H - anchorY) - y;
        X = x;
        Y = y;
        if (1f < W) W = 1f;
        if (1f < H) H = 1f;
        ClampInside();
        return true;
    }

    /// <summary>
    /// The middle-button drag of <c>OnMouseMove_Face8</c> S 005f2130: the rectangle moves against the cursor's move
    /// (<paramref name="dx"/>, <paramref name="dy"/> in fractions of the widget, the picture follows the cursor) by that
    /// fraction of its own size, then x and y are clamped to 0 and the far edges back inside the picture.
    /// </summary>
    public void Pan(float dx, float dy)
    {
        X -= dx * W;
        Y -= dy * H;
        ClampInside();
    }

    // x and y to 0, then the far edges back inside the picture (the size is at most the picture's)
    void ClampInside()
    {
        if (X < 0f) X = 0f;
        if (Y < 0f) Y = 0f;
        if (1f < X + W) X = 1f - W;
        if (1f < Y + H) Y = 1f - H;
    }

    /// <summary>
    /// The point of the picture (0..1) under a point of the widget (0..1): <c>u = x + w · cx</c>, <c>v = y + h · cy</c>
    /// (<c>FocusCameraOnCursor</c> S 005f1520).
    /// </summary>
    public (float U, float V) ToTexture(float cx, float cy) => (X + W * cx, Y + H * cy);

    /// <summary>
    /// The point of the widget (0..1) where a point of the picture (0..1) is drawn: <c>(u − x) / w</c>, <c>(v − y) / h</c>
    /// (<c>TextureToViewCoords</c> S 005f13f0).
    /// </summary>
    public (float X, float Y) ToView(float u, float v) => ((u - X) / W, (v - Y) / H);
}

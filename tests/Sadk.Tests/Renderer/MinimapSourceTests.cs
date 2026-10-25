using Core.Game.Rendering.Minimap;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The minimap's source rectangle (sadk-resurrected docs/sim/hud-panels.md §3.7): the wheel's zoom about the cursor
/// (<c>ZoomAroundPoint</c> S 005f1af0, <c>OnMouseWheel_Face8</c> S 005f2390), the middle-button pan
/// (<c>OnMouseMove_Face8</c> S 005f2130) and the mapping between the widget and the picture.
/// </summary>
public sealed class MinimapSourceTests
{
    [Fact]
    public void ZoomKeepsThePointUnderTheCursor()
    {
        var s = new MinimapSource();
        Assert.True(s.ZoomAround(0.5f, 0.25f, 0.75f));
        Assert.Equal(0.5f, s.W, 6);
        Assert.Equal(0.5f, s.H, 6);
        // the picture point under (0.25, 0.75) was (0.25, 0.75) and still is
        var (u, v) = s.ToTexture(0.25f, 0.75f);
        Assert.Equal(0.25f, u, 5);
        Assert.Equal(0.75f, v, 5);
        var (vx, vy) = s.ToView(u, v);
        Assert.Equal(0.25f, vx, 5);
        Assert.Equal(0.75f, vy, 5);
    }

    [Fact]
    public void ZoomOutStopsAtTheWholePictureAndSlidesInside()
    {
        var s = new MinimapSource();
        s.ZoomAround(0.5f, 0.9f, 0.9f);
        s.ZoomAround(0.5f, 1f, 1f);
        // the anchor (0.95, 0.95) stays: the corners scale about it
        Assert.Equal(0.25f, s.W, 5);
        Assert.Equal(0.7f, s.X, 5);
        Assert.True(s.ZoomAround(10f, 0.5f, 0.5f));
        Assert.Equal(1f, s.W);
        Assert.Equal(1f, s.H);
        Assert.Equal(0f, s.X);
        Assert.Equal(0f, s.Y);
    }

    [Fact]
    public void ZoomInIsRefusedOnceTheRectangleIsBelowATenthAndBeforeThatIsAllowed()
    {
        var s = new MinimapSource();
        int steps = 0;
        while (s.ZoomAround(MinimapSource.WheelFactor(1), 0.5f, 0.5f)) steps++;
        // 512 texels in the original: after 33 notches the width is 52.6 (>= 51.2), the 34th gives 49.0 and the next is refused
        Assert.Equal(34, steps);
        Assert.InRange(s.W, 0.09f, 0.1f);
        Assert.False(s.ZoomAround(MinimapSource.WheelFactor(1), 0.5f, 0.5f));
        Assert.True(s.ZoomAround(MinimapSource.WheelFactor(-1), 0.5f, 0.5f));
    }

    [Fact]
    public void PanMovesTheRectangleAgainstTheCursorAndClamps()
    {
        var s = new MinimapSource();
        s.ZoomAround(0.5f, 0f, 0f);                 // (0, 0, 0.5, 0.5)
        s.Pan(-0.5f, -0.25f);                       // the cursor moves left and up: the rectangle moves right and down
        Assert.Equal(0.25f, s.X, 6);
        Assert.Equal(0.125f, s.Y, 6);
        s.Pan(-10f, -10f);
        Assert.Equal(0.5f, s.X, 6);
        Assert.Equal(0.5f, s.Y, 6);
        s.Pan(10f, 10f);
        Assert.Equal(0f, s.X);
        Assert.Equal(0f, s.Y);
        var whole = new MinimapSource();
        whole.Pan(0.3f, 0.3f);                      // nothing to pan at the whole picture
        Assert.Equal((0f, 0f, 1f, 1f), (whole.X, whole.Y, whole.W, whole.H));
    }
}

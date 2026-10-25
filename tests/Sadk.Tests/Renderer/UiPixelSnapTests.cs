using Core.Game.Rendering.Panels;
using Godot;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The whole-pixel rectangle of an original shape (<c>UiSprite_RenderToOwnerRect</c> S 004aa310: <c>RelativeToPixels</c> S 004aab50
/// and <c>ftol</c> S 006f2af0 on x, y, width and height, each on its own).
/// </summary>
public sealed class UiPixelSnapTests
{
    [Fact]
    public void PositionAndSizeAreTruncatedOnTheirOwn()
    {
        var r = UiPixelSnap.Snap(new Rect2(10.5f, 20.75f, 100.5f, 50.9f));
        Assert.Equal(new Rect2(10, 20, 100, 50), r);
        // the right edge is trunc(x) + trunc(w), not trunc(x + w): 10.5 + 100.5 = 111 but the shape ends at 110
        Assert.Equal(110, r.End.X);
    }

    [Fact]
    public void ABoxOfOddWidthCentredOnAnEvenScreenLandsOnItsLeftPixel()
    {
        // a centred 301 px box on a 1600 px screen: left (1600 − 301) / 2 = 649.5, the original draws from 649
        var box = UiPixelSnap.Snap(new Rect2((1600 - 301) / 2f, 900 - 200.5f, 301, 200.5f));
        Assert.Equal(new Rect2(649, 699, 301, 200), box);
    }

    [Fact]
    public void AWholePixelRectangleStaysAndALayoutErrorOfAFewUlpsDoesNotLoseAPixel()
    {
        Assert.Equal(new Rect2(3, 4, 5, 6), UiPixelSnap.Snap(new Rect2(3, 4, 5, 6)));
        Assert.Equal(new Rect2(100, 99, 300, 20), UiPixelSnap.Snap(new Rect2(100 - 1e-5f, 99.5f, 300 - 1e-5f, 20 + 1e-5f)));
    }

    [Fact]
    public void ARectangleLeftOfTheScreenTruncatesTowardZeroLikeFtol()
    {
        Assert.Equal(new Rect2(-3, -4, 10, 10), UiPixelSnap.Snap(new Rect2(-3.5f, -4.9f, 10.2f, 10.9f)));
    }

    [Fact]
    public void AShapeFollowingAMovingOwnerLandsWhereTheOriginalDrawsItAfterEveryMove()
    {
        // the owner moves by half a pixel at a time; the shape's rectangle comes from the owner's each time, so a truncation
        // never carries into the next move: 10.6 draws at 10, 11.1 at 11, 11.6 at 11, 12.1 at 12 (S 004aa310 per frame)
        var owner = new Rect2(10.6f, 5.3f, 100.5f, 40.7f);
        for (int move = 0; move < 8; move++)
        {
            var (left, top, right, bottom) = UiPixelSnap.Offsets(owner);
            var shape = new Rect2(owner.Position + new Vector2(left, top), owner.Size + new Vector2(right - left, bottom - top));
            var expected = new Rect2(MathF.Truncate(owner.Position.X), MathF.Truncate(owner.Position.Y), 100, 40);
            Assert.True(shape.IsEqualApprox(expected), $"move {move}: {shape} instead of {expected}");
            owner.Position += new Vector2(0.5f, 0.5f);
        }
    }
}

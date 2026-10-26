using Godot;
using Core.Game.Rendering.Buildings;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The ground the house decals cover (core.game's <see cref="PlotCover"/>, docs/remake/renderer.md §8.2): the plots' shapes
/// and their cover in texels, which the streets fade out by.
/// </summary>
public class PlotCoverTests
{
    // a decal texture whose left half is opaque and whose right half has the alpha a
    static DecalAlpha HalfAlpha(byte a) => new(2, 1, new byte[] { 255, a });

    // the square [x0, x1] × [z0, z1] as two triangles, u running 0 .. 1 along x
    static PlotCover.Shape Square(float x0, float z0, float x1, float z1, DecalAlpha alpha) => new(
        new[] { new Vector2(x0, z0), new Vector2(x1, z0), new Vector2(x1, z1), new Vector2(x0, z0), new Vector2(x1, z1), new Vector2(x0, z1) },
        new[] { new Vector2(0, 0), new Vector2(0.999f, 0), new Vector2(0.999f, 0.999f), new Vector2(0, 0), new Vector2(0.999f, 0.999f), new Vector2(0, 0.999f) },
        alpha);

    [Fact]
    public void TheTexelsTakeTheDecalsAlphaUnderItsTrianglesAndNothingElsewhere()
    {
        var texels = new PlotCoverTexels(0, 0, 20, 20, 1);
        // a plot over x 4 .. 12, z 4 .. 8: opaque over x 4 .. 8, alpha 0.4 over x 8 .. 12
        texels.Raster(new[] { Square(4, 4, 12, 8, HalfAlpha(102)) }, new(0, 0, 19, 19));
        byte At(float x, float z) => texels.Texels[(int)z * texels.Width + (int)x];
        Assert.Equal(255, At(5.5f, 5.5f));
        Assert.Equal(102, At(10.5f, 6.5f));
        Assert.Equal(0, At(2.5f, 6.5f));
        Assert.Equal(0, At(10.5f, 10.5f));
        // a texel half covered: half the alpha
        var half = new PlotCoverTexels(0, 0, 20, 20, 1);
        half.Raster(new[] { Square(4, 4.5f, 8, 8, HalfAlpha(255)) }, new(0, 0, 19, 19));
        Assert.InRange(half.Texels[4 * half.Width + 5], 120, 135);
    }

    [Fact]
    public void OverlappingPlotsCoverAsTheMostOpaqueOfThemAndARasterLeavesTheTexelsOutsideItsRectangle()
    {
        var texels = new PlotCoverTexels(0, 0, 20, 20, 1);
        var faint = Square(0, 0, 10, 10, new DecalAlpha(1, 1, new byte[] { 50 }));
        var strong = Square(5, 5, 15, 15, new DecalAlpha(1, 1, new byte[] { 200 }));
        texels.Raster(new[] { faint, strong }, new(0, 0, 19, 19));
        Assert.Equal(200, texels.Texels[7 * texels.Width + 7]);
        Assert.Equal(50, texels.Texels[2 * texels.Width + 2]);
        // the faint plot alone, rastered again over a rectangle: the rest keeps what it had
        texels.Raster(new[] { faint }, new(0, 0, 7, 7));
        Assert.Equal(50, texels.Texels[7 * texels.Width + 7]);
        Assert.Equal(200, texels.Texels[9 * texels.Width + 9]);
    }

    [Fact]
    public void AClaimAnnouncesTheBoxItChangesAndAReleaseItsOldBox()
    {
        var cover = new PlotCover();
        var boxes = new List<Rect2>();
        cover.Changed += boxes.Add;
        var owner = new object();
        var alpha = HalfAlpha(0);
        cover.Claim(owner, Square(1, 2, 3, 4, alpha));
        cover.Claim(owner, Square(5, 2, 7, 4, alpha));
        cover.Release(owner);
        cover.Release(owner);
        Assert.Equal(new[] { new Rect2(1, 2, 2, 2), new Rect2(1, 2, 6, 2), new Rect2(5, 2, 2, 2) }, boxes);
        Assert.Equal(0, cover.Count);
    }

    [Fact]
    public void TheDecalsAlphaWrapsItsTextureCoordinatesAsTheShaderRepeatsIt()
    {
        var a = new DecalAlpha(2, 2, new byte[] { 0, 51, 102, 255 });
        Assert.Equal(0.2f, a.At(new Vector2(0.75f, 0.25f)), 3);
        Assert.Equal(0.2f, a.At(new Vector2(1.75f, -0.75f)), 3);
        Assert.Equal(1f, a.At(new Vector2(-0.25f, 0.75f)), 3);
    }

    [Fact]
    public void TheStreetsAreCutOffUnderThePlotsInEveryRenderer()
    {
        foreach (var renderer in ShaderSources.Renderers)
        {
            var street = ShaderSources.For("shaders/streets/street.gdshader", renderer);
            Assert.Contains("ALPHA = t.a * uncovered", street);
            // the cut's derivative is taken before the mirror view's discard
            Assert.True(street.IndexOf("sadk_plot_uncovered(v_world)", StringComparison.Ordinal) < street.IndexOf("discard", StringComparison.Ordinal));
            Assert.Contains("global uniform sampler2D sadk_plot_cover", street);
        }
    }
}

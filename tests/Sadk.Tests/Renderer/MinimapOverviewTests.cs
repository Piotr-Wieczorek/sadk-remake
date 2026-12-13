using Core.Game.Rendering.Minimap;
using Core.Game.Rendering.Objects;
using Godot;
using Sadk.Formats.Settings;
using Sadk.Tests.Lua;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The minimap's overview picture (<c>Scene::RenderOverviewTexture</c> S 00680d90): its camera (<c>MapCamera::ctor</c>
/// S 0067f9a0), the render target that keeps the original's stretch, the map objects of detail level 0
/// (<c>MapObjLayer::RenderEntries</c> S 0068d360) and the capture's reset of the zoom (<c>Shape::BindTexture</c> S 004a86d0).
/// </summary>
public sealed class MinimapOverviewTests
{
    [Fact]
    public void TheCameraLooksDownOnTheCornerCellsBox()
    {
        // cell (0, 0) at the near left, cell (W - 1, H - 1) at the far right (Godot's -z), the far corner higher
        var (eye, target, ex, ez) = MinimapOverviewCamera.Fit(new Vector3(2, 3, -1), new Vector3(202, 7, -151));
        Assert.Equal(200f, ex, 4);
        Assert.Equal(150f, ez, 4);
        // above the box's centre at its top + 50, looking at its bottom
        Assert.Equal(new Vector3(102, 57, -76), eye);
        Assert.Equal(new Vector3(102, 3, -76), target);
    }

    [Fact]
    public void TheBoxSpansTheWholeGroundNotOnlyTheCorners()
    {
        // the corners low (3 and 7), a mountain up to 90 and a sea floor down to -20 between them: the original's box (the corners
        // alone) would cut the mountain at 7 + 49.9 by the near plane; the remake's eye stands over the mountain
        var (eye, target, ex, ez) = MinimapOverviewCamera.Fit(new Vector3(2, 3, -1), new Vector3(202, 7, -151), -20, 90);
        Assert.Equal(200f, ex, 4);
        Assert.Equal(150f, ez, 4);
        Assert.Equal(new Vector3(102, 140, -76), eye);
        Assert.Equal(new Vector3(102, -20, -76), target);
        // the far plane reaches the sea floor (160 below the eye) with room to spare; a flat map keeps the original's 200
        Assert.Equal(210f, MinimapOverviewCamera.FarFor(eye, target), 4);
        var (flatEye, flatTarget, _, _) = MinimapOverviewCamera.Fit(new Vector3(2, 3, -1), new Vector3(202, 7, -151));
        Assert.Equal(MinimapOverviewCamera.Far, MinimapOverviewCamera.FarFor(flatEye, flatTarget), 4);
    }

    [Theory]
    [InlineData(200f, 150f, 683, 512, true)]     // wider than deep: the depth takes 512 pixels, the width the rest
    [InlineData(150f, 200f, 512, 683, false)]
    [InlineData(100f, 100f, 512, 512, true)]
    [InlineData(0f, 100f, 512, 512, true)]       // a degenerate box: the original's square
    public void TheTargetKeepsTheBoxsAspect(float ex, float ez, int w, int h, bool keepHeight)
    {
        var (size, keep) = MinimapOverviewCamera.Target(ex, ez, 512);
        Assert.Equal(new Vector2I(w, h), size);
        Assert.Equal(keepHeight, keep);
    }

    [Fact]
    public void TheOverviewDrawsElementsOfPriorityZeroThatAreNotTransparent()
    {
        Assert.True(ObjectVisual.DrawnInOverview(new LandscapeElement { Priority = 0 }));
        Assert.False(ObjectVisual.DrawnInOverview(new LandscapeElement { Priority = 1 }));
        Assert.False(ObjectVisual.DrawnInOverview(new LandscapeElement { Priority = 0, Transparent = true }));
    }

    [InstallationFact]
    public void TreesAndStonesAreInTheOverviewGrassIsNot()
    {
        var settings = GameSettings.Load(Path.Combine(InstallationFactAttribute.Root, "data"));
        var elements = settings.Elements.Values;
        // every tree and stone element has priority 0 (most by the attribute's absence, S 0068f57b)
        Assert.All(elements.Where(e => e.Type is "tree" or "stone"), e => Assert.Equal(0, e.Priority));
        Assert.Contains(elements, e => e.Type == "tree");
        // the small vegetation has priorities 1 to 4 and stays out
        Assert.Equal(4, settings.Elements["Grass01"].Priority);
        Assert.Equal(1, settings.Elements["Bush01"].Priority);
        Assert.Contains(elements, e => !ObjectVisual.DrawnInOverview(e));
    }
}

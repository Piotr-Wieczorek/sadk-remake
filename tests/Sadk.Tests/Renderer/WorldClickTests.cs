using Core.Game.Rendering;
using Core.Game.Rendering.BuildMode;
using Godot;

namespace Sadk.Tests.Renderer;

/// <summary>
/// When a left or right button event is a click on the world: the original's camera clicks on the press
/// (<c>nMenu::Game::OnMouseButton0Down</c> S 005eaae0, <c>OnMouseButton1Down</c> S 005eab40), the free camera, which pans with a
/// left drag and orbits with a right drag, on a release near the press.
/// </summary>
public sealed class WorldClickTests
{
    static readonly Vector2 Down = new(100, 100);

    [Fact]
    public void WithTheOriginalsCameraThePressClicks()
    {
        Assert.True(BuildController.LeftClickFires(MatchCameraStyle.Original, pressed: true, doubleClick: false, null, Down));
    }

    [Fact]
    public void WithTheOriginalsCameraTheReleaseNeverClicksWhereverThePointerIs()
    {
        // S 005f1150: the release only resets the focus state; no distance is looked at
        Assert.False(BuildController.LeftClickFires(MatchCameraStyle.Original, pressed: false, doubleClick: false, Down, Down));
        Assert.False(BuildController.LeftClickFires(MatchCameraStyle.Original, pressed: false, doubleClick: false, Down, Down + new Vector2(300, 0)));
    }

    [Fact]
    public void WithTheOriginalsCameraTheSecondPressOfADoubleClickIsLost()
    {
        // WM_LBUTTONDBLCLK → S 005eab30
        Assert.False(BuildController.LeftClickFires(MatchCameraStyle.Original, pressed: true, doubleClick: true, null, Down));
    }

    [Fact]
    public void WithTheFreeCameraThePressDoesNotClickAndAShortReleaseDoes()
    {
        Assert.False(BuildController.LeftClickFires(MatchCameraStyle.Free, pressed: true, doubleClick: false, null, Down));
        Assert.True(BuildController.LeftClickFires(MatchCameraStyle.Free, pressed: false, doubleClick: false, Down, Down + new Vector2(BuildController.ClickSlop, 0)));
    }

    [Fact]
    public void WithTheFreeCameraADragIsNoClick()
    {
        Assert.False(BuildController.LeftClickFires(MatchCameraStyle.Free, pressed: false, doubleClick: false, Down, Down + new Vector2(40, 0)));
        Assert.False(BuildController.LeftClickFires(MatchCameraStyle.Free, pressed: false, doubleClick: false, null, Down));
    }

    [Fact]
    public void WithTheOriginalsCameraTheRightPressClicksAndTheReleaseDoesNot()
    {
        // S 005eab40 acts at once; S 005eab70 only clears the held flag; no distance is looked at
        Assert.True(BuildController.RightClickFires(MatchCameraStyle.Original, pressed: true, doubleClick: false, null, Down));
        Assert.False(BuildController.RightClickFires(MatchCameraStyle.Original, pressed: false, doubleClick: false, Down, Down));
        Assert.False(BuildController.RightClickFires(MatchCameraStyle.Original, pressed: false, doubleClick: false, Down, Down + new Vector2(300, 0)));
    }

    [Fact]
    public void WithTheOriginalsCameraTheSecondRightPressOfADoubleClickIsLost()
    {
        // WM_RBUTTONDBLCLK → S 0072db80 (returns 0)
        Assert.False(BuildController.RightClickFires(MatchCameraStyle.Original, pressed: true, doubleClick: true, null, Down));
    }

    [Fact]
    public void WithTheFreeCameraARightDragIsNoClickAndAShortReleaseIs()
    {
        Assert.False(BuildController.RightClickFires(MatchCameraStyle.Free, pressed: true, doubleClick: false, null, Down));
        Assert.True(BuildController.RightClickFires(MatchCameraStyle.Free, pressed: false, doubleClick: false, Down, Down + new Vector2(BuildController.ClickSlop, 0)));
        Assert.False(BuildController.RightClickFires(MatchCameraStyle.Free, pressed: false, doubleClick: false, Down, Down + new Vector2(40, 0)));
    }
}

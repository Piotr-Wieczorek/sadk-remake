using Core.Game.Rendering;
using Core.Game.Rendering.Camera;
using Core.Game.Rendering.BuildMode;
using Godot;

namespace Sadk.Tests.Renderer;

/// <summary>
/// When a left or right button event is a click on the world (<see cref="BuildController.WorldClickFires"/>, one rule for both
/// buttons): the original's camera clicks on the press (<c>nMenu::Game::OnMouseButton0Down</c> S 005eaae0,
/// <c>OnMouseButton1Down</c> S 005eab40), the free camera, which pans with a left drag and orbits with a right drag, on a
/// release near the press.
/// </summary>
public sealed class WorldClickTests
{
    static readonly Vector2 Down = new(100, 100);

    // seenPress: the button's press was seen (at Down); moved: how far right of Down the event is
    [Theory]
    // the original's camera: the press clicks
    [InlineData(MatchCameraStyle.Original, true, false, false, 0f, true)]
    // the release never clicks, wherever the pointer is: S 005f1150 (left) only resets the focus state, S 005eab70 (right)
    // only clears the held flag; no distance is looked at
    [InlineData(MatchCameraStyle.Original, false, false, true, 0f, false)]
    [InlineData(MatchCameraStyle.Original, false, false, true, 300f, false)]
    // the second press of a double click is lost: WM_LBUTTONDBLCLK → S 005eab30, WM_RBUTTONDBLCLK → S 0072db80
    [InlineData(MatchCameraStyle.Original, true, true, false, 0f, false)]
    // the free camera: the press does not click, a release within the slop does
    [InlineData(MatchCameraStyle.Free, true, false, false, 0f, false)]
    [InlineData(MatchCameraStyle.Free, false, false, true, BuildController.ClickSlop, true)]
    // a drag is no click, nor a release without a press
    [InlineData(MatchCameraStyle.Free, false, false, true, 40f, false)]
    [InlineData(MatchCameraStyle.Free, false, false, false, 0f, false)]
    public void AButtonEventClicksTheWorldByTheCamerasRule(MatchCameraStyle style, bool pressed, bool doubleClick, bool seenPress,
        float moved, bool clicks)
    {
        Vector2? pressedAt = seenPress ? Down : null;
        Assert.Equal(clicks, BuildController.WorldClickFires(style, pressed, doubleClick, pressedAt, Down + new Vector2(moved, 0)));
    }

    // the second press of a right double click starts no look-around (S 0072db80); any other press of a hold action does
    [Theory]
    [InlineData(MatchCamera.Look, false, true)]
    [InlineData(MatchCamera.Look, true, false)]
    [InlineData(MatchCamera.Drag, true, true)]
    [InlineData(MatchCamera.Up, false, true)]
    public void OnlyTheSecondPressOfARightDoubleClickStartsNoHold(string action, bool doubleClick, bool starts) =>
        Assert.Equal(starts, MatchCamera.StartsHold(action, doubleClick));
}

using Core.Game.Rendering;
using Core.Game.Rendering.Camera;
using Godot;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The original's match camera on a real map's geometry (<see cref="MapCameraTerrain"/>: <c>TerrainGrid::FindNearestVertex</c>
/// S 00687570 over <c>g_MapVertexWidth</c> × <c>g_MapVertexHeight</c>, <c>SetFocusPointClamped</c> S 007851c0,
/// <c>Camera_SampleTerrainHeight</c> S 007852b0) and the handover from the free camera.
/// </summary>
public sealed class MatchCameraTests
{
    // a map of 8 × 8 cells, 32 × 32 vertices (four per cell and row), with the original's scaling
    // (graphics.xml <Map scaling="1.5 0.001 1.2990375"/>); the ground at height units h(x, y)
    static MapGeometry Map(Func<int, int, int>? height = null)
    {
        var m = new Sadk.Formats.Map.S2mMap { Width = 8, Height = 8, VertexWidth = 32, VertexHeight = 32, Heights = new int[32 * 32] };
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++) m.Heights[y * 32 + x] = height?.Invoke(x, y) ?? 0;
        return new MapGeometry(m, (1.5f, 0.001f, 1.2990375f));
    }

    // a vertex in the original's world (the Godot world with z negated)
    static Vector3 Original(MapGeometry g, int vx, int vy)
    {
        var v = g.Vertex(vx, vy);
        return new Vector3(v.X, v.Y, -v.Z);
    }

    [Fact]
    public void TheCamerasGroundIsTheMapsVertexGridNotItsCells()
    {
        var g = Map();
        var t = new MapCameraTerrain(g);
        Assert.Equal(32, t.VertexWidth);
        Assert.Equal(32, t.VertexHeight);
        // vertices beyond the cell counts (8) are found: the camera knows the whole map
        Assert.Equal((20, 20), t.NearestVertex(Original(g, 20, 20)));
        Assert.Equal((9, 25), t.NearestVertex(Original(g, 9, 25)));
        Assert.Equal((30, 3), t.NearestVertex(Original(g, 30, 3)));
    }

    [Fact]
    public void TheArrowKeysScrollTheViewOverTheMap()
    {
        // UpdateStandardMode S 00786e70: the arrows move the focus by 2 v a frame (MoveForward S 00785460, Strafe S 00785530),
        // accepted inside the map's interior (SetFocusPointClamped S 007851c0)
        var g = Map();
        var c = new CameraRules(new MapCameraTerrain(g));
        c.FocusOn(Original(g, 16, 18));
        for (int i = 0; i < 100; i++) c.Update(new CameraInput { Dt = 0.04f, ScrollSpeed = 0.25f, Screen = new Vector2(1024, 768) });
        var start = c.Focus;
        c.Update(new CameraInput { Dt = 0.04f, ScrollSpeed = 0.25f, Screen = new Vector2(1024, 768), Up = true });
        Assert.Equal(start.Z + 3.125f, c.Focus.Z, 3);
        Assert.Equal(start.X, c.Focus.X, 3);
        c.Update(new CameraInput { Dt = 0.04f, ScrollSpeed = 0.25f, Screen = new Vector2(1024, 768), Right = true });
        Assert.Equal(start.X + 3.125f, c.Focus.X, 3);
    }

    [Fact]
    public void TheWindowsEdgeScrollsWithinOneCursorStep()
    {
        // UpdateStandardMode S 00786e70: the cursor within a pixel of the window's edge strafes as the arrow does; on a Retina
        // screen at an interface size of 100 % the cursor moves by two of the window's pixels, so its last position at the
        // right edge is two short of the window's width (CameraInput.CursorStep 2)
        var g = Map();
        var screen = new Vector2(1024, 768);
        CameraRules Settled()
        {
            var c = new CameraRules(new MapCameraTerrain(g));
            c.FocusOn(Original(g, 16, 18));
            for (int i = 0; i < 100; i++) c.Update(new CameraInput { Dt = 0.04f, ScrollSpeed = 0.25f, Screen = screen });
            return c;
        }
        CameraInput At(float x, float step) => new()
        {
            Dt = 0.04f, ScrollSpeed = 0.25f, Screen = screen, BorderScrolling = true, Foreground = true, MouseKnown = true,
            Mouse = new Vector2(x, 384), CursorStep = step,
        };
        var start = Settled().Focus;

        var lastPixel = Settled();
        lastPixel.Update(At(1023, 0));
        Assert.Equal(start.X + 3.125f, lastPixel.Focus.X, 3);
        var twoShort = Settled();
        twoShort.Update(At(1022, 0));
        Assert.Equal(start.X, twoShort.Focus.X, 3);
        var retina = Settled();
        retina.Update(At(1022, 2));
        Assert.Equal(start.X + 3.125f, retina.Focus.X, 3);
    }

    [Fact]
    public void TheFocusAndTheEyeStandOnTheMapsGround()
    {
        // UpdateStandardView S 00785c10: the focus 5 above the ground's average (Camera_SampleTerrainHeight S 007852b0), the eye at
        // least 10 above the ground under it; on a hill of 20 000 height units (20 world units) both are above it
        var g = Map((_, _) => 20000);
        var c = new CameraRules(new MapCameraTerrain(g));
        // the focus 18 before the vertex, its four samples 10 around it inside the map
        c.FocusOn(Original(g, 16, 26));
        for (int i = 0; i < 100; i++) c.Update(new CameraInput { Dt = 0.04f, ScrollSpeed = 0.25f, Screen = new Vector2(1024, 768) });
        Assert.Equal(25f, c.Focus.Y, 3);
        Assert.True(c.Eye.Y >= 30f, $"eye at {c.Eye.Y}");
    }

    [Fact]
    public void TheHandoverBetweenTheCamerasKeepsThePointLookedAt()
    {
        // the remake's camera switch: the free camera's focus is the point the original's view then looks at (FocusOn S 00786060
        // would stop 18 before it), at rest and not turned; back and forth does not move the view
        var g = Map();
        var c = new CameraRules(new MapCameraTerrain(g));
        var p = Original(g, 12, 20);
        c.TakeOver(p);
        var at = c.LookedAt();
        Assert.Equal(p.X, at.X, 3);
        Assert.Equal(p.Z, at.Z, 3);
        Assert.Equal(0f, c.YawTarget);
        // at rest: a frame without input changes nothing
        var eye = c.Eye;
        c.Update(new CameraInput { Dt = 0.04f, ScrollSpeed = 0.25f, Screen = new Vector2(1024, 768) });
        Assert.Equal(eye.Z, c.Eye.Z, 3);
        Assert.Equal(eye.Y, c.Eye.Y, 3);
        for (int i = 0; i < 5; i++) c.TakeOver(c.LookedAt());
        Assert.Equal(p.Z, c.LookedAt().Z, 3);
        Assert.Equal(p.X, c.LookedAt().X, 3);
        // the view looks beyond its focus: the focus is south of the point looked at
        Assert.True(c.Focus.Z < p.Z);
    }

    [Fact]
    public void ThatsANiceViewTogglesTheFreeFlight()
    {
        // the cheat ThatsANiceView (S 005ec340): standard → ResetView(2), free flight → ResetView(0), another mode unchanged
        var g = Map();
        var c = new CameraRules(new MapCameraTerrain(g));
        c.FocusOn(Original(g, 16, 18));
        Assert.True(c.ToggleFreeFlight());
        Assert.Equal(CameraRules.CameraMode.FreeFlight, c.Mode);
        c.FocusOn(Original(g, 16, 18));
        // UpdateFreeFlyMode S 00786ae0: the eye is the focus, the look along the target direction
        var screen = new Vector2(1024, 768);
        c.Update(new CameraInput { Dt = 0.04f, Screen = screen });
        Assert.Equal(c.Focus, c.Eye);
        Assert.Equal(c.LookDirTarget, c.LookDir);
        // Up: the focus along the whole move direction by 2 · 15 dt · 0.2 (1 with Shift), its height included
        var start = c.Focus;
        var d = c.MoveDir.Normalized();
        c.Update(new CameraInput { Dt = 0.04f, Screen = screen, Up = true });
        Assert.Equal(start.Y + 2f * 0.6f * 0.2f * d.Y, c.Focus.Y, 3);
        Assert.Equal(start.Z + 2f * 0.6f * 0.2f * d.Z, c.Focus.Z, 3);
        start = c.Focus;
        c.Update(new CameraInput { Dt = 0.04f, Screen = screen, Up = true, Shift = true });
        Assert.Equal(start.Z + 2f * 0.6f * d.Z, c.Focus.Z, 3);
        // the wheel moves the focus down (forward) and up (back) by 2 · 10 dt
        start = c.Focus;
        c.WheelUp(0.04f, shift: false);
        Assert.Equal(start.Y - 0.8f, c.Focus.Y, 3);
        c.WheelDown(0.04f, shift: true);
        Assert.Equal(start.Y - 0.8f + 4f, c.Focus.Y, 3);
        // the middle button turns the view by the cursor's move
        var look = c.LookDirTarget;
        c.Update(new CameraInput { Dt = 0.04f, Screen = screen, Middle = true, MouseMove = new Vector2(0.01f, 0f) });
        Assert.NotEqual(look, c.LookDirTarget);
        Assert.True(c.ToggleFreeFlight());
        Assert.Equal(CameraRules.CameraMode.Standard, c.Mode);
        // the look-around: no change
        c.Update(new CameraInput { Dt = 0.04f, Screen = screen, RightButton = true });
        Assert.Equal(CameraRules.CameraMode.LookAround, c.Mode);
        Assert.False(c.ToggleFreeFlight());
        Assert.Equal(CameraRules.CameraMode.LookAround, c.Mode);
    }
}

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
    public void Camera_controllers_run_before_every_node_that_reads_the_camera_in_the_frame()
    {
        // Godot runs _Process by ascending priority; the screen overlays (priority 0) project world points through
        // the camera, so a controller at or above 0 would leave them one frame behind the scene while it moves.
        // The presentation clock's driver (int.MinValue) still comes first.
        Assert.True(WorldRenderer.CameraProcessPriority < 0);
        Assert.True(WorldRenderer.CameraProcessPriority > int.MinValue);
    }
}

using Core.Game.Rendering;
using Godot;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The environment's and the water's arithmetic (docs/remake/renderer.md §11, §11.1): the sphere blend, the shadow
/// factor, the fog that follows the zoom, the light direction, where water lies and the shore overlay.
/// </summary>
public sealed class EnvironmentAndWaterTests
{
    static EnvData Env(float v, float fog0 = 100, float fog1 = 200) => new()
    {
        Background = new[] { v, v, v }, Ambient = new[] { v, v, v }, LightColor = new[] { v, v, v },
        ShadowIntensity = v, Fog = new[] { fog0, fog1 },
    };

    [Fact]
    public void WithoutSpheresTheMapsValuesApply()
    {
        var b = MapEnvironment.Blend(Env(0.5f), 0, 0);
        Assert.Equal(new Vector3(0.5f, 0.5f, 0.5f), b.Background);
        Assert.Equal(0.5f, b.ShadowIntensity, 5);
        Assert.Equal((100f, 200f), (b.FogStart, b.FogEnd));
    }

    [Fact]
    public void ASphereWeighsOneInsideItsInnerRadiusAndFallsLinearlyToItsOuter()
    {
        var env = Env(0);
        env.Spheres.Add((10, 20, 4, 8, Env(1, 300, 400)));
        Assert.Equal(1f, MapEnvironment.Blend(env, 10, 23).LightColor.X, 5);        // inside the inner radius
        Assert.Equal(0.5f, MapEnvironment.Blend(env, 10, 26).LightColor.X, 5);      // half way between the radii
        Assert.Equal(200f, MapEnvironment.Blend(env, 10, 26).FogStart, 3);          // 0.5 × 300 + 0.5 × 100
        Assert.Equal(0f, MapEnvironment.Blend(env, 10, 29).LightColor.X, 5);        // beyond the outer radius
    }

    [Fact]
    public void OverlappingSpheresShareTheirWeights()
    {
        var env = Env(0);
        env.Spheres.Add((0, 0, 5, 10, Env(1)));
        env.Spheres.Add((0, 0, 5, 10, Env(0.5f)));
        // both weigh 1, divided by the two that have weight: 0.5 × 1 + 0.5 × 0.5, nothing left for the default
        Assert.Equal(0.75f, MapEnvironment.Blend(env, 0, 0).Ambient.X, 5);
    }

    [Fact]
    public void ASphereExactlyAtItsOuterRadiusCountsWithWeightZero()
    {
        // MapEnvData::Update S 006ae700: dsq == outer² takes the square-root branch, weight 0, and counts
        var env = Env(0);
        env.Spheres.Add((0, 0, 1, 5, Env(1)));          // (3, 4) lies at 5 = its outer radius
        env.Spheres.Add((3, 4, 1, 2, Env(0.5f)));       // the point lies in its inner radius
        var b = MapEnvironment.Blend(env, 3, 4);
        // two counted: 0.5 × 0 × 1 + 0.5 × 1 × 0.5 = 0.25, and the default (0) fills the other half
        Assert.Equal(0.25f, b.Ambient.X, 6);
        // with the outer sphere one unit farther it does not count: the inner one alone weighs 1
        env.Spheres[0] = (0, 0, 1, 4.99f, Env(1));
        Assert.Equal(0.5f, MapEnvironment.Blend(env, 3, 4).Ambient.X, 6);
    }

    [Fact]
    public void TheEnvironmentPointIsTheScreenCentresGroundHitPulledTowardTheCamera()
    {
        // Camera_GetGroundFocusPoint S 0068ce50: (60·hit + d·camera) / (60 + d), d the horizontal distance
        var g = Map();
        var origin = new Vector3(0, 40, -30);
        var dir = new Vector3(0, -40, 30).Normalized();
        var (x, z) = MapEnvironment.FocusPoint(g, origin, dir);
        // the ray meets y = 0 at (0, 0, 0); the vertex there is at height 0; d = 30
        Assert.Equal(0f, x, 4);
        Assert.Equal((60 * 0f + 30 * -30f) / 90f, z, 3);
        // a ray going up misses: the point 1000 along the ray, then the same pull
        var up = new Vector3(0, 0.6f, 0.8f);
        var (_, z2) = MapEnvironment.FocusPoint(g, origin, up);
        float hz = -30 + 800, d = 800;
        Assert.Equal((60 * hz + d * -30f) / (60 + d), z2, 2);
    }

    [Fact]
    public void AMissingValueCountsAsZeroAndAMissingFogIsNoFog()
    {
        var env = Env(1);
        env.Fog = null!;
        var b = MapEnvironment.Blend(env, 0, 0);
        Assert.Equal(0f, b.FogEnd);
        Assert.Null(EnvironmentMath.Fog(b.FogStart, b.FogEnd, 50, FogMode.Dynamic, MapRenderer.OriginalEyeDistance));
    }

    [Theory]
    [InlineData(20, 0.9f, 1f, 1f)]     // up to 20° the shadow takes nothing
    [InlineData(40, 0.5f, 1f, 0.5f)]   // from 40° the full intensity
    [InlineData(30, 0.8f, 1f, 0.6f)]   // half way: half the intensity
    [InlineData(-40, 0.5f, 1f, 0.5f)]  // the elevation's sign does not count
    [InlineData(40, 0.5f, 2f, 0f)]     // the darkness setting scales what is taken
    public void TheShadowFactorFollowsTheElevation(int elevation, float intensity, float darkness, float expected) =>
        Assert.Equal(expected, EnvironmentMath.ShadowFactor(elevation, intensity, darkness), 5);

    [Fact]
    public void TheFogIsTheMapsWithinTheOriginalsZoomAndScalesBeyond()
    {
        Assert.Equal((145f, 235f), EnvironmentMath.Fog(145, 235, 42, FogMode.Dynamic, MapRenderer.OriginalEyeDistance)!.Value);
        Assert.Equal((145f, 235f), EnvironmentMath.Fog(145, 235, MapRenderer.OriginalEyeDistance, FogMode.Dynamic, MapRenderer.OriginalEyeDistance)!.Value);
        Assert.Equal((290f, 470f), EnvironmentMath.Fog(145, 235, 2 * MapRenderer.OriginalEyeDistance, FogMode.Dynamic, MapRenderer.OriginalEyeDistance)!.Value);
        Assert.Equal((145f, 235f), EnvironmentMath.Fog(145, 235, 1000, FogMode.Fixed, MapRenderer.OriginalEyeDistance)!.Value);
        Assert.Null(EnvironmentMath.Fog(145, 235, 50, FogMode.Off, MapRenderer.OriginalEyeDistance));
    }

    [Fact]
    public void TheFarPlaneAndTheShadowRangeEndWithTheFog()
    {
        Assert.Equal(204f, EnvironmentMath.FarPlane((100, 200)), 3);
        Assert.Equal(30f, EnvironmentMath.ShadowDistance(5, 2.5f, 1000));          // at least 30
        Assert.Equal(1500f, EnvironmentMath.ShadowDistance(5000, 2.5f, 9000));     // at most 1500
        Assert.Equal(204f, EnvironmentMath.ShadowDistance(100, 2.5f, 204));        // never beyond the far plane
    }

    [Fact]
    public void TheLightTravelsByHeadingAndElevation()
    {
        var down = MapData.LightDirectionD3D(new EnvData { Heading = 0, Elevation = 90 });
        Assert.True(down.IsEqualApprox(new Vector3(0, -1, 0)), down.ToString());
        var east = MapData.LightDirectionD3D(new EnvData { Heading = 90, Elevation = 0 });
        Assert.True(east.IsEqualApprox(new Vector3(1, 0, 0)), east.ToString());
        var north = MapData.LightDirectionD3D(new EnvData { Heading = 0, Elevation = 0 });
        Assert.True(north.IsEqualApprox(new Vector3(0, 0, 1)), north.ToString());
    }

    /// <summary>
    /// An 8 × 8 cell map, all at height 0, with the given vertices deeper.
    /// </summary>
    static MapGeometry Map(params (int vx, int vy, int h)[] deep)
    {
        var m = new S2mMap { Width = 8, Height = 8, VertexWidth = 33, VertexHeight = 33 };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        foreach (var (vx, vy, h) in deep) m.Heights[vy * m.VertexWidth + vx] = h;
        return new MapGeometry(m, (1.5f, 0.001f, 1.3f));
    }

    [Fact]
    public void WaterLiesOnTheBlocksWhoseLowestVertexIsAtOrBelowTheSeaLevel()
    {
        var g = Map((2, 2, -100));
        var blocks = WaterMesher.Blocks(g, 4);
        var rect = Assert.Single(Assert.Single(blocks).Value);
        Assert.Equal(g.D3DX(0, 0), rect.X0, 4);
        Assert.Equal(g.D3DX(16, 0), rect.X1, 4);
        Assert.Equal(-g.D3DZ(16), rect.Z0, 4);
        Assert.Equal(-g.D3DZ(0), rect.Z1, 4);
        Assert.Empty(WaterMesher.Blocks(Map((2, 2, -99)), 4));
    }

    [Fact]
    public void WaterQuadsAreGroupedByRegion()
    {
        var g = Map((2, 2, -500), (22, 22, -500));
        // one block per region: block (0, 0) is region 0, block (1, 1) is region 1 × 2 + 1
        Assert.Equal(new[] { 0, 3 }, WaterMesher.Blocks(g, 1).Keys.ToArray());
        Assert.Equal(new[] { 0 }, WaterMesher.Blocks(g, 4).Keys.ToArray());
        // the last block column reaches the map's edge, half a step beyond the last cell's vertex on odd rows
        var last = WaterMesher.Blocks(g, 1)[3].Single();
        Assert.Equal(g.D3DX(4 * 7 + 2, 0), last.X1, 4);
    }

    [Fact]
    public void TheBorderWaterFramesTheMapArea()
    {
        var g = Map();
        var a = WaterMesher.MapArea(g);
        var frame = WaterMesher.BorderFrame(g);
        Assert.Equal(4, frame.Length);
        float r = WaterMesher.BorderReach;
        Assert.Contains(frame, f => f.Z0 == a.Z1 && f.Z1 == a.Z1 + r && f.X0 == a.X0 - r && f.X1 == a.X1 + r);
        Assert.Contains(frame, f => f.Z1 == a.Z0 && f.Z0 == a.Z0 - r);
        Assert.Contains(frame, f => f.X1 == a.X0 && f.X0 == a.X0 - r && f.Z0 == a.Z0 && f.Z1 == a.Z1);
        Assert.Contains(frame, f => f.X0 == a.X1 && f.X1 == a.X1 + r);
    }

    [Fact]
    public void TheShoreOverlayIsOneMinusTheRelativeDepth()
    {
        // cell (1, 0) has its vertex at (4, 0); cell (0, 1) at (2, 4), and its texels sit one further right
        var g = Map((4, 0, -1550), (2, 4, -3000));
        var blue = WaterMesher.ElevationOverlay(g);
        int tw = 2 * 8 + 1;
        Assert.Equal(1f, blue[0], 5);                    // cell (0, 0) above the water
        Assert.Equal(0.5f, blue[2], 5);                  // cell (1, 0): half way to the deep level
        Assert.Equal(0.5f, blue[3], 5);
        Assert.Equal(0f, blue[tw + 1], 5);               // cell (0, 1) at the deep level, texels 1 and 2 of row 1
        Assert.Equal(0f, blue[tw + 2], 5);
    }

    [Fact]
    public void AHeightChangeRecomputedOverItsRowsAndBlocksEqualsTheWholeMap()
    {
        // the water layer takes a height change over the overlay's rows and the blocks it touches only (renderer.md §11)
        var g = Map((4, 0, -1550), (2, 4, -3000));
        var blue = WaterMesher.ElevationOverlay(g);
        var (columns, rows) = WaterMesher.BlockCount(g);
        var before = Enumerable.Range(0, columns * rows).Select(i => WaterMesher.Block(g, i % columns, i / columns)).ToArray();
        // a pond dug at vertices 18 .. 21, 17 .. 20
        for (int vy = 17; vy <= 20; vy++)
            for (int vx = 18; vx <= 21; vx++) g.Map.Heights[vy * g.Map.VertexWidth + vx] = -2000;
        WaterMesher.ElevationOverlay(g, blue, 17 / 4, (20 + 3) / 4);
        Assert.Equal(WaterMesher.ElevationOverlay(g), blue);
        var after = Enumerable.Range(0, columns * rows).Select(i => WaterMesher.Block(g, i % columns, i / columns)).ToArray();
        var changed = Enumerable.Range(0, before.Length).Where(i => before[i] != after[i]).ToList();
        // only blocks whose vertices hold the pond got water ((1, 1), and (0, 1), whose last column is vertex 18), and the whole
        // map's lists have them in their regions
        Assert.Contains(1 * columns + 1, changed);
        foreach (int i in changed)
        {
            var (vx0, vy0, vx1, vy1) = WaterMesher.BlockVertices(g, i % columns, i / columns);
            Assert.True(vx0 <= 21 && vx1 >= 18 && vy0 <= 20 && vy1 >= 17, $"block {i}");
            Assert.Contains(after[i]!.Value, WaterMesher.Blocks(g, 1)[WaterMesher.RegionOf(g, i % columns, i / columns, 1)]);
        }
    }

    [Fact]
    public void TheMirrorDrawsWhatTheSettingsReflect()
    {
        var s = new RenderSettings { ReflectObjects = false, ReflectionShadows = false };
        uint mask = MirrorView.CullMask(s);
        Assert.Equal(RenderLayers.Terrain | RenderLayers.MirrorSun | RenderLayers.MirrorMarker, mask);
        s.ReflectObjects = true;
        s.ReflectionShadows = true;
        mask = MirrorView.CullMask(s);
        Assert.True((mask & RenderLayers.Objects) != 0 && (mask & RenderLayers.Sun) != 0 && (mask & RenderLayers.MirrorSun) == 0);
        Assert.Equal(0u, mask & (RenderLayers.Water | RenderLayers.Border));
    }
}

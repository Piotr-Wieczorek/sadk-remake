using Core.Game.Rendering.Streets;
using Godot;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The street meshes (world-objects-rendering.md §3.5, §3.6): the Hermite path through the cells, the strip's slices, its
/// trimming at flags with several streets, <c>v</c> per world unit, and the crossing's hexagon fan.
/// </summary>
public sealed class StreetMesherTests
{
    static float Flat(float x, float z) => 0;

    static RouteSpline Straight(int cells, float step = 6)
    {
        var points = Enumerable.Range(0, cells).Select(i => new Vector3(i * step, 0, 0)).ToArray();
        return new RouteSpline(points, points.Select(_ => Vector3.Up).ToArray());
    }

    [Fact]
    public void TheSplinePassesThroughTheCellsAndStaysOnTheirLine()
    {
        var s = Straight(4);
        Assert.Equal(new Vector3(6, 0, 0), s.Evaluate(1, 0));
        Assert.Equal(new Vector3(12, 0, 0), s.Evaluate(1, 1));
        // 31 of 32 chords per segment, the last 1/32 not counted, measured with the neighbour distances (S 006d71a0): the
        // tangent factor 1.3 makes a straight street's curve run unevenly, not longer
        Assert.InRange(s.TotalLength, 15f, 18f);
        var (p, t, n) = s.Frame(0, 0.5f);
        Assert.Equal(1, t.X, 3);
        Assert.Equal(Vector3.Up, n);
        Assert.Equal(0, p.Z, 4);
    }

    [Fact]
    public void TheStripHasNumSegmentsSlicesPerSegmentLessOneAtATrimmedEnd()
    {
        var s = Straight(3);
        int perSlice = (StreetMesher.Across + 1) * (StreetMesher.Along + 1);
        var full = StreetMesher.Strip(s, 8, 1, 0.25f, false, false, Flat);
        Assert.Equal(16 * perSlice, full.Positions.Count);
        var trimmed = StreetMesher.Strip(s, 8, 1, 0.25f, true, true, Flat);
        Assert.Equal(14 * perSlice, trimmed.Positions.Count);
        // u across 0..1, the width 2 (half width 1), the street lying on the ground
        Assert.All(full.Positions, p => Assert.InRange(p.Z, -1.0001f, 1.0001f));
        Assert.Equal(0, full.Uvs.Min(uv => uv.X));
        Assert.Equal(1, full.Uvs.Max(uv => uv.X));
        // v advances texStretch per world unit along the street: 12 units × 0.25
        Assert.Equal(3, full.Uvs.Max(uv => uv.Y), 2);
        // the trimmed strip starts and ends one slice (t = 1/8) in from the flags
        Assert.Equal(s.Evaluate(0, 1 / 8f).X, trimmed.Positions.Min(p => p.X), 3);
        Assert.Equal(s.Evaluate(1, 7 / 8f).X, trimmed.Positions.Max(p => p.X), 3);
    }

    [Fact]
    public void ACrossingIsASixTriangleFanOnTheGround()
    {
        var c = StreetMesher.Crossing(new Vector3(10, 0, 5), 2.25f, (x, z) => 1);
        Assert.Equal(7, c.Positions.Count);
        Assert.Equal(new[] { 0, 2, 1, 0, 3, 2, 0, 4, 3, 0, 5, 4, 0, 6, 5, 0, 1, 6 }, c.Indices);
        Assert.Equal(new Vector2(0.5f, 0.5f), c.Uvs[0]);
        Assert.All(c.Positions.Skip(1), p => Assert.Equal(1, p.Y));
        Assert.All(c.Positions.Skip(1), p => Assert.Equal(2.25f, new Vector2(p.X - 10, p.Z - 5).Length(), 3));
        // corner 6 at 360°: straight along the original's +z, Godot's -z
        Assert.Equal(new Vector3(10, 1, 5 - 2.25f), c.Positions[6]);
    }

    [Fact]
    public void ASplitCrossingIsTheFanWithItsBuriedPartsRaisedOntoTheGround()
    {
        // a hill whose top is at the flag: the fan from the centre (height 1) to the corners (on the slope) runs under the
        // bulging ground between them, which the original's near-plane pull shows anyway (S 006c3ab0)
        static float Hill(float x, float z) => 1 - 0.1f * ((x - 10) * (x - 10) + (z - 5) * (z - 5));
        var centre = new Vector3(10, 1, 5);
        const int n = 6;
        var fan = StreetMesher.Crossing(centre, 2.25f, Hill);
        var split = StreetMesher.Crossing(centre, 2.25f, Hill, pieces: n);
        Assert.Equal(6 * (n + 1) * (n + 2) / 2, split.Positions.Count);
        Assert.Equal(6 * n * n * 3, split.Indices.Count);
        // the fan's corners and centre are among the points, unchanged
        foreach (var p in fan.Positions) Assert.Contains(split.Positions, q => (q - p).Length() < 1e-4f);
        // no point under the ground, and points inside the fan's triangles are raised onto it
        Assert.All(split.Positions, p => Assert.True(p.Y >= Hill(p.X, p.Z) - 1e-5f));
        Assert.Contains(split.Positions, p => MathF.Abs(p.Y - Hill(p.X, p.Z)) < 1e-5f && new Vector2(p.X - 10, p.Z - 5).Length() is > 0.1f and < 2.2f);
        // uv is the original's planar mapping, inside the hexagon
        for (int i = 0; i < split.Positions.Count; i++)
        {
            var p = split.Positions[i];
            Assert.InRange(split.Uvs[i].X - ((p.X - 10) / 2.25f * 0.5f + 0.5f), -1e-4f, 1e-4f);
            Assert.InRange(split.Uvs[i].Y - ((-p.Z + 5) / 2.25f * 0.5f + 0.5f), -1e-4f, 1e-4f);
            Assert.True(new Vector2(p.X - 10, p.Z - 5).Length() <= 2.25f + 1e-4f);
        }
        // where the fan lies above the ground (a hollow), the split one keeps the fan's own plane
        static float Hollow(float x, float z) => 0.1f * ((x - 10) * (x - 10) + (z - 5) * (z - 5));
        var inHollow = StreetMesher.Crossing(new Vector3(10, 0, 5), 2.25f, Hollow, pieces: n);
        var f = StreetMesher.Crossing(new Vector3(10, 0, 5), 2.25f, Hollow).Positions;
        float FanHeight(Vector3 p)
        {
            // the fan triangle (centre, corner k, corner k + 1) whose xz holds p, and its plane's height there
            for (int k = 1; k <= 6; k++)
            {
                Vector2 a = new(f[0].X, f[0].Z), b = new(f[k].X, f[k].Z), c = new(f[k % 6 + 1].X, f[k % 6 + 1].Z), q = new(p.X, p.Z);
                float det = (b - a).Cross(c - a);
                float wb = (q - a).Cross(c - a) / det, wc = (b - a).Cross(q - a) / det;
                if (wb >= -1e-4f && wc >= -1e-4f && wb + wc <= 1 + 1e-4f) return (1 - wb - wc) * f[0].Y + wb * f[k].Y + wc * f[k % 6 + 1].Y;
            }
            throw new InvalidOperationException("outside the fan");
        }
        Assert.All(inHollow.Positions, p => Assert.InRange(p.Y - FanHeight(p), -1e-4f, 1e-4f));
    }

    [Fact]
    public void ACrossingCornerInAWaterStreetsDirectionKeepsTheCentresHeight()
    {
        // StreetFlagNode::GetCornerPoint S 006d1310: corner k is not laid on the terrain when streets[k] is a water street
        var c = StreetMesher.Crossing(new Vector3(10, 0.5f, 5), 2.25f, (x, z) => 1, waterDirections: (1 << 2) | (1 << 5));
        Assert.Equal(new[] { 1f, 1f, 0.5f, 1f, 1f, 0.5f }, c.Positions.Skip(1).Select(p => p.Y).ToArray());
        Assert.Equal(Vector3.Up, c.Normals[3]);
    }

    [Fact]
    public void ADoorPathIsOneStraightSliceFromTheFlagToTheBuildingCell()
    {
        // StreetDecal::BuildStraight S 006e0e30: the flag's cell (0, 0, 0) to the building's (6, 0, 0) on level ground, half
        // width 1, texStretch 0.25 (graphics.xml <Street>)
        var d = StreetMesher.Straight(Vector3.Zero, new Vector3(6, 0, 0), Vector3.Up, Vector3.Up, 1, 0.25f, Flat);
        Assert.Equal((StreetMesher.Across + 1) * (StreetMesher.Along + 1), d.Positions.Count);
        Assert.Equal(0, d.Positions.Min(p => p.X), 4);
        Assert.Equal(6, d.Positions.Max(p => p.X), 4);
        Assert.Equal(-1, d.Positions.Min(p => p.Z), 4);
        Assert.Equal(1, d.Positions.Max(p => p.Z), 4);
        // u across 0..1, v along 0 .. 6 × 0.25 from the flag
        Assert.Equal(0, d.Uvs.Min(uv => uv.X));
        Assert.Equal(1, d.Uvs.Max(uv => uv.X));
        Assert.Equal(0, d.Uvs.Where((_, i) => d.Positions[i].X == 0).Max(uv => uv.Y), 4);
        Assert.Equal(1.5f, d.Uvs.Where((_, i) => d.Positions[i].X == 6).Min(uv => uv.Y), 4);
        // each end's side is normal × d, not normalised: a tilted normal at the flag narrows that end (0.8 of the width)
        var tilted = new Vector3(-0.6f, 0.8f, 0);
        var s = StreetMesher.Straight(Vector3.Zero, new Vector3(6, 0, 0), tilted, Vector3.Up, 1, 0.25f, Flat);
        var atFlag = s.Positions.Where(p => MathF.Abs(p.X) < 1e-4f).ToArray();
        var atDoor = s.Positions.Where(p => MathF.Abs(p.X - 6) < 1e-4f).ToArray();
        Assert.Equal(0.8f, atFlag.Max(p => p.Z), 4);
        Assert.Equal(1, atDoor.Max(p => p.Z), 4);
        // laid in eight parts along (numSegments): the same strip, v still 0 .. 1.5
        var parts = StreetMesher.Straight(Vector3.Zero, new Vector3(6, 0, 0), Vector3.Up, Vector3.Up, 1, 0.25f, Flat, 8);
        Assert.Equal(8 * d.Positions.Count, parts.Positions.Count);
        Assert.Equal(1.5f, parts.Uvs.Max(uv => uv.Y), 4);
        Assert.All(parts.Positions.Zip(parts.Uvs), pu => Assert.Equal(pu.First.X * 0.25f, pu.Second.Y, 4));
        // no length, no strip
        Assert.True(StreetMesher.Straight(Vector3.One, Vector3.One, Vector3.Up, Vector3.Up, 1, 0.25f, Flat).IsEmpty);
    }
    [Fact]
    public void AWaterStreetIsTwoBuoysPerSegmentBesideItsMiddleAtTheSeaLevel()
    {
        // StreetBuoy::BuildBuoyChain S 006e1e30: the frame at t = 0.5 of each segment of the spline at the sea level, the
        // buoys at mid ± side · buoyDistance (graphics.xml <Street buoyDistance="1.7">), moved, not turned
        var cells = new[] { new Vector3(0, 5, 0), new Vector3(6, 3, 0), new Vector3(12, 1, 0) };
        var buoys = StreetLayer.BuoyPositions(cells, -0.1f, 1.7f);
        Assert.Equal(4, buoys.Length);
        Assert.All(buoys, b => Assert.Equal(-0.1f, b.Y, 5));
        Assert.Equal(new[] { 3f, 3f, 9f, 9f }, buoys.Select(b => MathF.Round(b.X, 4)).ToArray());
        Assert.Equal(new[] { 1.7f, -1.7f, 1.7f, -1.7f }, buoys.Select(b => MathF.Round(b.Z, 4)).ToArray());
        Assert.Empty(StreetLayer.BuoyPositions(cells[..1], 0, 1.7f));
    }

    [Fact]
    public void ASeaRouteIsARibbonOfRouteNumSegmentsQuadsPerSegmentOnTheWater()
    {
        // RouteDecal::BuildFromSpline S 006e2450 with graphics.xml <Street routeNumSegments="3" routeWidth="2.5"
        // routeTexStretch="0.1">: per segment three quads of four vertices, indices 0, 1, 2, 3, 2, 1, the edges at
        // ± routeWidth · side, u 0 on the left and 1 on the right, v the stretched length so far
        var points = Enumerable.Range(0, 3).Select(i => new Vector3(i * 6, -2.5f, 0)).ToArray();
        var spline = new RouteSpline(points, points.Select(_ => Vector3.Up).ToArray());
        var r = StreetMesher.Route(spline, 3, 2.5f, 0.1f);
        Assert.Equal(2 * 3 * 4, r.Positions.Count);
        Assert.Equal(new[] { 0, 1, 2, 3, 2, 1, 4, 5, 6, 7, 6, 5 }, r.Indices.Take(12).ToArray());
        Assert.All(r.Positions, p => Assert.Equal(-2.5f, p.Y, 5));
        Assert.All(r.Normals, n => Assert.Equal(Vector3.Up, n));
        Assert.All(r.Positions, p => Assert.Equal(2.5f, MathF.Abs(p.Z), 4));
        // each quad: the previous frame's left and right (the point ∓ width · side), then the new frame's
        for (int q = 0; q < 6; q++)
        {
            Assert.Equal(0, r.Uvs[4 * q].X, 4);
            Assert.Equal(1, r.Uvs[4 * q + 1].X, 4);
            Assert.Equal(0, r.Uvs[4 * q + 2].X, 4);
            Assert.Equal(1, r.Uvs[4 * q + 3].X, 4);
            Assert.Equal(r.Uvs[4 * q].Y, r.Uvs[4 * q + 1].Y, 4);
            Assert.Equal(r.Uvs[4 * q + 2].Y, r.Uvs[4 * q + 3].Y, 4);
            // the next quad starts where this one ended
            if (q < 5) Assert.Equal(r.Uvs[4 * q + 2].Y, r.Uvs[4 * (q + 1)].Y, 4);
        }
        // v: routeTexStretch times the chords' length, 12 units along a straight route
        Assert.Equal(0, r.Uvs[0].Y, 4);
        Assert.Equal(1.2f, r.Uvs[^1].Y, 3);
        // a path of one cell makes no ribbon
        Assert.True(StreetMesher.Route(new RouteSpline(points[..1], new[] { Vector3.Up }), 3, 2.5f, 0.1f).IsEmpty);
    }
}

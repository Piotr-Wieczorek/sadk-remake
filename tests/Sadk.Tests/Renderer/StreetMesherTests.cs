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
}

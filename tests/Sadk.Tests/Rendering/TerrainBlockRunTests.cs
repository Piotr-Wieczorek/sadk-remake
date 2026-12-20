using Core.Game.Rendering;
using Core.Game.Rendering.Terrain;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The blocks a rectangle of the terrain touches (<see cref="TerrainMesher.BlocksTouching"/>, a height change) and the blocks a
/// plot's box keeps (<see cref="TerrainMesher.BlocksUnder"/>) come from the runs of columns and rows that overlap, not from a walk
/// of every block (65,536 on a 1024 × 1024 map, per plot and per height change): the same blocks in the same order as that walk,
/// for rectangles inside, across and outside the map, on maps whose last blocks are short.
/// </summary>
public class TerrainBlockRunTests
{
    static readonly (float X, float H, float Z) Scaling = (1.5f, 0.001f, 1.2990375f);

    static (MapGeometry Geometry, TerrainMesher Mesher) Build(int w, int h)
    {
        var m = new S2mMap { Width = w, Height = h, VertexWidth = 4 * w + 1, VertexHeight = 4 * h + 1 };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        for (int i = 0; i < m.Heights.Length; i++) m.Heights[i] = 37 * (i % 11);
        m.Patterns = new int[w * h];
        Array.Fill(m.Patterns, 1);
        var g = new MapGeometry(m, Scaling);
        var grass = new TerrainPattern { Name = "grass", Rank = 0 };
        var mesher = new TerrainMesher(g.Map, Scaling, TerrainMesher.BuildRecords(new (int, string?)[] { (1, "grass") }, new[] { grass }), g.Surface);
        return (g, mesher);
    }

    // the walk of every block the two used to make
    static List<int> TouchingByWalk(TerrainMesher mesher, int vx0, int vy0, int vx1, int vy1)
    {
        var found = new List<int>();
        for (int i = 0; i < mesher.Grid.Count; i++)
        {
            var (x0, y0, x1, y1) = mesher.CellRect(i);
            int bx0 = 4 * x0, bx1 = 4 * x1 + 2, by0 = 4 * y0, by1 = 4 * y1;
            if (bx1 < vx0 || bx0 > vx1 || by1 < vy0 || by0 > vy1) continue;
            found.Add(i);
        }
        return found;
    }

    static List<int> UnderByWalk(TerrainMesher mesher, KeptGround.Area area)
    {
        var p = mesher.Surface.ToGrid(area.MinX, area.MaxZ);
        var q = mesher.Surface.ToGrid(area.MaxX, area.MinZ);
        float u0 = MathF.Min(p.X, q.X) - 1.5f, u1 = MathF.Max(p.X, q.X) + 1, r0 = MathF.Min(p.Y, q.Y) - 1, r1 = MathF.Max(p.Y, q.Y) + 1;
        var found = new List<int>();
        for (int i = 0; i < mesher.Grid.Count; i++)
        {
            var (x0, y0, x1, y1) = mesher.CellRect(i);
            int bx0 = 4 * x0, bx1 = 4 * x1 + 2, by0 = 4 * y0, by1 = 4 * y1;
            if (bx1 <= u0 || bx0 >= u1 || by1 <= r0 || by0 >= r1) continue;
            found.Add(i);
        }
        return found;
    }

    [Theory]
    [InlineData(8, 8)]
    [InlineData(9, 7)]
    [InlineData(17, 13)]
    [InlineData(2, 30)]
    public void TheBlocksOfARectangleAreThoseAWalkOfEveryBlockFinds(int w, int h)
    {
        var (_, mesher) = Build(w, h);
        var rng = new Random(w * 100 + h);
        int vw = 4 * w + 1, vh = 4 * h + 1;
        for (int k = 0; k < 2000; k++)
        {
            int ax = rng.Next(-8, vw + 8), bx = rng.Next(-8, vw + 8), ay = rng.Next(-8, vh + 8), by = rng.Next(-8, vh + 8);
            // a rectangle given with its ends swapped now and then: nothing overlaps
            var (vx0, vx1) = k % 7 == 0 ? (Math.Max(ax, bx), Math.Min(ax, bx)) : (Math.Min(ax, bx), Math.Max(ax, bx));
            var (vy0, vy1) = (Math.Min(ay, by), Math.Max(ay, by));
            Assert.Equal(TouchingByWalk(mesher, vx0, vy0, vx1, vy1), mesher.BlocksTouching(vx0, vy0, vx1, vy1).ToList());
        }
    }

    [Theory]
    [InlineData(8, 8)]
    [InlineData(9, 7)]
    [InlineData(17, 13)]
    [InlineData(2, 30)]
    public void TheBlocksUnderABoxAreThoseAWalkOfEveryBlockFinds(int w, int h)
    {
        var (g, mesher) = Build(w, h);
        var rng = new Random(w * 31 + h);
        var (x0, x1, z0, z1) = g.Extent;
        float spanX = x1 - x0, spanZ = z1 - z0;
        for (int k = 0; k < 2000; k++)
        {
            float ax = x0 - 5 + (float)rng.NextDouble() * (spanX + 10), bx = x0 - 5 + (float)rng.NextDouble() * (spanX + 10);
            float az = z0 - 5 + (float)rng.NextDouble() * (spanZ + 10), bz = z0 - 5 + (float)rng.NextDouble() * (spanZ + 10);
            // boxes on lattice points too, where the open comparisons decide
            if (k % 3 == 0) (ax, bx) = (mesher.Surface.X(rng.Next(0, 4 * w + 1)), mesher.Surface.X(rng.Next(0, 4 * w + 1)));
            var area = new KeptGround.Area(MathF.Min(ax, bx), MathF.Min(az, bz), MathF.Max(ax, bx), MathF.Max(az, bz));
            Assert.Equal(UnderByWalk(mesher, area), mesher.BlocksUnder(area).ToList());
        }
    }
}

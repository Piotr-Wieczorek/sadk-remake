using Core.Game.Rendering;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The blocks a height change lays again (<see cref="MapData.HeightsChanged"/>) come from a band of rows and columns around the
/// changed rectangle (<see cref="MapData.BlocksOverlapping"/>), not from a walk of every block (65,536 on a 1,024 × 1,024 map,
/// for each change): the same blocks in the same order as that walk, for rectangles inside, across and outside the map, on maps
/// with odd sizes (whose last row's vertex rectangles reach half a step further) and vertex sizes that clamp the last blocks.
/// </summary>
public class MapBlockOverlapTests
{
    // the walk of every block HeightsChanged made
    static List<int> ByWalk(int w, int h, int vw, int vh, int x0, int y0, int x1, int y1)
    {
        const int b = MapGeometry.BlockCells;
        int columns = (w + b - 1) / b, rows = (h + b - 1) / b;
        var found = new List<int>();
        for (int by = 0; by < rows; by++)
            for (int bx = 0; bx < columns; bx++)
            {
                var (vx0, vy0, vx1, vy1) = MapData.BlockVertices(w, h, vw, vh, bx, by);
                if (vx1 < x0 || vx0 > x1 || vy1 < y0 || vy0 > y1) continue;
                found.Add(by * columns + bx);
            }
        return found;
    }

    [Theory]
    [InlineData(8, 8, 1)]
    [InlineData(9, 7, 1)]
    [InlineData(17, 13, 1)]
    [InlineData(17, 13, 0)]
    [InlineData(2, 30, 2)]
    [InlineData(33, 21, -1)]
    public void TheBlocksOfAHeightChangeAreThoseAWalkOfEveryBlockFinds(int w, int h, int extra)
    {
        int vw = 4 * w + extra, vh = 4 * h + extra;
        var rng = new Random(w * 1000 + h * 10 + extra + 1);
        var into = new List<int>();
        for (int k = 0; k < 3000; k++)
        {
            int ax = rng.Next(-20, vw + 20), bx = rng.Next(-20, vw + 20), ay = rng.Next(-20, vh + 20), by = rng.Next(-20, vh + 20);
            // a small change most of the time (a builder's levelling), a swapped rectangle now and then: nothing overlaps
            if (k % 2 == 0) { bx = ax + rng.Next(0, 6); by = ay + rng.Next(0, 6); }
            var (x0, x1) = k % 9 == 0 ? (Math.Max(ax, bx), Math.Min(ax, bx)) : (Math.Min(ax, bx), Math.Max(ax, bx));
            var (y0, y1) = (Math.Min(ay, by), Math.Max(ay, by));
            MapData.BlocksOverlapping(w, h, vw, vh, x0, y0, x1, y1, into);
            Assert.Equal(ByWalk(w, h, vw, vh, x0, y0, x1, y1), into);
        }
    }

    [Fact]
    public void TheWholeMapLaysEveryBlock()
    {
        var into = new List<int>();
        MapData.BlocksOverlapping(17, 13, 69, 53, 0, 0, 68, 52, into);
        Assert.Equal(Enumerable.Range(0, 5 * 4), into);
    }
}

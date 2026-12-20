using Core.Game.Rendering;
using Godot;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The water layer's height change work changes no result (docs/remake/performance.md §3.5): the shore fade's overlay
/// computed over a change's columns is the overlay made again over the whole map, and the mirror request's boxes written in
/// their places are the boxes filled again, bit for bit.
/// </summary>
public sealed class WaterChangeTests
{
    [Fact]
    public void TheOverlayOverAChangesColumnsIsTheWholeOverlayMadeAgain()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var g = new MapGeometry(map.Map, (1.5f, 0.001f, 1.2990375f));
        var m = g.Map;
        var blue = WaterMesher.ElevationOverlay(g);
        var rnd = new Random(11);
        int edges = 0;
        for (int round = 0; round < 400; round++)
        {
            // a rectangle of grid vertices, a quarter of them at the map's edges, its heights set around the water's depths
            int w = rnd.Next(1, 40), h = rnd.Next(1, 40);
            int x0 = rnd.Next(4) == 0 ? (rnd.Next(2) == 0 ? 0 : m.VertexWidth - w) : rnd.Next(0, m.VertexWidth - w);
            int y0 = rnd.Next(4) == 0 ? (rnd.Next(2) == 0 ? 0 : m.VertexHeight - h) : rnd.Next(0, m.VertexHeight - h);
            int x1 = Math.Min(m.VertexWidth - 1, x0 + w - 1), y1 = Math.Min(m.VertexHeight - 1, y0 + h - 1);
            if (x0 <= 2 || y0 <= 0 || x1 >= 4 * (m.Width - 1) || y1 >= 4 * (m.Height - 1)) edges++;
            for (int vy = y0; vy <= y1; vy++)
                for (int vx = x0; vx <= x1; vx++)
                    m.Heights[vy * m.VertexWidth + vx] = rnd.Next(g.DeepWaterLevel - 200, g.SeaLevel + 400);
            // the water layer's rows and columns of the change
            int ry0 = Math.Max(0, y0 / 4), ry1 = Math.Min(m.Height - 1, (y1 + 3) / 4);
            var (t0, t1) = WaterMesher.OverlayColumns(g, x0, x1);
            WaterMesher.ElevationOverlay(g, blue, ry0, ry1, t0, t1);
            var whole = WaterMesher.ElevationOverlay(g);
            for (int i = 0; i < whole.Length; i++)
                if (BitConverter.SingleToInt32Bits(whole[i]) != BitConverter.SingleToInt32Bits(blue[i]))
                    Assert.Fail($"round {round}, change ({x0}, {y0})..({x1}, {y1}): texel {i % (2 * m.Width + 1)} of row "
                                + $"{i / (2 * m.Width + 1)} is {blue[i]}, made again {whole[i]}");
        }
        Assert.True(edges > 50, $"{edges} changes at the edges");
    }

    [Fact]
    public void TheMirrorBoxesWrittenInTheirPlacesAreTheBoxesFilledAgain()
    {
        var rnd = new Random(5);
        const int seaLevel = -100;
        const float waterY = -0.1f;
        float R(float span) => (float)(rnd.NextDouble() * 2 - 1) * span;
        TerrainBlock Block(int i) => new(i % 50, i / 50, new Aabb(new Vector3(R(500), R(5), R(500)), new Vector3(1 + R(1), R(3), 1 + R(1))),
            rnd.Next(seaLevel - 300, seaLevel + 300), 0, new HashSet<int>());
        var blocks = Enumerable.Range(0, 2500).Select(Block).ToList();
        var boxes = new List<Aabb>();
        var at = new int[blocks.Count];
        WaterMesher.MirrorBoxes(blocks, seaLevel, waterY, boxes, at);
        var changed = new List<int>();
        int kept = 0, filled = 0;
        for (int round = 0; round < 600; round++)
        {
            // blocks laid again: most keep their side of the sea level (their bounds and heights new), some cross it
            changed.Clear();
            for (int k = rnd.Next(1, 30); k > 0; k--)
            {
                int i = rnd.Next(blocks.Count);
                var next = Block(i);
                if (rnd.Next(8) != 0) next = next with { LowestHeight = blocks[i].LowestHeight <= seaLevel ? seaLevel - rnd.Next(300) : seaLevel + 1 + rnd.Next(300) };
                blocks[i] = next;
                changed.Add(i);
            }
            if (WaterMesher.MirrorBoxesChanged(blocks, seaLevel, waterY, changed, boxes, at)) kept++;
            else
            {
                WaterMesher.MirrorBoxes(blocks, seaLevel, waterY, boxes, at);
                filled++;
            }
            var again = new List<Aabb>();
            var againAt = new int[blocks.Count];
            WaterMesher.MirrorBoxes(blocks, seaLevel, waterY, again, againAt);
            Assert.Equal(againAt, at);
            Assert.Equal(again.Count, boxes.Count);
            for (int i = 0; i < again.Count; i++)
            {
                Assert.Equal(Bits(again[i].Position), Bits(boxes[i].Position));
                Assert.Equal(Bits(again[i].Size), Bits(boxes[i].Size));
            }
        }
        Assert.True(kept > 100 && filled > 100, $"{kept} written in place, {filled} filled again");
    }

    static (int, int, int) Bits(Vector3 v) =>
        (BitConverter.SingleToInt32Bits(v.X), BitConverter.SingleToInt32Bits(v.Y), BitConverter.SingleToInt32Bits(v.Z));
}

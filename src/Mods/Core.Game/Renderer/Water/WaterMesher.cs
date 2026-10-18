using Godot;
using Sadk.Formats.Map;

namespace Core.Game.Rendering;

/// <summary>
/// One flat water rectangle in Godot's x and z, at the water level.
/// </summary>
public readonly record struct WaterRect(float X0, float Z0, float X1, float Z1);

/// <summary>
/// Where the water lies (sadk-resurrected docs/sim/rendering.md §3.5): one flat quad per 4 × 4 cell block whose lowest
/// vertex is at or below the water level, at the water height, grouped by region (docs/remake/renderer.md §4.3, §11);
/// and the frame of water over the border skirt. Apart from Godot's meshes so it can be tested.
/// </summary>
public static class WaterMesher
{
    /// <summary>
    /// How far the border skirt and its water reach beyond the map's edge (S 006a7fa0 [inferred]).
    /// </summary>
    public const float BorderReach = 200;

    /// <summary>
    /// The water quads by region (region = by / regionBlocks * regionsX + bx / regionBlocks over the 4 × 4 cell blocks).
    /// Quads meet edge to edge, so no water is blended twice; the last row and column reach the map's edge.
    /// </summary>
    public static SortedDictionary<int, List<WaterRect>> Blocks(MapGeometry g, int regionBlocks)
    {
        var result = new SortedDictionary<int, List<WaterRect>>();
        var (columns, rows) = BlockCount(g);
        for (int by = 0; by < rows; by++)
            for (int bx = 0; bx < columns; bx++)
            {
                if (Block(g, bx, by) is not { } rect) continue;
                int region = RegionOf(g, bx, by, regionBlocks);
                if (!result.TryGetValue(region, out var list)) result[region] = list = new List<WaterRect>();
                list.Add(rect);
            }
        return result;
    }

    /// <summary>
    /// The 4 × 4 cell blocks across and down.
    /// </summary>
    public static (int Columns, int Rows) BlockCount(MapGeometry g) => ((g.Map.Width + 3) / 4, (g.Map.Height + 3) / 4);

    /// <summary>
    /// The region of a block (<see cref="Blocks"/>).
    /// </summary>
    public static int RegionOf(MapGeometry g, int bx, int by, int regionBlocks)
    {
        regionBlocks = Math.Max(1, regionBlocks);
        int regionsX = (g.Map.Width + 4 * regionBlocks - 1) / (4 * regionBlocks);
        return by / regionBlocks * regionsX + bx / regionBlocks;
    }

    /// <summary>
    /// The grid vertices a block's water depends on: its cells' sample vertices and the fine vertices between them.
    /// </summary>
    public static (int X0, int Y0, int X1, int Y1) BlockVertices(MapGeometry g, int bx, int by)
    {
        var m = g.Map;
        int x0 = bx * 4, y0 = by * 4, x1 = Math.Min(x0 + 4, m.Width - 1), y1 = Math.Min(y0 + 4, m.Height - 1);
        return (4 * x0, 4 * y0, Math.Min(4 * x1 + 2, m.VertexWidth - 1), Math.Min(4 * y1, m.VertexHeight - 1));
    }

    /// <summary>
    /// One block's water quad, or null when its lowest vertex lies above the water level.
    /// </summary>
    public static WaterRect? Block(MapGeometry g, int bx, int by)
    {
        var m = g.Map;
        int W = m.Width;
        int x1 = Math.Min(bx * 4 + 4, W - 1);
        var (vx0, vy0, vx1, vy1) = BlockVertices(g, bx, by);
        int min = int.MaxValue;
        for (int vy = vy0; vy <= vy1; vy++)
            for (int vx = vx0; vx <= vx1; vx++) min = Math.Min(min, m.HeightAt(vx, vy));
        if (min > g.SeaLevel) return null;
        float minX = g.D3DX(vx0, 0), maxX = x1 == W - 1 ? g.D3DX(4 * (W - 1) + 2, 0) : g.D3DX(4 * x1, 0);
        float z0 = -g.D3DZ(vy0), z1 = -g.D3DZ(vy1);
        return new WaterRect(minX, Math.Min(z0, z1), maxX, Math.Max(z0, z1));
    }

    /// <summary>
    /// The map's water area (the inner edge of the border water): x from the first column to the last odd row's end,
    /// z over the rows the terrain draws (to row 4(H − 1)).
    /// </summary>
    public static WaterRect MapArea(MapGeometry g)
    {
        var m = g.Map;
        float x0 = g.OriginX, x1 = g.D3DX(4 * (m.Width - 1) + 2, 0);
        float zTop = -g.D3DZ(0), zBottom = -g.D3DZ(4 * (m.Height - 1));
        return new WaterRect(x0, Math.Min(zTop, zBottom), x1, Math.Max(zTop, zBottom));
    }

    /// <summary>
    /// The frame of water over the border skirt: four rectangles around <see cref="MapArea"/>, <see cref="BorderReach"/> wide.
    /// </summary>
    public static WaterRect[] BorderFrame(MapGeometry g)
    {
        var a = MapArea(g);
        float r = BorderReach;
        return new[]
        {
            new WaterRect(a.X0 - r, a.Z1, a.X1 + r, a.Z1 + r),
            new WaterRect(a.X0 - r, a.Z0 - r, a.X1 + r, a.Z0),
            new WaterRect(a.X0 - r, a.Z0, a.X0, a.Z1),
            new WaterRect(a.X1, a.Z0, a.X1 + r, a.Z1),
        };
    }

    /// <summary>
    /// The overlay "WorldElevationMap" (rendering.md §3.7): (2W + 1) × H texels, cell (x, y) owns texels 2x and 2x + 1 of
    /// row y, one texel further right on odd rows; the value is 1 − the relative depth below the water level (the
    /// texture's blue channel). Row-major, <c>result[y * (2W + 1) + t]</c>.
    /// </summary>
    public static float[] ElevationOverlay(MapGeometry g)
    {
        var blue = new float[(2 * g.Map.Width + 1) * g.Map.Height];
        ElevationOverlay(g, blue, 0, g.Map.Height - 1);
        return blue;
    }

    /// <summary>
    /// Rows <c>y0</c> .. <c>y1</c> of the overlay (<see cref="ElevationOverlay(MapGeometry)"/>) into <c>blue</c>: the rows of
    /// the cells whose sample vertices changed.
    /// </summary>
    public static void ElevationOverlay(MapGeometry g, float[] blue, int y0, int y1)
    {
        var m = g.Map;
        int W = m.Width, H = m.Height, tw = 2 * W + 1;
        for (int y = Math.Max(0, y0); y <= Math.Min(H - 1, y1); y++)
            for (int t = 0; t < tw; t++)
            {
                int x = Math.Clamp(((y & 1) != 0 ? t - 1 : t) / 2, 0, W - 1);
                var (vx, vy) = Sadk.Engine.Simulation.HexGrid.SampleVertex(new Sadk.Engine.Simulation.MapPos(x, y));
                float h = m.HeightAt(vx, vy);
                blue[y * tw + t] = 1 - Math.Clamp((h - g.SeaLevel) / (float)(g.DeepWaterLevel - g.SeaLevel), 0, 1);
            }
    }

    /// <summary>
    /// The overlay's lookup in the water shader: u = x · a + b, v = z · c + d in the original's axes.
    /// </summary>
    public static Vector4 OverlayMapping(MapGeometry g)
    {
        int W = g.Map.Width, H = g.Map.Height;
        return new Vector4(1f / (4 * W * g.StepX), 0.5f / (2 * W + 1) + 0.5f, 1f / (4 * H * g.StepZ), 0.5f / H + 0.5f);
    }
}

using Sadk.Engine;
using Core.Game.Rendering.Terrain;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Rendering;

/// <summary>
/// Grid to world positions (sadk-resurrected docs/sim/rendering.md §2.1). The original's world is left-handed with Y up:
/// <c>x = vx * stepX + originX (+ stepX / 2 on odd vy)</c>, <c>y = height * heightScale</c>, <c>z = vy * stepZ + originZ</c>,
/// centred on the origin. Godot gets the same point with z negated; "D3D z" below is the original's z.
/// <para>
/// The vertex grid with its odd rows shifted by half a step is a triangular lattice, so its triangulation is unique.
/// <see cref="HeightAt"/> is the drawn terrain's surface (<see cref="Surface"/> in <see cref="HeightMode"/>, which the
/// terrain layer sets from the terrain detail setting): the original's flat triangles, or the smooth surface of the
/// refined look (docs/remake/renderer.md §10.2). It is the one height function of the renderer, the picking and object
/// placement.
/// </para>
/// </summary>
public sealed class MapGeometry
{
    /// <summary>
    /// The map cells per terrain block along each axis (<c>DAT_00881e7c</c>, <c>DAT_00881e80</c>, both 4 in the image, read
    /// by <c>CTerrainCellMgr::CreateTerrainCells</c> S 006b73b0, <c>CTerrainCellMgr::AddObject</c> S 006b7070 and S 006b6ea0)
    /// [known]. The terrain block is the original's culling, LOD, reveal and batching unit.
    /// </summary>
    public const int BlockCells = 4;

    /// <summary>
    /// The vertex steps from one cell's sample vertex to the next in a row (<c>HexGrid.SampleVertex</c>: <c>4x + 2(y &amp; 1)</c>).
    /// </summary>
    public const int VertexStepsPerCell = 4;

    /// <summary>
    /// The vertex steps per terrain block along each axis: 4 cells of 4 steps, 16.
    /// </summary>
    public const int BlockVertexSteps = BlockCells * VertexStepsPerCell;

    public S2mMap Map { get; }
    public float StepX { get; }
    public float HeightScale { get; }
    public float StepZ { get; }
    public float OriginX { get; }
    public float OriginZ { get; }

    /// <summary>
    /// The renderer's water plane: the constant seaLevel -100 (S 00881448), not the map's minHeight (rendering.md §2.1).
    /// </summary>
    public int SeaLevel { get; } = -100;

    /// <summary>
    /// The height at which the water's shore fade reaches full depth: the program constant S 0088144c (rendering.md §2.1),
    /// read by the overlay's blue channel (§3.7).
    /// </summary>
    public int DeepWaterLevel { get; } = -3000;

    /// <summary>
    /// The water plane's world height.
    /// </summary>
    [ModApi]
    public float WaterY => SeaLevel * HeightScale;

    /// <param name="map">the map</param>
    /// <param name="scaling"><c>graphics.xml &lt;Map scaling&gt;</c>: step x, height scale, step z</param>
    public MapGeometry(S2mMap map, (float X, float Height, float Z) scaling)
    {
        Map = map;
        (StepX, HeightScale, StepZ) = scaling;
        OriginX = -(map.VertexWidth - 1) * StepX / 2;
        OriginZ = -(map.VertexHeight - 1) * StepZ / 2;
        surface = new Lazy<TerrainSurface>(() => new TerrainSurface(map, scaling));
    }

    readonly Lazy<TerrainSurface> surface;

    /// <summary>
    /// The terrain's surface (the heights, the stored normals, the smooth patches), made on first use.
    /// </summary>
    public TerrainSurface Surface => surface.Value;

    /// <summary>
    /// The surface <see cref="HeightAt"/> follows: the original's flat triangles until the terrain layer sets the smooth
    /// one for the refined terrain detail.
    /// </summary>
    public SurfaceMode HeightMode { get; set; } = SurfaceMode.Flat;

    /// <summary>
    /// The levels of detail the terrain draws (set by the terrain layer with <see cref="HeightMode"/>; a new chain when the
    /// terrain detail changes), null while no terrain is shown: what a layer laid on the ground carries to lie on the level
    /// drawn under it (<see cref="GroundLevels"/>).
    /// </summary>
    public TerrainLodChain? Lod { get; set; }

    /// <summary>
    /// What a vertex laid on the drawn surface at Godot's <paramref name="x"/>, <paramref name="z"/> carries to lie on the
    /// terrain's level there (<see cref="GroundLevels.At"/>). Thread-safe.
    /// </summary>
    public GroundLevels.Vertex LevelsAt(TerrainLodChain chain, float x, float z) => GroundLevels.At(Surface, chain, Map.Width, Map.Height, x, z);

    /// <summary>
    /// The original's x of a vertex.
    /// </summary>
    public float D3DX(int vx, int vy) => vx * StepX + OriginX + ((vy & 1) != 0 ? StepX / 2 : 0);

    /// <summary>
    /// The original's z of a vertex row (Godot's z is its negation).
    /// </summary>
    public float D3DZ(int vy) => vy * StepZ + OriginZ;

    /// <summary>
    /// A vertex's Godot position.
    /// </summary>
    public Vector3 Vertex(int vx, int vy) => new(D3DX(vx, vy), Map.HeightAt(vx, vy) * HeightScale, -D3DZ(vy));

    /// <summary>
    /// A cell's sample vertex (its centre, the engine's <c>HexGrid.SampleVertex</c>) as a Godot position.
    /// </summary>
    public Vector3 CellCenter(Cell c) => CellCenter(new MapPos(c.X, c.Y));

    /// <summary>
    /// A cell's sample vertex as a Godot position.
    /// </summary>
    [ModApi]
    public Vector3 CellCenter(MapPos c)
    {
        var v = HexGrid.SampleVertex(c);
        return Vertex(v.X, v.Y);
    }

    /// <summary>
    /// The terrain block a Godot position lies in (<see cref="BlockVertexSteps"/> vertex steps a side), clamped to the map's
    /// first row and column.
    /// </summary>
    public (int X, int Y) BlockOf(Vector3 p) =>
        (Math.Max(0, (int)MathF.Floor((p.X - OriginX) / (BlockVertexSteps * StepX))),
         Math.Max(0, (int)MathF.Floor((-p.Z - OriginZ) / (BlockVertexSteps * StepZ))));

    /// <summary>
    /// The region of a Godot position: its terrain block divided by the region size in blocks.
    /// </summary>
    public (int X, int Y) RegionOf(Vector3 p, int regionBlocks)
    {
        var (bx, by) = BlockOf(p);
        return (bx / regionBlocks, by / regionBlocks);
    }

    /// <summary>
    /// The terrain blocks the fog of war tests for what stands at a Godot position: the block of the cell the shaders find
    /// (<see cref="FogOfWar.FogBlockSpan.At"/>), both where the position lies at a tie between two cells.
    /// </summary>
    public FogOfWar.FogBlockSpan FogBlocksAt(Vector3 p) =>
        FogOfWar.FogBlockSpan.At(p.X, -p.Z, (OriginX, OriginZ, StepX, StepZ), Map.Width, Map.Height);

    /// <summary>
    /// The map's extent in Godot's x and z: (x0, x1, z0, z1) with x0 &lt; x1 and z0 &lt; z1.
    /// </summary>
    [ModApi]
    public (float X0, float X1, float Z0, float Z1) Extent =>
        (OriginX, D3DX(Map.VertexWidth - 1, 1), -D3DZ(Map.VertexHeight - 1), -D3DZ(0));

    /// <summary>
    /// The Godot x, z box (x0 &lt; x1, z0 &lt; z1) of an inclusive rectangle of grid vertices, odd rows' half step included.
    /// </summary>
    public (float X0, float Z0, float X1, float Z1) VertexBox(GridRect vertices) =>
        (D3DX(vertices.X0, 0), -D3DZ(vertices.Y1), D3DX(vertices.X1, 1), -D3DZ(vertices.Y0));

    /// <summary>
    /// The terrain's triangles that overlap a Godot x, z rectangle, as Godot positions: between rows r and r + 1 an "up"
    /// and a "down" triangle per column (the small triangles the terrain draws).
    /// </summary>
    public IEnumerable<(Vector3 A, Vector3 B, Vector3 C)> TerrainTriangles(float x0, float z0, float x1, float z1)
    {
        // rows from the original's z (Godot z negated), columns from x with the half-step shift
        float d0 = -Math.Max(z0, z1), d1 = -Math.Min(z0, z1);
        int r0 = Math.Clamp((int)MathF.Floor((d0 - OriginZ) / StepZ) - 1, 0, Map.VertexHeight - 2);
        int r1 = Math.Clamp((int)MathF.Floor((d1 - OriginZ) / StepZ) + 1, 0, Map.VertexHeight - 2);
        int c0 = Math.Clamp((int)MathF.Floor((Math.Min(x0, x1) - OriginX) / StepX) - 2, 0, Map.VertexWidth - 2);
        int c1 = Math.Clamp((int)MathF.Floor((Math.Max(x0, x1) - OriginX) / StepX) + 2, 0, Map.VertexWidth - 2);
        for (int r = r0; r <= r1; r++)
            for (int i = c0; i <= c1; i++)
            {
                if ((r & 1) == 0)
                {
                    // row r + 1 is shifted right: its vertex i lies between i and i + 1 of row r
                    yield return (Vertex(i, r), Vertex(i + 1, r), Vertex(i, r + 1));
                    yield return (Vertex(i + 1, r), Vertex(i + 1, r + 1), Vertex(i, r + 1));
                }
                else
                {
                    // row r is shifted right: vertex i + 1 of row r + 1 lies between i and i + 1 of row r
                    yield return (Vertex(i, r), Vertex(i + 1, r), Vertex(i + 1, r + 1));
                    yield return (Vertex(i, r), Vertex(i + 1, r + 1), Vertex(i, r + 1));
                }
            }
    }

    /// <summary>
    /// The plane normal of the full-resolution terrain triangle under a Godot (x, z), in Godot's axes, turned up; null outside
    /// the map. <c>TerrainGrid::SampleHeightAndNormal</c> S 00687e60 returns it as its normal out: the cross product of the
    /// triangle's three vertices, normalised. A point on an edge takes the first triangle found containing it
    /// [inferred: <c>FindTriangleAt</c>'s tie rule on shared edges is not ported; both planes meet there].
    /// </summary>
    public Vector3? PlaneNormalAt(float x, float z)
    {
        // the triangles of TerrainTriangles(x, z, x, z) in its order, without its iterator (a street crossing asks per corner)
        float d = -z;
        int r0 = Math.Clamp((int)MathF.Floor((d - OriginZ) / StepZ) - 1, 0, Map.VertexHeight - 2);
        int r1 = Math.Clamp((int)MathF.Floor((d - OriginZ) / StepZ) + 1, 0, Map.VertexHeight - 2);
        int c0 = Math.Clamp((int)MathF.Floor((x - OriginX) / StepX) - 2, 0, Map.VertexWidth - 2);
        int c1 = Math.Clamp((int)MathF.Floor((x - OriginX) / StepX) + 2, 0, Map.VertexWidth - 2);
        for (int r = r0; r <= r1; r++)
            for (int i = c0; i <= c1; i++)
            {
                bool even = (r & 1) == 0;
                if (PlaneNormal(Vertex(i, r), Vertex(i + 1, r), even ? Vertex(i, r + 1) : Vertex(i + 1, r + 1), x, z) is { } n1) return n1;
                if (PlaneNormal(even ? Vertex(i + 1, r) : Vertex(i, r), Vertex(i + 1, r + 1), Vertex(i, r + 1), x, z) is { } n2) return n2;
            }
        return null;
    }

    // a triangle's plane normal turned up when it contains (x, z) and has an area, else null
    static Vector3? PlaneNormal(Vector3 a, Vector3 b, Vector3 c, float x, float z)
    {
        if (!Contains(a, b, c, x, z)) return null;
        var n = (b - a).Cross(c - a);
        float l = n.Length();
        if (l <= 0) return null;
        n /= l;
        return n.Y < 0 ? -n : n;
    }

    static bool Contains(Vector3 a, Vector3 b, Vector3 c, float x, float z)
    {
        static float Side(Vector3 p, Vector3 q, float x, float z) => (q.X - p.X) * (z - p.Z) - (q.Z - p.Z) * (x - p.X);
        float d0 = Side(a, b, x, z), d1 = Side(b, c, x, z), d2 = Side(c, a, x, z);
        bool neg = d0 < 0 || d1 < 0 || d2 < 0, pos = d0 > 0 || d1 > 0 || d2 > 0;
        return !(neg && pos);
    }

    /// <summary>
    /// The terrain's height at a Godot (x, z), clamped to the map: the drawn surface (<see cref="HeightMode"/>).
    /// </summary>
    [ModApi]
    public float HeightAt(float x, float z) => Surface.HeightAt(x, z, HeightMode);

    Func<float, float, float>? heightSampler;
    Func<float, float, Vector3?>? planeNormalSampler;

    /// <summary>
    /// <see cref="HeightAt"/> as one delegate, made once: <c>g.HeightAt</c> passed where a <c>Func</c> is taken makes a new
    /// delegate at every mention, and a street lay passes it per path point.
    /// </summary>
    public Func<float, float, float> HeightSampler => heightSampler ??= HeightAt;

    /// <summary>
    /// <see cref="PlaneNormalAt"/> as one delegate, made once (<see cref="HeightSampler"/>).
    /// </summary>
    public Func<float, float, Vector3?> PlaneNormalSampler => planeNormalSampler ??= PlaneNormalAt;

    /// <summary>
    /// The cell whose sample vertex is nearest to a Godot (x, z); null outside the map.
    /// </summary>
    [ModApi]
    public Cell? CellAt(float x, float z)
    {
        float d3dz = -z;
        int cy = (int)MathF.Round((d3dz - OriginZ) / (4 * StepZ));
        Cell? best = null;
        float bestD = float.MaxValue;
        for (int y = cy - 1; y <= cy + 1; y++)
        {
            if (y < 0 || y >= Map.Height) continue;
            int cx = (int)MathF.Round((x - OriginX - 2 * StepX * (y & 1)) / (4 * StepX));
            for (int xx = cx - 1; xx <= cx + 1; xx++)
            {
                if (xx < 0 || xx >= Map.Width) continue;
                var p = CellCenter(new Cell(xx, y));
                float d = (p.X - x) * (p.X - x) + (p.Z - z) * (p.Z - z);
                if (d < bestD) { bestD = d; best = new Cell(xx, y); }
            }
        }
        return best;
    }

    /// <summary>
    /// The first point of the terrain or the water surface along a ray, or null when the ray leaves the map's height
    /// range first (a march in growing steps, refined by halving).
    /// </summary>
    public Vector3? Raycast(Vector3 origin, Vector3 direction, float maxDistance)
    {
        var d = direction.Normalized();
        float Ground(Vector3 p) => MathF.Max(HeightAt(p.X, p.Z), WaterY);
        float t = 0, prev = 0;
        while (t < maxDistance)
        {
            var p = origin + d * t;
            if (p.Y <= Ground(p))
            {
                float lo = prev, hi = t;
                for (int k = 0; k < 20; k++)
                {
                    float mid = (lo + hi) / 2;
                    var q = origin + d * mid;
                    if (q.Y <= Ground(q)) hi = mid; else lo = mid;
                }
                return origin + d * hi;
            }
            prev = t;
            t += 0.5f * MathF.Max(1, t / 100);
        }
        return null;
    }
}

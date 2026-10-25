using System.Numerics;
using Sadk.Formats.Map;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// What a mesh laid on the terrain's finest level needs so that its vertex shader lies on the surface the terrain draws
/// (the remake's own, docs/remake/renderer.md §10.3, §13; <c>shaders/terrain/follow.gdshaderinc</c>). The refined settings
/// draw a block at a level chosen from the camera and blend its vertices toward the next coarser level
/// (<see cref="TerrainLodChain"/>, <see cref="TerrainMesher.BuildBlock"/>), so the drawn surface moves with the eye; a ground
/// decal laid once on the finest level (<c>GroundDecalMesh::Build</c> S 006da2a0 lays it 0.01 above the fine triangles, and
/// the original's terrain keeps the fine grid within half its level-of-detail distance) sinks under it where a coarser level
/// rises. The faithful look switches levels as the original does and its decals stay where the original lays them: it gets
/// no follow data.
/// <para>
/// Inside a triangle of the level <c>l</c> its block is drawn at, the terrain is <c>Sₗ(p) + Σ wᵢ m(dᵢ) Δ(cᵢ)</c>: its
/// corners <c>cᵢ</c> blend by their own distances <c>dᵢ</c> from the eye toward the next coarser level, <c>Δ</c> being the
/// height that level's surface has over level <c>l</c>'s. Per point and blending level (finest first, at most
/// <see cref="MaxLevels"/>) the mesh carries <c>(Δ, Gx, Gz, A)</c>: <c>Δ(p) = Σ wᵢ Δ(cᵢ)</c>, the moment
/// <c>G = Σ wᵢ (cᵢ − p) Δ(cᵢ)</c> with which the shader takes each corner's blend to first order in its distance
/// (<c>dᵢ ≈ d + u·(cᵢ − p)</c>, <c>u</c> the direction from the eye), and <c>A = Σ wᵢ max(Δ(cᵢ), 0)</c>. Where a blend
/// starts or ends between the corners the first order misses the clamp of the corners past it; the terrain then lies above
/// the first order only by the rising corners' part near the start (bounded by <c>A</c>) and the falling corners' part near
/// the end (bounded by <c>A − Δ</c>), times how far the corners reach past it: the shader lifts the point by that bound there,
/// so it never sinks under the terrain. A block drawn at level <c>l</c> has every finer level fully blended
/// (<see cref="TerrainLodSelector"/>), so the finer levels add their whole <c>Δ</c> (the coarser levels' triangles nest in
/// the finer ones', so <c>Σ wᵢ Δ(cᵢ)</c> is exact there). The mesh also carries its block (column, row); the shader reads the
/// level the block is drawn at and its blend scales from the terrain's textures (<see cref="TerrainLayer.LevelsGlobal"/>).
/// </para>
/// <para>
/// The drawn surface is flat over every piece of a mesh that lies in one finest-level triangle; a ground decal is cut so
/// (<see cref="Buildings.GroundDecal"/>). Pure geometry, safe on a worker thread (it reads the surface, as the terrain's own
/// workers do).
/// </para>
/// </summary>
public sealed class TerrainFollow
{
    /// <summary>
    /// The blending levels a mesh carries at most: the finest chain (very high, five levels) blends four times.
    /// </summary>
    public const int MaxLevels = 4;

    readonly TerrainSurface surface;
    readonly TerrainLodChain chain;
    readonly TerrainBlockGrid grid;
    // the surface at the levels' lattice points and each level's Δ there, by grid coordinates rounded to a 32nd of a step
    // (the column) and a 16th (the row): finer than every level's lattice, whose points lie a sixth of a step apart at least
    readonly Dictionary<(int Column, int Row), float> heights = new();
    readonly Dictionary<(int Level, int Column, int Row), float> deltas = new();

    /// <summary>
    /// The blending levels the meshes carry: one fewer than the chain's levels (the last one does not blend), at most
    /// <see cref="MaxLevels"/>.
    /// </summary>
    public int Levels { get; }

    TerrainFollow(TerrainSurface surface, TerrainLodChain chain, TerrainBlockGrid grid)
    {
        this.surface = surface;
        this.chain = chain;
        this.grid = grid;
        Levels = Math.Min(chain.Count - 1, MaxLevels);
    }

    /// <summary>
    /// The follow data of a terrain detail's chain over a map's surface, or null for the faithful look (its levels switch as
    /// the original's do, and decals stay on the fine grid as the original lays them) and for a chain without a second
    /// level. Not shared between threads: each laying makes its own.
    /// </summary>
    public static TerrainFollow? For(MapGeometry map, TerrainLodChain chain) =>
        chain.Faithful || chain.Count < 2 ? null : new TerrainFollow(map.Surface, chain, BlockGrid(map.Map.Width, map.Map.Height));

    /// <summary>
    /// How far a point of a level's triangle can lie from the triangle's corners (its edge, in world units): what the shader
    /// takes as the spread of the corners' distances from the eye.
    /// </summary>
    public static float Reach(TerrainLodChain chain, float stepX, int level) => 4f / chain.Resolutions[level] * stepX;

    /// <summary>
    /// The data of a point at Godot <paramref name="x"/>, <paramref name="z"/>: per blending level (<see cref="Levels"/>)
    /// <c>(Δ, Gx, Gz, A)</c>, and the block (column, row) the point's cell triangle belongs to.
    /// </summary>
    public (Vector4[] Levels, Vector2 Block) At(float x, float z)
    {
        var g = surface.ToGrid(x, z);
        Span<Vector2> corners = stackalloc Vector2[3];
        Span<float> weights = stackalloc float[3];
        var levels = new Vector4[Levels];
        for (int l = 0; l < Levels; l++)
        {
            surface.LevelTriangle(g, chain.Resolutions[l], corners, weights);
            var v = Vector4.Zero;
            for (int k = 0; k < 3; k++)
            {
                if (weights[k] <= 0) continue;
                float d = DeltaAt(l, corners[k]);
                v += weights[k] * new Vector4(d, (surface.X(corners[k].X) - x) * d, (surface.Z(corners[k].Y) - z) * d, MathF.Max(d, 0));
            }
            levels[l] = v;
        }
        // the cell triangle under the point; the quad (x, y) it belongs to is its smallest cell column and row
        // (TerrainMesher.Triangle), and blocks hold 4 × 4 quads
        surface.LevelTriangle(g, 1, corners, weights);
        int qx = int.MaxValue, qy = int.MaxValue;
        for (int k = 0; k < 3; k++)
        {
            var c = TerrainMesher.CellAt(corners[k]);
            qx = Math.Min(qx, c.X);
            qy = Math.Min(qy, c.Y);
        }
        return (levels, new Vector2(Math.Clamp(qx / 4, 0, grid.Columns - 1), Math.Clamp(qy / 4, 0, grid.Rows - 1)));
    }

    /// <summary>
    /// The data of a mesh's vertices (Godot positions; a position that recurs is computed once).
    /// </summary>
    public TerrainFollowData Of(IReadOnlyList<Godot.Vector3> positions)
    {
        var values = new Vector4[positions.Count * Levels];
        var blocks = new Godot.Vector2[positions.Count];
        var done = new Dictionary<(float, float), int>();
        for (int i = 0; i < positions.Count; i++)
        {
            var key = (positions[i].X, positions[i].Z);
            if (done.TryGetValue(key, out int same))
            {
                Array.Copy(values, same * Levels, values, i * Levels, Levels);
                blocks[i] = blocks[same];
                continue;
            }
            done[key] = i;
            var (levels, block) = At(positions[i].X, positions[i].Z);
            levels.CopyTo(values, i * Levels);
            blocks[i] = new Godot.Vector2(block.X, block.Y);
        }
        return new TerrainFollowData(Levels, values, blocks);
    }

    /// <summary>
    /// The finest level's surface at Godot <paramref name="x"/>, <paramref name="z"/>, flat between its lattice points
    /// (<see cref="TerrainSurface.LevelHeight"/>), with the lattice points' heights kept for the next calls.
    /// </summary>
    public float FinestHeight(float x, float z)
    {
        Span<Vector2> corners = stackalloc Vector2[3];
        Span<float> weights = stackalloc float[3];
        surface.LevelTriangle(surface.ToGrid(x, z), chain.Resolutions[0], corners, weights);
        float h = 0;
        for (int k = 0; k < 3; k++) h += weights[k] * Height(corners[k]);
        return h;
    }

    // Δ of a level at one of its lattice points: the next coarser level's surface there over the level's own
    float DeltaAt(int level, Vector2 corner)
    {
        var key = (level, (int)MathF.Round(32 * corner.X), (int)MathF.Round(16 * corner.Y));
        if (deltas.TryGetValue(key, out float d)) return d;
        Span<Vector2> c = stackalloc Vector2[3];
        Span<float> w = stackalloc float[3];
        surface.LevelTriangle(corner, chain.Resolutions[level + 1], c, w);
        d = -Height(corner);
        for (int k = 0; k < 3; k++) if (w[k] > 0) d += w[k] * Height(c[k]);
        deltas[key] = d;
        return d;
    }

    // the surface at a lattice point of any level, kept for the next calls
    float Height(Vector2 corner)
    {
        var key = ((int)MathF.Round(32 * corner.X), (int)MathF.Round(16 * corner.Y));
        if (heights.TryGetValue(key, out float h)) return h;
        h = surface.At(corner, chain.Mode).Height;
        heights[key] = h;
        return h;
    }

    // the blocks' columns and rows as the terrain makes them (TerrainMesher.BuildPatches: 4 × 4 quads of cells)
    static TerrainBlockGrid BlockGrid(int cellsX, int cellsY)
    {
        int columns = Math.Max(1, (cellsX - 1 + 3) / 4), rows = Math.Max(1, (cellsY - 1 + 3) / 4);
        return new TerrainBlockGrid(columns, rows, Array.Empty<Vector2>(), Array.Empty<(Vector2, Vector2)>());
    }
}

/// <summary>
/// A mesh's <see cref="TerrainFollow"/> data: per vertex its blending levels' <c>(Δ, Gx, Gz, A)</c> (vertex-major,
/// <see cref="Levels"/> per vertex) and its block (column, row).
/// </summary>
public sealed record TerrainFollowData(int Levels, Vector4[] Values, Godot.Vector2[] Blocks)
{
    /// <summary>
    /// The largest height the data can move a vertex by (every level's whole Δ, moment and bound), for the mesh's bounds.
    /// </summary>
    public float Reach
    {
        get
        {
            float reach = 0;
            for (int i = 0; i < Blocks.Length; i++)
            {
                float r = 0;
                for (int l = 0; l < Levels; l++)
                {
                    var v = Values[i * Levels + l];
                    r += MathF.Abs(v.X) + MathF.Abs(v.Y) + MathF.Abs(v.Z) + v.W + MathF.Abs(v.W - v.X);
                }
                reach = MathF.Max(reach, r);
            }
            return reach;
        }
    }

    /// <summary>
    /// Puts the data into a mesh surface's arrays as <c>shaders/terrain/follow.gdshaderinc</c> reads them: blending level
    /// <c>l</c> in <c>CUSTOM&lt;l&gt;</c> as four half floats, the block in <c>UV2</c>; returns the custom formats to add to
    /// the surface's format.
    /// </summary>
    public Godot.Mesh.ArrayFormat AddTo(Godot.Collections.Array arrays)
    {
        var format = (Godot.Mesh.ArrayFormat)0;
        for (int l = 0; l < Levels; l++)
        {
            var halves = new Half[Blocks.Length * 4];
            for (int i = 0; i < Blocks.Length; i++)
            {
                var v = Values[i * Levels + l];
                halves[4 * i] = (Half)v.X; halves[4 * i + 1] = (Half)v.Y; halves[4 * i + 2] = (Half)v.Z; halves[4 * i + 3] = (Half)v.W;
            }
            arrays[(int)Godot.Mesh.ArrayType.Custom0 + l] = System.Runtime.InteropServices.MemoryMarshal.AsBytes(halves.AsSpan()).ToArray();
            int shift = l switch
            {
                0 => (int)Godot.Mesh.ArrayFormat.FormatCustom0Shift,
                1 => (int)Godot.Mesh.ArrayFormat.FormatCustom1Shift,
                2 => (int)Godot.Mesh.ArrayFormat.FormatCustom2Shift,
                _ => (int)Godot.Mesh.ArrayFormat.FormatCustom3Shift,
            };
            format |= (Godot.Mesh.ArrayFormat)((long)Godot.Mesh.ArrayCustomFormat.RgbaHalf << shift);
        }
        arrays[(int)Godot.Mesh.ArrayType.TexUV2] = Blocks;
        return format;
    }
}

using Godot;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// The refined terrain's baked normals (renderer.md §10.2): the smooth surface's normals in RG8 texels with mipmaps over
/// the map's extent, which the levels that keep every height sample read (globals <see cref="TerrainLayer.NormalsGlobal"/>,
/// <see cref="TerrainLayer.NormalRectGlobal"/>, <see cref="TerrainLayer.NormalTilesGlobal"/>,
/// <see cref="TerrainLayer.NormalOnGlobal"/>). The texels lie in tiles of a chunk's size, one layer of a texture array each
/// with a border of <see cref="Border"/> texels (<see cref="TileLayout"/>), so a height change sends only the tiles it
/// touches. The bake and every tile's layer and mipmaps are made on a worker (<see cref="WorkerJob{T}"/>); the main thread
/// only puts the layers in. Heights that change are patched: once the first bake is in place and no patch runs, the changed
/// texels are baked again on a worker into the kept texels and the layers of their tiles made there. A patch during which
/// heights changed again may hold normals of half-changed ground: it is not put in, and the next patch, started at once over
/// the new change, makes its tiles again from the kept texels.
/// </summary>
internal sealed class TerrainNormals
{
    /// <summary>
    /// A tile's border in texels: the filtered reads at a seam are those of one texture down to the mipmap level whose texel
    /// is this wide (the fourth level, 8 texels; <c>TERRAIN_NORMAL_BORDER</c> in <c>terrain/common.gdshaderinc</c>), a size
    /// the levels that read the baked normals do not reach past near the camera [the remake's own].
    /// </summary>
    public const int Border = 8;

    readonly TerrainSurface surface;
    readonly ITerrainWorkers workers;
    // the texels per fine-grid step, the map's (TerrainLayer.NormalTexelsFor), and the tiles
    readonly int perStep;
    readonly TileLayout layout;
    WorkerJob<(byte[] Texels, Godot.Collections.Array<Image> Layers)>? bake;
    TiledTexture? texture;
    // the baked texels (kept to patch them), the patch on a worker, the rectangles of texels still to patch (each apart, so
    // changes far from each other do not patch the ground between them) and the tiles a dropped patch still owes
    byte[]? texels;
    WorkerJob<(int StartedAt, int[] Tiles, Image[] Layers, double Milliseconds)>? patch;
    readonly List<(int I0, int J0, int I1, int J1)> pending = new();
    readonly List<int> owed = new();
    // the patch worker's layer buffer (one patch runs at a time)
    byte[]? scratch;
    // height changes so far (a patch that ran during one is not put in: the next patch covers it)
    int changes;

    /// <summary>
    /// Starts the bake of a surface's normals.
    /// </summary>
    public TerrainNormals(TerrainSurface surface, ITerrainWorkers workers)
    {
        this.surface = surface;
        this.workers = workers;
        perStep = TerrainLayer.NormalTexelsFor(surface);
        var (w, h) = surface.NormalTextureSize(perStep);
        // a tile of a chunk's size: its cells at four fine steps each, perStep texels a step
        int side = TerrainGpu.ChunkBlocks * MapGeometry.BlockCells * 4 * perStep;
        layout = TileLayout.Fit(w, h, Image.Format.Rg8, 2, side, side, Border, true, TileLayout.MostLayers());
        var tiles = layout;
        bake = WorkerJob<(byte[], Godot.Collections.Array<Image>)>.Start(workers, "terrain normals", () =>
        {
            var (_, _, t) = surface.BakeNormals(perStep);
            return (t, tiles.Layers(t));
        });
    }

    /// <summary>
    /// Whether a patch for a height change is still under way.
    /// </summary>
    public bool Pending => patch is not null || pending.Count > 0 || owed.Count > 0;

    /// <summary>
    /// The texture's size in bytes with its mipmaps, 0 without one.
    /// </summary>
    public long TextureBytes => texture is null ? 0 : layout.TextureBytes;

    /// <summary>
    /// Heights changed over a rectangle of cells: its texels are patched.
    /// </summary>
    public void Changed(int x0, int y0, int x1, int y1)
    {
        changes++;
        var t = surface.NormalTexels(perStep, x0, y0, x1, y1);
        if (t.I0 > t.I1 || t.J0 > t.J1) return;
        // a rectangle inside one already waiting adds nothing
        foreach (var p in pending)
            if (p.I0 <= t.I0 && p.J0 <= t.J0 && p.I1 >= t.I1 && p.J1 >= t.J1) return;
        pending.Add(t);
    }

    /// <summary>
    /// Every frame: the bake put in place once the worker has it, a finished patch's layers put in, the next patch started.
    /// Returns the worker and main-thread milliseconds of a patch put in now.
    /// </summary>
    public (double Work, double Upload)? Frame()
    {
        Place();
        (double, double)? uploaded = null;
        if (patch is { IsCompleted: true } done)
        {
            patch = null;
            if (done.Error is { } e) GD.PrintErr($"terrain: patching the normals failed: {e}");
            else if (texture is not null && (done.Result.StartedAt == changes || pending.Count == 0))
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < done.Result.Tiles.Length; i++) texture.Put(done.Result.Tiles[i], done.Result.Layers[i]);
                GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"terrain: normals patched in {done.Result.Milliseconds:0.0} ms on a worker, {done.Result.Tiles.Length} tiles uploaded in {sw.Elapsed.TotalMilliseconds:0.0} ms"));
                uploaded = (done.Result.Milliseconds, sw.Elapsed.TotalMilliseconds);
            }
            else
            {
                // dropped: its tiles are made again from the kept texels by the next patch
                owed.AddRange(done.Result.Tiles);
                foreach (var layer in done.Result.Layers) layer.Dispose();
            }
        }
        if (patch is not null || (pending.Count == 0 && owed.Count == 0) || texels is not { } t) return uploaded;
        StartPatch(t);
        return uploaded;
    }

    // the next patch on a worker: the waiting rectangles and the owed tiles. A method of its own: the worker's lambda makes its
    // closure where the method that holds it begins, and Frame runs every frame
    void StartPatch(byte[] t)
    {
        var rects = pending.ToArray();
        pending.Clear();
        var tiles = new SortedSet<int>(owed);
        owed.Clear();
        foreach (var r in rects)
        {
            var (tx0, ty0, tx1, ty1) = layout.TilesOf(r.I0, r.J0, r.I1, r.J1);
            for (int ty = ty0; ty <= ty1; ty++)
                for (int tx = tx0; tx <= tx1; tx++) tiles.Add(ty * layout.Columns + tx);
        }
        int startedAt = changes;
        var buffer = scratch ??= new byte[layout.LayerBytes];
        var (tiling, list) = (layout, tiles.ToArray());
        patch = WorkerJob<(int, int[], Image[], double)>.Start(workers, "terrain normal patch", () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (var r in rects) surface.BakeNormals(perStep, t, r.I0, r.J0, r.I1, r.J1);
            var layers = new Image[list.Length];
            for (int i = 0; i < list.Length; i++) layers[i] = tiling.Layer(t, list[i], buffer);
            return (startedAt, list, layers, sw.Elapsed.TotalMilliseconds);
        });
    }

    /// <summary>
    /// The map goes: the work is let go and the terrain lit without the texture.
    /// </summary>
    public void Clear()
    {
        bake?.Abandon();
        patch?.Abandon();
        bake = null;
        patch = null;
        pending.Clear();
        owed.Clear();
        texture = null;
        texels = null;
        RenderGlobals.Set(TerrainLayer.NormalOnGlobal, false);
    }

    /// <summary>
    /// Whether the first bake still runs on its worker (the refined levels are lit by the vertices' normals until then).
    /// </summary>
    public bool Baking => bake is not null;

    // the bake in place once the worker has it: the tiles' layers with their mipmaps in one texture array
    void Place()
    {
        if (bake is not { IsCompleted: true } done) return;
        bake = null;
        if (done.Error is { } e) { GD.PrintErr($"terrain: baking the normals failed: {e}"); return; }
        texels = done.Result.Texels;
        texture = new TiledTexture(layout, done.Result.Layers);
        var (min, max) = surface.Extent;
        RenderGlobals.Set(TerrainLayer.NormalsGlobal, texture.Texture);
        RenderGlobals.Set(TerrainLayer.NormalRectGlobal, new Vector4(min.X, min.Y, max.X - min.X, max.Y - min.Y));
        RenderGlobals.Set(TerrainLayer.NormalTilesGlobal, layout.Shape);
        RenderGlobals.Set(TerrainLayer.NormalOnGlobal, true);
    }
}

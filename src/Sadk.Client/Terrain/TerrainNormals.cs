using Godot;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// The refined terrain's baked normals (renderer.md §10.2): the smooth surface's normals in an RG8 texture with mipmaps over
/// the map's extent, which the levels that keep every height sample read (globals <see cref="TerrainLayer.NormalsGlobal"/>,
/// <see cref="TerrainLayer.NormalRectGlobal"/>, <see cref="TerrainLayer.NormalOnGlobal"/>). The texture's image and mipmaps
/// are made on a worker (<see cref="WorkerJob{T}"/>); the main thread only uploads it. Heights that change are patched: once
/// the first bake is in place and no patch runs, the changed texels are baked again on a worker into the kept texels, the
/// mipmaps made there, and the texture uploaded whole on the main thread when it is done (Godot updates a texture only
/// whole). A patch during which heights changed again may hold normals of half-changed ground: it is not uploaded, and the
/// next patch, started at once over the new change, covers its texels too (they are kept between patches).
/// </summary>
internal sealed class TerrainNormals
{
    readonly TerrainSurface surface;
    readonly ITerrainWorkers workers;
    // the texels per fine-grid step, the map's (TerrainLayer.NormalTexelsFor)
    readonly int perStep;
    WorkerJob<(byte[] Texels, Image Image)>? bake;
    ImageTexture? texture;
    // the baked texels (kept to patch them), the patch on a worker, and the texels still to patch
    byte[]? texels;
    WorkerJob<(int StartedAt, Image Image, double Milliseconds)>? patch;
    (int I0, int J0, int I1, int J1)? pending;
    // height changes so far (a patch that ran during one is not uploaded: the next patch covers it)
    int changes;

    /// <summary>
    /// Starts the bake of a surface's normals.
    /// </summary>
    public TerrainNormals(TerrainSurface surface, ITerrainWorkers workers)
    {
        this.surface = surface;
        this.workers = workers;
        perStep = TerrainLayer.NormalTexelsFor(surface);
        bake = WorkerJob<(byte[], Image)>.Start(workers, "terrain normals", () =>
        {
            var (w, h, t) = surface.BakeNormals(perStep);
            var image = Image.CreateFromData(w, h, false, Image.Format.Rg8, t);
            image.GenerateMipmaps();
            return (t, image);
        });
    }

    /// <summary>
    /// Whether a patch for a height change is still under way.
    /// </summary>
    public bool Pending => patch is not null || pending is not null;

    /// <summary>
    /// The texture's size in bytes with its mipmaps, 0 without one.
    /// </summary>
    public long TextureBytes => texture is null ? 0 : (long)texture.GetWidth() * texture.GetHeight() * 2 * 4 / 3;

    /// <summary>
    /// Heights changed over a rectangle of cells: its texels are patched.
    /// </summary>
    public void Changed(int x0, int y0, int x1, int y1)
    {
        changes++;
        var t = surface.NormalTexels(perStep, x0, y0, x1, y1);
        if (t.I0 > t.I1 || t.J0 > t.J1) return;
        pending = pending is { } p ? (Math.Min(p.I0, t.I0), Math.Min(p.J0, t.J0), Math.Max(p.I1, t.I1), Math.Max(p.J1, t.J1)) : t;
    }

    /// <summary>
    /// Every frame: the bake put in place once the worker has it, a finished patch uploaded, the next patch started. Returns
    /// the worker and upload milliseconds of a patch uploaded now.
    /// </summary>
    public (double Work, double Upload)? Frame()
    {
        Place();
        (double, double)? uploaded = null;
        if (patch is { IsCompleted: true } done)
        {
            patch = null;
            if (done.Error is { } e) GD.PrintErr($"terrain: patching the normals failed: {e}");
            else if (texture is not null && (done.Result.StartedAt == changes || pending is null))
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                texture.Update(done.Result.Image);
                GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"terrain: normals patched in {done.Result.Milliseconds:0.0} ms on a worker, uploaded in {sw.Elapsed.TotalMilliseconds:0.0} ms"));
                uploaded = (done.Result.Milliseconds, sw.Elapsed.TotalMilliseconds);
            }
        }
        if (patch is not null || pending is not { } rect || texels is not { } t) return uploaded;
        pending = null;
        var (w, h) = surface.NormalTextureSize(perStep);
        int startedAt = changes;
        patch = WorkerJob<(int, Image, double)>.Start(workers, "terrain normal patch", () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            surface.BakeNormals(perStep, t, rect.I0, rect.J0, rect.I1, rect.J1);
            var image = Image.CreateFromData(w, h, false, Image.Format.Rg8, t);
            image.GenerateMipmaps();
            return (startedAt, image, sw.Elapsed.TotalMilliseconds);
        });
        return uploaded;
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
        pending = null;
        texture = null;
        texels = null;
        RenderGlobals.Set(TerrainLayer.NormalOnGlobal, false);
    }

    /// <summary>
    /// Whether the first bake still runs on its worker (the refined levels are lit by the vertices' normals until then).
    /// </summary>
    public bool Baking => bake is not null;

    // the bake in place once the worker has it: an RG8 texture with mipmaps over the map's extent
    void Place()
    {
        if (bake is not { IsCompleted: true } done) return;
        bake = null;
        if (done.Error is { } e) { GD.PrintErr($"terrain: baking the normals failed: {e}"); return; }
        texels = done.Result.Texels;
        texture = ImageTexture.CreateFromImage(done.Result.Image);
        var (min, max) = surface.Extent;
        RenderGlobals.Set(TerrainLayer.NormalsGlobal, texture);
        RenderGlobals.Set(TerrainLayer.NormalRectGlobal, new Vector4(min.X, min.Y, max.X - min.X, max.Y - min.Y));
        RenderGlobals.Set(TerrainLayer.NormalOnGlobal, true);
    }
}

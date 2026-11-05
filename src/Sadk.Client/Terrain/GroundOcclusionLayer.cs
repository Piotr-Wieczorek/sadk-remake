using Godot;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// core.game's baked ambient occlusion of the ground (docs/remake/renderer.md §25 item 1; the remake's own, the setting
/// <c>&lt;Terrain occlusion&gt;</c>, <see cref="GroundOcclusionLevel"/>): a <see cref="GroundOcclusion"/> baked on a worker when a
/// map is shown, kept as an RG8 texture with mipmaps in the globals <see cref="TextureGlobal"/>, <see cref="MappingGlobal"/>
/// and <see cref="StrengthGlobal"/> (core.game's, <c>shaders/terrain/occlusion.gdshaderinc</c>). The terrain passes, the
/// streets and the ground decals darken by its R channel; the trees, rocks and doodads by its G channel at their foot. Off
/// sets the strength to 0, so every shader skips its read and draws the original's light.
/// <para>
/// The map objects and the buildings report what they occlude (<see cref="SetOccluder"/>, <see cref="RemoveOccluder"/>,
/// <see cref="RemoveOccluders"/>) at every level, so switching to <see cref="GroundOcclusionLevel.Objects"/> needs nothing from
/// them; only that level composes them in. Changes are gathered on the main thread and worked off by one job at a time on
/// a worker: a height change samples the changed texels at once (the surface is current on the main thread) and computes the
/// terrain's occlusion within its reach, an occluder that comes, goes or moves composes the texels it reaches. The job owns
/// the bake's arrays while it runs; its image is uploaded whole on the main thread (Godot updates a texture only whole).
/// </para>
/// </summary>
public sealed class GroundOcclusionLayer : IMapLayer, IMapChangeListener, IGroundOcclusion
{
    /// <summary>
    /// The globals the occlusion's readers use (declared by core.game when it loads).
    /// </summary>
    public const string TextureGlobal = "sadk_ground_occlusion", MappingGlobal = "sadk_ground_occlusion_map",
        StrengthGlobal = "sadk_ground_occlusion_strength";

    MapRenderer? renderer;
    MapData? map;
    GroundOcclusion? bake;
    ImageTexture? texture;
    GroundOcclusionLevel level;
    float strength;
    SurfaceMode heightMode;
    int generation;
    readonly Dictionary<OccluderKey, Occluder> occluders = new();
    // gathered on the main thread for the next job: heights sampled since, the texels whose terrain occlusion they reach,
    // the texels to compose, and whether the whole map is to be baked
    readonly List<(TexelRect Rect, float[] Values)> pendingHeights = new();
    TexelRect pendingTerrain = TexelRect.Empty;
    // the texels to compose again, as separate rectangles (overlapping ones merged): changes far apart do not make one box
    // over the ground between them
    readonly List<TexelRect> pendingCompose = new();

    // an update's worker time from which it is logged
    const double SlowUpdateMilliseconds = 50;
    bool pendingAll;
    WorkerJob<Result>? job;

    sealed record Result(int Generation, Image Image, double Milliseconds, bool Whole, int Texels);

    public string Name => "core.game.occlusion";

    /// <summary>
    /// The bake of the shown map, null while none is shown or the level is Off.
    /// </summary>
    public GroundOcclusion? Bake => bake;

    /// <summary>
    /// The occluders reported, for tests and reports.
    /// </summary>
    public int OccluderCount => occluders.Count;

    /// <summary>
    /// Whether a job runs or changes wait for one.
    /// </summary>
    public bool Pending => job is not null || pendingAll || pendingCompose.Count > 0 || !pendingTerrain.IsEmpty;

    /// <summary>
    /// What the bakes cost since the last <see cref="TakeCounters"/>: whole bakes and window updates with their worker
    /// milliseconds, the texels the updates composed, and the uploads' main-thread milliseconds.
    /// </summary>
    public readonly record struct Counters(int Bakes, double BakeMilliseconds, int Updates, double UpdateMilliseconds, long UpdateTexels,
        double UploadMilliseconds);

    Counters counters;

    public Counters TakeCounters()
    {
        var c = counters;
        counters = default;
        return c;
    }

    public void ProvideServices(RenderServices services) => services.Provide<IGroundOcclusion>(this);

    public void Show(MapRenderer renderer, MapData map)
    {
        this.renderer = renderer;
        this.map = map;
        heightMode = map.Geometry.HeightMode;
        level = renderer.Settings.TerrainOcclusion;
        strength = renderer.Settings.TerrainOcclusionStrength;
        RenderGlobals.Set(StrengthGlobal, 0f);
        if (level == GroundOcclusionLevel.Off) return;
        bake = GroundOcclusion.For(map.Geometry);
        pendingAll = true;
    }

    public void Clear()
    {
        Drop();
        occluders.Clear();
        map = null;
    }

    // no bake: every reader draws the original's light
    void Drop()
    {
        generation++;
        job?.Abandon();
        job = null;
        bake = null;
        texture = null;
        pendingHeights.Clear();
        pendingTerrain = TexelRect.Empty;
        pendingCompose.Clear();
        pendingAll = false;
        RenderGlobals.Set(StrengthGlobal, 0f);
    }

    public void ApplySettings()
    {
        if (renderer is null || map is null) return;
        var s = renderer.Settings;
        // another terrain detail draws another surface (the terrain layer, shown before, set it): baked again; Terrain and
        // Objects compose the whole map again
        bool newSurface = map.Geometry.HeightMode != heightMode;
        if (s.TerrainOcclusion != level || newSurface)
        {
            level = s.TerrainOcclusion;
            heightMode = map.Geometry.HeightMode;
            if (level == GroundOcclusionLevel.Off) Drop();
            else
            {
                if (bake is null || newSurface)
                {
                    // a job on the old bake is left to finish unseen
                    generation++;
                    job?.Abandon();
                    job = null;
                    bake = GroundOcclusion.For(map.Geometry);
                }
                pendingAll = true;
            }
        }
        if (s.TerrainOcclusionStrength != strength)
        {
            strength = s.TerrainOcclusionStrength;
            if (texture is not null) RenderGlobals.Set(StrengthGlobal, strength);
        }
    }

    public void Frame(double delta)
    {
        if (bake is null) return;
        Finish();
        Start();
    }

    // ── occluders ──

    /// <summary>
    /// An object occludes the ground (or occludes it otherwise: it moved, grew or changed); null takes its occluder away.
    /// </summary>
    public void SetOccluder(OccluderKey key, Occluder? occluder)
    {
        if (occluder is not { } o)
        {
            RemoveOccluder(key);
            return;
        }
        if (occluders.TryGetValue(key, out var old))
        {
            if (old.Near(o)) return;
            Dirty(old);
        }
        occluders[key] = o;
        Dirty(o);
    }

    /// <summary>
    /// An object's occluder goes.
    /// </summary>
    public void RemoveOccluder(OccluderKey key)
    {
        if (occluders.Remove(key, out var old)) Dirty(old);
    }

    /// <summary>
    /// Every occluder of a reporter goes (the reporter's layer is cleared).
    /// </summary>
    public void RemoveOccluders(string source)
    {
        foreach (var key in occluders.Keys.Where(k => k.Source == source).ToList()) RemoveOccluder(key);
    }

    // the texels an occluder reaches compose again, when the objects are composed in at all
    void Dirty(Occluder o)
    {
        if (bake is null || level != GroundOcclusionLevel.Objects || pendingAll) return;
        Compose(bake.TexelsOf(o));
    }

    // ── height changes ──

    /// <summary>
    /// Heights changed (renderer.md §10.1): the changed texels are sampled again here, where the surface already holds the new
    /// heights, and the terrain's occlusion of every texel within reach of them is computed with the next job.
    /// </summary>
    public void MapChanged(IReadOnlyList<MapChange> changes)
    {
        if (bake is null || map is null || pendingAll) return;
        var g = map.Geometry;
        foreach (var c in changes)
        {
            if (c.Layer != Sadk.Engine.Simulation.MapLayer.Heights) continue;
            var (bx0, bz0, bx1, bz1) = g.VertexBox(c.Rect);
            var rect = bake.TexelsOf(bx0, bz0, bx1, bz1);
            if (rect.IsEmpty) continue;
            pendingHeights.Add((rect, bake.SampleHeights(rect)));
            var reached = bake.Reached(rect);
            pendingTerrain = pendingTerrain.Union(reached);
            Compose(reached);
        }
    }

    // a rectangle to compose again, merged with every pending one it overlaps
    void Compose(TexelRect rect)
    {
        if (rect.IsEmpty) return;
        for (int i = pendingCompose.Count - 1; i >= 0; i--)
            if (pendingCompose[i].Overlaps(rect))
            {
                rect = rect.Union(pendingCompose[i]);
                pendingCompose.RemoveAt(i);
                i = pendingCompose.Count;
            }
        pendingCompose.Add(rect);
    }

    // ── jobs ──

    // a finished job's picture in place
    void Finish()
    {
        if (job is not { IsCompleted: true } done) return;
        job = null;
        if (done.Error is { } e)
        {
            GD.PrintErr($"occlusion: baking failed: {e}");
            return;
        }
        var r = done.Result;
        if (r.Generation != generation || bake is null) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        if (texture is null || texture.GetWidth() != r.Image.GetWidth() || texture.GetHeight() != r.Image.GetHeight())
        {
            texture = ImageTexture.CreateFromImage(r.Image);
            RenderGlobals.Set(TextureGlobal, texture);
            RenderGlobals.Set(MappingGlobal, bake.Mapping);
        }
        else texture.Update(r.Image);
        RenderGlobals.Set(StrengthGlobal, strength);
        double upload = sw.Elapsed.TotalMilliseconds;
        counters = r.Whole
            ? counters with { Bakes = counters.Bakes + 1, BakeMilliseconds = counters.BakeMilliseconds + r.Milliseconds, UploadMilliseconds = counters.UploadMilliseconds + upload }
            : counters with
            {
                Updates = counters.Updates + 1, UpdateMilliseconds = counters.UpdateMilliseconds + r.Milliseconds,
                UpdateTexels = counters.UpdateTexels + r.Texels, UploadMilliseconds = counters.UploadMilliseconds + upload,
            };
        // a whole bake is logged; an update only when it is slow (the counters keep them all for the reports)
        var c = System.Globalization.CultureInfo.InvariantCulture;
        if (r.Whole)
            GD.Print(string.Create(c, $"occlusion: {bake.Width} x {bake.Height} texels, {occluders.Count} occluders ({level}) baked in {r.Milliseconds:0.0} ms on workers, uploaded in {upload:0.0} ms"));
        else if (r.Milliseconds >= SlowUpdateMilliseconds || upload >= 2)
            GD.Print(string.Create(c, $"occlusion: {r.Texels} texels updated in {r.Milliseconds:0.0} ms on workers, uploaded in {upload:0.0} ms"));
    }

    // the changes gathered since go to a worker as one job, unless one runs
    void Start()
    {
        if (job is not null || bake is null) return;
        if (!pendingAll && pendingCompose.Count == 0 && pendingTerrain.IsEmpty) return;
        var b = bake;
        int gen = generation;
        // the objects as they are now; the job reads only this copy
        var objects = level == GroundOcclusionLevel.Objects ? occluders.Values.ToArray() : Array.Empty<Occluder>();
        if (pendingAll)
        {
            pendingAll = false;
            pendingHeights.Clear();
            pendingTerrain = TexelRect.Empty;
            pendingCompose.Clear();
            // the whole surface is sampled on the worker: a height change while it runs samples its texels on the main thread
            // and the next job puts them in and computes their reach again
            job = WorkerJob<Result>.Start(GodotTerrainWorkers.Shared, "ground occlusion", () =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                b.Bake(objects);
                var image = b.ToImage();
                return new Result(gen, image, sw.Elapsed.TotalMilliseconds, true, b.Width * b.Height);
            });
            return;
        }
        var heights = pendingHeights.ToArray();
        var terrainRect = pendingTerrain;
        var composeRects = pendingCompose.ToArray();
        pendingHeights.Clear();
        pendingTerrain = TexelRect.Empty;
        pendingCompose.Clear();
        job = WorkerJob<Result>.Start(GodotTerrainWorkers.Shared, "ground occlusion", () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (var (rect, values) in heights) b.SetHeights(rect, values);
            b.ComputeTerrain(terrainRect);
            foreach (var rect in composeRects) b.Compose(rect, objects);
            var image = b.ToImage();
            return new Result(gen, image, sw.Elapsed.TotalMilliseconds, false, composeRects.Sum(r => r.Count));
        });
    }

    public void Report(List<string> lines)
    {
        if (bake is null) return;
        lines.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"occlusion ({level}, strength {strength:0.##}): {bake.Width} x {bake.Height} texels ({bake.Texel:0.##} units), radius {bake.Radius}, {occluders.Count} occluders"));
    }
}

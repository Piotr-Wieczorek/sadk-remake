using Godot;
using Sadk.Presentation.Rendering;
using GlobalType = Godot.RenderingServer.GlobalShaderParameterType;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// core.game's baked ambient occlusion of the ground (docs/remake/renderer.md §25 item 1; the remake's own, the setting
/// <c>&lt;Terrain occlusion&gt;</c>, <see cref="GroundOcclusionLevel"/>): a <see cref="GroundOcclusion"/> baked on a worker when a
/// map is shown, kept as an RG8 texture with mipmaps in the globals <see cref="TextureGlobal"/>, <see cref="MappingGlobal"/>
/// and <see cref="StrengthGlobal"/> (core.game's, <c>shaders/terrain/occlusion.gdshaderinc</c>). The terrain passes and the
/// streets darken by its R channel (a ground decal shows over the terrain's darkening); the trees, rocks and doodads by its G channel at their foot. Off
/// sets the strength to 0, so every shader skips its read and draws the original's light.
/// <para>
/// The map objects and the buildings report what they occlude (<see cref="SetOccluder"/>, <see cref="RemoveOccluder"/>,
/// <see cref="RemoveOccluders"/>) at every level, so switching to <see cref="GroundOcclusionLevel.Objects"/> needs nothing from
/// them; only that level composes them in. Changes are gathered on the main thread and worked off by one job at a time on
/// a worker: a height change samples the changed texels at once (the surface is current on the main thread) and computes the
/// terrain's occlusion within its reach. The bake is made with the load: the occluders the shown map reports first are
/// composed as they come, and once a job has composed all of them (<see cref="Settled"/>) every later change (an occluder
/// that comes, goes, grows or moves, a height change) only gathers the texels it reaches, and those are worked in together at
/// most every <see cref="RefreshSeconds"/> (the moving and growing things have their real-time shadows; the bake is the
/// ground's lasting light, the maintainer's rule of 2026-11-06). The job owns the bake's arrays while it runs. The texture is
/// an array of tiles with a border of <see cref="Border"/> texels and their mipmaps (<see cref="TileLayout"/>, renderer.md
/// §10.6): the job makes the layers of the tiles its texels changed on the worker, and the main thread only puts them in.
/// </para>
/// </summary>
public sealed class GroundOcclusionLayer : IMapLayer, IMapChangeListener, IGroundOcclusion
{
    /// <summary>
    /// The globals the occlusion's readers use (declared by core.game when it loads).
    /// </summary>
    public const string TextureGlobal = "sadk_ground_occlusion", TilesGlobal = "sadk_ground_occlusion_tiles",
        MappingGlobal = "sadk_ground_occlusion_map", StrengthGlobal = "sadk_ground_occlusion_strength";

    /// <summary>
    /// The occlusion's globals with their values before a map sets them (the ground's baked ambient occlusion, renderer.md §25
    /// item 1, read by the ground's and the map objects' shaders), declared by core.game when it loads.
    /// </summary>
    public static IReadOnlyList<RenderGlobals.Global> Globals => new RenderGlobals.Global[]
    {
        new(TextureGlobal, GlobalType.Sampler2Darray, default(Variant)),
        new(TilesGlobal, GlobalType.Ivec4, new Vector4I(1, 1, 1, 1)),
        new(MappingGlobal, GlobalType.Vec4, new Vector4(0, 0, 0, 0)),
        new(StrengthGlobal, GlobalType.Float, 0f),
    };

    /// <summary>
    /// A tile's side in texels before the device's layer limit makes it larger: a chunk of the terrain's
    /// (<see cref="TerrainGpu.ChunkBlocks"/> blocks of 4 cells of 4 fine steps, <see cref="GroundOcclusion.TexelsPerStep"/>
    /// texels a step across) [the remake's own].
    /// </summary>
    public const int TileSide = TerrainGpu.ChunkBlocks * MapGeometry.BlockCells * 4 * GroundOcclusion.TexelsPerStep;

    /// <summary>
    /// A tile's border in texels, as the baked normals' (<see cref="TerrainNormals.Border"/>; <c>SADK_OCCLUSION_BORDER</c> in
    /// <c>terrain/occlusion.gdshaderinc</c>).
    /// </summary>
    public const int Border = TerrainNormals.Border;

    MapRenderer? renderer;
    MapData? map;
    GroundOcclusion? bake;
    TileLayout layout;
    TiledTexture? texture;
    // a partial job's layer buffer (one job runs at a time)
    byte[]? scratch;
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

    /// <summary>
    /// How often the changes after the load (the objects' and the heights') are worked in at most (seconds of real time).
    /// </summary>
    public const double RefreshSeconds = 60;

    // the changes gathered after the load: the texels to compose (separate rectangles, overlapping ones merged), the texels
    // whose terrain occlusion the heights sampled since reach, and the time since the first
    readonly List<TexelRect> pendingLater = new();
    TexelRect laterTerrain = TexelRect.Empty;
    double sinceLater;

    /// <summary>
    /// Whether the objects reported with the load are composed in: from then on every change waits for the refresh.
    /// </summary>
    public bool Settled { get; private set; }
    bool pendingAll;
    WorkerJob<Result>? job;

    // a job's result: every tile's layer (a whole bake) or the layers of the tiles its texels changed
    sealed record Result(int Generation, Godot.Collections.Array<Image>? All, int[] Tiles, Image[] Layers, double Milliseconds, bool Whole,
        int Texels, int Objects);

    public string Name => "core.game.occlusion";

    /// <summary>
    /// The load's bake is not in place yet: no job has composed every occluder so far and one runs or waits.
    /// </summary>
    public bool Preparing => !Settled && Pending;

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
    public bool Pending => job is not null || pendingAll || pendingCompose.Count > 0 || pendingLater.Count > 0 || !pendingTerrain.IsEmpty
        || !laterTerrain.IsEmpty;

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
        layout = TileLayout.Fit(bake.Width, bake.Height, Image.Format.Rg8, 2, TileSide, TileSide, Border, true, TileLayout.MostLayers());
        Rebake();
    }

    public void Clear()
    {
        // the map closes: a running job is waited for, not let go (nothing would release it afterwards)
        job?.Wait();
        job = null;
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
        pendingLater.Clear();
        laterTerrain = TexelRect.Empty;
        pendingAll = false;
        Settled = false;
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
                Rebake();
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
        if ((pendingLater.Count > 0 || !laterTerrain.IsEmpty) && (sinceLater += delta) >= RefreshSeconds)
        {
            foreach (var rect in pendingLater) AddMerged(pendingCompose, rect);
            pendingTerrain = pendingTerrain.Union(laterTerrain);
            pendingLater.Clear();
            laterTerrain = TexelRect.Empty;
        }
        Start();
    }

    // the whole map baked again with the next job, its objects then composed as they come until a job has them
    void Rebake()
    {
        pendingAll = true;
        Settled = false;
        pendingLater.Clear();
        laterTerrain = TexelRect.Empty;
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

    // the texels an occluder reaches compose again, when the objects are composed in at all: with the next job while the load's
    // objects arrive, with the next refresh once they are in
    void Dirty(Occluder o)
    {
        if (bake is null || level != GroundOcclusionLevel.Objects || pendingAll) return;
        var rect = bake.TexelsOf(o);
        if (!Settled)
        {
            Compose(rect);
            return;
        }
        Later(rect, TexelRect.Empty);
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
            if (Settled) Later(reached, reached);
            else
            {
                pendingTerrain = pendingTerrain.Union(reached);
                Compose(reached);
            }
        }
    }

    // a change after the load waits for the refresh: the texels to compose, and those whose terrain occlusion to compute (the
    // heights it sampled wait with it)
    void Later(TexelRect compose, TexelRect terrain)
    {
        if (pendingLater.Count == 0 && laterTerrain.IsEmpty) sinceLater = 0;
        AddMerged(pendingLater, compose);
        laterTerrain = laterTerrain.Union(terrain);
    }

    // a rectangle to compose again with the next job
    void Compose(TexelRect rect) => AddMerged(pendingCompose, rect);

    // a rectangle added to a list, merged with every one in it that it overlaps
    static void AddMerged(List<TexelRect> list, TexelRect rect)
    {
        if (rect.IsEmpty) return;
        for (int i = list.Count - 1; i >= 0; i--)
            if (list[i].Overlaps(rect))
            {
                rect = rect.Union(list[i]);
                list.RemoveAt(i);
                i = list.Count;
            }
        list.Add(rect);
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
        if (r.Generation != generation || bake is null)
        {
            if (r.All is { } dropped) foreach (var image in dropped) image.Dispose();
            foreach (var image in r.Layers) image.Dispose();
            return;
        }
        // the load's objects are in once a job had objects and none came or went while it ran
        if (r.Objects > 0 && r.Objects == occluders.Count && !pendingAll) Settled = true;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        if (r.All is { } all)
        {
            texture = new TiledTexture(layout, all);
            RenderGlobals.Set(TextureGlobal, texture.Texture);
            RenderGlobals.Set(TilesGlobal, layout.Shape);
            RenderGlobals.Set(MappingGlobal, bake.Mapping);
        }
        else if (texture is not null)
            for (int i = 0; i < r.Tiles.Length; i++) texture.Put(r.Tiles[i], r.Layers[i]);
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
            pendingLater.Clear();
            laterTerrain = TexelRect.Empty;
            // the whole surface is sampled on the worker: a height change while it runs samples its texels on the main thread
            // and the next job puts them in and computes their reach again
            var tiling = layout;
            job = WorkerJob<Result>.Start(GodotTerrainWorkers.Shared, "ground occlusion", () =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                b.Bake(objects);
                var all = tiling.Layers(b.Texels);
                return new Result(gen, all, [], [], sw.Elapsed.TotalMilliseconds, true, b.Width * b.Height, objects.Length);
            });
            return;
        }
        var heights = pendingHeights.ToArray();
        var terrainRect = pendingTerrain;
        var composeRects = pendingCompose.ToArray();
        pendingHeights.Clear();
        pendingTerrain = TexelRect.Empty;
        pendingCompose.Clear();
        var l = layout;
        var buffer = scratch ??= new byte[l.LayerBytes];
        job = WorkerJob<Result>.Start(GodotTerrainWorkers.Shared, "ground occlusion", () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (var (rect, values) in heights) b.SetHeights(rect, values);
            b.ComputeTerrain(terrainRect);
            foreach (var rect in composeRects) b.Compose(rect, objects);
            // the tiles of the composed texels (the only ones a partial job writes), each made once
            var tiles = new SortedSet<int>();
            foreach (var rect in composeRects)
            {
                var (tx0, ty0, tx1, ty1) = l.TilesOf(rect.I0, rect.J0, rect.I1, rect.J1);
                for (int ty = ty0; ty <= ty1; ty++)
                    for (int tx = tx0; tx <= tx1; tx++) tiles.Add(ty * l.Columns + tx);
            }
            var list = tiles.ToArray();
            var layers = new Image[list.Length];
            for (int i = 0; i < list.Length; i++) layers[i] = l.Layer(b.Texels, list[i], buffer);
            return new Result(gen, null, list, layers, sw.Elapsed.TotalMilliseconds, false, composeRects.Sum(r => r.Count), objects.Length);
        });
    }

    public void Report(List<string> lines)
    {
        if (bake is null) return;
        lines.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"occlusion ({level}, strength {strength:0.##}): {bake.Width} x {bake.Height} texels ({bake.Texel:0.##} units), radius {bake.Radius}, {occluders.Count} occluders"));
    }
}

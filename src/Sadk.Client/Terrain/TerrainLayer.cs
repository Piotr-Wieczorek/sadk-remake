using System.Runtime.InteropServices;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Settings;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// core.game's terrain layer (docs/remake/renderer.md §10): under the renderer a <c>Terrain</c> node with, per region,
/// a <c>Solid</c> mesh (opaque, casting shadows from the shadow quality level 5, <see cref="ShadowCasters.Landscape"/>) and
/// a <c>Blend</c> mesh (alpha-blended through the transition masks,
/// casting none), one surface per pattern in record order. How each pattern type is drawn comes from
/// <see cref="TerrainTypes"/> (<c>shaders/terrain/types.xml</c>).
/// <para>
/// Levels of detail (§10.3): every frame each 4 × 4 cell block gets a level (<see cref="TerrainLodSelector"/>); the
/// geometry of a block at a level is built on the CPU (<see cref="TerrainMesher.BuildBlock"/>), positions and normals on
/// the terrain's surface, and a region's mesh is the concatenation of its blocks at their levels, with the edges toward
/// coarser neighbours stitched. A region is rebuilt when a level or a stitch of one of its blocks changes. Blocks finer
/// than the fine grid (the refined settings' near levels) are drawn on their own, so the region meshes behind them stay
/// small and change seldom. The levels finer than the fine grid are built on worker threads ahead of need and dropped
/// again behind the camera; until a level is built its block shows its next coarser built level. The original's levels a
/// batch built are kept for the next batches within the budget of the setting <c>Terrain cache</c> (least recently used out,
/// dropped when their ground changes), so a region rebuilt for one block's new level builds only that block. The vertex shader only
/// blends a refined vertex toward the coarser position it carries (global <c>sadk_terrain_eye</c>). With the setting
/// <c>Terrain lod="Shape"</c> each block's bands reach as far as its shape needs (<see cref="TerrainLodScales"/>). Under the
/// ground the plots claim (<see cref="MapData.FinestGround"/>) every refined detail keeps its finest level at every distance
/// and does not blend, so a house stands on its levelled ground and its plot lies on the level it was laid on; the faithful
/// look keeps the original's levels. The level each block is drawn at, with its blend, is a texture of one texel per block
/// (global <c>sadk_terrain_levels</c>), which the layers laid on the ground read to lie on the level drawn under them
/// (<see cref="GroundLevels"/>).
/// </para>
/// <para>
/// All of it runs on Godot's <c>WorkerThreadPool</c> at low priority (<see cref="TerrainRebuilds"/>,
/// <see cref="GodotTerrainWorkers"/>, <see cref="WorkerJob{T}"/>): the main thread only plans a batch and puts the finished
/// meshes in place; the Godot meshes are made on the workers from a copy of the materials the main thread keeps.
/// </para>
/// <para>
/// The materials are <see cref="TerrainMaterials"/>; a type's entry asks for the mirror picture over the blocks holding its
/// patterns. The refined settings light the levels that keep every height sample with baked normals
/// (<see cref="TerrainNormals"/>).
/// </para>
/// <para>
/// Height changes during a match (<see cref="MapChanged"/>, §10.1): the blocks whose geometry reads the changed surface are
/// rebuilt with the next batch at the level they want, on the workers like every rebuild, and the baked normal texture is
/// baked again over the changed texels on a worker and uploaded whole; the rest of the map is not touched. The surface
/// takes the new heights on the main thread while workers may read it (<see cref="TerrainSurface.UpdateHeights"/>): a
/// batch region, a level built ahead or a normal patch that may have read half-changed ground is never shown but made
/// again.
/// </para>
/// </summary>
public sealed class TerrainLayer : IMapLayer, IMapChangeListener
{
    /// <summary>
    /// The globals the terrain's vertex shader reads (declared by core.game when it loads).
    /// </summary>
    public const string EyeGlobal = "sadk_terrain_eye", MorphGlobal = "sadk_terrain_morph", DebugGlobal = "sadk_terrain_debug",
        NormalsGlobal = "sadk_terrain_normals", NormalRectGlobal = "sadk_terrain_normal_rect", NormalOnGlobal = "sadk_terrain_normal_on",
        // whether a pattern's depth map is drawn with parallax (common.gdshaderinc terrain_parallax): with every terrain detail but Faithful
        ParallaxGlobal = "sadk_terrain_parallax",
        FineLevelsGlobal = "sadk_terrain_fine_levels", LevelsGlobal = "sadk_terrain_levels", LevelsOnGlobal = "sadk_terrain_levels_on";

    /// <summary>
    /// A cell triangle edge's subdivision at the fine grid (one vertex per height sample, rendering.md §3.3): the levels
    /// at least this fine keep every height sample, and only they read the baked normal texture.
    /// </summary>
    public const int FineResolution = 4;

    /// <summary>
    /// The baked normal texture's texels per fine-grid step (renderer.md §10.2), on a map small enough
    /// (<see cref="NormalTexelsFor"/>).
    /// </summary>
    public const int NormalTexelsPerStep = 4;

    /// <summary>
    /// The baked normal texture's longest side: a size every desktop GPU takes (the remake's own value).
    /// </summary>
    public const int MaxNormalTextureSize = 8192;

    /// <summary>
    /// The baked normal texture's texels per fine-grid step on a surface: <see cref="NormalTexelsPerStep"/>, fewer where the
    /// texture's longest side would pass <see cref="MaxNormalTextureSize"/>, at least 1. Maps up to 511 × 511 cells keep 4,
    /// 512 × 512 has 3, 768 × 768 2 and 1024 × 1024 1, one texel per vertex step (at 4 its 16386-texel texture passed Godot's
    /// image limit, the bake failed and the levels that read it lit the ground near the camera dark; the maintainer,
    /// 2026-12-12: maximum-size maps).
    /// </summary>
    public static int NormalTexelsFor(TerrainSurface surface)
    {
        var (w, h) = surface.NormalTextureSize(1);
        return Math.Clamp(MaxNormalTextureSize / Math.Max(1, Math.Max(w, h)), 1, NormalTexelsPerStep);
    }

    /// <summary>
    /// Colour every terrain level for looking at the bands (the map view's <c>levels=true</c>); read when a map is shown.
    /// </summary>
    public static bool DebugLevels { get; set; }

    /// <summary>
    /// The point the levels are chosen from instead of the camera's (the map view's <c>lodX</c>, <c>lodZ</c>): pictures of
    /// one spot from one camera at different levels; null for the camera's.
    /// </summary>
    public static System.Numerics.Vector2? DebugSelectionPoint { get; set; }

    MapRenderer? renderer;
    MapData? map;
    Node3D? root;
    TerrainTypes types = new();
    TerrainMaterials? materials;
    // the refined settings' baked normals; null for the faithful look
    TerrainNormals? normals;
    ReflectionMode reflections;
    TerrainDetail detail;
    // the original's ground detail the levels' distances follow (RenderSettings.GroundDetail, its option cGroundDetail)
    float groundDetail = 1;
    TerrainLodMode lod;
    TerrainCacheStage cacheStage;
    int regionBlocks;
    readonly List<string> log = new();

    TerrainMesher? mesher;
    TerrainLodChain? chain;
    // the levels, the batches and the block levels built on the workers (Godot's WorkerThreadPool)
    TerrainRebuilds? rebuilds;
    readonly ITerrainWorkers workers = GodotTerrainWorkers.Shared;
    Pieces[] regions = Array.Empty<Pieces>();
    // per region the blocks finer than the fine grid (the refined settings' near levels), drawn apart from the rest
    Pieces[] near = Array.Empty<Pieces>();
    // the shadow quality level the solid meshes cast by (ShadowCasters.Landscape)
    int shadowLevel = ShadowCasters.MaxLevel;
    // the drawn level and blend of every block for the layers laid on the ground (GroundLevels.Texel, global LevelsGlobal): the
    // levels the texture holds, its texels, and whether the blends changed since (a claim, a height change)
    int[]? levelsUploaded, stitchUploaded;
    float[]? levelTexels;
    ImageTexture? levelTexture;
    bool levelBlendsChanged;
    Counters counters;
    HeightCounters heightCounters;

    public string Name => "terrain";

    /// <summary>
    /// The terrain's node, or null while no map is shown.
    /// </summary>
    public Node3D? Root => root;

    /// <summary>
    /// The pattern records of the shown map, by map pattern id.
    /// </summary>
    public IReadOnlyDictionary<int, TerrainRecord> Records { get; private set; } = new Dictionary<int, TerrainRecord>();

    /// <summary>
    /// How long building the patches and the first meshes took, in milliseconds.
    /// </summary>
    public (long Mesh, long Nodes) Timing { get; private set; }

    /// <summary>
    /// The levels in use (an index into the chain per block), for tests and reports.
    /// </summary>
    public IReadOnlyList<int> ShownLevels => rebuilds?.Shown ?? Array.Empty<int>();

    /// <summary>
    /// The chain of the shown map.
    /// </summary>
    public TerrainLodChain? Chain => chain;

    /// <summary>
    /// The drawn meshes of a region or a block on its own: the solid and the blend part.
    /// </summary>
    sealed class Pieces
    {
        public MeshInstance3D? Solid, Blend;
        public long Signature = -1;
        public int Vertices, Triangles;
        public long Bytes;
    }

    /// <summary>
    /// What the terrain did since the last <see cref="TakeCounters"/>: frames, region and block meshes rebuilt, the
    /// milliseconds that took on the main thread, block levels built ahead on workers, batch regions dropped because their
    /// ground changed while they were built, the block levels the batches took from the cache or built, and the jumps of the
    /// view (<see cref="WorldRenderer.ViewJumped"/>) with the longest time one took to build the new place's levels.
    /// </summary>
    public readonly record struct Counters(int Frames, int Rebuilds, double Milliseconds, int Built, int Dropped, int Reused = 0, int Rebuilt = 0,
        int Jumps = 0, double LongestJumpMilliseconds = 0);

    /// <summary>
    /// What height changes cost since the last <see cref="TakeHeightCounters"/>: the changes, the blocks they made dirty, the
    /// batches that rebuilt them with the worker milliseconds of those batches, the normal patches with their worker and
    /// upload milliseconds and the main thread's milliseconds of taking the changes.
    /// </summary>
    public readonly record struct HeightCounters(int Changes, int Blocks, int Batches, double BatchMilliseconds, int NormalPatches,
        double NormalMilliseconds, double UploadMilliseconds, double MainMilliseconds);

    /// <summary>
    /// The height counters since the last call.
    /// </summary>
    public HeightCounters TakeHeightCounters()
    {
        var c = heightCounters;
        heightCounters = default;
        return c;
    }

    /// <summary>
    /// Whether a rebuild or a normal patch for a height change is still under way.
    /// </summary>
    public bool HeightsPending => rebuilds is { Pending: true } || normals is { Pending: true };

    /// <summary>
    /// The counters since the last call.
    /// </summary>
    public Counters TakeCounters()
    {
        var c = counters;
        counters = default;
        return c;
    }

    public void Show(MapRenderer renderer, MapData map)
    {
        this.renderer = renderer;
        this.map = map;
        reflections = renderer.Settings.Reflections;
        detail = renderer.Settings.TerrainDetail;
        groundDetail = renderer.Settings.GroundDetail;
        lod = renderer.Settings.TerrainLod;
        regionBlocks = Math.Max(1, renderer.Settings.RegionBlocks);
        var rc = renderer.Context;
        types = TerrainTypes.Read(rc.Document(TerrainTypes.Path));
        foreach (var p in types.Problems) Note(p);
        materials = new TerrainMaterials(rc, map, types, reflections, Note);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var g = map.Geometry;
        // the records from every pattern property, in the original's order (CTerrainPatternManager::Init S 006bb3a0); a
        // pattern whose type the table does not know keeps its record and is not drawn, like an id without a record
        var properties = map.Registry.EntriesById(Sadk.Engine.Content.BaseKinds.Pattern)
            .Select(e => (e.Id, (e.Definition as Sadk.Engine.Content.PatternDef)?.GfxName));
        bool Drawable(TerrainPattern p)
        {
            if (types.Get(p.Type) is not null) return true;
            Note($"pattern {p.Name}: type {p.Type} has no entry in {TerrainTypes.Path}: not drawn");
            return false;
        }
        var records = TerrainMesher.BuildRecords(properties, map.Settings.Patterns, Drawable);
        mesher = new TerrainMesher(map.Map, (g.StepX, g.HeightScale, g.StepZ), records, g.Surface);
        // the under-water tint comes from the map's water preset; without a complete one there is none
        var water = map.Water is { IsComplete: true } w ? w : null;
        if (water is null) Note("no complete water preset: the ground under water has no tint");
        mesher.SetWater(water);
        Records = mesher.Records;
        NoteUndrawn();
        chain = TerrainLodChain.For(detail, map.Settings.LandscapeLodDistance, g.StepX, g.StepZ, groundDetail);
        // object placement, picking and the camera stand on the drawn surface; the layers laid on it follow its levels
        g.HeightMode = chain.Mode;
        g.Lod = chain;
        // the blocks' own bands (renderer.md §10.3): with the setting Terrain lod="Shape" from the height their coarser levels
        // lose; under the plots' ground at every refined detail the finest level at every distance (the faithful look: the
        // original's levels)
        bool shape = lod == TerrainLodMode.Shape;
        mesher.Scales = chain.Faithful && !shape ? null : new TerrainLodScales(mesher, chain, shape);
        if (mesher.Scales is { } scales)
            foreach (var area in map.FinestGround.Areas) scales.Keep(mesher.BlocksUnder(area), true);
        map.FinestGround.Changed += FinestGroundChanged;
        rebuilds = new TerrainRebuilds(mesher, chain, regionBlocks, workers, MakeMeshes);
        // the built levels kept for the next rebuilds (the setting <Terrain cache>, renderer.md §10.4)
        cacheStage = renderer.Settings.TerrainCache;
        rebuilds.CacheBudget = TerrainRebuilds.BudgetOf(cacheStage);
        shadowLevel = renderer.Settings.ShadowQuality;
        regions = new Pieces[rebuilds.RegionsX * rebuilds.RegionsY];
        near = new Pieces[regions.Length];
        for (int i = 0; i < regions.Length; i++) { regions[i] = new Pieces(); near[i] = new Pieces(); }
        long tMesh = sw.ElapsedMilliseconds;
        root = new Node3D { Name = "Terrain" };
        renderer.AddChild(root);
        RequestMirror();
        RenderGlobals.Set(MorphGlobal, !chain.Faithful);
        RenderGlobals.Set(ParallaxGlobal, !chain.Faithful);
        // the levels that keep every height sample (renderer.md §10.2): the baked normals light only them; a coarser level
        // is lit by its own vertices' normals interpolated, as the original lights each level with the stored normals of
        // the height samples it keeps (rendering.md §3.3, TerrainDrawBatch::AddPatch S 006bd940)
        RenderGlobals.Set(FineLevelsGlobal, chain.Resolutions.TakeWhile(n => n >= FineResolution).Count());
        RenderGlobals.Set(DebugGlobal, DebugLevels);
        // the refined settings' light reads the smooth surface's normals, baked on a worker
        RenderGlobals.Set(NormalOnGlobal, false);
        if (!chain.Faithful) normals = new TerrainNormals(g.Surface, workers);
        // every drawn pattern's materials, here on the main thread: the meshes are made on workers
        materials.Add(Records, mesher.UsedPatterns);
        // the levels follow the camera, which the caller places after showing the map: the first frame builds every block
        // at its level before the first picture (the renderer runs a frame before it draws), not on the workers
        firstUpdate = true;
        Timing = (tMesh, 0);
    }

    bool firstUpdate;

    public void Clear()
    {
        if (map is not null) map.FinestGround.Changed -= FinestGroundChanged;
        renderer?.Mirror.Remove(this);
        if (root is not null)
        {
            root.GetParent()?.RemoveChild(root);
            root.QueueFree();
        }
        root = null;
        MirrorBlocks = 0;
        rebuilds?.Close();
        rebuilds = null;
        materials = null;
        normals?.Clear();
        normals = null;
        RenderGlobals.Set(NormalOnGlobal, false);
        RenderGlobals.Set(LevelsOnGlobal, false);
        levelTexture?.Dispose();
        levelTexture = null;
        levelsUploaded = null;
        stitchUploaded = null;
        levelTexels = null;
        regions = Array.Empty<Pieces>();
        near = Array.Empty<Pieces>();
        Records = new Dictionary<int, TerrainRecord>();
        mesher = null;
        chain = null;
        log.Clear();
        map = null;
    }

    public void Frame(double delta)
    {
        if (renderer is null || mesher is null) return;
        if (firstUpdate)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Update(sync: true);
            firstUpdate = false;
            Timing = (Timing.Mesh, sw.ElapsedMilliseconds);
            var st = State();
            GD.Print($"terrain: first picture built in {Timing.Nodes} ms ({detail}: {st.Vertices / 1000}k vertices, {st.Triangles / 1000}k triangles)");
            return;
        }
        Update(sync: false);
    }

    /// <summary>
    /// Chooses the levels from the camera and keeps the drawn meshes in step (<see cref="TerrainRebuilds"/>): what changed is
    /// rebuilt on the workers as one batch and put in place in one frame, so neighbouring blocks never show different states;
    /// a batch region whose ground changed while it was built is not shown but built again; the dense levels are built
    /// ahead of need.
    /// </summary>
    void Update(bool sync)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        counters = counters with { Frames = counters.Frames + 1 };
        var cam = renderer!.Camera.IsInsideTree() ? renderer.Camera.GlobalPosition : renderer.Camera.Position;
        var eye = DebugSelectionPoint ?? TerrainLodChain.SelectionPoint(ToNumerics(cam), ToNumerics(renderer.Focus));
        RenderGlobals.Set(EyeGlobal, new Vector2(eye.X, eye.Y));
        if (normals?.Frame() is { } patched)
            heightCounters = heightCounters with
            {
                NormalPatches = heightCounters.NormalPatches + 1,
                NormalMilliseconds = heightCounters.NormalMilliseconds + patched.Work,
                UploadMilliseconds = heightCounters.UploadMilliseconds + patched.Upload,
            };
        // a jump of the view (the minimap, a good button, a message, the home key): the levels of the new place are built
        // before the frame is drawn, as the first picture's are, so no old coarse mesh shows and then swaps in under the geomorph
        bool jumped = !sync && renderer.ViewJumped;
        long stepStart = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (var b in rebuilds!.Step(eye, sync || jumped)) Apply(b);
        UploadLevels();
        if (jumped)
            counters = counters with
            {
                Jumps = counters.Jumps + 1,
                LongestJumpMilliseconds = Math.Max(counters.LongestJumpMilliseconds, System.Diagnostics.Stopwatch.GetElapsedTime(stepStart).TotalMilliseconds),
            };
        if (rebuilds.Failure is { } failure && !failureReported)
        {
            failureReported = true;
            GD.PrintErr($"terrain: building a level ahead failed: {failure}");
        }
        var rc = rebuilds.TakeCounters();
        counters = counters with
        {
            Built = counters.Built + rc.Built, Dropped = counters.Dropped + rc.Dropped, Reused = counters.Reused + rc.Reused,
            Rebuilt = counters.Rebuilt + rc.Rebuilt,
        };
        if (rc.GroundBatches > 0)
            heightCounters = heightCounters with { Batches = heightCounters.Batches + rc.GroundBatches, BatchMilliseconds = heightCounters.BatchMilliseconds + rc.GroundMilliseconds };
        counters = counters with { Milliseconds = counters.Milliseconds + sw.Elapsed.TotalMilliseconds };
    }

    bool failureReported;

    /// <summary>
    /// The texture of the blocks' drawn levels (<see cref="GroundLevels.Texel"/>, global <see cref="LevelsGlobal"/>, one RGBA
    /// float texel per block in rows), filled again in the frame a batch changes a block's level, so the layers laid on the
    /// ground (the streets) move with the meshes put in place in that frame, and after the blends changed.
    /// </summary>
    void UploadLevels()
    {
        if (rebuilds is null || mesher is null || chain is null) return;
        var shown = rebuilds.Shown;
        var stitch = rebuilds.ShownStitch;
        bool changed = levelBlendsChanged || levelsUploaded is null;
        if (!changed)
            for (int b = 0; b < shown.Count; b++)
                if (shown[b] != levelsUploaded![b] || stitch[b] != stitchUploaded![b]) { changed = true; break; }
        if (!changed) return;
        levelBlendsChanged = false;
        levelsUploaded ??= new int[shown.Count];
        stitchUploaded ??= new int[shown.Count];
        var texels = levelTexels ??= new float[4 * shown.Count];
        for (int b = 0; b < shown.Count; b++)
        {
            levelsUploaded[b] = shown[b];
            stitchUploaded[b] = stitch[b];
            // a block not drawn yet (before the first batch) holds the last level
            var t = GroundLevels.Texel(chain, mesher.Scales, b, shown[b] < 0 ? chain.Count - 1 : shown[b], stitch[b]);
            texels[4 * b] = t.X; texels[4 * b + 1] = t.Y; texels[4 * b + 2] = t.Z; texels[4 * b + 3] = t.W;
        }
        var image = Image.CreateFromData(mesher.Grid.Columns, mesher.Grid.Rows, false, Image.Format.Rgbaf,
            MemoryMarshal.AsBytes(texels.AsSpan()).ToArray());
        if (levelTexture is null)
        {
            levelTexture = ImageTexture.CreateFromImage(image);
            RenderGlobals.Set(LevelsGlobal, levelTexture);
            RenderGlobals.Set(LevelsOnGlobal, true);
        }
        else levelTexture.Update(image);
    }

    /// <summary>
    /// A plot's claim changed (<see cref="FinestGround"/>): the blocks under the new box keep the finest level, those under the
    /// old one let it go, and the blocks that blend differently now are rebuilt with the next batch.
    /// </summary>
    void FinestGroundChanged(FinestGround.Area? before, FinestGround.Area? now)
    {
        if (mesher?.Scales is not { } scales || rebuilds is null) return;
        var touched = new HashSet<int>();
        if (now is { } n) touched.UnionWith(scales.Keep(mesher.BlocksUnder(n), true));
        if (before is { } b) touched.UnionWith(scales.Keep(mesher.BlocksUnder(b), false));
        if (touched.Count == 0) return;
        rebuilds.Changed(touched);
        levelBlendsChanged = true;
    }

    /// <summary>
    /// The baked normal texture's size in bytes with its mipmaps, 0 without one.
    /// </summary>
    public long NormalTextureBytes => normals?.TextureBytes ?? 0;

    /// <summary>
    /// Puts a finished batch in place on the main thread: every mesh it made at once (the workers made the Godot meshes;
    /// the regions dropped as stale keep theirs).
    /// </summary>
    void Apply(TerrainRebuilds.Batch b)
    {
        // the meshes of the regions dropped as stale are freed now rather than when the collector finds them
        foreach (var job in b.Jobs)
            if (job.Dropped && job.Output is Made dropped)
            {
                dropped.Solid?.Dispose();
                dropped.Blend?.Dispose();
            }
        if (b.Failed is { } e)
        {
            GD.PrintErr($"terrain: rebuilding failed: {e}");
            return;
        }
        if (root is null) return;
        int jobs = 0;
        foreach (var job in b.Applied)
        {
            var p = job.Near ? near[job.Region] : regions[job.Region];
            var made = (Made)job.Output!;
            p.Vertices = made.Vertices;
            p.Triangles = made.Triangles;
            p.Bytes = made.Bytes;
            string name = $"{(job.Near ? "Near" : "Region")}{job.Region}";
            p.Solid = Swap(p.Solid, made.Solid, $"Solid{name}", true);
            p.Blend = Swap(p.Blend, made.Blend, $"Blend{name}", false);
            jobs++;
        }
        if (b.Dirty.Count > 0)
            GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"terrain: heights changed: {jobs} region meshes rebuilt in {b.WorkMilliseconds:0.0} ms on workers, in place {b.Milliseconds:0.0} ms after planning ({detail})"));
        counters = counters with { Rebuilds = counters.Rebuilds + jobs };
    }

    /// <summary>
    /// The stitch bits of every block from the levels drawn (see <see cref="TerrainLodSelector"/>): of two neighbours with
    /// different levels the finer stitches; the faithful look only at levels 0 and 1, as the original.
    /// </summary>
    public static void StitchMasks(TerrainBlockGrid grid, TerrainLodChain chain, IReadOnlyList<int> levels, int[] masks)
    {
        for (int b = 0; b < grid.Count; b++)
        {
            int mask = 0;
            for (int s = 0; s < 4; s++)
            {
                int n = grid.Neighbour(b, s);
                if (n < 0 || levels[b] >= levels[n]) continue;
                if (chain.Faithful && levels[b] > 1) continue;
                mask |= 1 << s;
            }
            masks[b] = mask;
        }
    }

    // ── Height changes ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Heights changed (renderer.md §10.1, §10.2): the blocks whose geometry reads the changed surface are rebuilt with the
    /// next batch, the baked normals are patched over the changed texels. The original updates its mesh positions, normals,
    /// height texels and block bounds in place (slot 0 of <c>NMap::CallbackReceiver</c>, S 0067ef80, S 006882e0). Patterns
    /// changed (a sown field, <c>MapModifier::SetCellPattern</c> S 00674360, slot 1): the blocks holding the changed cells get
    /// their pattern patches anew (<see cref="TerrainMesher.PatternsChanged"/>) and are rebuilt the same way; a pattern new to
    /// the map gets its materials.
    /// </summary>
    /// <summary>
    /// The shown map's water preset changed (<see cref="MapData.Water"/>, the map editor's Edit, Water shader): the under-water
    /// tint takes the new preset's shallow and deep colours (<see cref="TerrainMesher.SetWater"/>; none without a complete one),
    /// every block built again.
    /// </summary>
    public void SetWater(WaterPreset? water)
    {
        if (mesher is null || rebuilds is null) return;
        mesher.SetWater(water is { IsComplete: true } ? water : null);
        rebuilds.Changed(mesher.BlocksTouching(int.MinValue, int.MinValue, int.MaxValue, int.MaxValue));
    }

    public void MapChanged(IReadOnlyList<MapChange> changes)
    {
        if (mesher is null || chain is null || rebuilds is null) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int changed = 0, blocks = 0, patterns = 0;
        foreach (var c in changes)
        {
            if (c.Layer == Sadk.Engine.Simulation.MapLayer.Patterns)
            {
                patterns++;
                blocks += rebuilds.Changed(mesher.PatternsChanged(c.Rect.X0, c.Rect.Y0, c.Rect.X1, c.Rect.Y1));
                continue;
            }
            if (c.Layer != Sadk.Engine.Simulation.MapLayer.Heights) continue;
            changed++;
            var touched = mesher.BlocksTouching(c.Rect.X0, c.Rect.Y0, c.Rect.X1, c.Rect.Y1).ToList();
            // with Terrain lod="Shape" the blocks whose bands changed with the ground, and their neighbours, blend anew
            if (mesher.Scales is { } scales)
            {
                touched = touched.Union(scales.Update(touched)).ToList();
                levelBlendsChanged = true;
            }
            blocks += rebuilds.Changed(touched);
            normals?.Changed(c.Rect.X0, c.Rect.Y0, c.Rect.X1, c.Rect.Y1);
        }
        if (patterns > 0)
        {
            // a pattern new to the map: its materials (here, on the main thread), its place among the blend layers, and the
            // mirror when it reads it; its record is the one it has had from the start
            Records = mesher.Records;
            bool added = materials?.Add(Records, mesher.UsedPatterns) == true;
            NoteUndrawn();
            if (added) RequestMirror();
        }
        if (changed + patterns == 0) return;
        GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"terrain: {changed} height and {patterns} pattern changes, {blocks} blocks to rebuild, taken in {sw.Elapsed.TotalMilliseconds:0.00} ms"));
        heightCounters = heightCounters with
        {
            Changes = heightCounters.Changes + changed, Blocks = heightCounters.Blocks + blocks,
            MainMilliseconds = heightCounters.MainMilliseconds + sw.Elapsed.TotalMilliseconds,
        };
    }

    // ── Meshes ──────────────────────────────────────────────────────────────────────────────────────────────────

    // a region's new mesh in place of its old one, the old one freed at once (OwnedMeshes: left to the collector, the replaced
    // meshes of every rebuild piled up while the camera moved)
    MeshInstance3D? Swap(MeshInstance3D? node, ArrayMesh? mesh, string name, bool shadows)
    {
        if (mesh is null)
        {
            if (node is not null) OwnedMeshes.Free(node);
            return null;
        }
        if (node is null)
        {
            node = new MeshInstance3D
            {
                Name = name, Layers = RenderLayers.Terrain | RenderLayers.Overview,
                // the solid terrain casts while the shadow mask has the landscape's bit (CMapRenderer::RenderWithExternalEffect
                // S 006884a0, CLandscape::RenderWithExternalEffect)
                CastShadow = shadows ? ShadowCasters.CastSetting(shadowLevel, ShadowCasters.Landscape) : GeometryInstance3D.ShadowCastingSetting.Off,
            };
            root!.AddChild(node);
        }
        OwnedMeshes.Replace(node, mesh);
        return node;
    }

    /// <summary>
    /// A job's Godot meshes, made on the worker that merged its surfaces.
    /// </summary>
    sealed record Made(ArrayMesh? Solid, ArrayMesh? Blend, int Vertices, int Triangles, long Bytes);

    // on a worker (TerrainRebuilds' finish): the solid and the blend mesh of a job's surfaces
    Made MakeMeshes(TerrainRebuilds.Job job, IReadOnlyList<TerrainMeshSurface> surfaces)
    {
        var mats = materials?.ForWorkers ?? new Dictionary<int, (ShaderMaterial, ShaderMaterial?)>();
        var (solid, sb) = MakeMesh(surfaces, blend: false, mats);
        var (blend, bb) = MakeMesh(surfaces, blend: true, mats);
        return new Made(solid, blend, surfaces.Sum(x => x.Positions.Length), surfaces.Sum(x => x.Indices.Length / 3), sb + bb);
    }

    static (ArrayMesh?, long) MakeMesh(IReadOnlyList<TerrainMeshSurface> surfaces, bool blend,
        IReadOnlyDictionary<int, (ShaderMaterial Solid, ShaderMaterial? Blend)> materials)
    {
        ArrayMesh? mesh = null;
        long bytes = 0;
        var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = -min;
        foreach (var s in surfaces)
        {
            if (s.Blend != blend || s.Indices.Length == 0) continue;
            // the materials are made on the main thread, when the map is shown or a pattern is new; this runs on a worker
            if (!materials.TryGetValue(s.MapPatternId, out var mats)) continue;
            Material? material = blend ? mats.Blend : mats.Solid;
            if (material is null) continue;
            using var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            // System.Numerics and Godot vectors are both sequential floats
            arrays[(int)Mesh.ArrayType.Vertex] = MemoryMarshal.Cast<System.Numerics.Vector3, Vector3>(s.Positions).ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = MemoryMarshal.Cast<System.Numerics.Vector3, Vector3>(s.Normals).ToArray();
            arrays[(int)Mesh.ArrayType.Tangent] = s.Tangents;
            arrays[(int)Mesh.ArrayType.Color] = MemoryMarshal.Cast<System.Numerics.Vector4, Color>(s.Colors).ToArray();
            if (s.Uv2.Length > 0) arrays[(int)Mesh.ArrayType.TexUV2] = MemoryMarshal.Cast<System.Numerics.Vector2, Vector2>(s.Uv2).ToArray();
            var flags = (Mesh.ArrayFormat)0;
            if (s.Morph.Length > 0)
            {
                arrays[(int)Mesh.ArrayType.Custom0] = MemoryMarshal.Cast<System.Numerics.Vector4, float>(s.Morph).ToArray();
                arrays[(int)Mesh.ArrayType.Custom1] = MemoryMarshal.Cast<System.Numerics.Vector4, float>(s.MorphNormal).ToArray();
                flags |= (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift)
                         | (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom1Shift);
            }
            // the vertex's level: the refined levels' baked-normal weight (common.gdshaderinc) and the level colours
            if (s.Morph.Length > 0 || DebugLevels) arrays[(int)Mesh.ArrayType.TexUV] = LevelUv(s);
            arrays[(int)Mesh.ArrayType.Index] = s.Indices;
            mesh ??= new ArrayMesh();
            MeshSurfaces.Add(mesh, Mesh.PrimitiveType.Triangles, arrays, flags);
            int si = mesh.GetSurfaceCount() - 1;
            mesh.SurfaceSetMaterial(si, material);
            var format = (RenderingServer.ArrayFormat)(long)mesh.SurfaceGetFormat(si);
            int n = s.Positions.Length;
            bytes += (long)n * (RenderingServer.MeshSurfaceGetFormatVertexStride(format, n)
                                + RenderingServer.MeshSurfaceGetFormatNormalTangentStride(format, n)
                                + RenderingServer.MeshSurfaceGetFormatAttributeStride(format, n))
                     + (long)s.Indices.Length * RenderingServer.MeshSurfaceGetFormatIndexStride(format, n);
            min = min.Min(ToGodot(s.Bounds.Min));
            max = max.Max(ToGodot(s.Bounds.Max));
        }
        // the vertex shader moves vertices only toward positions inside these bounds
        if (mesh is not null) mesh.CustomAabb = new Aabb(min, max - min);
        return (mesh, bytes);
    }

    // the vertex's level (UV.x)
    static Vector2[] LevelUv(TerrainMeshSurface s)
    {
        var uv = new Vector2[s.Positions.Length];
        for (int i = 0; i < uv.Length; i++) uv[i] = new Vector2(s.Levels[i], 0);
        return uv;
    }

    static System.Numerics.Vector3 ToNumerics(Vector3 v) => new(v.X, v.Y, v.Z);
    static Vector3 ToGodot(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

    // ── Settings, report, mirror ────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A new reflection mode swaps the shaders of the patterns whose types have variants for it (types.xml); a new
    /// terrain detail, ground detail or region size builds the terrain again; a new shadow quality level decides whether the
    /// solid meshes cast shadows; a new cache stage changes the budget of the kept levels at once.
    /// </summary>
    public void ApplySettings()
    {
        if (renderer is null || root is null || map is null) return;
        if (renderer.Settings.TerrainDetail != detail || renderer.Settings.TerrainLod != lod || renderer.Settings.GroundDetail != groundDetail
            || Math.Max(1, renderer.Settings.RegionBlocks) != regionBlocks)
        {
            var (r, m) = (renderer, map);
            Clear();
            Show(r, m);
            Frame(0);
            return;
        }
        if (renderer.Settings.TerrainCache != cacheStage && rebuilds is not null)
        {
            cacheStage = renderer.Settings.TerrainCache;
            rebuilds.CacheBudget = TerrainRebuilds.BudgetOf(cacheStage);
        }
        // the terrain is drawn into the shadow map only when the shadow quality level's mask holds its bit (0x1, from level
        // 5: Scene::ApplyShadowQuality S 0067f420, CMapRenderer::RenderWithExternalEffect S 006884a0)
        if (renderer.Settings.ShadowQuality != shadowLevel)
        {
            shadowLevel = renderer.Settings.ShadowQuality;
            var cast = ShadowCasters.CastSetting(shadowLevel, ShadowCasters.Landscape);
            foreach (var p in regions.Concat(near))
                if (p.Solid is { } solid) solid.CastShadow = cast;
        }
        reflections = renderer.Settings.Reflections;
        materials?.SetReflections(reflections);
    }

    /// <summary>
    /// The terrain's state for a report: blocks per level, what is drawn, the vertex buffers' size, the built levels kept on
    /// the CPU (all of them, their vertices and bytes, <see cref="TerrainBlockMesh.Bytes"/>), and of those the original's levels
    /// the cache stage keeps with their bytes.
    /// </summary>
    public (int[] BlocksPerLevel, int Vertices, int Triangles, long GpuBytes, int Cached, long CpuVertices, long CpuBytes, int Building,
        TerrainCacheStage Stage, int KeptLevels, long KeptBytes) State()
    {
        var per = new int[chain?.Count ?? 0];
        foreach (int l in ShownLevels) if (l >= 0) per[l]++;
        var all = regions.Concat(near).ToList();
        long cpu = 0, cpuBytes = 0;
        var cached = rebuilds?.Cached ?? Array.Empty<TerrainBlockMesh>();
        foreach (var m in cached)
        {
            cpu += m.VertexCount;
            cpuBytes += m.Bytes;
        }
        return (per, all.Sum(p => p.Vertices), all.Sum(p => p.Triangles), all.Sum(p => p.Bytes), cached.Count, cpu, cpuBytes, rebuilds?.Building ?? 0,
            cacheStage, rebuilds?.KeptLevels ?? 0, rebuilds?.KeptBytes ?? 0);
    }

    public void Report(List<string> lines)
    {
        if (root is null || chain is null) return;
        var usedRecords = mesher!.UsedPatterns.Select(id => Records[id]).ToList();
        int drawn = usedRecords.Count(r => r.Pattern is not null);
        var byType = usedRecords.Where(r => r.Pattern is not null).GroupBy(r => r.Pattern!.Type).OrderBy(t => t.Key)
            .Select(t => $"{types.Get(t.Key)?.Name ?? $"type {t.Key}"} ×{t.Count()}");
        var st = State();
        var c = System.Globalization.CultureInfo.InvariantCulture;
        string bands = string.Join(", ", chain.Resolutions.Select((n, i) =>
            string.Create(c, $"{n}×{(chain.BandEnds[i] >= TerrainLodChain.Never ? "" : $" to {chain.BandEnds[i]:0}")}: {st.BlocksPerLevel[i]}")));
        lines.Add($"terrain: {drawn} of the map's {usedRecords.Count} patterns drawn, {Records.Values.Count(r => r.Order >= 0)} records ({string.Join(", ", byType)}); detail {detail}, levels by {lod}, cache {st.Stage} ({st.KeptLevels} levels, {string.Create(c, $"{st.KeptBytes / 1048576.0:0.0}")} MB), "
                  + $"{mesher!.Grid.Count} blocks by level ({bands}); {st.Vertices / 1000}k vertices, {st.Triangles / 1000}k triangles, "
                  + string.Create(c, $"vertex buffers {st.GpuBytes / 1048576.0:0.0} MB, normal texture {NormalTextureBytes / 1048576.0:0.0} MB; built {Timing.Mesh} + {Timing.Nodes} ms")
                  + (MirrorBlocks > 0 ? $"; mirror asked for over {MirrorBlocks} blocks" : ""));
        lines.AddRange(log);
    }

    // the map's pattern ids that draw nothing: no record (S 006bb3a0 made none for them) or a pattern refused above
    void NoteUndrawn()
    {
        foreach (int id in mesher!.UsedPatterns)
            if (Records.TryGetValue(id, out var r) && r.Pattern is null && r.Order < 0)
                Note($"pattern {(uint)id:x8} ({map!.PatternDefOf(id)?.GfxName ?? "not in the registry"}) has no pattern record: not drawn");
    }

    /// <summary>
    /// Asks for the mirror picture over the blocks that hold a pattern whose type reads it.
    /// </summary>
    void RequestMirror()
    {
        var mirroring = Records.Values.Where(r => r.Pattern is { } p && types.Get(p.Type) is { Mirror: true })
                                      .Select(r => r.MapPatternId).ToHashSet();
        if (mirroring.Count == 0) return;
        var boxes = map!.Blocks.Where(b => b.PatternIds.Overlaps(mirroring)).Select(b => b.Bounds).ToList();
        renderer!.Mirror.Set(this, boxes);
        MirrorBlocks = boxes.Count;
    }

    /// <summary>
    /// How many terrain blocks hold a pattern whose material reads the mirror picture.
    /// </summary>
    public int MirrorBlocks { get; private set; }

    void Note(string line)
    {
        if (!log.Contains(line)) log.Add(line);
    }
}

using System.Runtime.InteropServices;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Settings;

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
/// <c>Terrain lod="Shape"</c> each block's bands reach as far as its shape needs (<see cref="TerrainLodScales"/>). The meshes
/// laid on the finest level (the ground decals) follow the drawn surface through the blocks' drawn levels, a texture updated
/// in the frame a batch is put in place, and the chain's blend distances (<see cref="TerrainFollow"/>).
/// </para>
/// <para>
/// All of it runs on Godot's <c>WorkerThreadPool</c> at low priority (<see cref="TerrainRebuilds"/>,
/// <see cref="GodotTerrainWorkers"/>): the main thread only plans a batch and puts the finished meshes in place; the
/// Godot meshes are made on the workers from a copy of the materials the main thread keeps.
/// </para>
/// <para>
/// Every material gets the pattern's values as uniforms (<c>diffuse_tex</c>, <c>normal_tex</c>, <c>has_normal</c>,
/// <c>tex_scale</c>, <c>nrm_scale</c>, <c>spec</c>, and <c>mask_tex</c> on the blend pass); a type's entry adds the
/// environment cube map or asks for the mirror picture over the blocks holding its patterns.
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
        FineLevelsGlobal = "sadk_terrain_fine_levels";

    /// <summary>
    /// The globals the meshes laid on the terrain read to follow its drawn surface (<see cref="TerrainFollow"/>,
    /// <c>shaders/terrain/follow.gdshaderinc</c>): per block the level it is drawn at (an R8 texture, a texel per block) and
    /// one over its blend scale per blending level (RGBA float; all 1 but with <c>Terrain lod="Shape"</c>,
    /// <see cref="TerrainLodScales.Scale"/>); per blending level where its blend starts and ends (the chain's distances; four
    /// at most) and how far a point of its triangles lies from their corners (<see cref="TerrainFollow.Reach"/>); and how many
    /// levels blend.
    /// </summary>
    public const string LevelsGlobal = "sadk_terrain_levels", BlendScalesGlobal = "sadk_terrain_blend_scales",
        MorphStartGlobal = "sadk_terrain_morph_start", MorphEndGlobal = "sadk_terrain_morph_end",
        FollowReachGlobal = "sadk_terrain_follow_reach", FollowLevelsGlobal = "sadk_terrain_follow_levels";

    /// <summary>
    /// A cell triangle edge's subdivision at the fine grid (one vertex per height sample, rendering.md §3.3): the levels
    /// at least this fine keep every height sample, and only they read the baked normal texture.
    /// </summary>
    public const int FineResolution = 4;

    /// <summary>
    /// The baked normal texture's texels per fine-grid step (renderer.md §10.2).
    /// </summary>
    public const int NormalTexelsPerStep = 4;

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
    readonly Dictionary<int, (ShaderMaterial Solid, ShaderMaterial? Blend)> materials = new();
    // every material with its type and pass, so a change of the reflection mode swaps their shaders at once
    readonly List<(ShaderMaterial Material, TerrainType Type, string Pass)> shaded = new();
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
    readonly GodotTerrainWorkers workers = new();
    Pieces[] regions = Array.Empty<Pieces>();
    // per region the blocks finer than the fine grid (the refined settings' near levels), drawn apart from the rest
    Pieces[] near = Array.Empty<Pieces>();
    // the shadow quality level the solid meshes cast by (ShadowCasters.Landscape)
    int shadowLevel = ShadowCasters.MaxLevel;
    // the materials by map pattern id as the workers read them: replaced whole on the main thread when one is added
    volatile Dictionary<int, (ShaderMaterial Solid, ShaderMaterial? Blend)> workerMaterials = new();
    int generation;
    Counters counters;
    // height changes so far (a normal patch that ran during one is not uploaded: the next patch covers it)
    int heightChanges;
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
    public bool HeightsPending => rebuilds is { Pending: true } || normalPatch is not null || pendingNormals is not null;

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
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var g = map.Geometry;
        // the records from every pattern property, in the original's order (CTerrainPatternManager::Init S 006bb3a0); a
        // pattern whose type the table does not know keeps its record and is not drawn, like an id without a record
        var properties = map.Registry.EntriesByOriginalId(Sadk.Engine.Content.BaseKinds.Pattern)
            .Where(e => e.OriginalId is not null)
            .Select(e => (e.OriginalId!.Value, (e.Definition as Sadk.Engine.Content.PatternDef)?.GfxName));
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
        // object placement, picking and the camera stand on the drawn surface
        g.HeightMode = chain.Mode;
        // the setting Terrain lod="Shape": every block's bands from the height its coarser levels lose (renderer.md §10.3)
        mesher.Scales = lod == TerrainLodMode.Shape ? new TerrainLodScales(mesher, chain) : null;
        rebuilds = new TerrainRebuilds(mesher, chain, regionBlocks, workers, MakeMeshes);
        // the built levels kept for the next rebuilds (the setting <Terrain cache>, renderer.md §10.4)
        cacheStage = renderer.Settings.TerrainCache;
        rebuilds.CacheBudget = TerrainRebuilds.BudgetOf(cacheStage);
        heightChanges = 0;
        shadowLevel = renderer.Settings.ShadowQuality;
        regions = new Pieces[rebuilds.RegionsX * rebuilds.RegionsY];
        near = new Pieces[regions.Length];
        for (int i = 0; i < regions.Length; i++) { regions[i] = new Pieces(); near[i] = new Pieces(); }
        long tMesh = sw.ElapsedMilliseconds;
        root = new Node3D { Name = "Terrain" };
        renderer.AddChild(root);
        RequestMirror();
        RenderGlobals.Set(MorphGlobal, !chain.Faithful);
        SetFollowGlobals(chain, mesher.Grid, g.StepX);
        // the levels that keep every height sample (renderer.md §10.2): the baked normals light only them; a coarser level
        // is lit by its own vertices' normals interpolated, as the original lights each level with the stored normals of
        // the height samples it keeps (rendering.md §3.3, TerrainDrawBatch::AddPatch S 006bd940)
        RenderGlobals.Set(FineLevelsGlobal, chain.Resolutions.TakeWhile(n => n >= FineResolution).Count());
        RenderGlobals.Set(DebugGlobal, DebugLevels);
        // the refined settings' light reads the smooth surface's normals, baked on a worker
        RenderGlobals.Set(NormalOnGlobal, false);
        if (!chain.Faithful)
        {
            // the texture's image and mipmaps are made on the worker too: the main thread only uploads it
            var (surface, gen) = (g.Surface, generation);
            normalBake = Task.Run(() =>
            {
                var (w, h, texels) = surface.BakeNormals(NormalTexelsPerStep);
                var image = Image.CreateFromData(w, h, false, Image.Format.Rg8, texels);
                image.GenerateMipmaps();
                return (gen, texels, image);
            });
        }
        // every drawn pattern's materials, here on the main thread: the meshes are made on workers
        foreach (int id in mesher.UsedPatterns) if (Records[id].Pattern is not null) MaterialsFor(id);
        OrderBlendLayers();
        workerMaterials = new(materials);
        // the levels follow the camera, which the caller places after showing the map: the first frame builds every block
        // at its level before the first picture (the renderer runs a frame before it draws), not on the workers
        firstUpdate = true;
        Timing = (tMesh, 0);
    }

    bool firstUpdate;

    public void Clear()
    {
        generation++;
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
        materials.Clear();
        workerMaterials = new();
        shaded.Clear();
        normalBake = null;
        normalTexture = null;
        normalTexels = null;
        levelTexels = null;
        levelImage = null;
        levelTexture = null;
        scaleImage = null;
        scaleTexture = null;
        normalPatch = null;
        pendingNormals = null;
        RenderGlobals.Set(NormalOnGlobal, false);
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
        PlaceNormals();
        PatchNormals();
        // a jump of the view (the minimap, a good button, a message, the home key): the levels of the new place are built
        // before the frame is drawn, as the first picture's are, so no old coarse mesh shows and then swaps in under the geomorph
        bool jumped = !sync && renderer.ViewJumped;
        long stepStart = System.Diagnostics.Stopwatch.GetTimestamp();
        bool applied = false;
        foreach (var b in rebuilds!.Step(eye, sync || jumped))
        {
            Apply(b);
            applied = true;
        }
        if (applied) UploadLevels();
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

    // the drawn level of every block for the meshes that follow the terrain (LevelsGlobal): one byte per block, in rows; and
    // one over each block's blend scales (BlendScalesGlobal)
    byte[]? levelTexels;
    Image? levelImage;
    ImageTexture? levelTexture;
    Image? scaleImage;
    ImageTexture? scaleTexture;

    /// <summary>
    /// The chain's blend distances and the textures for the meshes that follow the drawn terrain
    /// (<see cref="TerrainFollow"/>): set when the terrain is shown; the level texture filled as batches are put in place,
    /// the scale texture when the blend scales change.
    /// </summary>
    void SetFollowGlobals(TerrainLodChain c, TerrainBlockGrid grid, float stepX)
    {
        var start = new float[TerrainFollow.MaxLevels];
        var end = new float[TerrainFollow.MaxLevels];
        var reach = new float[TerrainFollow.MaxLevels];
        for (int l = 0; l < TerrainFollow.MaxLevels; l++)
        {
            (start[l], end[l]) = l < c.Count ? c.Morph[l] : (TerrainLodChain.Never, TerrainLodChain.Never);
            reach[l] = l < c.Count ? TerrainFollow.Reach(c, stepX, l) : 0;
        }
        RenderGlobals.Set(MorphStartGlobal, new Vector4(start[0], start[1], start[2], start[3]));
        RenderGlobals.Set(MorphEndGlobal, new Vector4(end[0], end[1], end[2], end[3]));
        RenderGlobals.Set(FollowReachGlobal, new Vector4(reach[0], reach[1], reach[2], reach[3]));
        RenderGlobals.Set(FollowLevelsGlobal, Math.Min(c.Count - 1, TerrainFollow.MaxLevels));
        levelTexels = new byte[grid.Count];
        levelImage = Image.CreateFromData(grid.Columns, grid.Rows, false, Image.Format.R8, levelTexels);
        levelTexture = ImageTexture.CreateFromImage(levelImage);
        RenderGlobals.Set(LevelsGlobal, levelTexture);
        scaleImage = Image.CreateFromData(grid.Columns, grid.Rows, false, Image.Format.Rgbaf, ScaleTexels(grid.Count));
        scaleTexture = ImageTexture.CreateFromImage(scaleImage);
        RenderGlobals.Set(BlendScalesGlobal, scaleTexture);
    }

    // per block and blending level one over its blend scale (1: the chain's distances), as floats
    byte[] ScaleTexels(int blocks)
    {
        var texels = new float[blocks * 4];
        Array.Fill(texels, 1f);
        if (mesher?.Scales is { } scales && chain is not null)
            for (int b = 0; b < blocks; b++)
                for (int l = 0; l < Math.Min(chain.Count, TerrainFollow.MaxLevels); l++)
                    texels[4 * b + l] = 1 / scales.Scale(b, l);
        return MemoryMarshal.AsBytes(texels.AsSpan()).ToArray();
    }

    /// <summary>
    /// The blend scales changed (<c>Terrain lod="Shape"</c>, ground changed): the scale texture anew.
    /// </summary>
    void UploadScales()
    {
        if (scaleImage is null || scaleTexture is null || mesher is null) return;
        scaleImage.SetData(scaleImage.GetWidth(), scaleImage.GetHeight(), false, Image.Format.Rgbaf, ScaleTexels(mesher.Grid.Count));
        scaleTexture.Update(scaleImage);
    }

    /// <summary>
    /// The blocks' drawn levels into the level texture, in the frame their meshes are put in place.
    /// </summary>
    void UploadLevels()
    {
        if (rebuilds is null || levelTexels is null || levelImage is null || levelTexture is null) return;
        var shown = rebuilds.Shown;
        for (int b = 0; b < levelTexels.Length; b++) levelTexels[b] = (byte)Math.Max(0, shown[b]);
        levelImage.SetData(levelImage.GetWidth(), levelImage.GetHeight(), false, Image.Format.R8, levelTexels);
        levelTexture.Update(levelImage);
    }

    Task<(int Generation, byte[] Texels, Image Image)>? normalBake;
    ImageTexture? normalTexture;

    /// <summary>
    /// Puts the baked normals in place once the worker has them: an RG8 texture with mipmaps over the map's extent.
    /// </summary>
    void PlaceNormals()
    {
        if (normalBake is not { IsCompleted: true } task) return;
        normalBake = null;
        if (task.IsFaulted) { GD.PrintErr($"terrain: baking the normals failed: {task.Exception}"); return; }
        var (gen, texels, image) = task.Result;
        if (gen != generation || mesher is null) return;
        normalTexels = texels;
        normalTexture = ImageTexture.CreateFromImage(image);
        var (min, max) = mesher.Surface.Extent;
        RenderGlobals.Set(NormalsGlobal, normalTexture);
        RenderGlobals.Set(NormalRectGlobal, new Vector4(min.X, min.Y, max.X - min.X, max.Y - min.Y));
        RenderGlobals.Set(NormalOnGlobal, true);
    }

    /// <summary>
    /// The baked normal texture's size in bytes with its mipmaps, 0 without one.
    /// </summary>
    public long NormalTextureBytes => normalTexture is null ? 0 : (long)normalTexture.GetWidth() * normalTexture.GetHeight() * 2 * 4 / 3;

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

    // the baked normals' texels (kept to patch them), the patch on a worker, and the texels still to patch
    byte[]? normalTexels;
    Task<(int Generation, int StartedAt, Image Image, double Milliseconds)>? normalPatch;
    (int I0, int J0, int I1, int J1)? pendingNormals;

    /// <summary>
    /// Heights changed (renderer.md §10.1, §10.2): the blocks whose geometry reads the changed surface are rebuilt with the
    /// next batch, the baked normals are patched over the changed texels. The original updates its mesh positions, normals,
    /// height texels and block bounds in place (slot 0 of <c>NMap::CallbackReceiver</c>, S 0067ef80, S 006882e0). Patterns
    /// changed (a sown field, <c>MapModifier::SetCellPattern</c> S 00674360, slot 1): the blocks holding the changed cells get
    /// their pattern patches anew (<see cref="TerrainMesher.PatternsChanged"/>) and are rebuilt the same way; a pattern new to
    /// the map gets its materials.
    /// </summary>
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
            heightChanges++;
            var touched = mesher.BlocksTouching(c.Rect.X0, c.Rect.Y0, c.Rect.X1, c.Rect.Y1).ToList();
            // with Terrain lod="Shape" the blocks whose bands changed with the ground, and their neighbours, blend anew
            if (mesher.Scales is { } scales)
            {
                touched = touched.Union(scales.Update(touched)).ToList();
                UploadScales();
            }
            blocks += rebuilds.Changed(touched);
            if (!chain.Faithful)
            {
                var t = mesher.Surface.NormalTexels(NormalTexelsPerStep, c.Rect.X0, c.Rect.Y0, c.Rect.X1, c.Rect.Y1);
                if (t.I0 <= t.I1 && t.J0 <= t.J1)
                    pendingNormals = pendingNormals is { } p
                        ? (Math.Min(p.I0, t.I0), Math.Min(p.J0, t.J0), Math.Max(p.I1, t.I1), Math.Max(p.J1, t.J1)) : t;
            }
        }
        if (patterns > 0)
        {
            // a pattern new to the map: its materials (here, on the main thread), its place among the blend layers, and the
            // mirror when it reads it; its record is the one it has had from the start
            Records = mesher.Records;
            bool added = false;
            foreach (int id in mesher.UsedPatterns)
                if (Records[id].Pattern is not null && !materials.ContainsKey(id))
                {
                    MaterialsFor(id);
                    added = true;
                }
            NoteUndrawn();
            if (added)
            {
                OrderBlendLayers();
                workerMaterials = new(materials);
                RequestMirror();
            }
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

    /// <summary>
    /// The normal patch: once the first bake is in place and no patch runs, the changed texels are baked again on a worker
    /// into the kept texels, the mipmaps made there, and the texture uploaded whole on the main thread when it is done
    /// (Godot updates a texture only whole). A patch during which heights changed again may hold normals of half-changed
    /// ground: it is not uploaded, and the next patch, started at once over the new change, covers its texels too (they
    /// are kept between patches).
    /// </summary>
    void PatchNormals()
    {
        if (normalPatch is { IsCompleted: true } done)
        {
            normalPatch = null;
            if (done.IsFaulted) GD.PrintErr($"terrain: patching the normals failed: {done.Exception}");
            else if (done.Result.Generation == generation && normalTexture is not null
                     && (done.Result.StartedAt == heightChanges || pendingNormals is null))
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                normalTexture.Update(done.Result.Image);
                GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"terrain: normals patched in {done.Result.Milliseconds:0.0} ms on a worker, uploaded in {sw.Elapsed.TotalMilliseconds:0.0} ms"));
                heightCounters = heightCounters with
                {
                    NormalPatches = heightCounters.NormalPatches + 1,
                    NormalMilliseconds = heightCounters.NormalMilliseconds + done.Result.Milliseconds,
                    UploadMilliseconds = heightCounters.UploadMilliseconds + sw.Elapsed.TotalMilliseconds,
                };
            }
        }
        if (normalPatch is not null || pendingNormals is not { } rect || normalTexels is not { } texels || mesher is null) return;
        pendingNormals = null;
        var (surface, gen) = (mesher.Surface, generation);
        var (w, h) = surface.NormalTextureSize(NormalTexelsPerStep);
        int startedAt = heightChanges;
        normalPatch = Task.Run(() =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            surface.BakeNormals(NormalTexelsPerStep, texels, rect.I0, rect.J0, rect.I1, rect.J1);
            var image = Image.CreateFromData(w, h, false, Image.Format.Rg8, texels);
            image.GenerateMipmaps();
            return (gen, startedAt, image, sw.Elapsed.TotalMilliseconds);
        });
    }

    // ── Meshes ──────────────────────────────────────────────────────────────────────────────────────────────────

    MeshInstance3D? Swap(MeshInstance3D? node, ArrayMesh? mesh, string name, bool shadows)
    {
        if (mesh is null)
        {
            node?.QueueFree();
            return null;
        }
        if (node is null)
        {
            node = new MeshInstance3D
            {
                Name = name, Layers = RenderLayers.Terrain,
                // the solid terrain casts while the shadow mask has the landscape's bit (CMapRenderer::RenderWithExternalEffect
                // S 006884a0, CLandscape::RenderWithExternalEffect)
                CastShadow = shadows ? ShadowCasters.CastSetting(shadowLevel, ShadowCasters.Landscape) : GeometryInstance3D.ShadowCastingSetting.Off,
            };
            root!.AddChild(node);
        }
        node.Mesh = mesh;
        return node;
    }

    /// <summary>
    /// A job's Godot meshes, made on the worker that merged its surfaces.
    /// </summary>
    sealed record Made(ArrayMesh? Solid, ArrayMesh? Blend, int Vertices, int Triangles, long Bytes);

    // on a worker (TerrainRebuilds' finish): the solid and the blend mesh of a job's surfaces
    object? MakeMeshes(TerrainRebuilds.Job job, IReadOnlyList<TerrainMeshSurface> surfaces)
    {
        var mats = workerMaterials;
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
            var arrays = new Godot.Collections.Array();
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
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, flags);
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
        if (renderer.Settings.Reflections == reflections) return;
        reflections = renderer.Settings.Reflections;
        foreach (var (mat, type, pass) in shaded)
            if (ShaderOf(type, pass) is { } shader && mat.Shader != shader) mat.Shader = shader;
    }

    /// <summary>
    /// The shader of a type's pass in the current reflection mode; a reflecting type without a variant for the mode is
    /// reported and drawn with its own shader, without reflection.
    /// </summary>
    Shader? ShaderOf(TerrainType type, string pass)
    {
        var path = type.ShaderFor(pass, reflections, out bool fellBack);
        if (fellBack && type.Mirror) Note($"type {type.Name}: no {reflections} variant in {TerrainTypes.Path}: drawn without reflection");
        return path is null ? null : Shader(path);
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

    /// <summary>
    /// The blend layers' render priorities in record order (<c>RenderTransitionLayers</c> S 006bbeb0 draws the records in
    /// index order, rendering.md §3.3): the records the map uses, numbered in their order, so the priorities stay as dense as
    /// the map's patterns however many pattern properties there are; the offset centres Godot's priority range, the top stays
    /// below the build overlay and the particles (<see cref="DrawOrder"/>). Set again when a pattern new to the map adds
    /// materials.
    /// </summary>
    void OrderBlendLayers()
    {
        int i = 0;
        foreach (var (id, mm) in materials.OrderBy(kv => Records[kv.Key].Order))
        {
            if (mm.Blend is { } blend) blend.RenderPriority = Math.Clamp(i - 64, -128, DrawOrder.MapMax);
            i++;
        }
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

    // ── Materials ───────────────────────────────────────────────────────────────────────────────────────────────
    /// <summary>
    /// A pattern's two materials; the blend one is null when the pattern has no transition mask, and its blend patches
    /// are left out.
    /// </summary>
    (ShaderMaterial Solid, ShaderMaterial? Blend) MaterialsFor(int mapPatternId)
    {
        if (materials.TryGetValue(mapPatternId, out var mm)) return mm;
        var rc = renderer!.Context;
        var r = Records[mapPatternId];
        var def = r.Pattern!;
        var tex = r.TextureSource ?? def;
        var type = types.Get(def.Type)!;
        var diffuse = rc.Texture(tex.Texture);
        var normal = rc.Texture(tex.Normal);
        Cubemap? cube = null;
        if (type.EnvironmentCube)
        {
            cube = rc.Cubemap(map!.Settings.EnvironmentCube);
            if (cube is null) Note($"type {type.Name}: no environment cube map (graphics.xml <Enviroment><Cubemap>): drawn without it");
        }
        ShaderMaterial Make(string pass)
        {
            var mat = new ShaderMaterial { Shader = ShaderOf(type, pass) };
            shaded.Add((mat, type, pass));
            mat.SetShaderParameter("diffuse_tex", OrNil(diffuse));
            mat.SetShaderParameter("normal_tex", OrNil(normal));
            mat.SetShaderParameter("has_normal", normal is not null);
            mat.SetShaderParameter("tex_scale", new Vector2(def.TexScale[0], def.TexScale[1]));
            mat.SetShaderParameter("nrm_scale", new Vector2(def.NrmScale[0], def.NrmScale[1]));
            mat.SetShaderParameter("spec", new Vector2(def.SpecularIntensity, def.SpecularPower));
            if (type.EnvironmentCube)
            {
                mat.SetShaderParameter("env_cube", OrNil(cube));
                mat.SetShaderParameter("has_env_cube", cube is not null);
            }
            return mat;
        }
        var solid = Make("solid");
        // a solid pass whose shader reads the screen (a screen-space reflection) is drawn in Godot's transparent pass;
        // the lowest priority keeps it before every blend layer there, as the original draws the solid patches first
        solid.RenderPriority = (int)Material.RenderPriorityMin;
        var transitions = map!.Settings.Transitions;
        var mask = def.Transition >= 0 && def.Transition < transitions.Count ? rc.Texture(transitions[def.Transition]) : null;
        ShaderMaterial? blend = null;
        if (mask is null) Note($"pattern {def.Name}: no transition mask (index {def.Transition}): its blend patches are not drawn");
        else
        {
            blend = Make("blend");
            blend.SetShaderParameter("mask_tex", mask);
        }
        mm = (solid, blend);
        materials[mapPatternId] = mm;
        return mm;
    }

    static Variant OrNil(GodotObject? o) => o is null ? default : Variant.From(o);

    Shader? Shader(string path)
    {
        try { return renderer!.Context.Assets.Load<Shader>(path, AssetKinds.Shader); }
        catch (AssetLoadException e)
        {
            Note($"{path}: {e.Message}");
            return null;
        }
    }

    void Note(string line)
    {
        if (!log.Contains(line)) log.Add(line);
    }
}

/// <summary>
/// <see cref="ITerrainWorkers"/> on Godot's <c>WorkerThreadPool</c> (renderer.md §10.4; Godot-first): each work is a group
/// task. The terrain's background work runs at low priority, so it never holds the threads the engine's own short tasks
/// wait for, and leaves the main thread its core; only the first picture, which the main thread waits for, runs at high
/// priority on every thread.
/// </summary>
public sealed class GodotTerrainWorkers : ITerrainWorkers
{
    public ITerrainWork Start(string name, int count, Action<int> item, bool urgent) =>
        count <= 0 ? new Work(-1, finished: true) : new Work(WorkerThreadPool.AddGroupTask(Callable.From(item), count, -1, urgent, name));

    sealed class Work(long id, bool finished = false) : ITerrainWork
    {
        public bool IsCompleted => finished || WorkerThreadPool.IsGroupTaskCompleted(id);

        public void Finish()
        {
            if (finished) return;
            WorkerThreadPool.WaitForGroupTaskCompletion(id);
            finished = true;
        }
    }
}

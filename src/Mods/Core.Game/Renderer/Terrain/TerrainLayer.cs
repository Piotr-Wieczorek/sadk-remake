using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// core.game's terrain layer (docs/remake/renderer.md §10): under the renderer a <c>Terrain</c> node with, per region,
/// a <c>Solid</c> mesh (opaque, casting shadows) and a <c>Blend</c> mesh (alpha-blended through the transition masks,
/// casting none), one surface per pattern in record order. How each pattern type is drawn comes from
/// <see cref="TerrainTypes"/> (<c>shaders/terrain/types.xml</c>).
/// <para>
/// Levels of detail (§10.3): every frame each 4 × 4 cell block gets a level (<see cref="TerrainLodSelector"/>); the
/// geometry of a block at a level is built on the CPU (<see cref="TerrainMesher.BuildBlock"/>), positions and normals on
/// the terrain's surface, and a region's mesh is the concatenation of its blocks at their levels, with the edges toward
/// coarser neighbours stitched. A region is rebuilt when a level or a stitch of one of its blocks changes. Blocks finer
/// than the fine grid (the refined settings' near levels) are drawn on their own, so the region meshes behind them stay
/// small and change seldom. The levels finer than the fine grid are built on worker threads ahead of need and dropped
/// again behind the camera; until a level is built its block shows its next coarser built level. The vertex shader only
/// blends a refined vertex toward the coarser position it carries (global <c>sadk_terrain_eye</c>).
/// </para>
/// <para>
/// Every material gets the pattern's values as uniforms (<c>diffuse_tex</c>, <c>normal_tex</c>, <c>has_normal</c>,
/// <c>tex_scale</c>, <c>nrm_scale</c>, <c>spec</c>, and <c>mask_tex</c> on the blend pass); a type's entry adds the
/// environment cube map or asks for the mirror picture over the blocks holding its patterns.
/// </para>
/// <para>
/// Height changes during a match (<see cref="MapChanged"/>, §10.1): the blocks whose geometry reads the changed surface are
/// rebuilt with the next batch at the level they want, on the workers like every rebuild, and the baked normal texture is
/// baked again over the changed texels on a worker and uploaded whole; the rest of the map is not touched.
/// </para>
/// </summary>
public sealed class TerrainLayer : IMapLayer, IMapChangeListener
{
    /// <summary>
    /// The globals the terrain's vertex shader reads (declared by core.game when it loads).
    /// </summary>
    public const string EyeGlobal = "sadk_terrain_eye", MorphGlobal = "sadk_terrain_morph", DebugGlobal = "sadk_terrain_debug",
        NormalsGlobal = "sadk_terrain_normals", NormalRectGlobal = "sadk_terrain_normal_rect", NormalOnGlobal = "sadk_terrain_normal_on";

    /// <summary>
    /// The baked normal texture's texels per fine-grid step (renderer.md §10.2).
    /// </summary>
    public const int NormalTexelsPerStep = 4;

    /// <summary>
    /// Colour every terrain level for looking at the bands (the map view's <c>levels=true</c>); read when a map is shown.
    /// </summary>
    public static bool DebugLevels { get; set; }

    MapRenderer? renderer;
    MapData? map;
    Node3D? root;
    TerrainTypes types = new();
    readonly Dictionary<int, (ShaderMaterial Solid, ShaderMaterial? Blend)> materials = new();
    // every material with its type and pass, so a change of the reflection mode swaps their shaders at once
    readonly List<(ShaderMaterial Material, TerrainType Type, string Pass)> shaded = new();
    ReflectionMode reflections;
    TerrainDetail detail;
    int regionBlocks;
    readonly List<string> log = new();

    TerrainMesher? mesher;
    TerrainLodChain? chain;
    TerrainLodSelector? selector;
    int[] shown = Array.Empty<int>();
    int[] stitch = Array.Empty<int>();
    long[] signature = Array.Empty<long>();
    int regionsX, regionsY;
    Pieces[] regions = Array.Empty<Pieces>();
    // per region the blocks finer than the fine grid (the refined settings' near levels), drawn apart from the rest
    Pieces[] near = Array.Empty<Pieces>();
    readonly Dictionary<(int Block, int Level), TerrainBlockMesh> cache = new();
    readonly HashSet<(int, int)> building = new();
    readonly ConcurrentQueue<(int Generation, int Version, TerrainBlockMesh Mesh)> built = new();
    int generation;
    Counters counters;
    // height changes: the blocks to rebuild with the next batch, and per block the change it last saw (a mesh built from
    // the surface before that is stale)
    readonly SortedSet<int> dirty = new();
    int[] changedAt = Array.Empty<int>();
    int heightVersion;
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
    public IReadOnlyList<int> ShownLevels => shown;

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
    /// milliseconds that took on the main thread, block levels built on workers.
    /// </summary>
    public readonly record struct Counters(int Frames, int Rebuilds, double Milliseconds, int Built);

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
    public bool HeightsPending => dirty.Count > 0 || batch is { HeightVersion: > 0 } || normalPatch is not null || pendingNormals is not null;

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
        regionBlocks = Math.Max(1, renderer.Settings.RegionBlocks);
        var rc = renderer.Context;
        types = TerrainTypes.Read(rc.Document(TerrainTypes.Path));
        foreach (var p in types.Problems) Note(p);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var g = map.Geometry;
        // a pattern whose type the table does not know is not drawn, like one without a <Pattern>
        TerrainPattern? Drawable(int id)
        {
            var p = map.PatternOf(id);
            if (p is null) return null;
            if (types.Get(p.Type) is null)
            {
                Note($"pattern {p.Name}: type {p.Type} has no entry in {TerrainTypes.Path}: not drawn");
                return null;
            }
            return p;
        }
        mesher = new TerrainMesher(map.Map, (g.StepX, g.HeightScale, g.StepZ), Drawable, map.TextureSource, g.Surface);
        // the under-water tint comes from the map's water preset; without a complete one there is none
        var water = map.Water is { IsComplete: true } w ? w : null;
        if (water is null) Note("no complete water preset: the ground under water has no tint");
        mesher.SetWater(water);
        Records = mesher.Records;
        chain = TerrainLodChain.For(detail, map.Settings.LandscapeLodDistance, g.StepX, g.StepZ);
        // object placement, picking and the camera stand on the drawn surface
        g.HeightMode = chain.Mode;
        selector = new TerrainLodSelector(mesher.Grid, chain);
        int count = mesher.Grid.Count;
        shown = new int[count];
        Array.Fill(shown, -1);
        stitch = new int[count];
        signature = new long[count];
        Array.Fill(signature, -1);
        changedAt = new int[count];
        dirty.Clear();
        heightVersion = 0;
        regionsX = (mesher.Grid.Columns + regionBlocks - 1) / regionBlocks;
        regionsY = (mesher.Grid.Rows + regionBlocks - 1) / regionBlocks;
        regions = new Pieces[regionsX * regionsY];
        near = new Pieces[regions.Length];
        for (int i = 0; i < regions.Length; i++) { regions[i] = new Pieces(); near[i] = new Pieces(); }
        long tMesh = sw.ElapsedMilliseconds;
        root = new Node3D { Name = "Terrain" };
        renderer.AddChild(root);
        RequestMirror();
        RenderGlobals.Set(MorphGlobal, !chain.Faithful);
        RenderGlobals.Set(DebugGlobal, DebugLevels);
        // the refined settings' light reads the smooth surface's normals, baked on a worker
        RenderGlobals.Set(NormalOnGlobal, false);
        if (!chain.Faithful)
        {
            var (surface, gen) = (g.Surface, generation);
            normalBake = Task.Run(() => (gen, surface.BakeNormals(NormalTexelsPerStep)));
        }
        // every drawn pattern's materials, here on the main thread: the meshes are made on workers
        foreach (var r in Records.Values) if (r.Pattern is not null) MaterialsFor(r.MapPatternId);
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
        materials.Clear();
        shaded.Clear();
        cache.Clear();
        building.Clear();
        batch = null;
        normalBake = null;
        normalTexture = null;
        normalTexels = null;
        normalPatch = null;
        pendingNormals = null;
        dirty.Clear();
        RenderGlobals.Set(NormalOnGlobal, false);
        while (built.TryDequeue(out _)) { }
        regions = Array.Empty<Pieces>();
        near = Array.Empty<Pieces>();
        Records = new Dictionary<int, TerrainRecord>();
        mesher = null;
        selector = null;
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
    /// Chooses the levels from the camera and keeps the drawn meshes in step: what changed is rebuilt on a worker as one
    /// batch and put in place in one frame, so neighbouring blocks never show different states; the dense levels are
    /// built ahead of need.
    /// </summary>
    void Update(bool sync)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        counters = counters with { Frames = counters.Frames + 1 };
        while (built.TryDequeue(out var b))
        {
            if (b.Generation != generation) continue;
            building.Remove((b.Mesh.Block, b.Mesh.Level));
            // built from the surface before a height change under it: dropped (the block is dirty and rebuilt)
            if (changedAt[b.Mesh.Block] > b.Version) continue;
            cache[(b.Mesh.Block, b.Mesh.Level)] = b.Mesh;
            counters = counters with { Built = counters.Built + 1 };
        }
        var cam = renderer!.Camera.IsInsideTree() ? renderer.Camera.GlobalPosition : renderer.Camera.Position;
        var eye = TerrainLodChain.SelectionPoint(ToNumerics(cam), ToNumerics(renderer.Focus));
        RenderGlobals.Set(EyeGlobal, new Vector2(eye.X, eye.Y));
        selector!.Update(eye);
        var want = selector.Levels;
        PlaceNormals();
        PatchNormals();
        if (batch is { Work.IsCompleted: true }) Apply(batch);
        if (batch is null && Plan(want, sync) is { } next)
        {
            if (sync) { Run(next); Apply(next); }
            else
            {
                batch = next;
                next.Work = Task.Run(() => Run(next));
            }
        }
        // ahead of need: the next finer level when a block is close to its band
        var grid = mesher!.Grid;
        if (!chain!.Faithful)
            for (int b = 0; b < grid.Count; b++)
            {
                int w = want[b];
                if (w > 0 && chain.Resolutions[w - 1] > 4
                    && grid.NearestDistance(b, eye) < chain.BandEnds[w - 1] + TerrainLodChain.Hysteresis)
                    Request(b, w - 1);
            }
        Evict(want);
        counters = counters with { Milliseconds = counters.Milliseconds + sw.Elapsed.TotalMilliseconds };
    }

    /// <summary>
    /// The rebuilds one batch makes and puts in place together.
    /// </summary>
    sealed class Batch
    {
        public required int[] Levels;
        public required int[] Stitch;
        public required long[] Signatures;
        public readonly List<Job> Jobs = new();
        public readonly List<TerrainBlockMesh> Built = new();
        public Task? Work;
        public Exception? Failed;
        // the height change the batch was planned after; 0 for a batch without dirty blocks
        public int HeightVersion;
        public int PlannedAt;
        public double Milliseconds;
    }

    /// <summary>
    /// One mesh of a batch: a region's, or a block's drawn on its own (or taken away when it no longer is).
    /// </summary>
    sealed class Job
    {
        public required Pieces Target;
        public required string Name;
        public required int Region;
        public readonly List<(int Block, int Level, TerrainBlockMesh? Mesh)> Members = new();
        public ArrayMesh? Solid, Blend;
        public int Vertices, Triangles;
        public long Bytes;
    }

    Batch? batch;
    Task<(int Generation, (int Width, int Height, byte[] Texels) Bake)>? normalBake;
    ImageTexture? normalTexture;

    /// <summary>
    /// Puts the baked normals in place once the worker has them: an RG8 texture with mipmaps over the map's extent.
    /// </summary>
    void PlaceNormals()
    {
        if (normalBake is not { IsCompleted: true } task) return;
        normalBake = null;
        if (task.IsFaulted) { GD.PrintErr($"terrain: baking the normals failed: {task.Exception}"); return; }
        var (gen, (w, h, texels)) = task.Result;
        if (gen != generation || mesher is null) return;
        normalTexels = texels;
        var image = Image.CreateFromData(w, h, false, Image.Format.Rg8, texels);
        image.GenerateMipmaps();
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

    bool SingleAt(IReadOnlyList<int> levels, int block) => levels[block] >= 0 && chain!.Resolutions[levels[block]] > 4;

    int RegionOf(int block)
    {
        var grid = mesher!.Grid;
        int bx = block % grid.Columns, by = block / grid.Columns;
        return by / regionBlocks * regionsX + bx / regionBlocks;
    }

    // a block's drawn state: its level, its stitch bits and the levels of the neighbours it stitches to
    long Signature(int b, int[] levels, int[] masks)
    {
        long sig = levels[b] * 16L + masks[b];
        for (int s = 0; s < 4; s++)
        {
            int n = mesher!.Grid.Neighbour(b, s);
            sig = sig * 8 + ((masks[b] & (1 << s)) != 0 && n >= 0 ? levels[n] + 1 : 0);
        }
        return sig;
    }

    /// <summary>
    /// The level a block can show: the wanted one when built or cheap enough to build with the batch (the original's
    /// levels), else the next coarser one while the wanted one is built on a worker. <c>sync</c> takes every level.
    /// </summary>
    int Target(int block, int want, bool sync)
    {
        for (int l = want; l < chain!.Count; l++)
        {
            // a block whose ground changed keeps its level: the batch builds it (no coarser stand-in that would pop)
            if (sync || cache.ContainsKey((block, l)) || chain.Resolutions[l] <= 4 || dirty.Contains(block)) return l;
            Request(block, l);
        }
        return chain.Count - 1;
    }

    /// <summary>
    /// The next batch: the levels to show, their stitching, and the regions and blocks whose meshes change; null when
    /// nothing does.
    /// </summary>
    Batch? Plan(IReadOnlyList<int> want, bool sync)
    {
        var grid = mesher!.Grid;
        var levels = new int[grid.Count];
        for (int b = 0; b < levels.Length; b++) levels[b] = Target(b, want[b], sync);
        var masks = new int[grid.Count];
        StitchMasks(grid, chain!, levels, masks);
        var sigs = new long[grid.Count];
        var regionsDirty = new SortedSet<int>();
        var nearDirty = new SortedSet<int>();
        for (int b = 0; b < grid.Count; b++)
        {
            sigs[b] = Signature(b, levels, masks);
            if (sigs[b] == signature[b] && !dirty.Contains(b)) continue;
            bool wasNear = SingleAt(shown, b), isNear = SingleAt(levels, b);
            // a near block rebuilds its region's near mesh; one joining or leaving the near blocks rebuilds both
            if (isNear || wasNear) nearDirty.Add(RegionOf(b));
            if (!(isNear && wasNear)) regionsDirty.Add(RegionOf(b));
        }
        if (regionsDirty.Count + nearDirty.Count == 0) return null;
        var next = new Batch { Levels = levels, Stitch = masks, Signatures = sigs, PlannedAt = heightVersion, HeightVersion = dirty.Count > 0 ? heightVersion : 0 };
        // the dirty blocks are rebuilt by this batch; a change after this point marks them again
        dirty.Clear();
        TerrainBlockMesh? Cached(int b) => cache.TryGetValue((b, levels[b]), out var m) ? m : null;
        void AddJob(int r, bool nearPart)
        {
            var job = new Job { Target = nearPart ? near[r] : regions[r], Name = $"{(nearPart ? "Near" : "Region")}{r}", Region = r };
            int cx = r % regionsX, cy = r / regionsX;
            for (int by = cy * regionBlocks; by < Math.Min(grid.Rows, (cy + 1) * regionBlocks); by++)
                for (int bx = cx * regionBlocks; bx < Math.Min(grid.Columns, (cx + 1) * regionBlocks); bx++)
                {
                    int b = by * grid.Columns + bx;
                    if (SingleAt(levels, b) == nearPart) job.Members.Add((b, levels[b], Cached(b)));
                }
            next.Jobs.Add(job);
        }
        foreach (int r in regionsDirty) AddJob(r, false);
        foreach (int r in nearDirty) AddJob(r, true);
        return next;
    }

    /// <summary>
    /// A batch's work, on a worker (or on the main thread for the first picture): the missing block levels, the merged
    /// surfaces and the Godot meshes.
    /// </summary>
    void Run(Batch b)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            // the CPU part of every job in parallel: the missing block levels and the merged surfaces
            var surfaces = new IReadOnlyList<TerrainMeshSurface>[b.Jobs.Count];
            var built = new ConcurrentBag<TerrainBlockMesh>();
            Parallel.For(0, b.Jobs.Count, j =>
            {
                var meshes = new List<TerrainBlockMesh>();
                foreach (var (block, level, mesh) in b.Jobs[j].Members)
                {
                    var m = mesh ?? mesher!.BuildBlock(block, chain!, level);
                    if (mesh is null) built.Add(m);
                    meshes.Add(m);
                }
                surfaces[j] = mesher!.Merge(b.Jobs[j].Region, meshes, x => b.Stitch[x], x => b.Levels[x], chain!);
            });
            b.Built.AddRange(built);
            // the Godot meshes one after another
            for (int j = 0; j < b.Jobs.Count; j++)
            {
                var job = b.Jobs[j];
                (job.Solid, long sb) = MakeMesh(surfaces[j], blend: false);
                (job.Blend, long bb) = MakeMesh(surfaces[j], blend: true);
                job.Vertices = surfaces[j].Sum(s => s.Positions.Length);
                job.Triangles = surfaces[j].Sum(s => s.Indices.Length / 3);
                job.Bytes = sb + bb;
            }
        }
        catch (Exception e) { b.Failed = e; }
        b.Milliseconds = sw.Elapsed.TotalMilliseconds;
    }

    /// <summary>
    /// Puts a finished batch in place: every mesh at once, then the levels and stitches it was made for.
    /// </summary>
    void Apply(Batch b)
    {
        batch = null;
        if (b.Failed is { } e)
        {
            GD.PrintErr($"terrain: rebuilding failed: {e}");
            return;
        }
        if (root is null) return;
        // only the dense levels are kept: the original's levels are cheap to build again with the next batch; a block whose
        // ground changed while the batch ran is dirty again and its mesh stale
        foreach (var m in b.Built) if (chain!.Resolutions[m.Level] > 4 && changedAt[m.Block] <= b.PlannedAt) cache[(m.Block, m.Level)] = m;
        if (b.HeightVersion > 0)
        {
            heightCounters = heightCounters with { Batches = heightCounters.Batches + 1, BatchMilliseconds = heightCounters.BatchMilliseconds + b.Milliseconds };
            GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"terrain: heights changed: {b.Jobs.Count} region meshes rebuilt in {b.Milliseconds:0.0} ms on workers ({detail})"));
        }
        foreach (var job in b.Jobs)
        {
            var p = job.Target;
            p.Vertices = job.Vertices;
            p.Triangles = job.Triangles;
            p.Bytes = job.Bytes;
            p.Solid = Swap(p.Solid, job.Solid, $"Solid{job.Name}", true);
            p.Blend = Swap(p.Blend, job.Blend, $"Blend{job.Name}", false);
        }
        Array.Copy(b.Levels, shown, shown.Length);
        Array.Copy(b.Stitch, stitch, stitch.Length);
        Array.Copy(b.Signatures, signature, signature.Length);
        counters = counters with { Rebuilds = counters.Rebuilds + b.Jobs.Count };
    }

    void Request(int block, int level)
    {
        if (cache.ContainsKey((block, level)) || !building.Add((block, level))) return;
        var (m, c, gen, version) = (mesher!, chain!, generation, heightVersion);
        Task.Run(() => built.Enqueue((gen, version, m.BuildBlock(block, c, level))));
    }

    /// <summary>
    /// Keeps the built dense levels (finer than the fine grid) a block may show soon: the wanted one and one level to
    /// either side; the rest are dropped. The original's levels are not kept: they are built again with each batch.
    /// </summary>
    void Evict(IReadOnlyList<int> want)
    {
        List<(int, int)>? drop = null;
        foreach (var (block, level) in cache.Keys)
        {
            int w = want[block];
            if (chain!.Resolutions[level] <= 4 || level < w - 1 || level > w + 1) (drop ??= new()).Add((block, level));
        }
        if (drop is null) return;
        foreach (var k in drop) cache.Remove(k);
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
    Task<(int Generation, Image Image, double Milliseconds)>? normalPatch;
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
        if (mesher is null || chain is null) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int changed = 0, blocks = 0, patterns = 0;
        foreach (var c in changes)
        {
            if (c.Layer == Sadk.Engine.Simulation.MapLayer.Patterns)
            {
                patterns++;
                heightVersion++;
                foreach (int b in mesher.PatternsChanged(c.Rect.X0, c.Rect.Y0, c.Rect.X1, c.Rect.Y1))
                {
                    changedAt[b] = heightVersion;
                    if (dirty.Add(b)) blocks++;
                    for (int l = 0; l < chain.Count; l++) cache.Remove((b, l));
                }
                continue;
            }
            if (c.Layer != Sadk.Engine.Simulation.MapLayer.Heights) continue;
            changed++;
            heightVersion++;
            foreach (int b in mesher.BlocksTouching(c.Rect.X0, c.Rect.Y0, c.Rect.X1, c.Rect.Y1))
            {
                changedAt[b] = heightVersion;
                if (dirty.Add(b)) blocks++;
                for (int l = 0; l < chain.Count; l++) cache.Remove((b, l));
            }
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
            // a pattern new to the map: its record and materials (here, on the main thread), and the mirror when it reads it
            Records = mesher.Records;
            bool added = false;
            foreach (var r in Records.Values)
                if (r.Pattern is not null && !materials.ContainsKey(r.MapPatternId))
                {
                    MaterialsFor(r.MapPatternId);
                    added = true;
                }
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

    /// <summary>
    /// The normal patch: once the first bake is in place and no patch runs, the changed texels are baked again on a worker
    /// into the kept texels, the mipmaps made there, and the texture uploaded whole on the main thread when it is done
    /// (Godot updates a texture only whole).
    /// </summary>
    void PatchNormals()
    {
        if (normalPatch is { IsCompleted: true } done)
        {
            normalPatch = null;
            if (done.IsFaulted) GD.PrintErr($"terrain: patching the normals failed: {done.Exception}");
            else if (done.Result.Generation == generation && normalTexture is not null)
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
        normalPatch = Task.Run(() =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            surface.BakeNormals(NormalTexelsPerStep, texels, rect.I0, rect.J0, rect.I1, rect.J1);
            var image = Image.CreateFromData(w, h, false, Image.Format.Rg8, texels);
            image.GenerateMipmaps();
            return (gen, image, sw.Elapsed.TotalMilliseconds);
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
                CastShadow = shadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
            };
            root!.AddChild(node);
        }
        node.Mesh = mesh;
        return node;
    }

    (ArrayMesh?, long) MakeMesh(IReadOnlyList<TerrainMeshSurface> surfaces, bool blend)
    {
        ArrayMesh? mesh = null;
        long bytes = 0;
        var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = -min;
        foreach (var s in surfaces)
        {
            if (s.Blend != blend || s.Indices.Length == 0) continue;
            // the materials are made when the map is shown: this may run on a worker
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
            if (DebugLevels) arrays[(int)Mesh.ArrayType.TexUV] = DebugUv(s);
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

    // the vertex's level for the level colours (UV.x)
    static Vector2[] DebugUv(TerrainMeshSurface s)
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
    /// terrain detail or region size builds the terrain again.
    /// </summary>
    public void ApplySettings()
    {
        if (renderer is null || root is null || map is null) return;
        if (renderer.Settings.TerrainDetail != detail || Math.Max(1, renderer.Settings.RegionBlocks) != regionBlocks)
        {
            var (r, m) = (renderer, map);
            Clear();
            Show(r, m);
            Frame(0);
            return;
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
    /// The terrain's state for a report: blocks per level, what is drawn, the vertex buffers' size and the built levels
    /// kept on the CPU.
    /// </summary>
    public (int[] BlocksPerLevel, int Vertices, int Triangles, long GpuBytes, int Cached, long CpuVertices, long CpuBytes, int Building) State()
    {
        var per = new int[chain?.Count ?? 0];
        foreach (int l in shown) if (l >= 0) per[l]++;
        var all = regions.Concat(near).ToList();
        long cpu = 0, cpuBytes = 0;
        foreach (var m in cache.Values)
            foreach (var p in m.Parts)
            {
                cpu += p.Pos.Count;
                // position, normal, tint; the coarser position and normal; the mask coordinates; the indices
                cpuBytes += p.Pos.Count * (12L + 12 + 16 + (p.Morph.Count > 0 ? 32 : 0) + (p.Uv2.Count > 0 ? 8 : 0)) + p.Idx.Count * 4L;
            }
        return (per, all.Sum(p => p.Vertices), all.Sum(p => p.Triangles), all.Sum(p => p.Bytes), cache.Count, cpu, cpuBytes, building.Count);
    }

    public void Report(List<string> lines)
    {
        if (root is null || chain is null) return;
        int drawn = Records.Values.Count(r => r.Pattern is not null);
        var byType = Records.Values.Where(r => r.Pattern is not null).GroupBy(r => r.Pattern!.Type).OrderBy(t => t.Key)
            .Select(t => $"{types.Get(t.Key)?.Name ?? $"type {t.Key}"} ×{t.Count()}");
        var st = State();
        var c = System.Globalization.CultureInfo.InvariantCulture;
        string bands = string.Join(", ", chain.Resolutions.Select((n, i) =>
            string.Create(c, $"{n}×{(chain.BandEnds[i] >= TerrainLodChain.Never ? "" : $" to {chain.BandEnds[i]:0}")}: {st.BlocksPerLevel[i]}")));
        lines.Add($"terrain: {drawn} of {Records.Count} patterns drawn ({string.Join(", ", byType)}); detail {detail}, "
                  + $"{mesher!.Grid.Count} blocks by level ({bands}); {st.Vertices / 1000}k vertices, {st.Triangles / 1000}k triangles, "
                  + string.Create(c, $"vertex buffers {st.GpuBytes / 1048576.0:0.0} MB, normal texture {NormalTextureBytes / 1048576.0:0.0} MB; built {Timing.Mesh} + {Timing.Nodes} ms")
                  + (MirrorBlocks > 0 ? $"; mirror asked for over {MirrorBlocks} blocks" : ""));
        lines.AddRange(log);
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
            // the blend layers in record order (rendering.md §3.3 draw order); the offset centres Godot's priority range, the
            // top stays below the build overlay and the particles (DrawOrder)
            blend.RenderPriority = Math.Clamp(r.Order - 64, -128, DrawOrder.MapMax);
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

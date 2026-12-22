using System.Runtime.InteropServices;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Settings;
using Sadk.Presentation.Rendering;
using GlobalType = Godot.RenderingServer.GlobalShaderParameterType;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// core.game's terrain layer (docs/remake/renderer.md §10): the terrain drawn on the graphics processor
/// (<see cref="TerrainGpu"/>, §10.6) under a <c>Terrain</c> node: the map's heights, normals and cells' layers in textures, one
/// template mesh per level instanced over the cell quads of every 4 × 4 cell block, one material per terrain type and run
/// position (<see cref="TerrainTypes"/>, <c>shaders/terrain/types.xml</c>). The opaque runs cast shadows from the shadow
/// quality level 5 (<see cref="ShadowCasters.Landscape"/>).
/// <para>
/// Levels of detail (§10.3): every frame each block gets a level (<see cref="TerrainLodSelector"/>); a block whose level or
/// stitching changes moves its quads to another instance list, nothing is built. The vertex shader places the vertices on
/// the surface and blends a refined level toward the next coarser one (global <c>sadk_terrain_eye</c>). With the setting
/// <c>Terrain lod="Shape"</c> each block's bands reach as far as its shape needs (<see cref="TerrainLodScales"/>). Under the
/// ground the plots claim (<see cref="MapData.KeptGround"/>) every refined detail is never drawn coarser than the fine grid, so
/// a house stands on its levelled samples; the faithful look keeps the original's levels. The level each block is drawn at,
/// with its blend, is a texture of one texel per block (global <c>sadk_terrain_levels</c>), which the layers laid on the
/// ground read to lie on the level drawn under them (<see cref="GroundLevels"/>).
/// </para>
/// <para>
/// The refined settings light the levels that keep every height sample with baked normals (<see cref="TerrainNormals"/>),
/// baked on Godot's <c>WorkerThreadPool</c> (<see cref="GodotTerrainWorkers"/>).
/// </para>
/// <para>
/// Map changes during a match (<see cref="MapChanged"/>, §10.1): a height change writes the touched texels (heights, slopes,
/// normals) and the baked normals are baked again over the changed texels on a worker; a pattern change writes the changed
/// cells' layers, and a pattern new to the map gets its pictures and table row. The rest of the map is not touched.
/// </para>
/// </summary>
public sealed class TerrainLayer : IMapLayer, IMapChangeListener
{
    /// <summary>
    /// The globals the terrain's vertex shader reads (declared by core.game when it loads).
    /// </summary>
    public const string EyeGlobal = "sadk_terrain_eye", MorphGlobal = "sadk_terrain_morph", DebugGlobal = "sadk_terrain_debug",
        NormalsGlobal = "sadk_terrain_normals", NormalRectGlobal = "sadk_terrain_normal_rect", NormalTilesGlobal = "sadk_terrain_normal_tiles",
        NormalOnGlobal = "sadk_terrain_normal_on",
        // whether a pattern's depth map is drawn with parallax (common.gdshaderinc terrain_parallax): with every terrain detail but Faithful
        ParallaxGlobal = "sadk_terrain_parallax",
        FineLevelsGlobal = "sadk_terrain_fine_levels", LevelsGlobal = "sadk_terrain_levels",
        LevelTilesGlobal = "sadk_terrain_level_tiles", LevelsOnGlobal = "sadk_terrain_levels_on",
        ChainGlobal = "sadk_terrain_chain";

    /// <summary>
    /// The terrain's globals with their values before a map sets them, declared by core.game when it loads: its levels of detail
    /// (renderer.md §10.3), the blocks' drawn levels, which the layers laid on the ground follow (<see cref="GroundLevels"/>), and
    /// the chain of levels, for a mesh that finds the drawn level's height itself (<c>shaders/terrain/drawn.gdshaderinc</c>).
    /// </summary>
    public static IReadOnlyList<RenderGlobals.Global> Globals => new RenderGlobals.Global[]
    {
        new(EyeGlobal, GlobalType.Vec2, Vector2.Zero),
        new(MorphGlobal, GlobalType.Bool, false),
        new(DebugGlobal, GlobalType.Bool, false),
        new(NormalsGlobal, GlobalType.Sampler2Darray, default(Variant)),
        new(NormalRectGlobal, GlobalType.Vec4, new Vector4(0, 0, 1, 1)),
        new(NormalTilesGlobal, GlobalType.Ivec4, new Vector4I(1, 1, 1, 1)),
        new(NormalOnGlobal, GlobalType.Bool, false),
        new(FineLevelsGlobal, GlobalType.Int, 0),
        new(ParallaxGlobal, GlobalType.Bool, false),
        new(LevelsGlobal, GlobalType.Sampler2Darray, default(Variant)),
        new(LevelTilesGlobal, GlobalType.Ivec4, new Vector4I(1, 1, 1, 1)),
        new(LevelsOnGlobal, GlobalType.Bool, false),
        new(ChainGlobal, GlobalType.Ivec4, Vector4I.Zero),
    };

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
    /// The video memory an array's free layers may take when it is made: <see cref="PictureSpareLayers"/>.
    /// </summary>
    public const long PictureSpareBytes = 1L << 20;

    /// <summary>
    /// How many free layers a picture array of layers of <paramref name="layerBytes"/> bytes is made with: as many as
    /// <see cref="PictureSpareBytes"/> hold, at least one and at most four. A pattern new to the map during play that was not
    /// loaded ahead (<see cref="MapData.LaterPatterns()"/>: a script's or a mod's <c>MapModifier::SetCellPattern</c>
    /// S 00674360, the map editor's brush) then puts its picture into a free layer, one upload of one picture; without one the
    /// whole array is made again, which held a frame for 85 ms and the next one for 59 ms on the maintainer's rig (a sown
    /// field, 2026-12-19). An array that runs out of free layers is made again with twice as many.
    /// </summary>
    public static int PictureSpareLayers(long layerBytes) => (int)Math.Clamp(PictureSpareBytes / Math.Max(1, layerBytes), 1, 4);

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
    // the refined settings' baked normals; null for the faithful look
    TerrainNormals? normals;
    ReflectionMode reflections;
    TerrainDetail detail;
    // the original's ground detail the levels' distances follow (RenderSettings.GroundDetail, its option cGroundDetail)
    float groundDetail = 1;
    TerrainLodMode lod;
    readonly List<string> log = new();

    TerrainMesher? mesher;
    TerrainLodChain? chain;
    // the terrain drawn on the graphics processor (renderer.md §10.6)
    TerrainGpu? gpu;
    readonly ITerrainWorkers workers = GodotTerrainWorkers.Shared;
    // the shadow quality level the opaque runs cast by (ShadowCasters.Landscape)
    int shadowLevel = ShadowCasters.MaxLevel;
    // the drawn level and blend of every block for the layers laid on the ground (GroundLevels.Texel, global LevelsGlobal): the
    // levels the texture holds, its texels, and whether the blends changed since (a claim, a height change)
    int[]? levelsUploaded, stitchUploaded;
    // the levels' texels (four floats a block, in rows) and their texture in tiles along the chunks
    byte[]? levelBytes;
    TiledTexture? levelTexture;
    bool levelBlendsChanged;
    Counters counters;
    HeightCounters heightCounters;

    public string Name => "terrain";

    /// <summary>
    /// The first bake of the normal texture still runs.
    /// </summary>
    public bool Preparing => normals?.Baking ?? false;

    /// <summary>
    /// The terrain's node, or null while no map is shown.
    /// </summary>
    public Node3D? Root => root;

    /// <summary>
    /// The pattern records of the shown map, by map pattern id.
    /// </summary>
    public IReadOnlyDictionary<int, TerrainRecord> Records { get; private set; } = new Dictionary<int, TerrainRecord>();

    /// <summary>
    /// How long making the textures and instance lists and choosing the first levels took, in milliseconds.
    /// </summary>
    public (long Mesh, long Nodes) Timing { get; private set; }

    /// <summary>
    /// The levels in use (an index into the chain per block), for tests and reports.
    /// </summary>
    public IReadOnlyList<int> ShownLevels => gpu?.Shown ?? Array.Empty<int>();

    /// <summary>
    /// The chain of the shown map.
    /// </summary>
    public TerrainLodChain? Chain => chain;

    /// <summary>
    /// What the terrain did since the last <see cref="TakeCounters"/>: frames and the main thread's milliseconds (choosing the
    /// levels, filling the instance lists that changed, the levels texture).
    /// </summary>
    public readonly record struct Counters(int Frames, double Milliseconds);

    /// <summary>
    /// What height changes cost since the last <see cref="TakeHeightCounters"/>: the changes, the normal patches with their
    /// worker and upload milliseconds and the main thread's milliseconds of writing the changes.
    /// </summary>
    public readonly record struct HeightCounters(int Changes, int NormalPatches, double NormalMilliseconds, double UploadMilliseconds,
        double MainMilliseconds);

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
    /// Whether a normal patch for a height change is still under way.
    /// </summary>
    public bool HeightsPending => normals is { Pending: true };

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
        var rc = renderer.Context;
        types = TerrainTypes.Read(rc.Document(TerrainTypes.Path));
        foreach (var p in types.Problems) Note(p);
        // a pattern that names its look (a mod's or a map's) gets the number the table gave it (an unknown name: -1, drawn with
        // the table's default)
        types.Resolve(map.Settings.Patterns);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var g = map.Geometry;
        // the records from every pattern property, in the original's order (CTerrainPatternManager::Init S 006bb3a0); a
        // pattern whose type the table does not know is drawn with the table's default type, and without one keeps its record
        // and is not drawn, like an id without a record
        var properties = map.Registry.EntriesById(Sadk.Engine.Content.BaseKinds.Pattern)
            .Select(e => (e.Id, (e.Definition as Sadk.Engine.Content.PatternDef)?.GfxName));
        bool Drawable(TerrainPattern p)
        {
            if (types.Has(p.Type)) return true;
            var drawnAs = types.Default is { } d ? $"drawn as {d.Name} (<Default>)" : "not drawn";
            Note($"pattern {p.Name}: type {p.TypeName ?? p.Type.ToString(System.Globalization.CultureInfo.InvariantCulture)} has no entry in {TerrainTypes.Path}: {drawnAs}");
            return types.Default is not null;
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
        // lose; under the plots' ground at every refined detail never coarser than the fine grid (the faithful look: the
        // original's levels)
        bool shape = lod == TerrainLodMode.Shape;
        mesher.Scales = chain.Faithful && !shape ? null : new TerrainLodScales(mesher, chain, shape);
        if (mesher.Scales is { } scales)
            foreach (var area in map.KeptGround.Areas) scales.Keep(mesher.BlocksUnder(area), true);
        map.KeptGround.Changed += KeptGroundChanged;
        shadowLevel = renderer.Settings.ShadowQuality;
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
        RenderGlobals.Set(ChainGlobal, chain.GlobalValue());
        RenderGlobals.Set(DebugGlobal, DebugLevels);
        // the refined settings' light reads the smooth surface's normals, baked on a worker
        RenderGlobals.Set(NormalOnGlobal, false);
        if (!chain.Faithful) normals = new TerrainNormals(g.Surface, workers);
        gpu = new TerrainGpu(mesher, map, g.Surface, rc, types, reflections, chain, root,
            ShadowCasters.CastSetting(shadowLevel, ShadowCasters.Landscape), Note);
        // the levels follow the camera, which the caller places after showing the map: the first frame chooses them before
        // the first picture (the renderer runs a frame before it draws)
        firstUpdate = true;
        Timing = (sw.ElapsedMilliseconds, 0);
    }

    bool firstUpdate;

    public void Clear()
    {
        if (map is not null) map.KeptGround.Changed -= KeptGroundChanged;
        renderer?.Mirror.Remove(this);
        if (root is not null)
        {
            root.GetParent()?.RemoveChild(root);
            root.QueueFree();
        }
        root = null;
        MirrorBlocks = 0;
        gpu?.Dispose();
        gpu = null;
        normals?.Clear();
        normals = null;
        RenderGlobals.Set(NormalOnGlobal, false);
        RenderGlobals.Set(LevelsOnGlobal, false);
        RenderGlobals.Set(ChainGlobal, Vector4I.Zero);
        levelTexture?.Dispose();
        levelTexture = null;
        levelsUploaded = null;
        stitchUploaded = null;
        levelBytes = null;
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
            Update();
            firstUpdate = false;
            Timing = (Timing.Mesh, sw.ElapsedMilliseconds);
            var st = State();
            GD.Print($"terrain: first picture in {Timing.Mesh} + {Timing.Nodes} ms ({detail}: {st.Triangles / 1000}k triangles)");
            return;
        }
        Update();
    }

    /// <summary>
    /// Chooses the levels from the camera (<see cref="TerrainGpu.Update"/>: the blocks whose level or stitching changed move to
    /// their other instance lists in this frame), takes a finished normal patch and fills the levels texture again when a
    /// block's level changed.
    /// </summary>
    void Update()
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
        gpu?.Update(eye);
        UploadLevels();
        counters = counters with { Milliseconds = counters.Milliseconds + sw.Elapsed.TotalMilliseconds };
    }

    /// <summary>
    /// The texture of the blocks' drawn levels (<see cref="GroundLevels.Texel"/>, global <see cref="LevelsGlobal"/>, one RGBA
    /// float texel per block in rows, in tiles of a chunk's blocks, <see cref="TiledTexture"/>), written again in the frame a
    /// block's level changes, so the layers laid on the ground (the streets, the plots) move with the terrain in that frame,
    /// and after the blends changed; only the tiles of blocks whose texel changed are sent.
    /// </summary>
    void UploadLevels()
    {
        if (mesher is null || chain is null || gpu is null) return;
        IReadOnlyList<int> shown = gpu.Shown, stitch = gpu.ShownStitch;
        bool changed = levelBlendsChanged || levelsUploaded is null;
        if (!changed)
            for (int b = 0; b < shown.Count; b++)
                if (shown[b] != levelsUploaded![b] || stitch[b] != stitchUploaded![b]) { changed = true; break; }
        if (!changed) return;
        levelBlendsChanged = false;
        levelsUploaded ??= new int[shown.Count];
        stitchUploaded ??= new int[shown.Count];
        var bytes = levelBytes ??= new byte[16 * shown.Count];
        var texels = MemoryMarshal.Cast<byte, Vector4>(bytes.AsSpan());
        var grid = mesher.Grid;
        bool made = levelTexture is null;
        for (int b = 0; b < shown.Count; b++)
        {
            levelsUploaded[b] = shown[b];
            stitchUploaded[b] = stitch[b];
            // a block not drawn yet (before the first batch) holds the last level
            var t = GroundLevels.Texel(chain, mesher.Scales, b, shown[b] < 0 ? chain.Count - 1 : shown[b], stitch[b]);
            var texel = new Vector4(t.X, t.Y, t.Z, t.W);
            if (!made && texels[b] == texel) continue;
            texels[b] = texel;
            if (!made) levelTexture!.Mark(b % grid.Columns, b / grid.Columns, b % grid.Columns, b / grid.Columns);
        }
        // the tiles of the blocks whose texel changed sent (a chunk's blocks a tile)
        if (levelTexture is null)
        {
            levelTexture = new TiledTexture(bytes, TileLayout.Fit(grid.Columns, grid.Rows, Image.Format.Rgbaf, 16,
                TerrainGpu.ChunkBlocks, TerrainGpu.ChunkBlocks, 0, false, TileLayout.MostLayers()));
            RenderGlobals.Set(LevelsGlobal, levelTexture.Texture);
            RenderGlobals.Set(LevelTilesGlobal, levelTexture.Layout.Shape);
            RenderGlobals.Set(LevelsOnGlobal, true);
        }
        else levelTexture.Upload();
    }

    /// <summary>
    /// A plot's claim changed (<see cref="KeptGround"/>): the blocks under the new box are kept, those under the old one let go,
    /// and the blend scales are written again.
    /// </summary>
    void KeptGroundChanged(KeptGround.Area? before, KeptGround.Area? now)
    {
        if (mesher?.Scales is not { } scales) return;
        var touched = new HashSet<int>();
        if (now is { } n) touched.UnionWith(scales.Keep(mesher.BlocksUnder(n), true));
        if (before is { } b) touched.UnionWith(scales.Keep(mesher.BlocksUnder(b), false));
        if (touched.Count == 0) return;
        gpu?.ScalesChanged(touched);
        levelBlendsChanged = true;
    }

    /// <summary>
    /// The baked normal texture's size in bytes with its mipmaps, 0 without one.
    /// </summary>
    public long NormalTextureBytes => normals?.TextureBytes ?? 0;

    /// <summary>
    /// The bytes the terrain keeps on the CPU of its textures' changed tiles (<see cref="TerrainGpu.KeptBytes"/>), 0 without a map.
    /// </summary>
    public long KeptBytes => gpu?.KeptBytes ?? 0;

    // ── Height changes ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The shown map's water preset changed (<see cref="MapData.Water"/>, the map editor's Edit, Water shader): the under-water
    /// tint takes the new preset's shallow and deep colours (<see cref="TerrainMesher.SetWater"/>; none without a complete one).
    /// </summary>
    public void SetWater(WaterPreset? water)
    {
        if (mesher is null) return;
        mesher.SetWater(water is { IsComplete: true } ? water : null);
        gpu?.SetTint();
    }

    /// <summary>
    /// The map changed (renderer.md §10.1, §10.2). Heights: the touched texels are written (<see cref="TerrainGpu.HeightsChanged"/>:
    /// heights, slopes, normals, the blocks' boxes), the baked normals patched over the changed texels on a worker, and with
    /// <c>Terrain lod="Shape"</c> the bands of the blocks on the changed ground measured again; the original updates its mesh
    /// positions, normals, height texels and block bounds in place (slot 0 of <c>NMap::CallbackReceiver</c>, S 0067ef80,
    /// S 006882e0). Patterns (a sown field, <c>MapModifier::SetCellPattern</c> S 00674360, slot 1): the changed cells' layers are
    /// written (<see cref="TerrainGpu.PatternsChanged"/>); a pattern new to the map gets its pictures and table row and asks for
    /// the mirror when its type reads it.
    /// </summary>
    public void MapChanged(IReadOnlyList<MapChange> changes)
    {
        if (gpu is null || mesher is null) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool added = false;
        HashSet<int>? rescaled = null;
        int heights = 0, patterns = 0;
        foreach (var c in changes)
            if (c.Layer == Sadk.Engine.Simulation.MapLayer.Patterns)
            {
                patterns++;
                added |= gpu.PatternsChanged(c.Rect.X0, c.Rect.Y0, c.Rect.X1, c.Rect.Y1);
            }
            else if (c.Layer == Sadk.Engine.Simulation.MapLayer.Heights)
            {
                heights++;
                gpu.HeightsChanged(c.Rect.X0, c.Rect.Y0, c.Rect.X1, c.Rect.Y1);
                normals?.Changed(c.Rect.X0, c.Rect.Y0, c.Rect.X1, c.Rect.Y1);
                if (mesher.Scales is { } scales && scales.Update(mesher.BlocksTouching(c.Rect.X0, c.Rect.Y0, c.Rect.X1, c.Rect.Y1)) is { Count: > 0 } changed)
                    (rescaled ??= new HashSet<int>()).UnionWith(changed);
            }
        // the tiles the frame's height changes touched uploaded once
        if (heights > 0) gpu.UploadHeights();
        if (rescaled is not null)
        {
            gpu.ScalesChanged(rescaled);
            levelBlendsChanged = true;
        }
        if (patterns > 0)
        {
            Records = mesher.Records;
            NoteUndrawn();
        }
        if (added) RequestMirror();
        if (heights + patterns == 0) return;
        GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"terrain: {heights} height and {patterns} pattern changes written in {sw.Elapsed.TotalMilliseconds:0.00} ms"));
        heightCounters = heightCounters with
        {
            Changes = heightCounters.Changes + heights,
            MainMilliseconds = heightCounters.MainMilliseconds + sw.Elapsed.TotalMilliseconds,
        };
    }

    static System.Numerics.Vector3 ToNumerics(Vector3 v) => new(v.X, v.Y, v.Z);

    // ── Settings, report, mirror ────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A new reflection mode swaps the shaders of the terrain types that have variants for it (types.xml); a new terrain
    /// detail, level mode or ground detail makes the terrain again; a new shadow quality level decides whether the opaque runs
    /// cast shadows.
    /// </summary>
    public void ApplySettings()
    {
        if (renderer is null || root is null || map is null) return;
        if (renderer.Settings.TerrainDetail != detail || renderer.Settings.TerrainLod != lod || renderer.Settings.GroundDetail != groundDetail)
        {
            var (r, m) = (renderer, map);
            Clear();
            Show(r, m);
            Frame(0);
            return;
        }
        // the terrain is drawn into the shadow map only when the shadow quality level's mask holds its bit (0x1, from level
        // 5: Scene::ApplyShadowQuality S 0067f420, CMapRenderer::RenderWithExternalEffect S 006884a0)
        if (renderer.Settings.ShadowQuality != shadowLevel)
        {
            shadowLevel = renderer.Settings.ShadowQuality;
            gpu?.SetShadowCast(ShadowCasters.CastSetting(shadowLevel, ShadowCasters.Landscape));
        }
        reflections = renderer.Settings.Reflections;
        gpu?.SetReflections(reflections);
    }

    /// <summary>
    /// The terrain's state for a report: blocks per level, the quad instances drawn per level and their triangles, the
    /// instance lists' nodes, the map data's texture bytes (<see cref="TerrainGpu.DataBytes"/>) and the picture arrays with
    /// the pictures they hold.
    /// </summary>
    public (int[] BlocksPerLevel, int[] QuadsPerLevel, long Triangles, int Nodes, long DataBytes, int PictureArrays, int Pictures) State()
    {
        var per = new int[chain?.Count ?? 0];
        foreach (int l in ShownLevels) if (l >= 0) per[l]++;
        if (gpu is null) return (per, new int[per.Length], 0, 0, 0, 0, 0);
        var (quads, triangles, nodes) = gpu.Drawn();
        var (arrays, pictures) = gpu.PictureCount;
        return (per, quads, triangles, nodes, gpu.DataBytes, arrays, pictures);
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
        lines.Add($"terrain: {drawn} of the map's {usedRecords.Count} patterns drawn, {Records.Values.Count(r => r.Order >= 0)} records ({string.Join(", ", byType)}); detail {detail}, levels by {lod}, "
                  + $"{mesher!.Grid.Count} blocks by level ({bands}); {string.Join("/", st.QuadsPerLevel)} quads drawn per level, {st.Triangles / 1000}k triangles, {st.Nodes} instance lists, "
                  + string.Create(c, $"map data {st.DataBytes / 1048576.0:0.0} MB, {st.Pictures} pictures in {st.PictureArrays} arrays, normal texture {NormalTextureBytes / 1048576.0:0.0} MB; made in {Timing.Mesh} + {Timing.Nodes} ms")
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

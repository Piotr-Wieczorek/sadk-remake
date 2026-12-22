using System.Runtime.InteropServices;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Map;
using Sadk.Formats.Resources;
using Sadk.Presentation.Assets;
using Sadk.Presentation.Rendering;
using GlobalType = Godot.RenderingServer.GlobalShaderParameterType;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// The terrain drawn on the graphics processor (docs/remake/renderer.md §10.6): the map's heights (with the refined details'
/// Hermite slopes) and normals per fine vertex, every cell triangle's layers and the patterns' values in textures, the patterns' pictures in texture
/// arrays, one template mesh per level (a cell quad's two triangles) instanced over the quads of a chunk's blocks. Each cell triangle's layers are worked out here
/// by the original's rule (<see cref="LayersOf"/>, <see cref="TerrainMesher.PatchesOf"/>) when its cells change; the vertex
/// shader (<c>shaders/terrain/gpu.gdshaderinc</c>) keeps the triangles whose run of layers at the material's position is of
/// the material's terrain type, places them on the surface (the faithful look's flat triangles, the refined details' smooth
/// surface), blends a refined level toward the next coarser one and stitches the edges toward coarser neighbours; the fragment
/// shader mixes the run's layers and lights them once (<c>passes/run.gdshaderinc</c>). One material per terrain type and run
/// position, made from the type's own wrappers with <c>TERRAIN_GPU</c> defined, so a mod's look is drawn this way too.
/// Nothing is built while the view moves: a block whose level or stitching changes moves its quads to another instance list of
/// its chunk. The water mirror draws no level finer than the fine grid: each batch's mirror list (a render layer only the
/// mirror sees) holds the quads the main view draws finer, at the fine grid's level (<see cref="TerrainLodChain.InMirror"/>,
/// renderer.md §10.6 "The mirror's terrain").
/// <para>
/// A map change writes the touched texels (the map-sized textures lie in tiles along the chunks, <see cref="TiledTexture"/>,
/// and only the tiles a change touched are sent): a height change the heights, slopes and normals (and the boxes of the
/// blocks on them), a pattern change the cells'
/// triangles, and the blocks whose runs changed move to the instance lists of their new runs; a pattern new to the map gets
/// its table row and its pictures (the array of their size and format made again with them). The blocks' blend scales
/// (<see cref="TerrainLodScales"/>: kept ground, <c>Terrain lod="Shape"</c>) are written again when they change
/// (<see cref="ScalesChanged"/>).
/// </para>
/// </summary>
internal sealed class TerrainGpu : IDisposable
{
    /// <summary>
    /// A chunk's side in blocks: the blocks whose quads one instance list per terrain type and run position holds, culled as
    /// one box (the remake's own value: 8 drew fewest frames' milliseconds on <c>MP_6P_ship_ahoi</c> against 4 and 16).
    /// </summary>
    public const int ChunkBlocks = 8;

    /// <summary>
    /// The picture arrays the shader can sample (<c>sadk_tg_pictures0</c> to <c>15</c>).
    /// </summary>
    public const int PictureSlots = 16;

    /// <summary>
    /// The longest chain of levels the shader takes (its <c>tg_chain</c> array; <see cref="TerrainLodChain"/>'s longest has 5).
    /// </summary>
    public const int MaxChain = 5;

    /// <summary>
    /// The globals of <c>shaders/terrain/gpu.gdshaderinc</c>, declared by core.game when it loads.
    /// </summary>
    public const string HeightsGlobal = "sadk_tg_heights", NormalsGlobal = "sadk_tg_normals", TilesGlobal = "sadk_tg_tiles",
        LayersGlobal = "sadk_tg_layers", LayerTilesGlobal = "sadk_tg_layer_tiles", PatternsGlobal = "sadk_tg_patterns", ScalesGlobal = "sadk_tg_scales",
        ScaleTilesGlobal = "sadk_tg_scale_tiles",
        GridGlobal = "sadk_tg_grid", SmoothGlobal = "sadk_tg_smooth", ScaledGlobal = "sadk_tg_scaled",
        TintShallowGlobal = "sadk_tg_tint_shallow", TintDeepGlobal = "sadk_tg_tint_deep";

    /// <summary>
    /// The name of picture array <paramref name="slot"/>'s global.
    /// </summary>
    public static string PicturesGlobal(int slot) => "sadk_tg_pictures" + slot;

    /// <summary>
    /// Every global of the shader with its type and value before a map sets it.
    /// </summary>
    public static IEnumerable<RenderGlobals.Global> Globals
    {
        get
        {
            yield return new(HeightsGlobal, GlobalType.Sampler2Darray, default);
            yield return new(NormalsGlobal, GlobalType.Sampler2Darray, default);
            yield return new(TilesGlobal, GlobalType.Ivec4, new Vector4I(1, 1, 1, 1));
            yield return new(LayersGlobal, GlobalType.Sampler2Darray, default);
            yield return new(LayerTilesGlobal, GlobalType.Ivec4, new Vector4I(1, 1, 1, 1));
            yield return new(PatternsGlobal, GlobalType.Sampler2D, default);
            yield return new(ScalesGlobal, GlobalType.Sampler2Darray, default);
            yield return new(ScaleTilesGlobal, GlobalType.Ivec4, new Vector4I(1, 1, 1, 1));
            yield return new(GridGlobal, GlobalType.Vec4, new Vector4(1, 1, 0, 0));
            yield return new(SmoothGlobal, GlobalType.Bool, false);
            yield return new(ScaledGlobal, GlobalType.Bool, false);
            yield return new(TintShallowGlobal, GlobalType.Vec4, new Vector4(1, 1, 1, 0));
            yield return new(TintDeepGlobal, GlobalType.Vec4, new Vector4(1, 1, 1, 0));
            for (int i = 0; i < PictureSlots; i++) yield return new(PicturesGlobal(i), GlobalType.Sampler2Darray, default);
        }
    }

    // a compressed picture with fewer texels is decompressed into an RGBA8 array of its size, which is exact: the base game's
    // 125 terrain pictures then take 14 arrays instead of 20
    const int CompressedMinTexels = 512 * 512;
    // the pattern table's texels per row (gpu.gdshaderinc tg_layer, tg_mask_half)
    const int RowTexels = 5;
    // the most layers a cell triangle draws (a solid one, then a blend one for each of its three corners' patterns)
    const int MaxLayers = 4;
    // the layer texture's texels per cell quad: per triangle its layers' patterns and their kind, corner, run and type
    const int QuadTexels = 4;

    // a chunk's quads with a run of one terrain type at one position: per member block the quads (bit row · 4 + column) holding
    // a triangle of that run; per level the instance list and its data (InstanceFloats per instance, as many instances as
    // the members' quads)
    sealed class Batch
    {
        public required int Chunk, Type, Slot;
        public readonly List<(int Block, int Quads)> Members = new();
        public MultiMesh[] Multi = Array.Empty<MultiMesh>();
        public float[][] Data = Array.Empty<float[]>();
        // the mirror's instance list (the chain has levels finer than the fine grid): the quads of the members drawn finer,
        // at the fine grid's level
        public MultiMesh? Mirror;
        public float[] MirrorData = Array.Empty<float>();
        // the instance lists no longer fit the members (a pattern change): made again before they are filled
        public bool Resized;

        public int IndexOf(int block)
        {
            for (int i = 0; i < Members.Count; i++)
                if (Members[i].Block == block) return i;
            return -1;
        }
    }

    // an instance's floats in the MultiMesh buffer: its transform (3 × 4, the identity: the shader places the quad) and its
    // custom data
    const int InstanceFloats = 16;

    // a picture array: its size and format, the pictures it holds (by reference, in layer order) and its texture
    sealed class PictureArray
    {
        public required (int W, int H, Image.Format F) Key;
        public readonly List<string> References = new();
        public Texture2DArray? Texture;
        // the texture's layers (the pictures and the free layers after them), the free layers it is made with, a layer's bytes
        public int Capacity, Spare;
        public long LayerBytes;
    }

    /// <summary>
    /// How many patterns the map does not hold were loaded with it (<see cref="MapData.LaterPatterns()"/>).
    /// </summary>
    public int PatternsAhead { get; }

    // one layer of a cell triangle: its dense pattern, kind (0 the solid layer, 1 a blend layer held at one corner, 2 at two)
    // and blend corner (0 to 2, the corner the transition mask is centred on)
    readonly record struct Layer(int Pattern, int Kind, int Corner);

    readonly TerrainLodSelector selector;
    readonly TerrainBlockGrid grid;
    readonly TerrainLodChain chain;
    readonly TerrainMesher mesher;
    readonly TerrainSurface surface;
    readonly TerrainLodScales? scales;
    readonly S2mMap map;
    readonly List<string> masks;
    readonly Node3D root;
    GeometryInstance3D.ShadowCastingSetting cast;
    // the refined details: the smooth surface, its slopes and normals, the geomorph and the refined stitch
    readonly bool smooth;
    readonly int[] shown, shownStitch;
    readonly int chunk, chunkColumns;
    readonly List<Batch>[] byChunk;
    readonly Dictionary<(int Chunk, int Type, int Slot), Batch> batches = new();
    // per block the runs (terrain type, position) it is listed under, with the quads holding them
    readonly List<(int Type, int Slot, int Quads)>[] runsOf;
    readonly bool[] dirty;
    bool anyDirty;
    readonly RenderContext rc;
    readonly TerrainTypes types;
    readonly Action<string> note;
    readonly string? environmentCube;
    readonly ArrayMesh[] templates;
    readonly Dictionary<(int Type, int Slot), ShaderMaterial> materials = new();
    readonly Dictionary<string, Shader> shaders = new();
    readonly List<Node> nodes = new();
    // the mirror's instance lists' nodes (TerrainLodChain.MirrorLevel above 0)
    readonly List<Node> mirrorNodes = new();

    // the patterns by dense index (the table's rows): map id, rank, record order, terrain type (-1: not drawn), whether it has
    // a transition mask, and the table itself (RowTexels RGBA float texels per row)
    readonly Dictionary<int, int> dense = new();
    readonly List<int> ids = new();
    int[] rank = Array.Empty<int>(), order = Array.Empty<int>(), type = Array.Empty<int>();
    bool[] hasMask = Array.Empty<bool>();
    float[] table = Array.Empty<float>();
    ImageTexture? patterns;
    readonly List<PictureArray> arrays = new();
    readonly Dictionary<string, (int Array, int Layer)> pictureOf = new(StringComparer.OrdinalIgnoreCase);

    // the map's data in texture arrays whose layers are tiles along the chunks (TiledTexture): a change sends only the tiles
    // it touches. The heights, normals and cell layers have no copy on the CPU: a tile's layer is made from the surface and
    // the cells' patterns when it is sent (FillHeights, FillNormals, FillLayers). A height texel is the height alone at the
    // faithful look (Rf), the height and its three slopes at the refined details (Rgbaf)
    readonly int vw, vh, w, h;
    readonly Image.Format heightFormat;
    readonly int heightTexel;
    readonly byte[] scaleBytes;
    readonly int[] cellPattern;
    // per block the lowest rank of its cells' patterns (Classify), which its triangles' layers are worked out against
    readonly int[] lowRank;
    readonly TiledTexture heights, normals, layers, scaleTexture;
    // the scale texels that differ from 1 (the shader skips the scales while there are none)
    int scaledTexels;
    // per block the lowest and highest height its vertices reach (the surface and every level stay within its samples' range:
    // the patches do not overshoot), for the batches' boxes
    readonly float[] blockLow, blockHigh;

    ReflectionMode reflections;
    bool first = true;
    readonly int[] counts;

    /// <summary>
    /// The level each block is drawn at (−1 before the first frame).
    /// </summary>
    public IReadOnlyList<int> Shown => shown;

    /// <summary>
    /// The stitching each block is drawn with (bit s: the side s neighbour is coarser).
    /// </summary>
    public IReadOnlyList<int> ShownStitch => shownStitch;

    /// <summary>
    /// What is drawn (the last <see cref="Update"/>'s lists): the quad instances per level, the triangles they make (a quad's
    /// two cell triangles at the level's n × n each), and the instance lists' nodes.
    /// </summary>
    public (int[] QuadsPerLevel, long Triangles, int Nodes) Drawn()
    {
        var quads = new int[chain.Count];
        foreach (var batch in batches.Values)
            for (int l = 0; l < batch.Multi.Length; l++) quads[l] += Math.Max(0, batch.Multi[l].VisibleInstanceCount);
        long triangles = 0;
        for (int l = 0; l < quads.Length; l++) triangles += 2L * quads[l] * chain.Resolutions[l] * chain.Resolutions[l];
        return (quads, triangles, nodes.Count);
    }

    /// <summary>
    /// The picture arrays made and the pictures they hold.
    /// </summary>
    public (int Arrays, int Pictures) PictureCount => (arrays.Count, arrays.Sum(a => a.References.Count));

    /// <summary>
    /// The bytes kept on the CPU of the textures' tiles that changed (<see cref="TiledTexture.KeptBytes"/>).
    /// </summary>
    public long KeptBytes => heights.KeptBytes + normals.KeptBytes + layers.KeptBytes;

    /// <summary>
    /// The textures' size on the graphics device in bytes (heights, slopes, normals, layers, scales, the pattern table; the
    /// pictures not counted).
    /// </summary>
    public long DataBytes => heights.Layout.TextureBytes + normals.Layout.TextureBytes + layers.Layout.TextureBytes
        + scaleTexture.Layout.TextureBytes + table.Length * 4L;

    public TerrainGpu(TerrainMesher mesher, MapData data, TerrainSurface surface, RenderContext rc, TerrainTypes types,
        ReflectionMode reflections, TerrainLodChain chain, Node3D root, GeometryInstance3D.ShadowCastingSetting cast, Action<string> note)
    {
        if (chain.Count > MaxChain)
            throw new InvalidOperationException($"terrain on the graphics processor: {chain.Count} levels, the shader takes {MaxChain}");
        if (!OneWinding()) throw new InvalidOperationException("terrain on the graphics processor: the cell triangles turn different ways");
        this.mesher = mesher;
        this.surface = surface;
        this.rc = rc;
        this.types = types;
        this.reflections = reflections;
        this.chain = chain;
        this.root = root;
        this.cast = cast;
        this.note = note;
        smooth = !chain.Faithful;
        scales = mesher.Scales;
        environmentCube = data.Settings.EnvironmentCube;
        masks = data.Settings.Transitions;
        map = data.Map;
        grid = mesher.Grid;
        selector = new TerrainLodSelector(grid, chain, scales);
        shown = new int[grid.Count];
        Array.Fill(shown, -1);
        shownStitch = new int[grid.Count];
        runsOf = new List<(int, int, int)>[grid.Count];
        chunk = ChunkBlocks;
        chunkColumns = (grid.Columns + chunk - 1) / chunk;
        int chunkRows = (grid.Rows + chunk - 1) / chunk;
        byChunk = new List<Batch>[chunkColumns * chunkRows];
        for (int i = 0; i < byChunk.Length; i++) byChunk[i] = new List<Batch>();
        dirty = new bool[byChunk.Length];
        counts = new int[chain.Count];

        // the patterns the cells use, their pictures and table rows; after them those the content can put on the map later
        // (MapData.LaterPatterns: a sown field's), so that their pictures are in the arrays before play
        w = map.Width; h = map.Height;
        var used = new List<int>();
        var seen = new HashSet<int>();
        foreach (int id in map.Patterns)
            if (seen.Add(id)) used.Add(id);
        int onMap = used.Count;
        foreach (int id in data.LaterPatterns())
            if (seen.Add(id)) used.Add(id);
        PatternsAhead = used.Count - onMap;
        AddPatterns(used);

        // the map's data: heights, normals and (refined) slopes per fine vertex; every cell triangle's layers; the blocks' scales
        vw = surface.VertexWidth; vh = surface.VertexHeight;
        heightFormat = smooth ? Image.Format.Rgbaf : Image.Format.Rf;
        heightTexel = smooth ? 4 : 1;
        // one tile per chunk (a texture array layer each), more chunks a tile where the device takes fewer layers
        int mostLayers = TileLayout.MostLayers(), chunkCells = chunk * MapGeometry.BlockCells, stepsPerCell = Math.Max(1, (vw - 1) / Math.Max(1, w));
        var vertexTiles = TileLayout.Fit(vw, vh, heightFormat, 4 * heightTexel, chunkCells * stepsPerCell, chunkCells * stepsPerCell, 0, false, mostLayers);
        var normalTiles = vertexTiles with { Format = Image.Format.Rgba8, TexelBytes = 4 };
        // a changed tile's layer is kept from its first change on, so a later change makes only its own texels again (the
        // refined heights' slopes cost the most per texel; the faithful heights are a copy of the surface's samples)
        heights = new TiledTexture(vertexTiles, (t, layer, x0, y0, x1, y1) => FillHeights(vertexTiles, t, layer, x0, y0, x1, y1), keepChanged: smooth);
        normals = new TiledTexture(normalTiles, (t, layer, x0, y0, x1, y1) => FillNormals(normalTiles, t, layer, x0, y0, x1, y1), keepChanged: true);
        blockLow = new float[grid.Count];
        blockHigh = new float[grid.Count];
        for (int b = 0; b < grid.Count; b++) MeasureBlock(b);
        cellPattern = new int[w * h];
        for (int i = 0; i < w * h; i++) cellPattern[i] = dense[map.Patterns[i]];
        int lw = Math.Max(1, QuadTexels * (w - 1)), lh = Math.Max(1, h - 1);
        lowRank = new int[grid.Count];
        scaleBytes = new byte[grid.Columns * chain.Count * grid.Rows * 4];
        MemoryMarshal.Cast<byte, float>(scaleBytes.AsSpan()).Fill(1);
        for (int b = 0; b < grid.Count; b++) WriteScales(b);

        templates = new ArrayMesh[chain.Count];
        for (int l = 0; l < chain.Count; l++) templates[l] = Template(chain.Resolutions[l]);

        // the batches: per chunk, terrain type and run position the blocks with a run of that type there
        for (int b = 0; b < grid.Count; b++)
        {
            var (x0, y0, x1, y1) = mesher.CellRect(b);
            if (x0 != 4 * (b % grid.Columns) || y0 != 4 * (b / grid.Columns) || x1 - x0 > 4 || y1 - y0 > 4)
                throw new InvalidOperationException($"terrain on the graphics processor: block {b} covers cells {x0},{y0}..{x1},{y1}, not the 4 x 4 its template holds");
            runsOf[b] = new List<(int, int, int)>();
            Classify(b, runsOf[b]);
            foreach (var run in runsOf[b]) Join(b, run);
        }
        var layerTiles = TileLayout.Fit(lw, lh, Image.Format.Rgbaf, 16, QuadTexels * chunkCells, chunkCells, 0, false, mostLayers);
        layers = new TiledTexture(layerTiles, (t, layer, x0, y0, x1, y1) => FillLayers(layerTiles, t, layer, x0, y0, x1, y1), keepChanged: true);
        scaleTexture = new TiledTexture(scaleBytes, TileLayout.Fit(grid.Columns * chain.Count, grid.Rows, Image.Format.Rf, 4,
            chunk * chain.Count, chunk, 0, false, mostLayers));

        RenderGlobals.Set(HeightsGlobal, heights.Texture);
        RenderGlobals.Set(NormalsGlobal, normals.Texture);
        RenderGlobals.Set(TilesGlobal, heights.Layout.Shape);
        RenderGlobals.Set(LayersGlobal, layers.Texture);
        RenderGlobals.Set(LayerTilesGlobal, layers.Layout.Shape);
        RenderGlobals.Set(ScalesGlobal, scaleTexture.Texture);
        RenderGlobals.Set(ScaleTilesGlobal, scaleTexture.Layout.Shape);
        RenderGlobals.Set(SmoothGlobal, smooth);
        RenderGlobals.Set(ScaledGlobal, scaledTexels > 0);
        RenderGlobals.Set(GridGlobal, new Vector4(surface.StepX, surface.StepZ, surface.OriginX, surface.OriginZ));
        SetTint();

        int instances = 0;
        foreach (var batch in batches.Values)
        {
            MakeNodes(batch);
            foreach (var (_, quads) in batch.Members) instances += System.Numerics.BitOperations.PopCount((uint)quads);
        }
        GD.Print($"terrain on the graphics processor: {batches.Count} batches, {nodes.Count} nodes, {instances} quad instances over {grid.Count} blocks, "
                 + $"chunks of {chunk} x {chunk} blocks, {arrays.Count} picture arrays, {materials.Count} materials, "
                 + string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{DataBytes / 1048576.0:0.0} MB of map data ({chain.Detail}), ")
                 + string.Create(System.Globalization.CultureInfo.InvariantCulture,
                     $"{PictureBytes.Bytes / 1048576.0:0.0} MB of pictures ({PictureCount.Pictures} and {arrays.Sum(a => a.Capacity - a.References.Count)} free layers, {PictureBytes.Spare / 1048576.0:0.0} MB; {PatternsAhead} patterns loaded ahead)"));
    }

    int ChunkOf(int b) => (b / grid.Columns / chunk) * chunkColumns + b % grid.Columns / chunk;

    /// <summary>
    /// The under-water tint's colours from the mesher's (<see cref="TerrainMesher.SetWater"/>): when the map's water preset
    /// changed.
    /// </summary>
    public void SetTint()
    {
        var (tinted, shallowColour, deepColour) = mesher.TintColours;
        RenderGlobals.Set(TintShallowGlobal, new Vector4(shallowColour.X, shallowColour.Y, shallowColour.Z, tinted ? 1 : 0));
        RenderGlobals.Set(TintDeepGlobal, new Vector4(deepColour.X, deepColour.Y, deepColour.Z, 0));
    }

    // a block's runs (terrain type, position) over its 32 cell triangles, in the order they are met, with the quads holding
    // each, and the lowest rank of its cells' patterns, which its triangles' layers are worked out against (FillLayers)
    void Classify(int b, List<(int Type, int Slot, int Quads)> runs)
    {
        var (x0, y0, x1, y1) = mesher.CellRect(b);
        int low = int.MaxValue;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                low = Math.Min(low, rank[cellPattern[y * w + x]]);
        lowRank[b] = low;
        runs.Clear();
        Span<Layer> found = stackalloc Layer[MaxLayers];
        Span<float> texels = stackalloc float[2 * QuadTexels * 4];
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                QuadLayers(x, y, low, found, texels);
                int quad = 1 << ((y - y0) * 4 + x - x0);
                for (int t = 0; t < 2; t++)
                    for (int i = 0; i < MaxLayers; i++)
                    {
                        // a drawn layer: its run (terrain type, position) holds the quad
                        if (texels[t * 8 + i] < 0) continue;
                        int bits = (int)texels[t * 8 + 4 + i];
                        int ty = bits >> 6, run = (bits >> 4) & 3, at = -1;
                        for (int r = 0; r < runs.Count; r++)
                            if (runs[r].Type == ty && runs[r].Slot == run) { at = r; break; }
                        if (at < 0) runs.Add((ty, run, quad));
                        else runs[at] = (ty, run, runs[at].Quads | quad);
                    }
            }
    }

    // a cell quad's two triangles' layer texels (four: per triangle its layers' dense patterns, -1 for none or not drawn, then
    // per layer kind + 4 corner + 16 run + 64 terrain type, exact in a float up to 2^24), the triangles' corners as
    // TerrainMesher.Triangle orders them (tables S 007fad68 / S 007fad80)
    void QuadLayers(int x, int y, int low, Span<Layer> found, Span<float> texels)
    {
        int c00 = cellPattern[y * w + x], c10 = cellPattern[y * w + x + 1];
        int c01 = cellPattern[(y + 1) * w + x], c11 = cellPattern[(y + 1) * w + x + 1];
        if ((y & 1) == 1)
        {
            TriangleLayers(c00, c10, c11, low, found, texels[..8]);
            TriangleLayers(c11, c01, c00, low, found, texels[8..]);
        }
        else
        {
            TriangleLayers(c00, c10, c01, low, found, texels[..8]);
            TriangleLayers(c01, c10, c11, low, found, texels[8..]);
        }
    }

    // one cell triangle's two texels
    void TriangleLayers(int a, int b, int c, int low, Span<Layer> found, Span<float> texels)
    {
        int count = LayersOf(a, b, c, low, found);
        for (int i = 0; i < MaxLayers; i++) { texels[i] = -1; texels[4 + i] = 0; }
        int run = 0;
        for (int i = 0; i < count; i++)
        {
            var layer = found[i];
            if (i > 0 && type[layer.Pattern] != type[found[i - 1].Pattern]) run++;
            int ty = type[layer.Pattern];
            if (ty < 0) continue;
            texels[i] = layer.Pattern;
            texels[4 + i] = layer.Kind + 4 * layer.Corner + 16 * run + 64 * ty;
        }
    }

    // the quads of the texels lx0 .. lx1, ly0 .. ly1 of tile t of the cell layers (TileLayout l: four texels per cell quad
    // across, one quad row down), made from the cells' patterns; the part past the map repeats its last quad (no shader
    // reads it)
    void FillLayers(TileLayout l, int t, Span<byte> layer, int lx0, int ly0, int lx1, int ly1)
    {
        var f = MemoryMarshal.Cast<byte, float>(layer);
        Span<Layer> found = stackalloc Layer[MaxLayers];
        int quads = l.TileWidth / QuadTexels, qx0 = t % l.Columns * quads, qy0 = t / l.Columns * l.TileHeight;
        for (int ly = ly0; ly <= ly1; ly++)
        {
            int y = Math.Min(qy0 + ly, h - 2);
            for (int lq = lx0 / QuadTexels; lq <= lx1 / QuadTexels; lq++)
            {
                int x = Math.Min(qx0 + lq, w - 2);
                int b = y / MapGeometry.BlockCells * grid.Columns + x / MapGeometry.BlockCells;
                QuadLayers(x, y, lowRank[b], found, f.Slice((ly * l.LayerWidth + lq * QuadTexels) * 4, QuadTexels * 4));
            }
        }
    }

    // a block joins its chunk's instance list of a run with the quads holding it (or changes them), or leaves it
    void Join(int b, (int Type, int Slot, int Quads) run)
    {
        int ch = ChunkOf(b);
        if (!batches.TryGetValue((ch, run.Type, run.Slot), out var batch))
        {
            batch = new Batch { Chunk = ch, Type = run.Type, Slot = run.Slot };
            batches[(ch, run.Type, run.Slot)] = batch;
            byChunk[ch].Add(batch);
        }
        int at = batch.IndexOf(b);
        if (at < 0) batch.Members.Add((b, run.Quads));
        else batch.Members[at] = (b, run.Quads);
        batch.Resized = true;
        dirty[ch] = anyDirty = true;
    }

    void Leave(int b, (int Type, int Slot) key)
    {
        int ch = ChunkOf(b);
        if (!batches.TryGetValue((ch, key.Type, key.Slot), out var batch)) return;
        int at = batch.IndexOf(b);
        if (at >= 0) batch.Members.RemoveAt(at);
        batch.Resized = true;
        dirty[ch] = anyDirty = true;
    }

    // a batch's nodes, one per level, made the first time it has members
    void MakeNodes(Batch batch)
    {
        if (batch.Multi.Length > 0 || batch.Members.Count == 0) return;
        if (Material(batch.Type, batch.Slot) is not { } material) return;
        batch.Multi = new MultiMesh[chain.Count];
        batch.Data = new float[chain.Count][];
        for (int l = 0; l < chain.Count; l++)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = templates[l],
            };
            batch.Multi[l] = mm;
            var node = new MultiMeshInstance3D
            {
                Name = $"terrain {batch.Chunk} {types.Get(batch.Type)!.Name} {batch.Slot} {l}", Multimesh = mm,
                MaterialOverride = material,
                Layers = (l < chain.MirrorLevel ? RenderLayers.TerrainFiner : RenderLayers.Terrain) | RenderLayers.Overview,
                CastShadow = batch.Slot == 0 ? cast : GeometryInstance3D.ShadowCastingSetting.Off,
            };
            root.AddChild(node);
            nodes.Add(node);
        }
        if (chain.MirrorLevel > 0)
        {
            batch.Mirror = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = templates[chain.MirrorLevel],
            };
            var node = new MultiMeshInstance3D
            {
                Name = $"terrain {batch.Chunk} {types.Get(batch.Type)!.Name} {batch.Slot} mirror", Multimesh = batch.Mirror,
                MaterialOverride = material, Layers = RenderLayers.MirrorTerrain,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            root.AddChild(node);
            mirrorNodes.Add(node);
        }
        batch.Resized = true;
        dirty[batch.Chunk] = anyDirty = true;
    }

    // a batch's instance lists sized to its members' quads (each list can hold every one: a block's level decides the list), its
    // data made with every transform the identity, and its box made from its blocks' rectangles and height ranges
    void Resize(Batch batch)
    {
        batch.Resized = false;
        var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        int capacity = 0;
        foreach (var (b, quads) in batch.Members)
        {
            capacity += System.Numerics.BitOperations.PopCount((uint)quads);
            var (rmin, rmax) = grid.Rects[b];
            min = new Vector3(Math.Min(min.X, rmin.X), Math.Min(min.Y, blockLow[b]), Math.Min(min.Z, rmin.Y));
            max = new Vector3(Math.Max(max.X, rmax.X), Math.Max(max.Y, blockHigh[b]), Math.Max(max.Z, rmax.Y));
        }
        var box = batch.Members.Count == 0 ? new Aabb()
            : new Aabb(min - new Vector3(2, 1, 2), max - min + new Vector3(4, 2, 4));
        for (int l = 0; l < batch.Multi.Length; l++)
        {
            var mm = batch.Multi[l];
            mm.InstanceCount = capacity;
            mm.VisibleInstanceCount = 0;
            mm.CustomAabb = box;
            if (batch.Data[l]?.Length != capacity * InstanceFloats) batch.Data[l] = Identities(capacity);
        }
        if (batch.Mirror is { } mirror)
        {
            mirror.InstanceCount = capacity;
            mirror.VisibleInstanceCount = 0;
            mirror.CustomAabb = box;
            if (batch.MirrorData.Length != capacity * InstanceFloats) batch.MirrorData = Identities(capacity);
        }
    }

    // an instance list's data for capacity instances, every transform the identity
    static float[] Identities(int capacity)
    {
        var data = new float[capacity * InstanceFloats];
        for (int i = 0; i < capacity; i++)
            data[i * InstanceFloats] = data[i * InstanceFloats + 5] = data[i * InstanceFloats + 10] = 1;
        return data;
    }

    // the texels lx0 .. lx1, ly0 .. ly1 of tile t of the fine vertices' heights (TileLayout l) from the surface: at the refined
    // details each with its slopes; the part past the map repeats its edge vertices
    void FillHeights(TileLayout l, int t, Span<byte> layer, int lx0, int ly0, int lx1, int ly1)
    {
        var f = MemoryMarshal.Cast<byte, float>(layer);
        int gx0 = t % l.Columns * l.TileWidth, gy0 = t / l.Columns * l.TileHeight;
        for (int ly = ly0; ly <= ly1; ly++)
        {
            int y = Math.Min(gy0 + ly, vh - 1);
            for (int lx = lx0; lx <= lx1; lx++)
            {
                int x = Math.Min(gx0 + lx, vw - 1), i = (ly * l.LayerWidth + lx) * heightTexel;
                f[i] = surface.Sample(x, y);
                if (!smooth) continue;
                var s = surface.LatticeSlopes(x, y);
                f[i + 1] = s.X; f[i + 2] = s.Y; f[i + 3] = s.Z;
            }
        }
    }

    // the texels lx0 .. lx1, ly0 .. ly1 of tile t of the fine vertices' normals (the stored ones at the faithful look, the
    // smooth surface's at the refined details)
    void FillNormals(TileLayout l, int t, Span<byte> layer, int lx0, int ly0, int lx1, int ly1)
    {
        int gx0 = t % l.Columns * l.TileWidth, gy0 = t / l.Columns * l.TileHeight;
        for (int ly = ly0; ly <= ly1; ly++)
        {
            int y = Math.Min(gy0 + ly, vh - 1);
            for (int lx = lx0; lx <= lx1; lx++)
            {
                int x = Math.Min(gx0 + lx, vw - 1), i = (ly * l.LayerWidth + lx) * 4;
                var n = smooth ? surface.SmoothNormal(x, y) : surface.StoredNormal(x, y);
                layer[i] = Byte(n.X); layer[i + 1] = Byte(n.Y); layer[i + 2] = Byte(n.Z); layer[i + 3] = 255;
            }
        }
        static byte Byte(float v) => (byte)Math.Clamp(MathF.Round((v * 0.5f + 0.5f) * 255), 0, 255);
    }

    // a block's height range: its fine vertices, from its first cell's sample vertex to its last one's, the odd rows' half
    // step included (TerrainMesher.BlocksTouching)
    void MeasureBlock(int b)
    {
        var (x0, y0, x1, y1) = mesher.CellRect(b);
        float lo = float.MaxValue, hi = float.MinValue;
        for (int vy = 4 * y0; vy <= Math.Min(vh - 1, 4 * y1); vy++)
            for (int vx = 4 * x0; vx <= Math.Min(vw - 1, 4 * x1 + 2); vx++)
            {
                float v = surface.Sample(vx, vy);
                lo = Math.Min(lo, v); hi = Math.Max(hi, v);
            }
        blockLow[b] = lo; blockHigh[b] = hi;
    }

    // a block's scale per level (TerrainLodScales.Scale; 1 without scales) into the CPU copy, the count of scales other than
    // 1 kept
    void WriteScales(int b)
    {
        var f = MemoryMarshal.Cast<byte, float>(scaleBytes.AsSpan());
        int levels = chain.Count;
        for (int l = 0; l < levels; l++)
        {
            float s = scales?.Scale(b, l) ?? 1;
            ref float texel = ref f[b * levels + l];
            scaledTexels += (s != 1 ? 1 : 0) - (texel != 1 ? 1 : 0);
            texel = s;
        }
    }

    /// <summary>
    /// The heights of an inclusive rectangle of fine vertices changed (the surface already holds them, with its normals around
    /// them): the tiles of their texels and their neighbours' are marked; <see cref="UploadHeights"/> then makes and sends them
    /// once for every rectangle of the frame, and the levelled ground shows in this frame.
    /// </summary>
    public void HeightsChanged(int vx0, int vy0, int vx1, int vy1)
    {
        heights.Mark(vx0 - 1, vy0 - 1, vx1 + 1, vy1 + 1);
        normals.Mark(vx0 - 1, vy0 - 1, vx1 + 1, vy1 + 1);
        // the boxes of the batches holding a block whose height range changed
        foreach (int b in mesher.BlocksTouching(vx0 - 1, vy0 - 1, vx1 + 1, vy1 + 1))
        {
            float lo = blockLow[b], hi = blockHigh[b];
            MeasureBlock(b);
            if (lo == blockLow[b] && hi == blockHigh[b]) continue;
            foreach (var batch in byChunk[ChunkOf(b)])
                if (batch.Multi.Length > 0 && batch.IndexOf(b) >= 0) { batch.Resized = true; dirty[batch.Chunk] = anyDirty = true; }
        }
    }

    /// <summary>
    /// The height and normal tiles the frame's <see cref="HeightsChanged"/> touched, each sent once (Godot updates a texture
    /// array a layer at a time, so the bytes moved follow the changes' size, not the map's); returns how many tiles.
    /// </summary>
    public int UploadHeights() => heights.Upload() + normals.Upload();

    /// <summary>
    /// Blocks' blend scales changed (<see cref="TerrainLodScales.Keep"/>, <see cref="TerrainLodScales.Update"/>): written,
    /// and the tiles holding them uploaded again; the selection reads them itself.
    /// </summary>
    public void ScalesChanged(IEnumerable<int> blocks)
    {
        foreach (int b in blocks)
        {
            WriteScales(b);
            int x = b % grid.Columns * chain.Count, y = b / grid.Columns;
            scaleTexture.Mark(x, y, x + chain.Count - 1, y);
        }
        scaleTexture.Upload();
        RenderGlobals.Set(ScaledGlobal, scaledTexels > 0);
    }

    /// <summary>
    /// The patterns of an inclusive rectangle of cells changed (the map holds them): a pattern new to the map gets its row
    /// and pictures, the layers of the triangles of every block holding a changed cell are worked out again, and those blocks
    /// move to the instance lists of their runs. Returns whether a pattern was new to the map.
    /// </summary>
    public bool PatternsChanged(int x0, int y0, int x1, int y1)
    {
        x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(w - 1, x1); y1 = Math.Min(h - 1, y1);
        var added = new List<int>();
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int id = map.Patterns[y * w + x];
                if (!dense.ContainsKey(id) && !added.Contains(id)) added.Add(id);
            }
        if (added.Count > 0) AddPatterns(added);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                cellPattern[y * w + x] = dense[map.Patterns[y * w + x]];
        // the blocks whose cells (their 5 x 5, the next block's first row and column included: the lowest rank) hold a changed cell
        int bx0 = Math.Max(0, (x0 - 1) / 4), by0 = Math.Max(0, (y0 - 1) / 4);
        int bx1 = Math.Min(grid.Columns - 1, x1 / 4), by1 = Math.Min(grid.Rows - 1, y1 / 4);
        var runs = new List<(int Type, int Slot, int Quads)>();
        for (int by = by0; by <= by1; by++)
            for (int bx = bx0; bx <= bx1; bx++)
            {
                int b = by * grid.Columns + bx;
                Classify(b, runs);
                foreach (var old in runsOf[b])
                    if (!runs.Exists(r => r.Type == old.Type && r.Slot == old.Slot)) Leave(b, (old.Type, old.Slot));
                foreach (var run in runs)
                    if (!runsOf[b].Contains(run)) Join(b, run);
                runsOf[b].Clear();
                runsOf[b].AddRange(runs);
            }
        // the reclassified blocks' quads: texel columns QuadTexels · 4 · bx onward, rows 4 · by onward
        layers.Mark(QuadTexels * 4 * bx0, 4 * by0, QuadTexels * 4 * (bx1 + 1) - 1, 4 * (by1 + 1) - 1);
        layers.Upload();
        foreach (var batch in batches.Values) MakeNodes(batch);
        return added.Count > 0;
    }

    // patterns (map ids) new to the table: their rows, and their pictures in the arrays
    void AddPatterns(List<int> added)
    {
        int start = ids.Count;
        foreach (int id in added) { dense[id] = ids.Count; ids.Add(id); }
        Array.Resize(ref rank, ids.Count);
        Array.Resize(ref order, ids.Count);
        Array.Resize(ref type, ids.Count);
        Array.Resize(ref hasMask, ids.Count);
        Array.Resize(ref table, ids.Count * RowTexels * 4);
        // the pictures first: a row names where they lie
        var references = new List<string>();
        for (int d = start; d < ids.Count; d++)
        {
            if (!mesher.Records.TryGetValue(ids[d], out var r) || r.Pattern is not { } def || types.Get(def.Type) is null) continue;
            var tex = r.TextureSource ?? def;
            Want(tex.Texture);
            Want(tex.Normal);
            if (def.ParallaxHeight > 0) Want(tex.Depth);
            if (def.Transition >= 0 && def.Transition < masks.Count) Want(masks[def.Transition]);
        }
        void Want(string? reference)
        {
            if (!string.IsNullOrWhiteSpace(reference) && !pictureOf.ContainsKey(reference) && !references.Contains(reference, StringComparer.OrdinalIgnoreCase))
                references.Add(reference);
        }
        PlacePictures(references);
        for (int d = start; d < ids.Count; d++) WriteRow(d);
        var old = patterns;
        patterns = ImageTexture.CreateFromImage(Image.CreateFromData(RowTexels, ids.Count, false, Image.Format.Rgbaf,
            MemoryMarshal.AsBytes(table.AsSpan()).ToArray()));
        RenderGlobals.Set(PatternsGlobal, patterns);
        old?.Dispose();
    }

    // a pattern's table row (gpu.gdshaderinc tg_layer, tg_mask_half) and its rank, record order, type and mask for the layer rule
    void WriteRow(int d)
    {
        var record = mesher.Records.TryGetValue(ids[d], out var r) ? r : null;
        rank[d] = record?.Rank ?? -1;
        order[d] = record?.Order ?? -1;
        type[d] = -1;
        hasMask[d] = false;
        Span<float> row = table.AsSpan(d * RowTexels * 4, RowTexels * 4);
        row.Fill(-1);
        row[16] = row[17] = row[18] = row[19] = 0;
        if (record?.Pattern is not { } def || types.Get(def.Type) is not { } drawn) return;
        // a type the table lacks is drawn as its default (TerrainTypes.Default): the runs and the row carry the default's number
        type[d] = drawn.Id;
        var tex = record.TextureSource ?? def;
        (int Array, int Layer) none = (-1, -1);
        (int Array, int Layer) Of(string? reference) =>
            reference is not null && pictureOf.TryGetValue(reference, out var at) ? at : none;
        var diffuse = Of(tex.Texture);
        var normal = Of(tex.Normal);
        var depth = def.ParallaxHeight > 0 ? Of(tex.Depth) : none;
        var mask = def.Transition >= 0 && def.Transition < masks.Count ? Of(masks[def.Transition]) : none;
        hasMask[d] = mask.Array >= 0;
        if (!hasMask[d]) note($"pattern {def.Name}: no transition mask (index {def.Transition}): its blend layers are not drawn");
        row[0] = diffuse.Array; row[1] = diffuse.Layer; row[2] = normal.Array; row[3] = normal.Layer;
        row[4] = depth.Array; row[5] = depth.Layer; row[6] = mask.Array; row[7] = mask.Layer;
        row[8] = def.TexScale[0]; row[9] = def.TexScale[1]; row[10] = def.NrmScale[0]; row[11] = def.NrmScale[1];
        row[12] = def.SpecularIntensity; row[13] = def.SpecularPower; row[14] = def.ParallaxHeight; row[15] = drawn.Id;
        if (hasMask[d])
        {
            var key = arrays[mask.Array].Key;
            row[16] = 0.5f / key.W; row[17] = 0.5f / key.H;
        }
    }

    // pictures new to the arrays, each read into an image and put into the array of its size and format (a compressed
    // picture under CompressedMinTexels and every uncompressed one as RGBA8): into a free layer of the array's texture when
    // it has one, else the array is made again from its files with free layers after them (SpareLayers). Past PictureSlots
    // arrays a picture is scaled into the RGBA8 array nearest its size (reported)
    void PlacePictures(List<string> references)
    {
        var grown = new Dictionary<int, List<(string Reference, Image Image)>>();
        foreach (var reference in references)
        {
            if (Read(reference) is not { } img) continue;
            var key = (img.GetWidth(), img.GetHeight(), img.GetFormat());
            int a = arrays.FindIndex(x => x.Key == key);
            if (a < 0 && arrays.Count < PictureSlots)
            {
                a = arrays.Count;
                arrays.Add(new PictureArray { Key = key });
            }
            if (a < 0)
            {
                a = Enumerable.Range(0, arrays.Count).Where(i => arrays[i].Key.F == Image.Format.Rgba8)
                    .DefaultIfEmpty(-1).MinBy(i => i < 0 ? int.MaxValue : Math.Abs(arrays[i].Key.W - key.Item1));
                if (a < 0)
                {
                    note($"{reference}: more than {PictureSlots} picture sizes and formats and no RGBA8 array to scale it into: not drawn");
                    continue;
                }
                note($"{reference}: more than {PictureSlots} picture sizes and formats: scaled from {key.Item1} x {key.Item2} {key.Item3} "
                     + $"to {arrays[a].Key.W} x {arrays[a].Key.H}");
                img = Fit(img, arrays[a].Key);
            }
            pictureOf[reference] = (a, arrays[a].References.Count);
            arrays[a].References.Add(reference);
            if (!grown.TryGetValue(a, out var list)) grown[a] = list = new();
            list.Add((reference, img));
        }
        foreach (var (a, fresh) in grown)
        {
            var arr = arrays[a];
            // room in the texture: each new picture into its layer, nothing else changes
            if (arr.Texture is not null && arr.References.Count <= arr.Capacity)
            {
                foreach (var (reference, img) in fresh) arr.Texture.UpdateLayer(img, arr.References.IndexOf(reference));
                PicturesPlaced += fresh.Count;
                continue;
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var images = new Godot.Collections.Array<Image>();
            foreach (var reference in arr.References)
            {
                int f = fresh.FindIndex(x => x.Reference == reference);
                var img = f >= 0 ? fresh[f].Image : Read(reference) is { } again ? Fit(again, arr.Key) : null;
                images.Add(img ?? Image.CreateEmpty(arr.Key.W, arr.Key.H, true, Image.Format.Rgba8));
            }
            // the free layers after them, in the pictures' own size, format and mipmaps (their content is never sampled); an
            // array that ran out of them during play gets twice as many
            arr.LayerBytes = images[0].GetDataSize();
            arr.Spare = arr.Texture is null ? TerrainLayer.PictureSpareLayers(arr.LayerBytes) : Math.Max(TerrainLayer.PictureSpareLayers(arr.LayerBytes), arr.Spare * 2);
            for (int i = 0; i < arr.Spare; i++) images.Add((Image)images[0].Duplicate());
            var texture = new Texture2DArray();
            var err = texture.CreateFromImages(images);
            if (err != Error.Ok) note($"terrain picture array {a} ({arr.Key.W} x {arr.Key.H} {arr.Key.F}): {err}");
            var old = arr.Texture;
            arr.Texture = texture;
            arr.Capacity = images.Count;
            RenderGlobals.Set(PicturesGlobal(a), texture);
            if (old is not null)
            {
                old.Dispose();
                ArraysRemade++;
                GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"terrain: picture array {a} ({arr.Key.W} x {arr.Key.H} {arr.Key.F}) made again in {sw.Elapsed.TotalMilliseconds:0.0} ms: {arr.References.Count} pictures, {arr.Spare} free layers, {arr.Capacity * arr.LayerBytes / 1048576.0:0.0} MB"));
            }
        }
    }

    /// <summary>
    /// How many pictures went into a free layer of their array after the arrays were made, and how many times an array
    /// without one was made again (<see cref="TerrainLayer.PictureSpareLayers"/>).
    /// </summary>
    public int PicturesPlaced { get; private set; }

    /// <inheritdoc cref="PicturesPlaced"/>
    public int ArraysRemade { get; private set; }

    /// <summary>
    /// The video memory of the picture arrays, and the part of it their free layers take.
    /// </summary>
    public (long Bytes, long Spare) PictureBytes =>
        (arrays.Sum(a => a.Capacity * a.LayerBytes), arrays.Sum(a => (a.Capacity - a.References.Count) * a.LayerBytes));

    // a picture in an array's size and format: as it is when it already has them, else as RGBA8 scaled to the size
    static Image Fit(Image img, (int W, int H, Image.Format F) key)
    {
        if (img.GetWidth() == key.W && img.GetHeight() == key.H && img.GetFormat() == key.F) return img;
        if (img.IsCompressed()) img.Decompress();
        if (img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8);
        img.ClearMipmaps();
        img.Resize(key.W, key.H, Image.Interpolation.Bilinear);
        img.GenerateMipmaps();
        return img;
    }

    /// <summary>
    /// The layers of a cell triangle with corner patterns <paramref name="a"/>, <paramref name="b"/>, <paramref name="c"/>
    /// (dense indices, in <see cref="TerrainMesher.Triangle"/>'s corner order) in drawing order (<see cref="TerrainMesher.PatchesOf"/>):
    /// the solid one, the lowest rank, of equal ranks the last in record order; then a blend layer for each pattern at one or
    /// two corners whose rank is not the block's lowest and that has a transition mask, in record order, centred on the corner
    /// holding it (one corner) or the one without it (two corners). Returns their count.
    /// </summary>
    int LayersOf(int a, int b, int c, int blockLowest, Span<Layer> layers)
    {
        int solid = a;
        if (rank[b] < rank[solid] || (rank[b] == rank[solid] && order[b] > order[solid])) solid = b;
        if (rank[c] < rank[solid] || (rank[c] == rank[solid] && order[c] > order[solid])) solid = c;
        layers[0] = new Layer(solid, 0, 0);
        int count = 1;
        Span<int> corners = stackalloc int[] { a, b, c };
        Span<int> dp = stackalloc int[3];
        Span<int> dn = stackalloc int[3];
        int nd = 0;
        foreach (int p in corners)
        {
            int at = dp[..nd].IndexOf(p);
            if (at >= 0) { dn[at]++; continue; }
            dp[nd] = p; dn[nd] = 1; nd++;
        }
        for (int i = 1; i < nd; i++)
            for (int j = i; j > 0 && order[dp[j]] < order[dp[j - 1]]; j--)
            {
                (dp[j], dp[j - 1]) = (dp[j - 1], dp[j]);
                (dn[j], dn[j - 1]) = (dn[j - 1], dn[j]);
            }
        for (int d = 0; d < nd; d++)
        {
            if (dn[d] == 3 || rank[dp[d]] == blockLowest || !hasMask[dp[d]]) continue;
            int corner = 0;
            for (int k = 0; k < 3; k++)
                if ((corners[k] == dp[d]) == (dn[d] == 1)) corner = k;
            layers[count++] = new Layer(dp[d], dn[d], corner);
        }
        return count;
    }

    /// <summary>
    /// Chooses the levels from the eye and moves the blocks whose level or stitching changed to their other instance lists;
    /// fills the lists a map change touched.
    /// </summary>
    public void Update(System.Numerics.Vector2 eye)
    {
        if (selector.Update(eye) || first)
        {
            var levels = selector.Levels;
            var stitch = selector.Stitch;
            for (int b = 0; b < shown.Length; b++)
            {
                if (levels[b] == shown[b] && stitch[b] == shownStitch[b] && !first) continue;
                shown[b] = levels[b];
                shownStitch[b] = stitch[b];
                dirty[ChunkOf(b)] = anyDirty = true;
            }
            first = false;
        }
        if (!anyDirty) return;
        anyDirty = false;
        int last = chain.Count - 1;
        for (int ch = 0; ch < dirty.Length; ch++)
        {
            if (!dirty[ch]) continue;
            dirty[ch] = false;
            foreach (var batch in byChunk[ch])
            {
                if (batch.Multi.Length == 0) continue;
                if (batch.Resized) Resize(batch);
                Array.Clear(counts);
                int mirrored = 0;
                foreach (var (b, quads) in batch.Members)
                {
                    int l = Math.Clamp(shown[b], 0, last);
                    var data = batch.Data[l];
                    float bx = b % grid.Columns, by = b / grid.Columns, packed = l + 8 * shownStitch[b];
                    // a block drawn finer than the fine grid: the mirror's list holds it as the mirror draws it
                    var (ml, ms) = chain.InMirror(l, shownStitch[b]);
                    bool mirror = ml != l;
                    float mirrorPacked = ml + 8 * ms;
                    for (int q = 0; q < 16; q++)
                    {
                        if ((quads & (1 << q)) == 0) continue;
                        int at = counts[l]++ * InstanceFloats + 12;
                        data[at] = bx; data[at + 1] = by; data[at + 2] = packed; data[at + 3] = q;
                        if (!mirror) continue;
                        at = mirrored++ * InstanceFloats + 12;
                        batch.MirrorData[at] = bx; batch.MirrorData[at + 1] = by; batch.MirrorData[at + 2] = mirrorPacked; batch.MirrorData[at + 3] = q;
                    }
                }
                for (int l = 0; l <= last; l++)
                {
                    if (batch.Data[l].Length > 0) RenderingServer.MultimeshSetBuffer(batch.Multi[l].GetRid(), batch.Data[l]);
                    batch.Multi[l].VisibleInstanceCount = counts[l];
                }
                if (batch.Mirror is { } mm)
                {
                    if (batch.MirrorData.Length > 0) RenderingServer.MultimeshSetBuffer(mm.GetRid(), batch.MirrorData);
                    mm.VisibleInstanceCount = mirrored;
                }
            }
        }
    }

    /// <summary>
    /// Whether the opaque runs cast shadows (the shadow quality level, <see cref="ShadowCasters.Landscape"/>).
    /// </summary>
    public void SetShadowCast(GeometryInstance3D.ShadowCastingSetting cast)
    {
        this.cast = cast;
        foreach (var node in nodes)
            if (node is MultiMeshInstance3D mi && mi.MaterialOverride is ShaderMaterial m && (int)m.GetShaderParameter("run_slot") == 0)
                mi.CastShadow = cast;
    }

    /// <summary>
    /// Swaps every material's shader for the reflection mode's (a type that reflects names other wrappers per mode).
    /// </summary>
    public void SetReflections(ReflectionMode mode)
    {
        if (mode == reflections) return;
        reflections = mode;
        foreach (var ((t, slot), material) in materials)
            if (ShaderOf(types.Get(t)!, slot) is { } shader) material.Shader = shader;
    }

    // the material of a terrain type's run at a position: the type's solid wrapper for the first, opaque run, its blend
    // wrapper for the later ones, which draw in order after it and before the streets; the chain of levels as its uniforms
    ShaderMaterial? Material(int t, int slot)
    {
        if (materials.TryGetValue((t, slot), out var m)) return m;
        var tt = types.Get(t)!;
        if (ShaderOf(tt, slot) is not { } shader) return null;
        m = new ShaderMaterial { Shader = shader };
        m.RenderPriority = slot == 0 ? DrawOrder.TerrainSolid : Math.Min(DrawOrder.BlendLayersFirst + slot - 1, DrawOrder.BlendLayersLast);
        m.SetShaderParameter("run_slot", slot);
        m.SetShaderParameter("run_type", t);
        var levels = new Vector4[MaxChain];
        for (int l = 0; l < chain.Count; l++)
            levels[l] = new Vector4(chain.Resolutions[l], chain.Morph[l].Start, chain.Morph[l].End, 0);
        m.SetShaderParameter("tg_chain", levels);
        m.SetShaderParameter("tg_levels", chain.Count);
        if (tt.EnvironmentCube)
        {
            var cube = rc.Cubemap(environmentCube);
            m.SetShaderParameter("env_cube", cube is null ? default : Variant.From(cube));
            m.SetShaderParameter("has_env_cube", cube is not null);
        }
        materials[(t, slot)] = m;
        return m;
    }

    // a type's wrapper for a run position in the current reflection mode, read as text and compiled with TERRAIN_GPU defined
    // after its shader_type line; its relative includes are written against its own vfs:// folder, as the vfs:// loader does
    Shader? ShaderOf(TerrainType tt, int slot)
    {
        var path = tt.ShaderFor(slot == 0 ? "solid" : "blend", reflections, out _);
        if (path is null) return null;
        if (shaders.TryGetValue(path, out var cached)) return cached;
        if (rc.Vfs.Resolve(path, AssetKinds.Shader) is not { } entry)
        {
            note($"{path}: not found");
            return null;
        }
        string text = System.Text.Encoding.UTF8.GetString(rc.Vfs.ReadAllBytes(entry));
        int at = text.IndexOf("shader_type", StringComparison.Ordinal);
        int end = at < 0 ? -1 : text.IndexOf('\n', at);
        if (end < 0)
        {
            note($"{path}: no shader_type line");
            return null;
        }
        text = text[..(end + 1)] + "#define TERRAIN_GPU\n" + text[(end + 1)..];
        var vfsPath = VfsResourceLoader.PathOf(entry.Path);
        var shader = new Shader { Code = ShaderIncludeLines.MakeAbsolute(text, vfsPath.GetBaseDir(), out _) };
        shaders[path] = shader;
        return shader;
    }

    // a picture as the array takes it: the file's format for a compressed one of at least CompressedMinTexels texels, RGBA8
    // otherwise; a full mipmap chain either way
    Image? Read(string reference)
    {
        if (rc.Find(reference, AssetKinds.Texture) is not { } entry)
        {
            note($"{reference}: not found");
            return null;
        }
        Image? img;
        try { img = GodotLoaders.DecodePicture(LogicalPath.Extension(entry.Path), rc.Vfs.ReadAllBytes(entry)); }
        catch (InvalidDataException e)
        {
            note($"{reference}: {e.Message}");
            return null;
        }
        if (img is null)
        {
            note($"{reference}: not a picture");
            return null;
        }
        bool compressed = img.IsCompressed();
        if (compressed && (img.GetWidth() * img.GetHeight() < CompressedMinTexels || !img.HasMipmaps()))
        {
            img.Decompress();
            compressed = false;
        }
        if (!compressed && img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8);
        if (!img.HasMipmaps()) img.GenerateMipmaps();
        return img;
    }

    /// <summary>
    /// A cell quad's two triangles at a level of <paramref name="n"/> subdivisions per cell edge: each triangle's lattice (i, j),
    /// i + j ≤ n, as <see cref="TerrainMesher.BuildBlock"/> lays it, with VERTEX = (i, t, j) for triangle t of the quad; the
    /// shader places it between the triangle's corners. Every cell triangle in <see cref="TerrainMesher.Triangle"/>'s corner
    /// order turns the same way (Godot's front faces are clockwise from above, as TerrainMesher's), so one index list serves all.
    /// </summary>
    static ArrayMesh Template(int n)
    {
        var verts = new List<Vector3>();
        var idx = new List<int>();
        for (int t = 0; t < 2; t++)
        {
            int start = verts.Count;
            for (int j = 0; j <= n; j++)
                for (int i = 0; i <= n - j; i++)
                    verts.Add(new Vector3(i, t, j));
            int L(int i, int j) => start + j * (2 * n + 3 - j) / 2 + i;
            void Tri(int x, int y, int z)
            {
                idx.Add(x); idx.Add(z); idx.Add(y);
            }
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n - j; i++)
                {
                    Tri(L(i, j), L(i + 1, j), L(i, j + 1));
                    if (i + j < n - 1) Tri(L(i + 1, j), L(i + 1, j + 1), L(i, j + 1));
                }
        }
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    /// <summary>
    /// Whether every cell triangle in <see cref="TerrainMesher.Triangle"/>'s corner order turns the same way in Godot's axes
    /// (the template's one index list relies on it): the four kinds (even and odd rows, triangles 0 and 1) checked.
    /// </summary>
    public static bool OneWinding()
    {
        int sign = 0;
        for (int y = 0; y < 2; y++)
            for (int t = 0; t < 2; t++)
            {
                var c = TerrainMesher.Triangle(0, y, t);
                var a = TerrainMesher.Corner(c[0]); var b = TerrainMesher.Corner(c[1]); var cc = TerrainMesher.Corner(c[2]);
                // Godot's x, z = grid u, −row: the cross product's y
                float cross = (b.X - a.X) * (-(cc.Y - a.Y)) - (-(b.Y - a.Y)) * (cc.X - a.X);
                int s = Math.Sign(-cross);
                if (sign == 0) sign = s;
                else if (s != sign) return false;
            }
        return true;
    }

    public void Dispose()
    {
        foreach (var node in nodes.Concat(mirrorNodes))
            if (GodotObject.IsInstanceValid(node)) node.QueueFree();
        nodes.Clear();
        mirrorNodes.Clear();
        foreach (var (name, _, value) in Globals) RenderGlobals.Set(name, value);
        heights.Dispose(); normals.Dispose(); layers.Dispose(); scaleTexture.Dispose(); patterns?.Dispose();
        foreach (var a in arrays) a.Texture?.Dispose();
        foreach (var t in templates) t.Dispose();
        foreach (var m in materials.Values) m.Dispose();
        foreach (var s in shaders.Values) s.Dispose();
    }
}

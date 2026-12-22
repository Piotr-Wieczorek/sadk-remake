using Godot;
using Core.Game.Rendering.Terrain;
using Sadk.Presentation.Rendering;
using GlobalType = Godot.RenderingServer.GlobalShaderParameterType;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// core.game's map of the ground the house decals cover (<see cref="PlotCover"/>; docs/remake/renderer.md §8.2, the remake's
/// own): <see cref="PlotCoverTexels"/> as an R8 texture array of tiles (<see cref="TileLayout"/>, renderer.md §10.6) in the
/// globals <see cref="TextureGlobal"/>, <see cref="TilesGlobal"/>, <see cref="MappingGlobal"/> and <see cref="OnGlobal"/>
/// (core.game's, <c>shaders/buildings/plot_cover.gdshaderinc</c>), which the streets are cut off by. The texture starts blank;
/// the tiles a plot that comes, goes or moves reaches are rastered again from the plots on the shown map's
/// <see cref="MapData.PlotCover"/>, by one job at a time on a worker, which makes each tile's layer there (in one working
/// layer kept for the shown map), and the layers are put in on the main thread. No texels are kept on the CPU, and a change
/// sends only its tiles.
/// </summary>
public sealed class PlotCoverLayer : IMapLayer
{
    /// <summary>
    /// The globals the cover's readers use (declared by core.game when it loads): the texture array, its tiles' shape
    /// (<see cref="TileLayout.Shape"/>), the mapping from world x, z and the switch.
    /// </summary>
    public const string TextureGlobal = "sadk_plot_cover", TilesGlobal = "sadk_plot_cover_tiles", MappingGlobal = "sadk_plot_cover_map",
        OnGlobal = "sadk_plot_cover_on";

    /// <summary>
    /// The cover's globals with their values before a map sets them (the ground the house decals cover, renderer.md §8.2, read
    /// by the streets' shader).
    /// </summary>
    public static IReadOnlyList<RenderGlobals.Global> Globals => new RenderGlobals.Global[]
    {
        new(TextureGlobal, GlobalType.Sampler2Darray, default(Variant)),
        new(TilesGlobal, GlobalType.Ivec4, new Vector4I(1, 1, 1, 1)),
        new(MappingGlobal, GlobalType.Vec4, new Vector4(0, 0, 0, 0)),
        new(OnGlobal, GlobalType.Bool, false),
    };

    /// <summary>
    /// A tile's side in texels, before the device's layer limit makes it larger (<see cref="TileLayout.Fit"/>) [the remake's
    /// own: a tile's layer is 66 KB, a plot reaches one to four of them].
    /// </summary>
    public const int TileSide = 256;

    /// <summary>
    /// A tile's border in texels: the filtered read at a seam takes its neighbour's texel (the texture has no mipmaps).
    /// </summary>
    public const int Border = 1;

    MapData? map;
    PlotCoverTexels? texels;
    TiledTexture? texture;
    // the tiles to raster again, each once
    readonly List<int> pending = new();
    bool[] marked = [];
    // the working layer every job of the shown map rasters its tiles in, one job at a time (Godot copies it into each tile's
    // image); a job abandoned with its map keeps the array it was given
    byte[] layerBytes = [];
    Terrain.WorkerJob<(int[] Tiles, Image[] Layers)>? job;

    public string Name => "core.game.plotcover";

    /// <summary>
    /// The texels of the shown map, null while none is shown.
    /// </summary>
    public PlotCoverTexels? Texels => texels;

    /// <summary>
    /// How the shown map's cover lies in its texture's layers, null while none is shown.
    /// </summary>
    public TileLayout? Layout => texture?.Layout;

    /// <summary>
    /// Whether a job runs or changes wait for one.
    /// </summary>
    public bool Pending => job is not null || pending.Count > 0;

    public void Show(MapRenderer renderer, MapData map)
    {
        this.map = map;
        texels = PlotCoverTexels.For(map.Geometry);
        var layout = TileLayout.Fit(texels.Width, texels.Height, Image.Format.R8, 1, TileSide, TileSide, Border, false, TileLayout.MostLayers());
        texture = new TiledTexture(layout);
        marked = new bool[layout.Count];
        layerBytes = new byte[layout.LayerBytes];
        // a blank texture is no cover: only the tiles the plots already claimed reach are rastered
        foreach (var s in map.PlotCover.Shapes) OnChanged(s.Box);
        map.PlotCover.Changed += OnChanged;
        RenderGlobals.Set(TextureGlobal, texture.Texture);
        RenderGlobals.Set(TilesGlobal, layout.Shape);
        RenderGlobals.Set(MappingGlobal, texels.Mapping);
        RenderGlobals.Set(OnGlobal, true);
    }

    public void Clear()
    {
        if (map is not null) map.PlotCover.Changed -= OnChanged;
        map = null;
        texels = null;
        RenderGlobals.Set(OnGlobal, false);
        texture = null;
        // a running job is left to finish unseen
        job?.Abandon();
        job = null;
        pending.Clear();
        marked = [];
        layerBytes = [];
    }

    public void Frame(double delta)
    {
        if (texels is null || map is null || texture is null) return;
        if (job is { IsCompleted: true } done)
        {
            job = null;
            if (done.Error is { } e) GD.PrintErr($"core.game.plotcover: rastering the plots failed: {e}");
            else
                for (int i = 0; i < done.Result.Tiles.Length; i++) texture.Put(done.Result.Tiles[i], done.Result.Layers[i]);
        }
        if (job is not null || pending.Count == 0) return;
        StartJob(texels, map, texture);
    }

    // the waiting tiles rastered again on a worker. A method of its own: the worker's lambda makes its closure where the method
    // that holds it begins, and Frame runs every frame
    void StartJob(PlotCoverTexels cover, MapData map, TiledTexture texture)
    {
        var tiles = pending.ToArray();
        pending.Clear();
        foreach (int t in tiles) marked[t] = false;
        var layout = texture.Layout;
        var bytes = layerBytes;
        // the plots that reach each tile's layer, taken on the main thread (the plot list is the main thread's)
        var shapes = new List<PlotCover.Shape>[tiles.Length];
        var slot = new Dictionary<int, int>(tiles.Length);
        for (int i = 0; i < tiles.Length; i++) { shapes[i] = new List<PlotCover.Shape>(); slot[tiles[i]] = i; }
        foreach (var s in map.PlotCover.Shapes)
        {
            var r = cover.TexelsOf(s.Box);
            var (tx0, ty0, tx1, ty1) = layout.TilesOf(r.I0, r.J0, r.I1, r.J1);
            for (int ty = ty0; ty <= ty1; ty++)
                for (int tx = tx0; tx <= tx1; tx++)
                    if (slot.TryGetValue(ty * layout.Columns + tx, out int k)) shapes[k].Add(s);
        }
        job = Terrain.WorkerJob<(int[], Image[])>.Start(Terrain.GodotTerrainWorkers.Shared, "plot cover", () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var layers = new Image[tiles.Length];
            int plots = 0;
            for (int i = 0; i < tiles.Length; i++)
            {
                cover.Layer(shapes[i], layout, tiles[i], bytes);
                layers[i] = Image.CreateFromData(layout.LayerWidth, layout.LayerHeight, false, Image.Format.R8, bytes);
                plots += shapes[i].Count;
            }
            GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"core.game.plotcover: {tiles.Length} tiles rastered from {plots} plots in {sw.Elapsed.TotalMilliseconds:0.0} ms on a worker"));
            return (tiles, layers);
        });
    }

    // a plot came, went or moved: the tiles its texels reach are rastered again
    void OnChanged(Rect2 box)
    {
        if (texels is null || texture is null) return;
        var r = texels.TexelsOf(box);
        var layout = texture.Layout;
        var (tx0, ty0, tx1, ty1) = layout.TilesOf(r.I0, r.J0, r.I1, r.J1);
        for (int ty = ty0; ty <= ty1; ty++)
            for (int tx = tx0; tx <= tx1; tx++)
            {
                int t = ty * layout.Columns + tx;
                if (marked[t]) continue;
                marked[t] = true;
                pending.Add(t);
            }
    }

    public void Report(List<string> lines)
    {
        if (texels is null || map is null || texture is null) return;
        var l = texture.Layout;
        lines.Add($"plot cover: {map.PlotCover.Count} plots over {texels.Width} x {texels.Height} texels ({texels.Texel:0.##} units) in {l.Count} tiles of {l.TileWidth} x {l.TileHeight}");
    }
}

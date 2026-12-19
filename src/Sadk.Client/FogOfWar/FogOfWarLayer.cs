using System.Diagnostics;
using Godot;
using Core.Game.Rendering.Terrain;
using Sadk.Engine.Simulation;
using GlobalType = Godot.RenderingServer.GlobalShaderParameterType;

namespace Core.Game.Rendering.FogOfWar;

/// <summary>
/// The fog of war of a match (docs/remake/renderer.md §4.5; sadk-resurrected docs/sim/rendering.md §3.7): the viewing
/// player's exploration (<see cref="MapData.ViewingPlayer"/>) as the original's overlay and block flags
/// (<see cref="FogOfWarGrid"/>), handed to every world shader as global textures. The shaders read them through
/// <c>shaders/fow/fow.gdshaderinc</c>: the terrain, the water and everything standing on the map are darkened by the
/// original's <c>CalcFOW</c>; map objects and goods piles of blocks not revealed, and characters, animals and ships on
/// cells not explored, are not drawn. Buildings follow their own rule on the CPU (<see cref="Buildings.BuildingLayer"/>).
/// <para>
/// The textures are filled once when the map is shown and updated only for the exploration changes of the viewing player
/// (<see cref="MapChangeRelay"/>, the original's <c>CMapRenderer::OnVisibilityRegionChanged</c> S 00688d40): the cells of
/// the rectangle are read, and the overlay's tiles whose texels changed (one byte per texel) and the block mask's tiles
/// around a revealed block are sent again: both are texture arrays of tiles (<see cref="TiledTexture"/>, renderer.md §10.6),
/// the overlay's with a border of one texel for its bilinear read. Without a viewing player (the map view) or with <see cref="RenderSettings.FogOfWar"/> off, the
/// shaders show the whole map.
/// </para>
/// </summary>
public sealed class FogOfWarLayer : IMapLayer, IMapChangeListener, IFogOfWar
{
    /// <summary>
    /// The globals the layer sets and <c>fow.gdshaderinc</c> reads: the overlay (R8, bilinear, the original's sampler 3) and
    /// its tiles' shape (<see cref="TileLayout.Shape"/>), the noise (the original's sampler 6), the block mask (R8) and its
    /// tiles' shape, the overlay's mapping from the original's world x, z (<c>u = x · .x + .y</c>, <c>v = z · .z + .w</c>), the
    /// cells' grid (origin x, origin z, step x, step z, the original's axes) and the switch.
    /// </summary>
    public const string OverlayGlobal = "sadk_fow_tex", OverlayTilesGlobal = "sadk_fow_tiles", NoiseGlobal = "sadk_fow_noise",
        BlocksGlobal = "sadk_fow_blocks", BlockTilesGlobal = "sadk_fow_block_tiles", MappingGlobal = "sadk_fow_map",
        GridGlobal = "sadk_fow_grid", OnGlobal = "sadk_fow_on";

    /// <summary>
    /// A tile of the overlay: a chunk of the terrain's (<see cref="TerrainGpu.ChunkBlocks"/> blocks of 4 cells, two texels a
    /// cell across), and of the block mask: the blocks of 16 chunks across and down [the remake's own].
    /// </summary>
    const int OverlayTileWidth = 2 * TerrainGpu.ChunkBlocks * MapGeometry.BlockCells, OverlayTileHeight = TerrainGpu.ChunkBlocks * MapGeometry.BlockCells,
        BlockTile = 16 * TerrainGpu.ChunkBlocks;

    /// <summary>
    /// The noise texture of the edge: <c>TerrainMesh::Create</c> S 006c0ec0 loads it into its second texture, bound to stage 6
    /// (<c>TerrainMesh::BindOverlayTextures</c> S 006bf390).
    /// </summary>
    public const string NoiseTexture = "[data]/map/textures/fow_noise.tga";

    /// <summary>
    /// The globals with their neutral values (no fog), which core.game declares when it loads.
    /// </summary>
    public static IReadOnlyList<(string Name, GlobalType Type, Variant Value)> Globals { get; } = new (string, GlobalType, Variant)[]
    {
        (OverlayGlobal, GlobalType.Sampler2Darray, default(Variant)),
        (OverlayTilesGlobal, GlobalType.Ivec4, new Vector4I(1, 1, 1, 1)),
        (NoiseGlobal, GlobalType.Sampler2D, default(Variant)),
        (BlocksGlobal, GlobalType.Sampler2Darray, default(Variant)),
        (BlockTilesGlobal, GlobalType.Ivec4, new Vector4I(1, 1, 1, 1)),
        (MappingGlobal, GlobalType.Vec4, new Vector4(0, 0.5f, 0, 0.5f)),
        (GridGlobal, GlobalType.Vec4, new Vector4(0, 0, 1, 1)),
        (OnGlobal, GlobalType.Bool, false),
    };

    MapRenderer? renderer;
    MapData? map;
    FogOfWarGrid? grid;
    TiledTexture? overlay, blocks;
    readonly List<string> report = new();

    public string Name => "core.game.fogofwar";

    /// <summary>
    /// The viewing player's exploration, or null without one.
    /// </summary>
    public FogOfWarGrid? Grid => grid;

    public bool HasViewer => grid is not null;

    /// <summary>
    /// Whether the fog of war is shown: a viewing player and the setting on.
    /// </summary>
    public bool Active => grid is not null && renderer is not null && renderer.Settings.FogOfWar && suspensions == 0;

    int suspensions;

    /// <summary>
    /// The fog of war is not drawn until the returned handle is disposed (several may stand): the original's
    /// <c>CLandscape::SetFogOfWarOverlay(0)</c> S 0068a120, which shows the whole map while a cinematic plays. The exploration
    /// goes on underneath.
    /// </summary>
    [Sadk.Engine.ModApi]
    public IDisposable Suspend()
    {
        suspensions++;
        ApplySettings();
        return new Undo(() =>
        {
            suspensions--;
            ApplySettings();
        });
    }

    public bool IsExplored(int x, int y) => grid is null || grid.IsExplored(x, y);

    /// <summary>
    /// Whether a cell is drawn as explored: always without the fog of war.
    /// </summary>
    public bool ShowsCell(int x, int y) => !Active || grid!.IsExplored(x, y);

    /// <summary>
    /// Whether a cell's block is drawn as revealed: always without the fog of war.
    /// </summary>
    public bool ShowsBlockOf(int x, int y) => !Active || grid!.IsBlockRevealed(x, y);

    /// <summary>
    /// Whether a block is drawn as revealed: always without the fog of war.
    /// </summary>
    public bool ShowsBlock(int blockX, int blockY) => !Active || grid!.IsRevealed(blockX, blockY);

    /// <summary>
    /// Raised after blocks of the viewing player were revealed and when the fog of war is switched on or off (the setting,
    /// <see cref="Suspend"/>), so the layers that hide whole batches by it (renderer.md §4.5) test them again.
    /// </summary>
    public event Action? Changed;

    // whether the fog of war was drawn when Changed was last raised
    bool wasActive;

    /// <summary>
    /// The exploration changes taken, the tiles sent and the time spent on them (reading the cells and uploading the tiles),
    /// for the statistics.
    /// </summary>
    public (int Changes, int Uploads, double Milliseconds) Counters => (changes, uploads, ticks * 1000.0 / Stopwatch.Frequency);
    int changes, uploads;
    long ticks;

    public void ProvideServices(RenderServices services) => services.Provide<IFogOfWar>(this);

    public void Show(MapRenderer renderer, MapData map)
    {
        this.renderer = renderer;
        this.map = map;
        report.Clear();
        int player = map.ViewingPlayer;
        if (player < 0 || player >= map.Map.Exploration.Length)
        {
            RenderGlobals.Set(OnGlobal, false);
            return;
        }
        var g = map.Geometry;
        int w = map.Map.Width, h = map.Map.Height;
        long start = Stopwatch.GetTimestamp();
        grid = new FogOfWarGrid(w, h);
        grid.Rebuild(Reader(player));
        int most = TileLayout.MostLayers();
        overlay = new TiledTexture(grid.Overlay, TileLayout.Fit(grid.TexelWidth, h, Image.Format.R8, 1, OverlayTileWidth, OverlayTileHeight, 1, false, most));
        blocks = new TiledTexture(grid.Blocks, TileLayout.Fit(grid.BlocksX, grid.BlocksY, Image.Format.R8, 1, BlockTile, BlockTile, 0, false, most));
        ticks += Stopwatch.GetTimestamp() - start;
        var noise = renderer.Context.Texture(NoiseTexture);
        if (noise is null) report.Add($"fog of war: {NoiseTexture} not found; the edge is drawn without its noise");
        RenderGlobals.Set(OverlayGlobal, overlay.Texture);
        RenderGlobals.Set(OverlayTilesGlobal, overlay.Layout.Shape);
        RenderGlobals.Set(BlocksGlobal, blocks.Texture);
        RenderGlobals.Set(BlockTilesGlobal, blocks.Layout.Shape);
        RenderGlobals.Set(NoiseGlobal, noise ?? (Variant)default);
        RenderGlobals.Set(MappingGlobal, WaterMesher.OverlayMapping(g));
        RenderGlobals.Set(GridGlobal, new Vector4(g.OriginX, g.OriginZ, g.StepX, g.StepZ));
        RenderGlobals.Set(OnGlobal, Active);
        wasActive = Active;
        Changed?.Invoke();
    }

    // the viewing player's explored cells as the shown map holds them
    Func<int, int, bool> Reader(int player)
    {
        var m = map!.Map;
        var explored = m.Exploration[player];
        int w = m.Width;
        if (explored.Length != w * m.Height) return (_, _) => false;
        return (x, y) => explored[y * w + x] != 0;
    }

    public void MapChanged(IReadOnlyList<MapChange> list)
    {
        if (grid is null || map is null || overlay is null || blocks is null) return;
        int player = map.ViewingPlayer;
        long start = Stopwatch.GetTimestamp();
        bool revealed = false;
        foreach (var c in list)
        {
            if (c.Layer != MapLayer.Exploration && c.Layer != MapLayer.Reinitialised) continue;
            if (c.Player != player && c.Player != -1) continue;
            int before = grid.RevealedBlocks;
            var (y0, y1) = grid.Update(Reader(player), c.Rect);
            // the changed rows' texels of the rectangle's cells: 2x and 2x + 1 shifted by one on odd rows, and a row's
            // left-over texel past its last cell
            var r = c.Rect.Clamp(grid.Width, grid.Height);
            if (y1 >= y0) overlay.Mark(2 * r.X0, y0, 2 * r.X1 + 2, y1);
            if (grid.RevealedBlocks != before)
            {
                // the blocks tested again: one beyond the rectangle's (FogOfWarGrid.Update)
                const int b = MapGeometry.BlockCells;
                blocks.Mark(r.X0 / b - 1, r.Y0 / b - 1, r.X1 / b + 1, r.Y1 / b + 1);
                revealed = true;
            }
            changes++;
        }
        uploads += overlay.Upload() + blocks.Upload();
        ticks += Stopwatch.GetTimestamp() - start;
        if (revealed) Changed?.Invoke();
    }

    public void ApplySettings()
    {
        RenderGlobals.Set(OnGlobal, Active);
        if (Active == wasActive) return;
        wasActive = Active;
        Changed?.Invoke();
    }

    public void Clear()
    {
        RenderGlobals.Set(OnGlobal, false);
        RenderGlobals.Set(OverlayGlobal, default(Variant));
        RenderGlobals.Set(BlocksGlobal, default(Variant));
        grid = null;
        overlay = blocks = null;
        map = null;
        changes = uploads = 0;
        ticks = 0;
        wasActive = false;
        Changed?.Invoke();
    }

    public void Report(List<string> lines)
    {
        if (grid is null)
        {
            if (map is not null) lines.Add("fog of war: no viewing player, the whole map is shown");
            return;
        }
        var (n, u, ms) = Counters;
        lines.Add($"fog of war: player {map!.ViewingPlayer}, {(Active ? "on" : "off")}; overlay {grid.TexelWidth} × {grid.Height}, "
                  + $"{grid.RevealedBlocks} of {grid.BlocksX * grid.BlocksY} blocks revealed; {n} changes, {u} tiles sent, {ms:F2} ms");
        lines.AddRange(report);
    }
}

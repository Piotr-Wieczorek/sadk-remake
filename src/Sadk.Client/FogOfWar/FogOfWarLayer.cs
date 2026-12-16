using System.Diagnostics;
using Godot;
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
/// the rectangle are read, the overlay is uploaded again when a texel changed (one byte per texel), the block mask when a
/// block was revealed. Without a viewing player (the map view) or with <see cref="RenderSettings.FogOfWar"/> off, the
/// shaders show the whole map.
/// </para>
/// </summary>
public sealed class FogOfWarLayer : IMapLayer, IMapChangeListener, IFogOfWar
{
    /// <summary>
    /// The globals the layer sets and <c>fow.gdshaderinc</c> reads: the overlay (R8, bilinear, the original's sampler 3),
    /// the noise (the original's sampler 6), the block mask (R8), the overlay's mapping from the original's world x, z
    /// (<c>u = x · .x + .y</c>, <c>v = z · .z + .w</c>), the cells' grid (origin x, origin z, step x, step z, the original's
    /// axes) and the switch.
    /// </summary>
    public const string OverlayGlobal = "sadk_fow_tex", NoiseGlobal = "sadk_fow_noise", BlocksGlobal = "sadk_fow_blocks",
        MappingGlobal = "sadk_fow_map", GridGlobal = "sadk_fow_grid", OnGlobal = "sadk_fow_on";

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
        (OverlayGlobal, GlobalType.Sampler2D, default(Variant)),
        (NoiseGlobal, GlobalType.Sampler2D, default(Variant)),
        (BlocksGlobal, GlobalType.Sampler2D, default(Variant)),
        (MappingGlobal, GlobalType.Vec4, new Vector4(0, 0.5f, 0, 0.5f)),
        (GridGlobal, GlobalType.Vec4, new Vector4(0, 0, 1, 1)),
        (OnGlobal, GlobalType.Bool, false),
    };

    MapRenderer? renderer;
    MapData? map;
    FogOfWarGrid? grid;
    Image? overlayImage, blockImage;
    ImageTexture? overlay, blocks;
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
    /// The exploration changes taken and the time spent on them (reading the cells and uploading the textures), for the
    /// statistics.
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
        overlayImage = Image.CreateFromData(grid.TexelWidth, h, false, Image.Format.R8, grid.Overlay);
        overlay = ImageTexture.CreateFromImage(overlayImage);
        blockImage = Image.CreateFromData(grid.BlocksX, grid.BlocksY, false, Image.Format.R8, grid.Blocks);
        blocks = ImageTexture.CreateFromImage(blockImage);
        ticks += Stopwatch.GetTimestamp() - start;
        var noise = renderer.Context.Texture(NoiseTexture);
        if (noise is null) report.Add($"fog of war: {NoiseTexture} not found; the edge is drawn without its noise");
        RenderGlobals.Set(OverlayGlobal, overlay);
        RenderGlobals.Set(BlocksGlobal, blocks);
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
        if (grid is null || map is null) return;
        int player = map.ViewingPlayer;
        long start = Stopwatch.GetTimestamp();
        bool texels = false, revealed = false;
        foreach (var c in list)
        {
            if (c.Layer != MapLayer.Exploration && c.Layer != MapLayer.Reinitialised) continue;
            if (c.Player != player && c.Player != -1) continue;
            int before = grid.RevealedBlocks;
            var (y0, y1) = grid.Update(Reader(player), c.Rect);
            texels |= y1 >= y0;
            revealed |= grid.RevealedBlocks != before;
            changes++;
        }
        if (texels)
        {
            overlayImage!.SetData(grid.TexelWidth, grid.Height, false, Image.Format.R8, grid.Overlay);
            overlay!.Update(overlayImage);
            uploads++;
        }
        if (revealed)
        {
            blockImage!.SetData(grid.BlocksX, grid.BlocksY, false, Image.Format.R8, grid.Blocks);
            blocks!.Update(blockImage);
            uploads++;
        }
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
        overlayImage = blockImage = null;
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
                  + $"{grid.RevealedBlocks} of {grid.BlocksX * grid.BlocksY} blocks revealed; {n} changes, {u} uploads, {ms:F2} ms");
        lines.AddRange(report);
    }
}

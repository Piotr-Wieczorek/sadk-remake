using Godot;
using Core.Game.Rendering.Terrain;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// core.game's map of the ground the house decals cover (<see cref="PlotCover"/>; docs/remake/renderer.md §8.2, the remake's
/// own): <see cref="PlotCoverTexels"/> kept as an R8 texture in the globals <see cref="TextureGlobal"/>,
/// <see cref="MappingGlobal"/> and <see cref="OnGlobal"/> (core.game's, <c>shaders/buildings/plot_cover.gdshaderinc</c>), which
/// the streets are cut off by. The plots claimed on the shown map's <see cref="MapData.PlotCover"/> are rastered by one job at a
/// time on a worker, the whole map when it is shown and then the texels a plot that comes, goes or moves reaches; the job owns
/// the texels while it runs, and its image is uploaded whole on the main thread (Godot updates a texture only whole).
/// </summary>
public sealed class PlotCoverLayer : IMapLayer
{
    /// <summary>
    /// The globals the cover's readers use (declared by core.game when it loads).
    /// </summary>
    public const string TextureGlobal = "sadk_plot_cover", MappingGlobal = "sadk_plot_cover_map", OnGlobal = "sadk_plot_cover_on";

    MapData? map;
    PlotCoverTexels? texels;
    ImageTexture? texture;
    TexelRect pending = TexelRect.Empty;
    Terrain.WorkerJob<Image>? job;

    public string Name => "core.game.plotcover";

    /// <summary>
    /// The texels of the shown map, null while none is shown.
    /// </summary>
    public PlotCoverTexels? Texels => texels;

    /// <summary>
    /// Whether a job runs or changes wait for one.
    /// </summary>
    public bool Pending => job is not null || !pending.IsEmpty;

    public void Show(MapRenderer renderer, MapData map)
    {
        this.map = map;
        texels = PlotCoverTexels.For(map.Geometry);
        pending = new TexelRect(0, 0, texels.Width - 1, texels.Height - 1);
        map.PlotCover.Changed += OnChanged;
        RenderGlobals.Set(OnGlobal, false);
    }

    public void Clear()
    {
        if (map is not null) map.PlotCover.Changed -= OnChanged;
        map = null;
        texels = null;
        texture = null;
        // a running job is left to finish unseen
        job?.Abandon();
        job = null;
        pending = TexelRect.Empty;
        RenderGlobals.Set(OnGlobal, false);
    }

    public void Frame(double delta)
    {
        if (texels is null || map is null) return;
        if (job is { IsCompleted: true } done)
        {
            job = null;
            if (done.Error is { } e) GD.PrintErr($"core.game.plotcover: rastering the plots failed: {e}");
            else Upload(done.Result);
        }
        if (job is not null || pending.IsEmpty) return;
        var rect = pending;
        pending = TexelRect.Empty;
        var t = texels;
        // the plots that reach the rectangle, taken on the main thread; the job owns the texels until it is done
        var shapes = map.PlotCover.Shapes.Where(s => t.TexelsOf(s.Box).Overlaps(rect)).ToList();
        job = Terrain.WorkerJob<Image>.Start(Terrain.GodotTerrainWorkers.Shared, "plot cover", () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            t.Raster(shapes, rect);
            GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"core.game.plotcover: {shapes.Count} plots rastered over {rect.Count} texels in {sw.Elapsed.TotalMilliseconds:0.0} ms on a worker"));
            return Image.CreateFromData(t.Width, t.Height, false, Image.Format.R8, t.Texels);
        });
    }

    void OnChanged(Rect2 box)
    {
        if (texels is null) return;
        pending = pending.Union(texels.TexelsOf(box));
    }

    void Upload(Image image)
    {
        if (texels is null) return;
        if (texture is null)
        {
            texture = ImageTexture.CreateFromImage(image);
            RenderGlobals.Set(TextureGlobal, texture);
            RenderGlobals.Set(MappingGlobal, texels.Mapping);
            RenderGlobals.Set(OnGlobal, true);
        }
        else texture.Update(image);
    }

    public void Report(List<string> lines)
    {
        if (texels is null || map is null) return;
        lines.Add($"plot cover: {map.PlotCover.Count} plots over {texels.Width} x {texels.Height} texels ({texels.Texel:0.##} units)");
    }
}

using System.Runtime.InteropServices;
using Godot;
using Core.Game.Rendering.FogOfWar;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Ui;
using Sadk.Session;

namespace Core.Game.Rendering.Minimap;

/// <summary>
/// What the minimap draws, in order (docs/remake/mod-api.md M12, hud-panels.md §3.7): each entry of
/// <see cref="Registry"/> makes a part that builds its own control over the controls of the parts before it and hears the
/// minimap's events (the records' events, the captures, the frames, the zoom). core.game's parts are the original's layers in
/// the original's order: the scene's picture (<see cref="Picture"/>, <c>MiniMap::RefreshMapTexture</c> S 005f1070), its
/// exploration mask (<see cref="Exploration"/>, <c>MiniMap_ApplyExplorationMask</c> S 005f16d0), overlay 0 the territory
/// (<see cref="Territory"/>, <c>UpdateTerritoryOverlay</c> S 005f3fc0), overlay 1 the buildings (<see cref="Buildings"/>,
/// <c>UpdateObjectOverlay</c> S 005f4390), then <c>MiniMap::RenderSymbols</c> S 005f5bb0: the ships and fights
/// (<see cref="WorldSymbols"/>), the camera's view frame (<see cref="ViewFrame"/>) and the list symbols
/// (<see cref="Symbols"/>). A mod adds a part between two by its order, or replaces or wraps one by its name:
/// <code><![CDATA[
/// sealed class Beacons : IMinimapContributor
/// {
///     Control? layer;
///     public Control? Build(MinimapContext minimap) => layer = new BeaconLayer(minimap);
///     public void Process(double delta) => layer?.QueueRedraw();
/// }
/// ctx.Register(MinimapContributors.Registry, "mymod.beacons", () => new Beacons(), 650);
/// ]]></code>
/// The registry is read when a minimap is built; a minimap that stands keeps its parts.
/// </summary>
[ModApi(Since = "0.4")]
public static class MinimapContributors
{
    /// <summary>
    /// The minimap's parts by name; a lower order is drawn first (under the later ones).
    /// </summary>
    public static readonly RegistryKey<Func<IMinimapContributor>> Registry = new("core.game.minimapContributors");

    /// <summary>The scene drawn from above (<see cref="MinimapPicture"/>).</summary>
    public const string Picture = "core.game.minimap.picture";

    /// <summary>The exploration mask over the picture (<see cref="MinimapExplorationMask"/>).</summary>
    public const string Exploration = "core.game.minimap.exploration";

    /// <summary>Overlay 0, the territory (<see cref="MinimapTerritory"/>).</summary>
    public const string Territory = "core.game.minimap.territory";

    /// <summary>Overlay 1, the buildings (<see cref="MinimapBuildings"/>).</summary>
    public const string Buildings = "core.game.minimap.buildings";

    /// <summary>The ships' and fights' symbols (<see cref="MinimapWorldSymbols"/>).</summary>
    public const string WorldSymbols = "core.game.minimap.worldSymbols";

    /// <summary>The camera's view frame (<see cref="MinimapViewFrame"/>).</summary>
    public const string ViewFrame = "core.game.minimap.viewFrame";

    /// <summary>The symbol list's symbols (<see cref="MinimapListSymbols"/>).</summary>
    public const string Symbols = "core.game.minimap.symbols";

    /// <summary>
    /// Registers core.game's seven parts (core.game's client entry point does).
    /// </summary>
    public static void Register(Registrar to)
    {
        to.Register(Registry, Picture, () => new MinimapPicture(), 100);
        to.Register(Registry, Exploration, () => new MinimapExplorationMask(), 200);
        to.Register(Registry, Territory, () => new MinimapTerritory(), 300);
        to.Register(Registry, Buildings, () => new MinimapBuildings(), 400);
        to.Register(Registry, WorldSymbols, () => new MinimapWorldSymbols(), 500);
        to.Register(Registry, ViewFrame, () => new MinimapViewFrame(), 600);
        to.Register(Registry, Symbols, () => new MinimapListSymbols(), 700);
    }
}

/// <summary>
/// A part of the minimap (<see cref="MinimapContributors"/>). Every member but <see cref="Build"/> does nothing by default.
/// </summary>
[ModApi(Since = "0.4")]
public interface IMinimapContributor
{
    /// <summary>
    /// Builds what the part draws: a control the minimap lays over the controls of the parts before it, filling the minimap
    /// (anchored to its rectangle, the mouse passed through), or null for a part that draws nothing of its own.
    /// </summary>
    Control? Build(MinimapContext minimap);

    /// <summary>
    /// Whether the minimap may capture now (<see cref="Capture"/>): core.game's picture holds the captures back until the
    /// scene's first picture is drawn (<c>MiniMap::Render</c> S 005f49e0, the countdown −1).
    /// </summary>
    bool Ready => true;

    /// <summary>
    /// An event of a published tick record (not the build's record).
    /// </summary>
    void Note(SimEvent e) { }

    /// <summary>
    /// The minimap captures (<c>MiniMap::Render</c> S 005f49e0): its dirty flag was set (any player's exploration, a building
    /// that came or went, a sacrifice that started or ended, <see cref="MinimapContext.RequestCapture"/>) and every part is
    /// <see cref="Ready"/>. The overlays are painted again here.
    /// </summary>
    void Capture() { }

    /// <summary>
    /// Once per frame after the frame's ticks, after a capture: the pictures that changed are uploaded.
    /// </summary>
    void Flush() { }

    /// <summary>
    /// Every frame (the minimap's <c>_Process</c>).
    /// </summary>
    void Process(double delta) { }

    /// <summary>
    /// The part of the pictures the minimap shows changed (<see cref="MinimapContext.Source"/>: the zoom, the pan).
    /// </summary>
    void SourceChanged() { }

    /// <summary>
    /// The minimap left the tree (it may enter it again).
    /// </summary>
    void Close() { }
}

/// <summary>
/// What a part of the minimap reaches (<see cref="IMinimapContributor.Build"/>): the minimap's control and the part of the
/// pictures it shows, the world it draws and the local player, the exploration source, the symbols, the masks of the round
/// shape and the mapping of a cell to the minimap.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class MinimapContext
{
    readonly Action requestCapture;
    readonly Func<int, Color> colourOf;
    ShaderMaterial? pictureMask, overlayMask;
    bool masksMade;
    readonly List<ShaderMaterial> masks = new();

    internal MinimapContext(Control view, MinimapSource source, MinimapSymbols symbols, IWorldView world, int local, IMatchHost? host,
                            MapRenderer renderer, MapData shown, UiElement element, RenderContext render, MinimapPixels pixels,
                            MinimapColours objectColours, Func<int, Color> colourOf, Action requestCapture)
    {
        View = view;
        Source = source;
        Symbols = symbols;
        World = world;
        Map = world.Map!;
        Local = local;
        Host = host;
        Renderer = renderer;
        Element = element;
        Shown = shown;
        Render = render;
        Pixels = pixels;
        ObjectColours = objectColours;
        this.colourOf = colourOf;
        this.requestCapture = requestCapture;
        Exploration = renderer.Services.Get<IExplorationSource>();
    }

    /// <summary>The minimap's control (its size is the parts').</summary>
    public Control View { get; }

    /// <summary>The minimap's size in pixels.</summary>
    public Vector2 Size => View.Size;

    /// <summary>The part of the pictures shown (zoom and pan).</summary>
    public MinimapSource Source { get; }

    /// <summary>The symbol definitions and the symbol list.</summary>
    public MinimapSymbols Symbols { get; }

    /// <summary>The world the minimap draws (the read model in a match).</summary>
    public IWorldView World { get; }

    /// <summary>The world's map.</summary>
    public IMapView Map { get; }

    /// <summary>The local player.</summary>
    public int Local { get; }

    /// <summary>The host the minimap's questions are asked of (null: answered at once from <see cref="World"/>).</summary>
    public IMatchHost? Host { get; }

    /// <summary>The match's map renderer: the scene the picture is drawn from, its camera the view frame's.</summary>
    public MapRenderer Renderer { get; }

    /// <summary>The layout's <c>miniMap</c> element.</summary>
    public UiElement Element { get; }

    /// <summary>The map's exploration source (<see cref="IExplorationSource"/>), or null when the map offers none.</summary>
    public IExplorationSource? Exploration { get; }

    internal MapData Shown { get; }
    internal RenderContext Render { get; }
    internal MinimapPixels Pixels { get; }
    internal MinimapColours ObjectColours { get; }

    /// <summary>
    /// Whether the local player is shown a cell as explored (<see cref="Exploration"/>; every cell without a source).
    /// </summary>
    public bool IsExplored(int x, int y) => Exploration?.IsExplored(x, y) ?? true;

    /// <summary>
    /// Whether an exploration change of a player changes what the minimap shows explored: the local player's, every
    /// player's (−1) and those the exploration source follows (<see cref="IExplorationSource.Follows"/>).
    /// </summary>
    public bool ShowsExplorationOf(int player) => player == Local || player < 0 || Exploration?.Follows(player) == true;

    /// <summary>A player's colour.</summary>
    public Color PlayerColour(int player) => colourOf(player);

    /// <summary>
    /// Sets the minimap's dirty flag: it captures at the next frame its parts are ready for.
    /// </summary>
    public void RequestCapture() => requestCapture();

    /// <summary>
    /// The material of a picture shown through the minimap's round shape (<paramref name="overlay"/> false: the shape of the
    /// map picture; true: the overlays' <c>&lt;overlays&gt;&lt;shape&gt;</c>), sampling the part of the picture shown
    /// (<c>src_rect</c> of <c>masked.gdshader</c>, kept up with the zoom and pan); one material per shape, shared by the
    /// pictures that use it. Null when the layout has no such shape.
    /// </summary>
    public ShaderMaterial? PictureMask(bool overlay)
    {
        MakeMasks();
        return overlay ? overlayMask : pictureMask;
    }

    /// <summary>
    /// The material of a drawing through the overlays' round shape (the symbols': <c>MiniMap_DrawMapSymbol</c> S 005f55a0
    /// takes overlays[0]'s mask and mask UVs), else the minimap's; null when the layout has neither.
    /// </summary>
    public Material? SymbolMask => symbolMask ??= Hud.HudFrame.MaskedMaterial(Render, Element.Child("overlays").Child("shape"), Size)
                                                ?? Hud.HudFrame.MaskedMaterial(Render, Element.Child("shape"), Size);
    Material? symbolMask;

    void MakeMasks()
    {
        if (masksMade) return;
        masksMade = true;
        pictureMask = Hud.HudFrame.MaskShaderMaterial(Render, Element.Child("shape"), Size);
        overlayMask = Hud.HudFrame.MaskShaderMaterial(Render, Element.Child("overlays").Child("shape"), Size);
        foreach (var m in new[] { pictureMask, overlayMask })
            if (m is not null) masks.Add(m);
    }

    // the pictures show the new source rectangle
    internal void SourceChanged()
    {
        var src = new Vector4(Source.X, Source.Y, Source.W, Source.H);
        foreach (var m in masks) m.SetShaderParameter("src_rect", src);
    }

    /// <summary>
    /// A cell's place on the minimap in pixels (<c>MapCellToViewPos</c> S 005f20c0 and <c>TextureToViewCoords</c>
    /// S 005f13f0): the picture point <c>(x / W, 1 − y / H)</c> of the cell's corner, through the zoom and pan.
    /// </summary>
    public Vector2 CellToLocal(MapPos c)
    {
        var (x, y) = Source.ToView(c.X / (float)Map.Width, 1f - c.Y / (float)Map.Height);
        return new Vector2(x, y) * Size;
    }

    /// <summary>
    /// Draws a symbol of a type at a cell on a canvas item of the minimap (<c>MiniMap_DrawMapSymbol</c> S 005f55a0): the
    /// definition's source rectangle of its texture in white, at its mapping size in screen pixels (no scaling with the zoom
    /// or the widget), centred on the cell's place, at the alpha (clamped to 0..1); nothing for a type without a definition or
    /// texture.
    /// </summary>
    public void DrawSymbol(CanvasItem on, int type, MapPos cell, float alpha)
    {
        if (!Symbols.Definitions.TryGetValue(type, out var d)) return;
        if (Render.Texture(UiLayout.TexturePath(d.Texture)) is not { } tex) return;
        var at = CellToLocal(cell);
        on.DrawTextureRectRegion(tex, new Rect2(at - new Vector2(d.W, d.H) / 2, new Vector2(d.W, d.H)), new Rect2(d.X, d.Y, d.W, d.H),
            new Color(1, 1, 1, Math.Clamp(alpha, 0f, 1f)));
    }
}

/// <summary>
/// The map picture (<see cref="MinimapContributors.Picture"/>): the scene drawn from above (<see cref="MinimapOverview"/>:
/// <c>MiniMap::RefreshMapTexture</c> S 005f1070, <c>Scene::RenderOverviewTexture</c> S 00680d90), drawn once on the minimap's
/// first update (the countdown +0x28c starts at 0, the constructor S 005f39b0) and hidden until then; the minimap captures
/// only once it is drawn. The capture is the widget's own shape (<c>CaptureMapTexture</c> S 005f3dd0 binds it,
/// <c>ShapedObject::BindTexture</c>), so the layout's <c>ui_ingame "0 0 1 1"</c> is never drawn; it is sampled linearly (the
/// layout has no pointfiltering: <c>RenderUIElementMaskedTex2Linear</c>, <c>DrawQuad</c> S 004a88a0).
/// </summary>
public sealed class MinimapPicture : IMinimapContributor
{
    MinimapOverview? overview;

    /// <summary>The scene's render, once built.</summary>
    public MinimapOverview? Overview => overview;

    /// <inheritdoc/>
    public Control? Build(MinimapContext minimap)
    {
        overview = new MinimapOverview(minimap.Renderer, minimap.Shown);
        var picture = new TextureRect
        {
            Name = "picture", Texture = overview.GetTexture(), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale, TextureFilter = CanvasItem.TextureFilterEnum.Linear,
            Material = minimap.PictureMask(false), Visible = false,
        };
        overview.Rendered += () => picture.Visible = true;
        picture.AddChild(overview);
        overview.Request();
        return picture;
    }

    /// <inheritdoc/>
    public bool Ready => overview?.Drawn ?? true;
}

/// <summary>
/// A picture of the minimap painted on the CPU (<see cref="MinimapPixels"/>) and uploaded when it changed: the base of the
/// exploration mask and the two overlays.
/// </summary>
public abstract class MinimapCpuPicture : IMinimapContributor
{
    Image? image;
    ImageTexture? texture;
    bool changed;

    /// <summary>The minimap, once built.</summary>
    protected MinimapContext? Minimap { get; private set; }

    /// <summary>The control's name.</summary>
    protected abstract string Name { get; }

    /// <summary>Whether the picture goes through the overlays' shape (else the map picture's).</summary>
    protected abstract bool Overlay { get; }

    /// <summary>The picture's bytes (RGBA) and side.</summary>
    protected abstract (byte[] Bytes, int Side) Picture(MinimapPixels pixels);

    /// <summary>Paints the picture for the constructor's capture, before its texture is made.</summary>
    protected abstract void PaintFirst(MinimapContext minimap);

    /// <summary>The picture changed: it is uploaded at the next <see cref="Flush"/>.</summary>
    protected void Changed() => changed = true;

    /// <inheritdoc/>
    public Control? Build(MinimapContext minimap)
    {
        Minimap = minimap;
        PaintFirst(minimap);
        var (bytes, side) = Picture(minimap.Pixels);
        image = Image.CreateFromData(side, side, false, Image.Format.Rgba8, bytes);
        texture = ImageTexture.CreateFromImage(image);
        changed = false;
        return new TextureRect
        {
            Name = Name, Texture = texture, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            TextureFilter = CanvasItem.TextureFilterEnum.Linear, Material = minimap.PictureMask(Overlay),
        };
    }

    /// <inheritdoc/>
    public virtual void Note(SimEvent e) { }

    /// <inheritdoc/>
    public virtual void Capture() { }

    /// <inheritdoc/>
    public virtual void Flush()
    {
        if (!changed || image is null || texture is null || Minimap is null) return;
        var (bytes, side) = Picture(Minimap.Pixels);
        image.SetData(side, side, false, Image.Format.Rgba8, bytes);
        texture.Update(image);
        changed = false;
    }

    /// <summary>A rectangle joined to a pending one.</summary>
    protected static void Mark(ref GridRect? dirty, GridRect r) => dirty = dirty is { } d ? d.Union(r) : r;
}

/// <summary>
/// The exploration mask (<see cref="MinimapContributors.Exploration"/>): <c>MiniMap::CaptureMapTexture</c> S 005f3dd0 masks
/// the capture with the local player's exploration (<c>MiniMap_ApplyExplorationMask</c> S 005f16d0,
/// <see cref="MinimapPixels.MaskPixel"/>; the remake draws the mask as a picture over the render), here as the exploration
/// source answers it (<see cref="MinimapContext.IsExplored"/>). Only the rectangles whose exploration changed are painted again.
/// </summary>
public sealed class MinimapExplorationMask : MinimapCpuPicture
{
    GridRect? dirty;

    /// <inheritdoc/>
    protected override string Name => "exploration";

    /// <inheritdoc/>
    protected override bool Overlay => false;

    /// <inheritdoc/>
    protected override (byte[] Bytes, int Side) Picture(MinimapPixels pixels) => (pixels.Mask, pixels.BaseSize);

    /// <inheritdoc/>
    protected override void PaintFirst(MinimapContext minimap) => minimap.Pixels.PaintMask(GridRect.All(minimap.Map.Width, minimap.Map.Height), minimap.IsExplored);

    /// <inheritdoc/>
    public override void Note(SimEvent e)
    {
        if (e is not MapChanged mc || Minimap is not { } m) return;
        var all = GridRect.All(m.Map.Width, m.Map.Height);
        if (mc.Layer == MapLayer.Exploration && m.ShowsExplorationOf(mc.Player)) Mark(ref dirty, mc.Rect.IsEmpty ? all : mc.Rect);
        else if (mc.Layer == MapLayer.Reinitialised) Mark(ref dirty, all);
    }

    /// <inheritdoc/>
    public override void Capture()
    {
        if (dirty is not { } r || Minimap is not { } m) return;
        m.Pixels.PaintMask(r, m.IsExplored);
        dirty = null;
        Changed();
    }
}

/// <summary>
/// Overlay 0, the territory (<see cref="MinimapContributors.Territory"/>, <c>MiniMap::UpdateTerritoryOverlay</c>
/// S 005f3fc0, <see cref="MinimapPixels.TerritoryPixel"/>), rebuilt at a capture over the rectangles whose territory or
/// shown exploration changed (the same pixels as the original's whole rebuild, which reads the same state). Territory changes
/// alone do not capture: the original rebuilds the overlay only at a capture.
/// </summary>
public sealed class MinimapTerritory : MinimapCpuPicture
{
    GridRect? dirty;

    /// <inheritdoc/>
    protected override string Name => "territory";

    /// <inheritdoc/>
    protected override bool Overlay => true;

    /// <inheritdoc/>
    protected override (byte[] Bytes, int Side) Picture(MinimapPixels pixels) => (pixels.Territory, pixels.OverlaySize);

    /// <inheritdoc/>
    protected override void PaintFirst(MinimapContext minimap) => Paint(minimap, GridRect.All(minimap.Map.Width, minimap.Map.Height));

    static void Paint(MinimapContext m, GridRect r) =>
        m.Pixels.PaintTerritory(r, m.Map, m.IsExplored, p => { var c = m.PlayerColour(p); return MinimapPixels.Argb(c.R, c.G, c.B); });

    /// <inheritdoc/>
    public override void Note(SimEvent e)
    {
        if (e is not MapChanged mc || Minimap is not { } m) return;
        var all = GridRect.All(m.Map.Width, m.Map.Height);
        var r = mc.Rect.IsEmpty ? all : mc.Rect;
        if (mc.Layer == MapLayer.Territory) Mark(ref dirty, r);
        else if (mc.Layer == MapLayer.Exploration && m.ShowsExplorationOf(mc.Player)) Mark(ref dirty, r);
        else if (mc.Layer == MapLayer.Reinitialised) Mark(ref dirty, all);
    }

    /// <inheritdoc/>
    public override void Capture()
    {
        if (dirty is not { } r || Minimap is not { } m) return;
        Paint(m, r);
        dirty = null;
        Changed();
    }
}

/// <summary>
/// Overlay 1, the buildings (<see cref="MinimapContributors.Buildings"/>, <c>MiniMap::UpdateObjectOverlay</c> S 005f4390,
/// <see cref="MinimapPixels.ObjectPixel"/>), whole at every capture: the buildings are asked of the world
/// (<see cref="MinimapObjectsQuery"/>, one question at a time; a capture while one is out asks again after it) and painted
/// when the answer is handed over, with the exploration as it is then. The colours of sacrifice sites and chests are the
/// layout's <c>sacrifices_color</c> and <c>chests_color</c>.
/// </summary>
public sealed class MinimapBuildings : MinimapCpuPicture
{
    Questions? questions;
    bool asked, pending;

    /// <inheritdoc/>
    protected override string Name => "objects";

    /// <inheritdoc/>
    protected override bool Overlay => true;

    /// <inheritdoc/>
    protected override (byte[] Bytes, int Side) Picture(MinimapPixels pixels) => (pixels.Objects, pixels.OverlaySize);

    /// <inheritdoc/>
    protected override void PaintFirst(MinimapContext minimap)
    {
        questions = new Questions(() => minimap.Host, () => minimap.World);
        pending = true;
        Paint();
    }

    /// <inheritdoc/>
    public override void Capture()
    {
        pending = true;
        Paint();
    }

    /// <inheritdoc/>
    public override void Flush()
    {
        Paint();
        base.Flush();
    }

    void Paint()
    {
        if (questions is null || Minimap is not { } m) return;
        questions.Take();
        if (asked || !pending) return;
        pending = false;
        asked = true;
        questions.Ask(new MinimapObjectsQuery(), found =>
        {
            asked = false;
            m.Pixels.PaintObjects(found, m.IsExplored, m.ObjectColours);
            Changed();
        });
    }
}

/// <summary>
/// The ships' and fights' symbols (<see cref="MinimapContributors.WorldSymbols"/>; <c>MiniMap::RenderSymbols</c> S 005f5bb0
/// items 1 to 3), as their question answers them for the frame (<see cref="MinimapSymbolsQuestion"/>, watched while the
/// minimap stands; the answer changes with a tick), drawn through the overlays' mask.
/// </summary>
public sealed class MinimapWorldSymbols : IMinimapContributor
{
    MinimapContext? minimap;
    MinimapSymbolsQuestion? question;
    readonly WatchedAnswer<MinimapSymbolsQuestion, MinimapSymbolsShown> watched = new();
    readonly List<MinimapWorldSymbol> shown = new();
    SymbolCanvas? canvas;

    /// <inheritdoc/>
    public Control? Build(MinimapContext minimap)
    {
        this.minimap = minimap;
        question = new MinimapSymbolsQuestion(minimap.Local);
        return canvas = new SymbolCanvas(on =>
        {
            foreach (var s in shown) minimap.DrawSymbol(on, s.Type, new MapPos(s.X, s.Y), s.Alpha);
        }) { Name = "worldSymbols", Material = minimap.SymbolMask };
    }

    /// <inheritdoc/>
    public void Process(double delta)
    {
        if (minimap is null || question is null) return;
        if (watched.TryAnswer(minimap.Host, minimap.World, question, out var answered)
            && !CollectionsMarshal.AsSpan(answered.Symbols).SequenceEqual(CollectionsMarshal.AsSpan(shown)))
        {
            shown.Clear();
            shown.AddRange(answered.Symbols);
            canvas?.QueueRedraw();
        }
    }

    /// <inheritdoc/>
    public void SourceChanged() => canvas?.QueueRedraw();

    /// <inheritdoc/>
    public void Close() => watched.Dispose();
}

/// <summary>
/// The camera's view frame (<see cref="MinimapContributors.ViewFrame"/>; <c>MiniMap::DrawCameraFrustum</c> S 005f2a50
/// [known]): the frustum's corners 0, 1, 7, 6 (<c>Frustum::ComputeCorners</c> S 004d51b0: left-bottom-near, right-bottom-near,
/// right-top-far, left-top-far), each cast from the camera position onto the ground (<see cref="GroundRay.HitApprox"/>,
/// <c>Terrain_RayHitGroundApprox</c> S 0068a610; a miss keeps the corner); the near pair always takes the result, the far pair
/// only when it lies nearer to the camera than the far corner; when all four miss there is no frame. A point goes to the map's
/// <c>(u, v) = ((x − originX) / extentX, 1 − (z − originZ) / extentZ)</c> in the original's axes (<c>Map_GetWorldExtentX</c>
/// S 00686f80: (vertices − 1) × step), then through the source rectangle to the widget (<c>TextureToViewCoords</c>
/// S 005f13f0). Each edge is clipped to the round picture (<see cref="MinimapView.ClipToCircle"/>) and drawn unmasked in white.
/// </summary>
public sealed class MinimapViewFrame : IMinimapContributor
{
    /// <summary>
    /// The camera's near and far planes the original's frustum has (<c>nGame::Camera::ResetView</c> S 007867c0: 1 and 500;
    /// renderer.md §8.1); the remake's own camera may reach farther with the fog.
    /// </summary>
    const float NearPlane = 1f, FarPlane = 500f;

    MinimapContext? minimap;
    SymbolCanvas? canvas;
    readonly Vector2[] frame = new Vector2[4];
    int frameCount;

    /// <inheritdoc/>
    public Control? Build(MinimapContext minimap)
    {
        this.minimap = minimap;
        return canvas = new SymbolCanvas(Draw) { Name = "frame" };
    }

    /// <inheritdoc/>
    public void Process(double delta)
    {
        // worked out on the stack every frame; keep a copy only when it moved
        Span<Vector2> corners = stackalloc Vector2[4];
        var now = corners[..Frame(corners)];
        if (now.SequenceEqual(frame.AsSpan(0, frameCount))) return;
        canvas?.QueueRedraw();
        now.CopyTo(frame);
        frameCount = now.Length;
    }

    /// <inheritdoc/>
    public void SourceChanged() => canvas?.QueueRedraw();

    // each edge clipped to the round picture and drawn in white with the shape's alpha (the layout's shape has no colour: 1),
    // its ends truncated to whole pixels (__ftol2) as UIRenderer::DrawLine2D S 004e1cb0 takes them
    void Draw(CanvasItem on)
    {
        if (frameCount != 4 || minimap is null) return;
        for (int k = 0; k < 4; k++)
            if (MinimapView.ClipToCircle(frame[k], frame[(k + 1) & 3], minimap.Size) is { } seg)
                on.DrawLine(new Vector2((int)seg.A.X, (int)seg.A.Y), new Vector2((int)seg.B.X, (int)seg.B.Y), Colors.White, 1f);
    }

    // the four corners into `result`; returns 4, or 0 for no frame
    int Frame(Span<Vector2> result)
    {
        if (minimap is null) return 0;
        var eye = minimap.Renderer.Camera;
        if (!GodotObject.IsInstanceValid(eye) || !eye.IsInsideTree()) return 0;
        var g = minimap.Shown.Geometry;
        var vp = eye.GetViewport().GetVisibleRect().Size;
        var camGodot = eye.GlobalPosition;
        var cam = new Vector3(camGodot.X, camGodot.Y, -camGodot.Z);
        Span<Vector2> screen = stackalloc Vector2[] { new Vector2(0, vp.Y), vp, new Vector2(vp.X, 0), Vector2.Zero };
        Span<Vector3> corners = stackalloc Vector3[4];
        int misses = 0;
        for (int k = 0; k < 4; k++)
        {
            var c = eye.ProjectPosition(screen[k], k < 2 ? NearPlane : FarPlane);
            var corner = new Vector3(c.X, c.Y, -c.Z);
            var point = corner;
            // Ray::SetFromPoints(camera, corner)
            if (GroundRay.HitApprox(g, cam, corner - cam, ref point) < 0) misses++;
            if (k < 2 || (cam - point).LengthSquared() < (cam - corner).LengthSquared()) corner = point;
            corners[k] = corner;
        }
        if (misses == 4) return 0;
        float extentX = (g.Map.VertexWidth - 1) * g.StepX, extentZ = (g.Map.VertexHeight - 1) * g.StepZ;
        var size = minimap.Size;
        for (int k = 0; k < 4; k++)
        {
            var uv = new Vector2((corners[k].X - g.OriginX) / extentX, 1 - (corners[k].Z - g.OriginZ) / extentZ);
            var (vx, vy) = minimap.Source.ToView(uv.X, uv.Y);
            result[k] = new Vector2(vx, vy) * size;
        }
        return 4;
    }
}

/// <summary>
/// The symbol list's symbols (<see cref="MinimapContributors.Symbols"/>; <c>MiniMap_DrawMinimapSymbolEntry</c> S 005f5a20):
/// the alpha is the widget's (1) times <c>remaining / (lifetime / 2)</c> while the symbol has a lifetime (full above half of
/// it), at the symbol's cell truncated to whole cells, through the overlays' mask.
/// </summary>
public sealed class MinimapListSymbols : IMinimapContributor
{
    SymbolCanvas? canvas;
    MinimapContext? minimap;
    bool had;

    /// <inheritdoc/>
    public Control? Build(MinimapContext minimap)
    {
        this.minimap = minimap;
        return canvas = new SymbolCanvas(on =>
        {
            var symbols = minimap.Symbols;
            foreach (var s in symbols.Symbols)
            {
                float alpha = 1f;
                if (s.Remaining >= 0 && symbols.Definitions.TryGetValue(s.Type, out var life) && life.Lifetime / 2 > 0)
                    alpha = s.Remaining / (float)(life.Lifetime / 2);
                minimap.DrawSymbol(on, s.Type, new MapPos((int)s.X, (int)s.Y), alpha);
            }
        }) { Name = "symbols", Material = minimap.SymbolMask };
    }

    /// <inheritdoc/>
    public void Process(double delta)
    {
        if (minimap is null) return;
        bool any = minimap.Symbols.Symbols.Count > 0;
        if (any || had) canvas?.QueueRedraw();
        had = any;
    }

    /// <inheritdoc/>
    public void SourceChanged() => canvas?.QueueRedraw();
}

/// <summary>
/// A control of the minimap that draws by a function (a part's symbols, the view frame); the mouse passes through it.
/// </summary>
internal sealed partial class SymbolCanvas : Control
{
    readonly Action<CanvasItem>? draw;

    public SymbolCanvas() { }

    /// <param name="draw">draws on the control, given it</param>
    public SymbolCanvas(Action<CanvasItem> draw)
    {
        this.draw = draw;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Draw() => draw?.Invoke(this);
}

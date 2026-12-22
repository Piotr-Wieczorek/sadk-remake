using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Minimap;

/// <summary>
/// The minimap (<c>nMenu::MiniMap</c>, <c>menuingame.xml &lt;miniMap&gt;</c>; hud-panels.md §2.7, §3.7, ingame-ui.md §3.8.5): the
/// map picture, overlay 0 (territory) and overlay 1 (buildings) through the round mask <c>ui_mask_minimap</c>, the camera's
/// view frame and the list symbols on top, each a part of <see cref="MinimapContributors"/> drawn in its order (a mod adds,
/// replaces or wraps one by name); a left press, and every move while the left button stays held, moves the camera to
/// the vertex under the cursor (<c>MiniMap::FocusCameraOnCursor</c> S 005f1520 from <c>OnMouseButton0Down</c> S 005f18e0 and
/// <c>OnMouseMove_Face8</c> S 005f2130).
/// <para>
/// The map picture is the scene drawn from above (<see cref="MinimapOverview"/>: <c>MiniMap::RefreshMapTexture</c> S 005f1070,
/// <c>Scene::RenderOverviewTexture</c> S 00680d90), drawn once on the minimap's first update. A capture
/// (<c>MiniMap::CaptureMapTexture</c> S 005f3dd0) masks it with the local player's exploration
/// (<c>MiniMap_ApplyExplorationMask</c> S 005f16d0, <see cref="MinimapPixels.MaskPixel"/>; the remake draws the mask as a picture
/// over the render, <see cref="MinimapExplorationMask"/>), and the minimap's <c>Render</c> S 005f49e0 rebuilds both overlays after it (<c>UpdateTerritoryOverlay</c>
/// S 005f3fc0, <c>UpdateObjectOverlay</c> S 005f4390). <c>Render</c> captures when the dirty flag (+0x9a8) is set and the first
/// render is done (countdown −1), then clears the flag; the flag is set by the constructor, by every changed rectangle of any
/// player's exploration (<c>OnVisibilityRegionChanged</c> S 005f11a0, from <c>NotifyPlayerRectChanged</c> S 00677ea0: an
/// explored area, a reset of the player grids, the map's load) and by <c>MarkDirty</c> S 005f1190 for a building that comes or
/// goes (<c>Game::OnBuildingCreated</c> S 005ead80, at the placement, every player's; <c>OnBuildingRemoved</c> S 005eadb0) and a
/// sacrifice that starts or ends (S 005eb2e0, S 005eae10). <see cref="Note"/> sets the flag on those events and hands them to
/// the parts, which collect the rectangles that changed; <see cref="Flush"/>, once per frame, captures when every part is
/// ready (<see cref="IMinimapContributor.Ready"/>): the remake repaints only the changed rectangles of the mask and of
/// overlay 0 (the same pixels as the original's whole rebuild, which reads the same state) and overlay 1 whole, and uploads
/// what changed.
/// </para>
/// <para>
/// Zoom and pan: the widget shows a rectangle of the pictures (<see cref="Source"/>, the original's mapping of the shape,
/// <see cref="MinimapSource"/>). The wheel zooms about the cursor (<c>OnMouseWheel_Face8</c> S 005f2390,
/// <c>ZoomAroundPoint</c> S 005f1af0), a held middle button pans (<c>OnMouseMove_Face8</c> S 005f2130, middle press
/// S 005f1890); the rectangle goes to the pictures' shader (<c>src_rect</c> of <c>masked.gdshader</c>), the symbols, the view
/// frame and the click mapping (<c>FocusCameraOnCursor</c> S 005f1520) follow it (<c>TextureToViewCoords</c> S 005f13f0). Every
/// capture binds the picture to the shape again (<c>ShapedObject::BindTexture</c> S 004b51e0 → <c>Shape::BindTexture</c>
/// S 004a86d0: the mapping becomes the whole texture), so the original sets the rectangle back to the whole picture at each
/// capture, and a capture follows every exploration step of any player: nearly every frame of a running match. The remake
/// keeps the player's rectangle (a harmful UI bug of the original, fixed outright).
/// </para>
/// <para>
/// [TODO] S 005f49e0, S 005f5bb0: the developer switches <c>ui.MiniMapRender</c> (the picture, the captures and the overlays)
/// and <c>ui.MiniMapRenderSymbols</c> (all symbols), both on by default (S 0087f5d0, S 0087f61a), are not read; the remake has
/// no console variables.
/// </para>
/// <para>
/// Symbols (<c>MiniMap::RenderSymbols</c> S 005f5bb0): the local player's finished ships (symbol 3), the fights (symbol 4,
/// those of other players at half alpha), the camera's view frame, then the list symbols (<see cref="MinimapWorldSymbols"/>,
/// <see cref="MinimapViewFrame"/>, <see cref="MinimapListSymbols"/>). What the parts paint as explored is the map's exploration
/// source (<see cref="FogOfWar.IExplorationSource"/>).
/// </para>
/// </summary>
public sealed partial class MinimapView : Control
{
    readonly MinimapPixels pixels = null!;
    readonly IMapView map = null!;
    readonly Action<int, int, bool> focus = null!;
    readonly MinimapContext context = null!;
    readonly List<IMinimapContributor> parts = new();
    readonly List<string> partNames = new();
    // the original's dirty flag (+0x9a8)
    bool dirty;
    bool dragging, panning;
    Vector2 lastPress;

    /// <summary>
    /// The part of the pictures the widget shows (zoom and pan).
    /// </summary>
    public MinimapSource Source { get; } = new();

    /// <summary>
    /// The symbol list (new messages put theirs here).
    /// </summary>
    public MinimapSymbols Symbols { get; } = new();

    public MinimapView() { }

    /// <param name="ui">builds the layout's widgets</param>
    /// <param name="e">the layout's <c>miniMap</c> element</param>
    /// <param name="rc">loads textures and the shader</param>
    /// <param name="shown">the shown map (geometry, patterns, light, water)</param>
    /// <param name="world">the world whose map, buildings and chests are drawn</param>
    /// <param name="local">the local player (exploration)</param>
    /// <param name="colours">the players' colours</param>
    /// <param name="focus">moves the match camera to a vertex (x, y): the original's <c>FocusOnVertex</c>; the flag is true for
    /// a jump of the view (the press), false for the moves of a left drag</param>
    /// <param name="renderer">the match's map renderer: the scene the map picture is drawn from, its camera the view frame's</param>
    /// <param name="symbols">the symbol definitions</param>
    /// <param name="host">the host the minimap's questions are asked of (<see cref="MinimapObjectsQuery"/>,
    /// <see cref="MinimapSymbolsQuestion"/>); null answers them at once from <paramref name="world"/></param>
    public MinimapView(UiBuilder ui, UiElement e, RenderContext rc, MapData shown, IWorldView world, int local, PlayerColours colours,
                       Action<int, int, bool> focus, MapRenderer renderer, MinimapSymbols symbols, IMatchHost? host = null)
    {
        Name = "miniMap";
        this.focus = focus;
        Symbols = symbols;
        map = world.Map!;
        MouseFilter = MouseFilterEnum.Stop;
        ClipContents = false;
        var r = e.Rect(new Vector2(1024, 768), ui.Screen);
        Size = r.Size;
        CustomMinimumSize = r.Size;
        var objectColours = new MinimapColours(ColourAttr(e, "sacrifices_color"), ColourAttr(e, "chests_color"));
        pixels = new MinimapPixels(map.Width, map.Height);
        context = new MinimapContext(this, Source, symbols, world, local, host, renderer, shown, e, rc, pixels, objectColours,
            colours.Of, () => dirty = true);

        // the parts in their order, each over the ones before it; the constructor sets the dirty flag and the parts paint
        // their pictures at once as they are built (the picture under them follows the first render)
        foreach (var entry in MinimapContributors.Registry.Current.Entries)
        {
            var part = entry.Value();
            parts.Add(part);
            partNames.Add(entry.Name);
            if (part.Build(context) is not { } control) continue;
            control.MouseFilter = MouseFilterEnum.Ignore;
            control.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(control);
        }
        dirty = false;
    }

    /// <summary>
    /// The CPU pictures (tests and reports).
    /// </summary>
    public MinimapPixels Pixels => pixels;

    /// <summary>
    /// The names of the minimap's parts in their order (<see cref="MinimapContributors"/>).
    /// </summary>
    public IReadOnlyList<string> Parts => partNames;

    /// <summary>
    /// What the minimap's parts reach.
    /// </summary>
    public MinimapContext Context => context;

    static uint ColourAttr(UiElement e, string name) =>
        UiLayout.Colour(e.Attr(name)) is { } c ? MinimapPixels.Argb(c.R, c.G, c.B, c.A) : 0xffffffffu;

    /// <summary>
    /// Takes one event of a published tick record: the events that set the original's dirty flag set it (any player's
    /// exploration, a building that comes or goes, a sacrifice that starts or ends; see the class), and every part hears it
    /// (the rectangles whose mask or territory changed are collected for the next capture).
    /// </summary>
    public void Note(SimEvent e)
    {
        switch (e)
        {
            // OnVisibilityRegionChanged S 005f11a0 ignores the player
            case MapChanged { Layer: var layer } when layer == MapLayer.Exploration || layer == MapLayer.Reinitialised:
                dirty = true;
                break;
            case EntityAdded a when a.Kind == EntityKind.Building:
                dirty = true;
                break;
            case EntityRemoved x when x.Kind == EntityKind.Building:
                dirty = true;
                break;
            case SacrificeState:
                dirty = true;
                break;
        }
        foreach (var part in parts) part.Note(e);
    }

    /// <summary>
    /// After a frame's ticks (<c>MiniMap::Render</c> S 005f49e0, once per frame): a capture when the dirty flag is set and
    /// every part is ready (the map picture drawn), then the parts upload what changed.
    /// </summary>
    public void Flush()
    {
        if (dirty && parts.TrueForAll(static p => p.Ready))
        {
            foreach (var part in parts) part.Capture();
            dirty = false;
        }
        foreach (var part in parts) part.Flush();
    }

    /// <summary>
    /// A cell's place on the minimap in pixels of the widget (<see cref="MinimapContext.CellToLocal"/>).
    /// </summary>
    public Vector2 CellToLocal(MapPos c) => context.CellToLocal(c);

    /// <summary>
    /// <c>FocusCameraOnCursor</c> S 005f1520: the camera to the vertex under a point of the widget (0..1 across and down). The
    /// point goes through the source rectangle to the picture point <c>(u, v)</c>; the vertex is <c>x = ⌊(4W + 1) · u⌋</c>,
    /// <c>y = (4H + 1) − ⌊(4H + 1) · v⌋</c>, each clamped to the map's vertices (<c>nGame::Camera::FocusOnVertex</c> S 00786060).
    /// <paramref name="jump"/>: a press (a jump of the view) rather than a move of a left drag.
    /// </summary>
    public void FocusAt(Vector2 fraction, bool jump = true)
    {
        var (u, v) = Source.ToTexture(Math.Clamp(fraction.X, 0f, 1f), Math.Clamp(fraction.Y, 0f, 1f));
        int vw = map.VertexWidth, vh = map.VertexHeight;
        focus(Math.Clamp((int)(vw * u), 0, vw - 1), Math.Clamp(vh - (int)(vh * v), 0, vh - 1), jump);
    }

    /// <summary>
    /// The wheel (<c>OnMouseWheel_Face8</c> S 005f2390): <paramref name="notches"/> (forward positive) zoom the source
    /// rectangle by <c>(15 − notches) / 15</c> about the point of the widget (0..1 across and down; <c>ZoomAroundPoint</c>
    /// S 005f1af0). False when a zoom in is refused at the limit.
    /// </summary>
    public bool Wheel(int notches, Vector2 at)
    {
        if (!Source.ZoomAround(MinimapSource.WheelFactor(notches), at.X, at.Y)) return false;
        SourceChanged();
        return true;
    }

    /// <summary>
    /// The middle-button drag (<c>OnMouseMove_Face8</c> S 005f2130): the picture follows a cursor move of
    /// (<paramref name="dx"/>, <paramref name="dy"/>) in fractions of the widget.
    /// </summary>
    public void Pan(float dx, float dy)
    {
        Source.Pan(dx, dy);
        SourceChanged();
    }

    // the pictures show the new source rectangle; the symbols and the view frame are placed through it
    void SourceChanged()
    {
        context.SourceChanged();
        foreach (var part in parts) part.SourceChanged();
    }

    Vector2 Fraction(Vector2 local) => local / Size;

    // the widget's input, the hovered gate is the ellipse (_HasPoint): the original's mouse down is delivered to the
    // hovered object only (Object::DispatchMouseDown S 0049ff00), a move and the wheel are handled "if hovered"
    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } left)
        {
            // OnMouseButton0Down S 005f18e0: lastPress = the cursor, then FocusCameraOnCursor
            dragging = left.Pressed;
            if (left.Pressed) { lastPress = Fraction(left.Position); FocusAt(lastPress); }
            AcceptEvent();
        }
        else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Middle } middle)
        {
            // OnMouseButton2Down S 005f1890: lastPress = the cursor, pressed[2] = 1; the release is the base class's
            panning = middle.Pressed;
            if (middle.Pressed) lastPress = Fraction(middle.Position);
            AcceptEvent();
        }
        else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
        {
            Wheel(wheel.ButtonIndex == MouseButton.WheelUp ? 1 : -1, Fraction(wheel.Position));
            AcceptEvent();
        }
        else if (e is InputEventMouseMotion motion && (dragging || panning))
        {
            // OnMouseMove_Face8 S 005f2130: only while hovered; the pan wins over the left button's follow, which focuses on
            // every move (FocusCameraOnCursor → FocusOnVertex, the same instant focus as the press; not a jump of the view here)
            if (_HasPoint(motion.Position))
            {
                var c = Fraction(motion.Position);
                if (panning) Pan(c.X - lastPress.X, c.Y - lastPress.Y);
                else FocusAt(c, jump: false);
                lastPress = c;
            }
            AcceptEvent();
        }
    }

    // a click lands only inside the round picture (intersectionType="1": the ellipse)
    public override bool _HasPoint(Vector2 point)
    {
        var c = Size / 2;
        if (c.X <= 0 || c.Y <= 0) return false;
        var d = (point - c) / c;
        return d.LengthSquared() <= 1f;
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        Symbols.TickExpire();
        foreach (var part in parts) part.Process(delta);
    }

    public override void _ExitTree()
    {
        foreach (var part in parts) part.Close();
    }

    /// <summary>
    /// <c>Math_IntersectLineCircle2D</c> S 005f23f0: the parameters where <c>p + t·d</c> meets the circle, <c>t1 = (√D − b) / 2a</c>
    /// and <c>t2 = (−b − √D) / 2a</c>; false when <c>|a|</c> is below 1.1920929e-07 or the line misses.
    /// </summary>
    public static bool IntersectLineCircle(Vector2 p, Vector2 d, Vector2 centre, float radius, out float t1, out float t2)
    {
        t1 = t2 = 0;
        float a = d.X * d.X + d.Y * d.Y;
        float b = ((p.Y - centre.Y) * d.Y + (p.X - centre.X) * d.X) * 2f;
        float c = (p.X * p.X + p.Y * p.Y + centre.Y * centre.Y + centre.X * centre.X) - (centre.Y * p.Y + p.X * centre.X) * 2f
                  - radius * radius;
        if (!(1.1920929e-07f <= MathF.Abs(a)) || !(0f <= b * b - a * 4f * c)) return false;
        float sq = (float)Math.Sqrt(b * b - a * 4f * c);
        t1 = (sq - b) / (a + a);
        t2 = (-b - sq) / (a + a);
        return true;
    }

    /// <summary>
    /// One edge of the view frame clipped to the round minimap as <c>DrawCameraFrustum</c> S 005f2a50 clips it: a circle around
    /// the widget's centre with half its width as the radius; an end outside moves to <c>t1</c>, a start outside to <c>t2</c>
    /// (<see cref="IntersectLineCircle"/>), and the edge is dropped when the line misses or that parameter lies outside 0..1.
    /// Null for a dropped edge.
    /// </summary>
    public static (Vector2 A, Vector2 B)? ClipToCircle(Vector2 start, Vector2 end, Vector2 size)
    {
        var centre = size * 0.5f;
        float radius = size.X * 0.5f, r2 = radius * radius;
        bool endOut = r2 < (end - centre).LengthSquared();
        bool startOut = r2 < (start - centre).LengthSquared();
        if (!endOut && !startOut) return (start, end);
        var d = end - start;
        if (!IntersectLineCircle(start, d, centre, radius, out float t1, out float t2)) return null;
        if (endOut && !(t1 <= 1f && 0f <= t1)) return null;
        if (startOut && !(t2 <= 1f && 0f <= t2)) return null;
        var a = startOut ? start + d * t2 : start;
        var b = endOut ? start + d * t1 : end;
        return (a, b);
    }
}

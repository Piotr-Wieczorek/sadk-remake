using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Minimap;

/// <summary>
/// The minimap (<c>nMenu::MiniMap</c>, <c>menuingame.xml &lt;miniMap&gt;</c>; hud-panels.md §2.7, §3.7, ingame-ui.md §3.8.5): the
/// map picture, overlay 0 (territory) and overlay 1 (buildings) through the round mask <c>ui_mask_minimap</c>, the camera's
/// view frame and the list symbols on top; a left press or drag moves the camera to the point under the cursor
/// (<c>MiniMap::FocusCameraOnCursor</c> S 005f1520).
/// <para>
/// The pictures are painted on the CPU (<see cref="MinimapPixels"/>) once, then only for the rectangles the world's
/// <see cref="MapChanged"/> events name (<see cref="Note"/>: patterns and heights the map picture; territory overlay 0;
/// exploration all three) and, for overlay 1, whenever a building or chest comes or goes (the original's <c>MarkDirty</c>);
/// they reach the GPU once per frame in which something changed (<see cref="Flush"/>).
/// </para>
/// <para>
/// The map picture: the original has the scene render the map from above into a 512 × 512 target
/// (<c>MiniMap::RefreshMapTexture</c> S 005f1070; whether objects are in it is open, hud-panels.md §10 #9). The remake paints
/// each cell in its terrain pattern's mean colour (the pattern texture of <c>terrain_static_data.xml</c>, reduced on the
/// CPU) lit by the map's light as the original's terrain shader lights it (<c>ambient + lightColor · saturate(N·L)</c>,
/// rendering.md §3.3), and water cells (grid bit 0x4) in the map's water colour [the remake's own: a picture of the same
/// ground without a second render of the scene].
/// </para>
/// <para>
/// Not yet: the wheel zoom and the middle-button pan of the source rectangle (S 005f2390, S 005f2130), the ship and fight
/// symbols (S 005f5bb0 items 1 to 3).
/// </para>
/// </summary>
public sealed partial class MinimapView : Control
{
    readonly MinimapPixels pixels = null!;
    readonly IMapView map = null!;
    readonly World world = null!;
    readonly MapData shown = null!;
    readonly int local;
    readonly PlayerColours colours = null!;
    readonly Action<Vector3> focus = null!;
    readonly Camera3D eye = null!;
    readonly RenderContext rc = null!;
    readonly MinimapColours objectColours = null!;
    readonly Dictionary<int, (float R, float G, float B)> patternColours = new();
    readonly (float R, float G, float B) ambient = (1, 1, 1), lightColour = (0, 0, 0);
    readonly Vector3 toLight = Vector3.Up;
    readonly uint waterColour;
    readonly Image?[] images = new Image?[3];
    readonly ImageTexture?[] textures = new ImageTexture?[3];
    readonly bool[] changed = new bool[3];
    readonly Control symbolLayer = null!;
    GridRect? dirtyBase, dirtyTerritory;
    bool dirtyObjects;
    Vector2[] frame = Array.Empty<Vector2>();
    bool dragging;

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
    /// <param name="focus">moves the match camera to a ground point (Godot's x and z): the original's <c>FocusOnVertex</c></param>
    /// <param name="eye">the camera the view frame is taken from</param>
    /// <param name="symbols">the symbol definitions</param>
    public MinimapView(UiBuilder ui, UiElement e, RenderContext rc, MapData shown, World world, int local, PlayerColours colours,
                       Action<Vector3> focus, Camera3D eye, MinimapSymbols symbols)
    {
        Name = "miniMap";
        this.rc = rc;
        this.shown = shown;
        this.world = world;
        this.local = local;
        this.colours = colours;
        this.focus = focus;
        this.eye = eye;
        Symbols = symbols;
        map = world.Map!;
        MouseFilter = MouseFilterEnum.Stop;
        ClipContents = false;
        var r = e.Rect(new Vector2(1024, 768), ui.Screen);
        Size = r.Size;
        CustomMinimumSize = r.Size;
        objectColours = new MinimapColours(ColourAttr(e, "sacrifices_color"), ColourAttr(e, "chests_color"));
        if (shown.Environment is { } env)
        {
            ambient = (env.Ambient[0], env.Ambient[1], env.Ambient[2]);
            lightColour = (env.LightColor[0], env.LightColor[1], env.LightColor[2]);
            var d = MapData.LightDirectionD3D(env);
            // the light travels along d in the original's axes; toward the light in Godot's (z negated)
            toLight = new Vector3(-d.X, -d.Y, d.Z).Normalized();
        }
        var w = shown.Water;
        var wc = w?.WaterColor ?? w?.DeepColor;
        waterColour = wc is { Length: >= 3 } ? MinimapPixels.Argb(wc[0], wc[1], wc[2]) : 0xff203040u;

        pixels = new MinimapPixels(map.Width, map.Height);
        var all = GridRect.All(map.Width, map.Height);
        pixels.PaintBase(all, BaseColour, Explored);
        pixels.PaintTerritory(all, map, local, PlayerArgb);
        pixels.PaintObjects(Buildings(), Explored, objectColours);

        // the map picture is the widget's own shape: CaptureMapTexture S 005f3dd0 binds the capture to it
        // (ShapedObject::BindTexture) in the first update, so the layout's ui_ingame "0 0 1 1" is never drawn; it goes
        // through the shape's mask, the two overlay pictures through the mask of <overlays><shape> (menuingame.xml <miniMap>)
        var material = Hud.HudFrame.MaskedMaterial(rc, e.Child("shape"), Size);
        var overlayMaterial = Hud.HudFrame.MaskedMaterial(rc, e.Child("overlays").Child("shape"), Size) ?? material;
        for (int i = 0; i < 3; i++)
        {
            images[i] = Image.CreateFromData(map.Width, map.Height, false, Image.Format.Rgba8, Picture(i));
            textures[i] = ImageTexture.CreateFromImage(images[i]);
            var rect = new TextureRect
            {
                Name = i switch { 0 => "picture", 1 => "territory", _ => "objects" }, Texture = textures[i],
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
                TextureFilter = TextureFilterEnum.Nearest, MouseFilter = MouseFilterEnum.Ignore, Material = i == 0 ? material : overlayMaterial,
            };
            rect.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(rect);
        }
        symbolLayer = new SymbolLayer(this) { Name = "symbols", MouseFilter = MouseFilterEnum.Ignore };
        symbolLayer.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(symbolLayer);
    }

    /// <summary>
    /// The CPU pictures (tests and reports).
    /// </summary>
    public MinimapPixels Pixels => pixels;

    static uint ColourAttr(UiElement e, string name) =>
        BuildMode.BuildMenuLayout.Colour(e.Attr(name)) is { } c ? MinimapPixels.Argb(c.R, c.G, c.B, c.A) : 0xffffffffu;

    byte[] Picture(int i) => i switch { 0 => pixels.Base, 1 => pixels.Territory, _ => pixels.Objects };

    bool Explored(int x, int y) => map.IsExplored(new MapPos(x, y), local);

    uint PlayerArgb(int player)
    {
        var c = colours.Of(player);
        return MinimapPixels.Argb(c.R, c.G, c.B);
    }

    uint BaseColour(int x, int y)
    {
        int i = y * map.Width + x;
        var states = map.GridStates;
        if (i < states.Length && (states[i] & GridBits.Water) != 0) return waterColour;
        var patterns = map.Patterns;
        var (r, g, b) = i < patterns.Length ? PatternColour(patterns[i]) : (0f, 0f, 0f);
        var n = Normal(x, y);
        float lit = Math.Clamp(n.Dot(toLight), 0f, 1f);
        return MinimapPixels.Argb(r * Math.Min(1f, ambient.R + lightColour.R * lit), g * Math.Min(1f, ambient.G + lightColour.G * lit),
            b * Math.Min(1f, ambient.B + lightColour.B * lit));
    }

    // the terrain's normal at a cell's sample vertex, from its neighbours two vertices away in the row and the column
    Vector3 Normal(int x, int y)
    {
        var g = shown.Geometry;
        var v = HexGrid.SampleVertex(new MapPos(x, y));
        int x0 = Math.Max(0, v.X - 2), x1 = Math.Min(map.VertexWidth - 1, v.X + 2);
        int y0 = Math.Max(0, v.Y - 2), y1 = Math.Min(map.VertexHeight - 1, v.Y + 2);
        var a = g.Vertex(x0, v.Y) - g.Vertex(x1, v.Y);
        var b = g.Vertex(v.X, y0) - g.Vertex(v.X, y1);
        var n = b.Cross(a);
        if (n.Y < 0) n = -n;
        return n.LengthSquared() > 0 ? n.Normalized() : Vector3.Up;
    }

    // a pattern's mean colour: its texture (the alias's when it has one) decoded on the CPU and reduced to 16 × 16
    (float R, float G, float B) PatternColour(int id)
    {
        if (patternColours.TryGetValue(id, out var c)) return c;
        c = (0.5f, 0.5f, 0.5f);
        if (shown.PatternOf(id) is { } p && shown.TextureSource(p).Texture is { } tex && rc.Find(tex, AssetKinds.Texture) is { } entry)
        {
            try
            {
                using var s = rc.Vfs.Open(entry);
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                var img = new Image();
                var bytes = ms.ToArray();
                var err = entry.Path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) ? img.LoadDdsFromBuffer(bytes) : img.LoadPngFromBuffer(bytes);
                if (err == Error.Ok)
                {
                    if (img.IsCompressed()) img.Decompress();
                    img.ClearMipmaps();
                    img.Convert(Image.Format.Rgba8);
                    img.Resize(16, 16, Image.Interpolation.Lanczos);
                    float r = 0, g = 0, b = 0;
                    for (int yy = 0; yy < 16; yy++)
                        for (int xx = 0; xx < 16; xx++)
                        {
                            var px = img.GetPixel(xx, yy);
                            r += px.R; g += px.G; b += px.B;
                        }
                    c = (r / 256f, g / 256f, b / 256f);
                }
                else GD.PrintErr($"core.game.minimap: {entry.Path}: {err}");
            }
            catch (IOException ex) { GD.PrintErr($"core.game.minimap: {entry.Path}: {ex.Message}"); }
        }
        patternColours[id] = c;
        return c;
    }

    IEnumerable<MinimapBuilding> Buildings()
    {
        var ids = new List<EntityId>();
        world.Query(EntityKind.Building, GridRect.All(map.Width, map.Height), ids);
        var chests = new List<EntityId>();
        foreach (var id in ids)
        {
            if (!world.TryGet<IEntityView>(id, out var b) || b.Type?.Definition is not BuildingDef def) continue;
            // only a building on its anchor cell's object layer 1 (S 005f4390 walks that layer)
            if (map.ObjectAt(b.Cell, CellLayer.Building) != id) continue;
            chests.Clear();
            world.Query(EntityKind.Chest, new GridRect(b.Cell.X, b.Cell.Y, b.Cell.X, b.Cell.Y), chests);
            yield return new MinimapBuilding(b.Cell.X, b.Cell.Y, def.Military.TerritoryBuilding, def.Depot,
                def.Production.WorkingMode == BuildingWorkingMode.Sacrifice, chests.Count > 0);
        }
    }

    /// <summary>
    /// Takes one event of a published tick record: map changes mark their pictures' rectangles, buildings and chests that
    /// come or go mark overlay 1.
    /// </summary>
    public void Note(SimEvent e)
    {
        switch (e)
        {
            case MapChanged mc:
                var all = GridRect.All(map.Width, map.Height);
                if (mc.Layer == MapLayer.Heights)
                    Mark(ref dirtyBase, new GridRect(mc.Rect.X0 / 4 - 1, mc.Rect.Y0 / 4 - 1, mc.Rect.X1 / 4 + 1, mc.Rect.Y1 / 4 + 1));
                else if (mc.Layer == MapLayer.Patterns) Mark(ref dirtyBase, mc.Rect);
                else if (mc.Layer == MapLayer.Territory) Mark(ref dirtyTerritory, mc.Rect.IsEmpty ? all : mc.Rect);
                else if (mc.Layer == MapLayer.Exploration && (mc.Player == local || mc.Player < 0))
                {
                    var r = mc.Rect.IsEmpty ? all : mc.Rect;
                    Mark(ref dirtyBase, r);
                    Mark(ref dirtyTerritory, r);
                    dirtyObjects = true;
                }
                else if (mc.Layer == MapLayer.Reinitialised)
                {
                    Mark(ref dirtyBase, all);
                    Mark(ref dirtyTerritory, all);
                    dirtyObjects = true;
                }
                break;
            case EntityAdded a when a.Kind == EntityKind.Building || a.Kind == EntityKind.Chest:
                dirtyObjects = true;
                break;
            case EntityRemoved r when r.Kind == EntityKind.Building || r.Kind == EntityKind.Chest:
                dirtyObjects = true;
                break;
            case SacrificeState:
                dirtyObjects = true;
                break;
        }
    }

    static void Mark(ref GridRect? dirty, GridRect r) => dirty = dirty is { } d ? d.Union(r) : r;

    /// <summary>
    /// After a frame's ticks: repaints the marked rectangles and uploads the pictures that changed.
    /// </summary>
    public void Flush()
    {
        if (dirtyBase is { } b) { pixels.PaintBase(b, BaseColour, Explored); changed[0] = true; dirtyBase = null; }
        if (dirtyTerritory is { } t) { pixels.PaintTerritory(t, map, local, PlayerArgb); changed[1] = true; dirtyTerritory = null; }
        if (dirtyObjects) { pixels.PaintObjects(Buildings(), Explored, objectColours); changed[2] = true; dirtyObjects = false; }
        for (int i = 0; i < 3; i++)
        {
            if (!changed[i] || images[i] is not { } img || textures[i] is not { } tex) continue;
            img.SetData(map.Width, map.Height, false, Image.Format.Rgba8, Picture(i));
            tex.Update(img);
            changed[i] = false;
        }
    }

    // Godot's ground (x, z) → the minimap's 0..1 (u right, v down; the map's far side, larger y, at the top)
    Vector2 ToUv(float x, float z)
    {
        var (x0, x1, z0, z1) = shown.Geometry.Extent;
        return new Vector2((x - x0) / (x1 - x0), (z - z0) / (z1 - z0));
    }

    Vector2 FromUv(Vector2 uv)
    {
        var (x0, x1, z0, z1) = shown.Geometry.Extent;
        return new Vector2(x0 + uv.X * (x1 - x0), z0 + uv.Y * (z1 - z0));
    }

    /// <summary>
    /// A cell's place on the minimap in pixels of the widget (<c>MapCellToViewPos</c> S 005f20c0).
    /// </summary>
    public Vector2 CellToLocal(MapPos c)
    {
        var p = shown.Geometry.CellCenter(c);
        return ToUv(p.X, p.Z) * Size;
    }

    /// <summary>
    /// <c>FocusCameraOnCursor</c> S 005f1520: the camera to the map point under a point of the widget, clamped to the map.
    /// </summary>
    public void FocusAt(Vector2 local)
    {
        var uv = new Vector2(Math.Clamp(local.X / Size.X, 0f, 1f), Math.Clamp(local.Y / Size.Y, 0f, 1f));
        var p = FromUv(uv);
        focus(new Vector3(p.X, 0, p.Y));
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
        {
            dragging = mb.Pressed;
            if (mb.Pressed) FocusAt(mb.Position);
            AcceptEvent();
        }
        else if (e is InputEventMouseMotion mm && dragging)
        {
            FocusAt(mm.Position);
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
        Symbols.TickExpire();
        var corners = ViewFrame();
        if (!corners.SequenceEqual(frame) || Symbols.Symbols.Count > 0)
        {
            frame = corners;
            symbolLayer.QueueRedraw();
        }
    }

    /// <summary>
    /// The camera's near and far planes the original's frustum has (<c>nGame::Camera::ResetView</c> S 007867c0: 1 and 500;
    /// renderer.md §8.1); the remake's own camera may reach farther with the fog.
    /// </summary>
    const float NearPlane = 1f, FarPlane = 500f;

    // the camera's view frame on the minimap, in the widget's pixels (MiniMap::DrawCameraFrustum S 005f2a50 [known]): the
    // frustum's corners 0, 1, 7, 6 (Frustum::ComputeCorners S 004d51b0: left-bottom-near, right-bottom-near,
    // right-top-far, left-top-far), each cast from the camera position onto the ground (GroundRay.HitApprox,
    // Terrain_RayHitGroundApprox S 0068a610; a miss keeps the corner); the near pair always takes the result, the far pair only
    // when it lies nearer to the camera than the far corner; when all four miss there is no frame. A point goes to the map's
    // (u, v) = ((x − originX) / extentX, 1 − (z − originZ) / extentZ) in the original's axes (Map_GetWorldExtentX S 00686f80:
    // (vertices − 1) × step), then to the widget (TextureToViewCoords S 005f13f0 is the identity for the shape's mapping
    // "0 0 1 1")
    Vector2[] ViewFrame()
    {
        if (!IsInstanceValid(eye) || !eye.IsInsideTree()) return Array.Empty<Vector2>();
        var g = shown.Geometry;
        var vp = eye.GetViewport().GetVisibleRect().Size;
        var camGodot = eye.GlobalPosition;
        var cam = new Vector3(camGodot.X, camGodot.Y, -camGodot.Z);
        var screen = new[] { new Vector2(0, vp.Y), vp, new Vector2(vp.X, 0), Vector2.Zero };
        var corners = new Vector3[4];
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
        if (misses == 4) return Array.Empty<Vector2>();
        float extentX = (g.Map.VertexWidth - 1) * g.StepX, extentZ = (g.Map.VertexHeight - 1) * g.StepZ;
        var result = new Vector2[4];
        for (int k = 0; k < 4; k++)
        {
            var uv = new Vector2((corners[k].X - g.OriginX) / extentX, 1 - (corners[k].Z - g.OriginZ) / extentZ);
            result[k] = uv * Size;
        }
        return result;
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

    sealed partial class SymbolLayer : Control
    {
        readonly MinimapView owner;

        public SymbolLayer(MinimapView owner) => this.owner = owner;

        public override void _Draw()
        {
            var f = owner.frame;
            if (f.Length == 4)
            {
                // each edge clipped to the round picture and drawn in white with the shape's alpha (the layout's shape has no
                // colour: 1), its ends truncated to whole pixels (__ftol2) as UIRenderer::DrawLine2D S 004e1cb0 takes them
                for (int k = 0; k < 4; k++)
                    if (ClipToCircle(f[k], f[(k + 1) & 3], owner.Size) is { } seg)
                        DrawLine(new Vector2((int)seg.A.X, (int)seg.A.Y), new Vector2((int)seg.B.X, (int)seg.B.Y), Colors.White, 1f);
            }
            foreach (var s in owner.Symbols.Symbols)
            {
                if (!owner.Symbols.Definitions.TryGetValue(s.Type, out var d)) continue;
                if (owner.rc.Texture($"game/gfx/{d.Texture}.dds") is not { } tex) continue;
                var at = owner.CellToLocal(new MapPos((int)s.X, (int)s.Y));
                DrawTextureRectRegion(tex, new Rect2(at - new Vector2(d.W, d.H) / 2, new Vector2(d.W, d.H)), new Rect2(d.X, d.Y, d.W, d.H));
            }
        }
    }
}

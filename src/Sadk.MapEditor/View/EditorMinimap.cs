using Core.Game.Rendering.Hud;
using Core.Game.Rendering.Minimap;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;

namespace Core.MapEditor;

/// <summary>
/// The editor's minimap (docs/remake/map-editor.md §2: "the map from above, resizable; a click moves the view"), the region
/// <c>core.mapeditor.minimap</c> that <c>mapeditor/screen.xml</c> places: core.game's overview picture of the map
/// (<see cref="MinimapOverview"/>, the original's <c>Scene::RenderOverviewTexture</c> S 00680d90: the scene from straight above,
/// terrain, map objects and water), drawn again a moment after the edits, with the camera's view on it; a left press, and every
/// move while it stays held, moves the view to the point (as the game's minimap focuses the vertex under the cursor,
/// <c>MiniMap::FocusCameraOnCursor</c> S 005f1520). core.game's minimap widget itself is the game screen's (its round mask, the
/// local player's exploration, the players' symbols), which a world that stands still without players does not have. In the game's
/// look (<see cref="EditorLook"/>) it stands in the match minimap's round brass frame, masked round as the match's is
/// (<see cref="MinimapFrame"/>), the view's frame and the marks cut at the mask too, and a press outside the round does nothing; in
/// the plain look it fills its region, square.
/// </summary>
internal sealed partial class EditorMinimap : Control
{
    /// <summary>
    /// How long after the last edit the picture is drawn again, in seconds.
    /// </summary>
    public const double RedrawDelay = 1.0;

    readonly EditorContext c = null!;
    readonly MinimapOverview overview = null!;
    readonly TextureRect picture = null!;
    readonly Control frameLayer = null!;
    double redrawIn = -1;
    bool dragging;
    Vector2[] frame = [];

    // the round mask's materials (the game's look), whose rectangle follows the widget's size
    readonly List<ShaderMaterial> masks = new();

    public EditorMinimap() { }

    EditorMinimap(EditorContext c, MinimapFrame? round)
    {
        this.c = c;
        Name = "Minimap";
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Stop;
        overview = new MinimapOverview(c.Renderer, c.Shown);
        AddChild(overview);
        picture = new TextureRect
        {
            Texture = overview.GetTexture(), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore, Visible = false,
        };
        picture.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(picture);
        // the view's frame over the picture
        frameLayer = new Control { MouseFilter = MouseFilterEnum.Ignore };
        frameLayer.SetAnchorsPreset(LayoutPreset.FullRect);
        frameLayer.Draw += () =>
        {
            DrawMarks();
            if (frame.Length == 4) frameLayer.DrawPolyline([.. frame, frame[0]], new Color(1, 1, 1, 0.9f), 1.5f);
        };
        AddChild(frameLayer);
        overview.Rendered += () => picture.Visible = true;
        overview.Request();
        c.MapEdited += _ => redrawIn = RedrawDelay;
        if (round is null) return;
        // the picture, the view's frame and the marks through the match minimap's mask
        foreach (var item in new CanvasItem[] { picture, frameLayer })
            if (HudFrame.MaskShaderMaterial(c.Render, round.Shape, Vector2.One) is { } m)
            {
                item.Material = m;
                masks.Add(m);
            }
        Round = masks.Count > 0;
        Resized += () =>
        {
            foreach (var m in masks) m.SetShaderParameter("rect_size", Size);
        };
    }

    // drawn round (the game's look): a press outside the round does nothing
    bool Round { get; }

    /// <summary>
    /// The region's builder: the minimap in a panel of the region's size; in the game's look in the match minimap's frame.
    /// </summary>
    public static Control Create(EditorContext c)
    {
        var panel = new PanelContainer { ThemeTypeVariation = EditorVariations.Minimap };
        var frame = EditorLook.IsGame(c.Mod.Settings) ? MinimapFrame.Read(c.Render) : null;
        if (frame is null)
        {
            panel.AddChild(new EditorMinimap(c, null) { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill });
            return panel;
        }
        var holder = new Control { Name = "Frame", MouseFilter = MouseFilterEnum.Ignore };
        panel.AddChild(holder);
        var minimap = new EditorMinimap(c, frame)
        {
            AnchorLeft = frame.Inner.Position.X, AnchorTop = frame.Inner.Position.Y,
            AnchorRight = frame.Inner.End.X, AnchorBottom = frame.Inner.End.Y,
        };
        holder.AddChild(minimap);
        var border = new TextureRect
        {
            Name = "Border", Texture = frame.Border, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore,
        };
        border.SetAnchorsPreset(LayoutPreset.FullRect);
        holder.AddChild(border);
        return panel;
    }

    public override void _Process(double delta)
    {
        if (redrawIn >= 0 && (redrawIn -= delta) < 0) overview.Request();
        var corners = ViewFrame();
        if (!corners.AsSpan().SequenceEqual(frame) || MarksChanged)
        {
            frame = corners;
            frameLayer.QueueRedraw();
        }
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b)
        {
            if (b.Pressed && Round && (b.Position - Size / 2).Length() > Math.Min(Size.X, Size.Y) / 2) return;
            dragging = b.Pressed;
            if (b.Pressed) Focus(b.Position);
            AcceptEvent();
        }
        else if (e is InputEventMouseMotion m && dragging)
        {
            Focus(m.Position);
            AcceptEvent();
        }
    }

    // the picture spans the box of the corner cells' centres (MinimapOverviewCamera.Fit), its top the map's far side (the largest
    // y), stretched to the widget; a point of the widget is a point of that box
    (Vector3 A, Vector3 B) Box()
    {
        var g = c.Geometry;
        return (g.CellCenter(new MapPos(0, 0)), g.CellCenter(new MapPos(c.Map.Width - 1, c.Map.Height - 1)));
    }

    void Focus(Vector2 at)
    {
        if (Size.X <= 0 || Size.Y <= 0) return;
        var (a, b) = Box();
        float u = Math.Clamp(at.X / Size.X, 0, 1), v = Math.Clamp(at.Y / Size.Y, 0, 1);
        // Godot's z runs against the map's y: the picture's top (v = 0) is the far side, the smallest z
        float x = Mathf.Lerp(Math.Min(a.X, b.X), Math.Max(a.X, b.X), u);
        float z = Mathf.Lerp(Math.Min(a.Z, b.Z), Math.Max(a.Z, b.Z), v);
        c.Camera.Focus = new Vector3(x, 0, z);
        c.Camera.Apply();
    }

    // the ground under the view's corners, as points of the widget
    Vector2[] ViewFrame()
    {
        var cam = c.Renderer.Camera;
        if (!IsInstanceValid(cam) || !cam.IsInsideTree() || Size.X <= 0) return [];
        var vp = cam.GetViewport().GetVisibleRect().Size;
        var (a, b) = Box();
        float x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X, b.X), z0 = Math.Min(a.Z, b.Z), z1 = Math.Max(a.Z, b.Z);
        var result = new Vector2[4];
        var screen = new[] { new Vector2(0, vp.Y), vp, new Vector2(vp.X, 0), Vector2.Zero };
        var plane = new Plane(Vector3.Up, c.Geometry.WaterY);
        for (int k = 0; k < 4; k++)
        {
            var from = cam.ProjectRayOrigin(screen[k]);
            var dir = cam.ProjectRayNormal(screen[k]);
            var hit = plane.IntersectsRay(from, dir) ?? from + dir * cam.Far;
            result[k] = new Vector2((hit.X - x0) / Math.Max(x1 - x0, 0.001f) * Size.X, (hit.Z - z0) / Math.Max(z1 - z0, 0.001f) * Size.Y);
        }
        return result;
    }
}

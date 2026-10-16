using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Session;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// A match's build mode: the original's world-click state machine for building (<c>nMenu::MenuSelection</c>, ingame-ui.md
/// §3.5, §3.8.10), the build menu (<see cref="BuildMenuView"/>), the info-map overlay (<see cref="BuildOverlayLayer"/>) and the
/// cell marker. It changes nothing in the simulation: a chosen building goes out as the intent <c>core.game.build</c>, whose
/// handler submits <see cref="PlaceBuilding"/> (<see cref="BuildHandlers"/>).
/// <para>
/// The original's flow (<c>MenuSelection::HandleClick</c> S 00617910), the default:
/// </para>
/// <list type="number">
/// <item><description>Mode 1: a left click on a cell with nothing selected reads the cell's construction flags for the local
/// player. If a building fits (<c>flags &amp; 0x1f</c>) the build menu opens for that cell (<c>BeginBuildPlacement</c>
/// S 006176d0: the flags are the menu's filter, the "direct" flag is set, mode 2, the cell marked); if only a flag fits
/// (<c>flags == 0x20</c>) the cell is selected for the create-flag box (kind 0x13; not built yet: the cell is marked).</description></item>
/// <item><description>Choosing a building in the menu sends <c>0x20002</c> for the remembered cell at once, if it is inside the
/// map, and returns to mode 1 with the selection reset (<c>OnChildClicked</c> S 006340b0): one building per opening. A
/// button whose type id is 0 does nothing (the handler tests the id against 0 and −1).</description></item>
/// <item><description>Mode 2, a left click on the world with no type chosen: mode 1, reset, and the click counts again as a
/// mode-1 click (another buildable cell opens the menu there). A right click: shows the box when it is hidden, else
/// mode 1 and reset (<c>HandleRightClick</c> S 00617bc0). The box's close button, Esc and a right click on the box
/// reset too.</description></item>
/// </list>
/// <para>
/// Type first [the remake's own, a key of its own]: the original's box also has a mode without a cell (the "direct" flag
/// clear): a click on a button marks the type, and every later left click on the world sends <c>0x20002</c> for the cell
/// under the cursor, staying in mode 2 (S 00617910, S 006340b0). The original never enters it (its only writer of the flag
/// sets it, S 006176d0); the action <see cref="MenuAction"/> (B, rebindable) opens the menu that way. While a type is chosen
/// the cursor's cell is marked green where the type fits the cell's flags (<see cref="ConstructionIcons.TypeFits"/>) and red
/// where not, and the overlay is shown until the placement ends.
/// </para>
/// <para>
/// Info-map mode (<see cref="InfoMapAction"/>, the original's <c>btInfoMap1</c> with the hotkey space): toggles the overlay,
/// whose colour fades linearly over 0.2 s from its last drawn value to (1, 1, 1, on ? 1 : 0)
/// (<c>nMenu::Game::StartOverlayColorFade</c> S 005eac30, <c>nMenu::Game::Update</c> S 005efea0, which does not advance the
/// fade while paused). The overlay never depends on a chosen type: the original's icon is the cell's alone (S 006b36d0).
/// </para>
/// </summary>
public sealed partial class BuildController : Node
{
    /// <summary>
    /// The info-map toggle (<c>btInfoMap1</c> of <c>menuingame.xml</c>, hotkey space).
    /// </summary>
    public const string InfoMapAction = "core.game.infomap";

    /// <summary>
    /// Opens the build menu without a cell (type first) [the remake's own].
    /// </summary>
    public const string MenuAction = "core.game.buildmenu";

    /// <summary>
    /// The info-map fade's length (S 005efea0: 0.2).
    /// </summary>
    public const double FadeSeconds = 0.2;

    /// <summary>
    /// How far the pointer may move between press and release for a click [the remake's own: the free camera pans with a
    /// left drag].
    /// </summary>
    public const float ClickSlop = 4;

    /// <summary>
    /// The actions with their default keys (rebindable in <c>settings.xml &lt;Input&gt;</c>).
    /// </summary>
    public static IReadOnlyList<(string Action, InputEvent[] Events)> Actions => new (string, InputEvent[])[]
    {
        (InfoMapAction, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Space } }),
        (MenuAction, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.B } }),
    };

    readonly MapRenderer renderer = null!;
    readonly CurrentMatch match = null!;
    readonly IntentEmitter intents = null!;
    readonly ISimHost host = null!;
    readonly BuildOverlayLayer? overlay;
    readonly BuildMenuView menu = null!;
    readonly MeshInstance3D marker = new() { Name = "BuildMarker", Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    readonly StandardMaterial3D markerMaterial = new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled, DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
    };
    readonly Func<MapPos, uint> flags = null!;
    readonly int local;
    int mode = 1;
    bool direct;
    MapPos cell = MapPos.None, hovered = MapPos.None, markerCell = MapPos.None;
    BuildMenuEntry? chosen;
    int lastTab = -1;
    // info map: on or off, the fade's start (real seconds, −1 none), from and to, the alpha last drawn
    bool infoMap, autoInfoMap;
    double fadeStart = -1;
    float fadeFrom, fadeTo, lastDrawn;
    Vector2? leftDown, rightDown;

    public BuildController() { }

    /// <param name="renderer">the match's map renderer (picking, the overlay layer, the marker)</param>
    /// <param name="ui">the HUD's root the menu goes under</param>
    /// <param name="match">the game's current match (pause, hang)</param>
    /// <param name="intents">where the chosen building goes</param>
    /// <param name="host">the tick driver whose world's views are read</param>
    /// <param name="local">the local player's index</param>
    /// <param name="flagsOverride">a flags source instead of the world's grid (the debug rule), or null</param>
    public BuildController(MapRenderer renderer, Control ui, CurrentMatch match, IntentEmitter intents, ISimHost host, int local,
                           Func<MapPos, uint>? flagsOverride = null)
    {
        Name = "BuildMode";
        ProcessMode = ProcessModeEnum.Always;
        this.renderer = renderer;
        this.match = match;
        this.intents = intents;
        this.host = host;
        this.local = local;
        flags = flagsOverride ?? (c => host.World.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, local) : 0);
        var rc = renderer.Context;
        var layoutDoc = rc.Document(BuildMenuLayout.LayoutFile);
        var layout = BuildMenuLayout.Read(layoutDoc, rc.Document(BuildMenuLayout.TemplatesFile));
        float fadeIn = float.TryParse((string?)layoutDoc?.Root?.Element("selection")?.Element("infoboxes")?.Attribute("fadeInTime"),
            System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : 0;
        var icons = BuildingIcons.Read(rc.Document(BuildingIcons.File));
        foreach (var p in layout.Problems) GD.PrintErr($"core.game.build: {p}");
        if (icons.Count == 0) GD.PrintErr($"core.game.build: {BuildingIcons.File} has no <Buildings>; the menu's buttons have no icons");
        menu = new BuildMenuView(layout, icons, rc.Texture, fadeIn);
        menu.Chosen += Choose;
        menu.CloseRequested += () => Reset();
        ui.AddChild(menu);
        overlay = renderer.Layer<BuildOverlayLayer>();
        if (overlay is not null) overlay.Flags = flags;
        else GD.PrintErr("core.game.build: the renderer has no build overlay layer; the info map shows nothing");
        markerMaterial.RenderPriority = 1;
        marker.Layers = RenderLayers.Overlays;
        marker.MaterialOverride = markerMaterial;
        renderer.AddChild(marker);
        match.Build = this;
    }

    /// <summary>
    /// The build mode of a match: the world's construction flags for the local player, or the debug rule when the game was
    /// started with <see cref="DebugBuildFlags.Option"/>.
    /// </summary>
    public static BuildController ForMatch(MapRenderer renderer, Control ui, CurrentMatch match, IntentEmitter intents, ISimHost host, int local)
    {
        Func<MapPos, uint>? debug = null;
        if (DebugBuildFlags.Requested)
        {
            var starts = host.World.View<MapSystem>()?.Info.StartPositions;
            var start = starts is not null && local < starts.Count ? starts[local] : MapPos.None;
            GD.Print($"core.game.build: DEBUG construction flags from {DebugBuildFlags.Option}, not the simulation's (start {start})");
            debug = c => host.World.Map is { } m ? DebugBuildFlags.Rule(m, c, local, start) : 0;
        }
        return new BuildController(renderer, ui, match, intents, host, local, debug);
    }

    /// <summary>
    /// The info-map mode is on.
    /// </summary>
    public bool InfoMap => infoMap;

    /// <summary>
    /// 1 normal, 2 build placement (the original's <c>MenuSelection</c> modes).
    /// </summary>
    public int Mode => mode;

    /// <summary>
    /// The menu.
    /// </summary>
    public BuildMenuView Menu => menu;

    /// <summary>
    /// The match's tick records: a change of the local player's construction flags rebuilds the overlay's regions under it.
    /// </summary>
    public void Apply(TickRecord record)
    {
        foreach (var e in record.Events.Span)
        {
            if (e is not MapChanged m || overlay is null) continue;
            if (m.Layer == MapLayer.Reinitialised) overlay.MarkAll();
            else if (m.Layer == MapLayer.ConstructionFlags && (m.Player == local || m.Player < 0)) overlay.Refresh(m.Rect);
        }
    }

    /// <summary>
    /// Takes the build mode away (the match closes).
    /// </summary>
    public void Close()
    {
        if (match.Build == this) match.Build = null;
        if (overlay is not null) { overlay.Flags = null; overlay.Alpha = 0; }
        marker.QueueFree();
    }

    /// <summary>
    /// <c>btInfoMap1</c>: info-map mode on or off, with the fade.
    /// </summary>
    public void ToggleInfoMap()
    {
        autoInfoMap = false;
        SetInfoMap(!infoMap);
    }

    void SetInfoMap(bool on)
    {
        infoMap = on;
        fadeFrom = lastDrawn;
        fadeTo = on ? 1 : 0;
        fadeStart = Godot.Time.GetTicksUsec() / 1e6;
    }

    /// <summary>
    /// A left click on a cell, as the original's <c>MenuSelection::HandleClick</c> takes it (also the unattended
    /// <c>core.game.buildmenu?x=…&amp;y=…</c>).
    /// </summary>
    public void Click(MapPos c)
    {
        if (mode == 2)
        {
            if (chosen is { } type && !direct)
            {
                // the type-first placement: every click sends, the mode stays (S 00617a1f)
                if (InMap(c)) Send(type, c);
                return;
            }
            Reset();
        }
        // mode 1 with nothing selected (the remake has no object selection yet)
        uint f = flags(c);
        if ((f & 0x1f) != 0) BeginPlacement(c, f);
        else if (f == 0x20) MarkCell(c, Neutral);
    }

    /// <summary>
    /// A right click on the world (<c>HandleRightClick</c> S 00617bc0).
    /// </summary>
    public void RightClick()
    {
        if (mode == 2 && !menu.Visible)
        {
            menu.Visible = true;
            return;
        }
        Reset();
    }

    /// <summary>
    /// Opens the menu without a cell, type first [the remake's own].
    /// </summary>
    public void OpenTypeFirst()
    {
        Reset();
        if (Entries(0) is not { } entries) return;
        mode = 2;
        direct = false;
        menu.Open(entries, lastTab = BuildMenuModel.FirstTab(entries, 0, lastTab), BuildMenuModel.HelpKey(0));
    }

    void BeginPlacement(MapPos c, uint filter)
    {
        if (Entries(filter) is not { } entries) return;
        mode = 2;
        direct = true;
        cell = c;
        menu.Open(entries, lastTab = BuildMenuModel.FirstTab(entries, filter, lastTab), BuildMenuModel.HelpKey(filter));
        MarkCell(c, Neutral);
    }

    List<BuildMenuEntry>? Entries(uint filter)
    {
        var tribe = host.World.View<IPlayersView>()?.PlayerOf(local).Tribe?.Definition as TribeDef;
        if (tribe is null)
        {
            GD.PrintErr($"core.game.build: player {local} has no tribe; no build menu");
            return null;
        }
        // Player::IsLocked (menu.lockBuilding) is not in the player view yet: nothing is locked
        var skipped = new List<Sadk.Engine.Registry.RegistryEntry>();
        var list = BuildMenuModel.For(tribe, filter, null, skipped);
        foreach (var s in skipped) GD.PrintErr($"core.game.build: {s} has a size mask without a plot class (bits 0..4); left out of the menu");
        return list;
    }

    void Choose(BuildMenuEntry e)
    {
        if (!e.Enabled || BuildParams.For(e, MapPos.None) is null) return;
        if (direct)
        {
            if (!InMap(cell)) return;
            Send(e, cell);
            Reset();
            return;
        }
        chosen = e;
        menu.Mark(e);
        if (!infoMap)
        {
            autoInfoMap = true;
            SetInfoMap(true);
        }
    }

    void Send(BuildMenuEntry e, MapPos c)
    {
        if (BuildParams.For(e, c) is { } p) intents.Emit("core.game.build", ("type", p.Type), ("x", p.X), ("y", p.Y));
    }

    /// <summary>
    /// <c>ResetSelection</c> S 00615d10 and mode 1: the box hidden, the marker cleared, the chosen type forgotten; the
    /// info map the type-first placement turned on goes off again.
    /// </summary>
    void Reset()
    {
        mode = 1;
        direct = false;
        chosen = null;
        cell = MapPos.None;
        menu.Mark(null);
        menu.Close();
        MarkCell(MapPos.None, Neutral);
        if (autoInfoMap)
        {
            autoInfoMap = false;
            SetInfoMap(false);
        }
    }

    bool InMap(MapPos c) => renderer.Map is { } m && c.X >= 0 && c.Y >= 0 && c.X < m.Map.Width && c.Y < m.Map.Height;

    public override void _UnhandledInput(InputEvent e)
    {
        if (e.IsActionPressed(InfoMapAction))
        {
            GetViewport().SetInputAsHandled();
            if (match.TakesKey(InfoMapAction)) intents.Emit(InfoMapAction);
            return;
        }
        if (e.IsActionPressed(MenuAction))
        {
            GetViewport().SetInputAsHandled();
            if (match.TakesKey(MenuAction)) intents.Emit(MenuAction);
            return;
        }
        if (e.IsActionPressed("ui_cancel") && mode == 2)
        {
            GetViewport().SetInputAsHandled();
            Reset();
            return;
        }
        // clicks on the world: a press and a release close together; the press and release go on to the camera
        if (e is not InputEventMouseButton mb) return;
        if (mb.ButtonIndex == MouseButton.Left)
        {
            if (mb.Pressed) leftDown = mb.Position;
            else if (leftDown is { } d && d.DistanceTo(mb.Position) <= ClickSlop)
            {
                leftDown = null;
                // left clicks on the world are swallowed while the session hangs (OnMouseButton0Down S 005eaae0)
                if (!match.Hanging && CellUnder(mb.Position) is { } c) Click(c);
            }
        }
        else if (mb.ButtonIndex == MouseButton.Right)
        {
            if (mb.Pressed) rightDown = mb.Position;
            else if (rightDown is { } d && d.DistanceTo(mb.Position) <= ClickSlop)
            {
                rightDown = null;
                RightClick();
            }
        }
    }

    MapPos? CellUnder(Vector2 screen) =>
        renderer.Pick(screen) is { } p && renderer.CellAt(p.X, p.Z) is { } c ? new MapPos(c.X, c.Y) : null;

    public override void _Process(double delta)
    {
        // the fade advances only while the game is not paused (nMenu::Game::Update returns before it)
        if (fadeStart >= 0 && !match.Paused)
        {
            double t = Godot.Time.GetTicksUsec() / 1e6 - fadeStart;
            float a = t <= FadeSeconds ? fadeFrom + (float)(t / FadeSeconds) * (fadeTo - fadeFrom) : fadeTo;
            if (t > FadeSeconds) fadeStart = -1;
            if (overlay is not null) overlay.Alpha = a;
            // the overlay keeps the colour it last drew with (S 00688c40 copies it only while alpha > 0)
            if (a > 0) lastDrawn = a;
        }
        // the cursor's cell, only while something shows it (a ray march per frame otherwise wasted)
        bool placing = mode == 2 && chosen is not null && !direct;
        hovered = (placing || (overlay?.Alpha ?? 0) > 0) && renderer.Map is not null && CellUnder(GetViewport().GetMousePosition()) is { } h
            ? h : MapPos.None;
        // the overlay skips the cursor's cell (S 006b36d0)
        if (overlay is not null) overlay.Excluded = hovered;
        if (mode == 2 && chosen is { } type && !direct)
            MarkCell(hovered, ConstructionIcons.TypeFits(flags(hovered), type.Building.Size) ? Fits : DoesNotFit);
    }

    // the marker's tints [the remake's own]: the original marks the clicked cell with a selection decal whose picture is
    // not read yet (rendering.md §3.14)
    static Color Neutral => new(1, 1, 1, 0.35f);
    static Color Fits => new(0.3f, 1, 0.3f, 0.45f);
    static Color DoesNotFit => new(1, 0.25f, 0.2f, 0.45f);

    /// <summary>
    /// Marks a cell with a hexagon laid on the drawn terrain (the original marks the clicked cell, <c>x · 4</c> (+2 on odd
    /// rows), <c>y · 4</c>, size 4, S 006176d0); <see cref="MapPos.None"/> clears it.
    /// </summary>
    void MarkCell(MapPos c, Color tint)
    {
        markerMaterial.AlbedoColor = tint;
        if (c == markerCell && marker.Visible == !c.IsNone) return;
        markerCell = c;
        if (c.IsNone || renderer.Map is not { } map)
        {
            marker.Visible = false;
            return;
        }
        marker.Mesh = Hexagon(map.Geometry, c);
        marker.Visible = true;
    }

    // a pointy-top hexagon around the cell's point whose width is the cell spacing (4 vertex steps), so neighbours'
    // hexagons meet; each of its six triangles split into rings that follow the surface, lifted a little
    static ArrayMesh Hexagon(MapGeometry g, MapPos c)
    {
        const int Rings = 4;
        const float Lift = 0.15f;
        var centre = g.CellCenter(c);
        float r = 4 * g.StepX / MathF.Sqrt(3);
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 At(float x, float z) => new(x, g.HeightAt(x, z) + Lift, z);
        for (int k = 0; k < 6; k++)
        {
            float a0 = Mathf.DegToRad(90 + 60 * k), a1 = Mathf.DegToRad(150 + 60 * k);
            var p0 = new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * r;
            var p1 = new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * r;
            for (int i = 0; i < Rings; i++)
            {
                float t0 = (float)i / Rings, t1 = (float)(i + 1) / Rings;
                var a = p0 * t0; var b = p1 * t0; var d = p0 * t1; var e = p1 * t1;
                st.AddVertex(At(centre.X + d.X, centre.Z + d.Y));
                st.AddVertex(At(centre.X + e.X, centre.Z + e.Y));
                st.AddVertex(At(centre.X + a.X, centre.Z + a.Y));
                if (i == 0) continue;
                st.AddVertex(At(centre.X + a.X, centre.Z + a.Y));
                st.AddVertex(At(centre.X + e.X, centre.Z + e.Y));
                st.AddVertex(At(centre.X + b.X, centre.Z + b.Y));
            }
        }
        return st.Commit();
    }
}

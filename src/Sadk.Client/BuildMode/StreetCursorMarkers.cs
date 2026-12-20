using Core.Game.ReadModel.Queries;
using Core.Game.Map.Kernels;
using Core.Game.Rendering.Selection;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// One picture of the game cursor in street placement: a rectangle of <see cref="StreetCursorRules.Atlas"/> on a cell,
/// centred on the cell's point (the slope markers) or standing on it (the cursor's own marker).
/// </summary>
public readonly record struct StreetCursorMarker(MapPos Cell, Rect2 Region, bool Centred);

/// <summary>
/// What the game cursor shows while a street is placed (camera-input-cutscenes.md §3.10), in the original's drawing order:
/// <list type="number">
/// <item><description>the slope markers (<c>nGame::Cursor::DrawStreetSlopeMarkers</c> S 00788f90, called by
/// <c>Cursor::Update</c> S 0078a2b0 while the cursor is in placement mode and <c>nGame::System::Render</c> S 007835d0 hands it a
/// street path): a cog on the anchor (the start flag, then the last accepted waypoint); on each of its six neighbours
/// (directions 0..5, <c>MapPos::StepDirection</c> S 00675000) a circular arrow when the neighbour is on the path already,
/// otherwise, for placement kinds 1 and 2 when a land street may pass the neighbour (<c>CanStreetPassCell(cell, player, 0,
/// none)</c> S 0052fb10), the arrow of the slope class from the anchor to it (<c>GetSlopeClassBetween</c> S 00676200: green
/// flat, green, orange and red up or down), and then, for kinds 0 and 2 when a water street may step there
/// (<c>CanStreetStepTo(anchor, cell, player, path, none)</c> S 0052f5c0), the green flat bar over it;</description></item>
/// <item><description>the cursor's own marker on its cell (<c>Cursor::UpdateCellMarker</c> S 007885e0 in placement mode): a
/// street with a forbidden sign where no street may pass, a street with a flag where a flag may stand
/// (<c>CanPlaceFlagAt</c> S 0052f8a0), a plain street otherwise.</description></item>
/// </list>
/// Nothing is drawn unless the cursor's cell lies in the map (<c>Cursor::Update</c> returns before both).
/// <para>
/// A slope of class +4 shows the atlas's empty pixel (726, 710, 1 × 1), so nothing; class −4 has no case in the original's
/// switch and draws the marker's previous picture again. The remake draws nothing for −4 either: a stale arrow on a cliff
/// misleads the player (a UI bug fixed outright).
/// </para>
/// </summary>
public static class StreetCursorRules
{
    /// <summary>
    /// The pictures' texture: <c>"ui_ingame5"</c> through the UI resource manager (S 00788f90, S 007885e0).
    /// </summary>
    public const string Atlas = "game/gfx/ui_ingame5.dds";

    /// <summary>
    /// The anchor's cog, <c>(362, 619, 87, 54)</c> (S 00788f90).
    /// </summary>
    public static Rect2 AnchorRegion => new(362, 619, 87, 54);

    /// <summary>
    /// A neighbour on the path already, the circular arrow <c>(270, 619, 87, 54)</c> (S 00788f90).
    /// </summary>
    public static Rect2 OnPathRegion => new(270, 619, 87, 54);

    /// <summary>
    /// The cursor's marker in placement mode, <c>(u, 600, 82, 85)</c> (S 007885e0): <c>u</c> = 179 where no street passes,
    /// 92 where a flag may be placed, 4 otherwise.
    /// </summary>
    public static Rect2 CursorRegion(bool streetPasses, bool flagFits) => new(!streetPasses ? 179 : flagFits ? 92 : 4, 600, 82, 85);

    /// <summary>
    /// The arrow of a slope class (S 00788f90), 94 × 73 at y 707: 0 at x 2 (the flat bar, also the water step's picture),
    /// 1 at 108, −1 at 214, 2 at 311, −2 at 417, 3 at 524, −3 at 629; null for ±4 and anything else.
    /// </summary>
    public static Rect2? SlopeRegion(int slopeClass) => slopeClass switch
    {
        0 => new Rect2(2, 707, 94, 73),
        1 => new Rect2(108, 707, 94, 73),
        -1 => new Rect2(214, 707, 94, 73),
        2 => new Rect2(311, 707, 94, 73),
        -2 => new Rect2(417, 707, 94, 73),
        3 => new Rect2(524, 707, 94, 73),
        -3 => new Rect2(629, 707, 94, 73),
        _ => null,
    };

    /// <summary>
    /// The markers for a frame (see the class), appended to <paramref name="into"/> in drawing order.
    /// </summary>
    /// <param name="street">the street placement, or null (nothing is drawn unless it is <see cref="StreetBuildMode.Placing"/>)</param>
    /// <param name="cursor">the cursor's cell</param>
    /// <param name="inMap">whether a cell lies in the map</param>
    /// <param name="height">the height of a cell's sample vertex (<see cref="HexGrid.SampleVertex"/>)</param>
    /// <param name="queries">the street queries; null draws only the anchor and the path's neighbours</param>
    /// <param name="into">the list the markers are appended to</param>
    [ReadsWorld]
    public static void Markers(StreetBuildMode? street, MapPos cursor, Func<MapPos, bool> inMap, Func<MapPos, int> height,
                               IStreetNetQueries? queries, List<StreetCursorMarker> into)
    {
        if (street is not { Placing: true } s || cursor.IsNone || !inMap(cursor)) return;
        Markers(s, cursor, inMap, height,
            queries is null ? null : StreetCursor.Compute(queries, s.Player, s.Anchor, cursor, s.PlacementKind, s.CursorPath), into);
    }

    /// <summary>
    /// The markers for a frame from the answer of the street cursor's question (<see cref="StreetCursor"/>, a standing query the
    /// thread that holds the world answers: docs/remake/sim-boundary.md §4.4); without an answer only the anchor, the path's
    /// neighbours and the cursor's refused marker.
    /// </summary>
    public static void Markers(StreetBuildMode? street, MapPos cursor, Func<MapPos, bool> inMap, Func<MapPos, int> height,
                               StreetCursorAnswer? answer, List<StreetCursorMarker> into)
    {
        if (street is not { Placing: true } s || cursor.IsNone || !inMap(cursor)) return;
        var anchor = s.Anchor;
        var path = s.CursorPath;
        if (inMap(anchor)) into.Add(new StreetCursorMarker(anchor, AnchorRegion, true));
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(anchor, dir);
            if (Contains(path, n))
            {
                into.Add(new StreetCursorMarker(n, OnPathRegion, true));
                continue;
            }
            if (answer is not { Known: true } a) continue;
            if (a.Passes(dir) && SlopeRegion(SlopeRules.SlopeClass(height(n) - height(anchor))) is { } slope)
                into.Add(new StreetCursorMarker(n, slope, true));
            if (a.Steps(dir)) into.Add(new StreetCursorMarker(n, SlopeRegion(0)!.Value, true));
        }
        bool passes = answer is { Known: true, CursorPasses: true };
        bool flag = passes && answer!.Value.CursorFlag;
        into.Add(new StreetCursorMarker(cursor, CursorRegion(passes, flag), false));
    }

    static bool Contains(IReadOnlyList<MapPos> path, MapPos c)
    {
        for (int i = 0; i < path.Count; i++)
            if (path[i] == c) return true;
        return false;
    }
}

/// <summary>
/// The game cursor's pictures in street placement (<see cref="StreetCursorRules"/>), drawn as UI sprites over the world like
/// the cursor's cell marker (<see cref="CursorCellMarker"/>), under the HUD's widgets. Each sprite fills the projection of the
/// cursor's camera-facing quad of 3.5 × 3.5 world units on its cell (<c>Cursor_FitWidgetToProjectedBox</c> S 00787fb0, the same
/// box as <see cref="ConstructionIcons.CursorScreenRect"/>), so the atlas pictures are stretched to it as in the original; the
/// slope markers are then centred on the cell's projected point (S 00788f90), the cursor's marker stands on it (S 007885e0). A
/// sprite whose cell's point does not project into the viewport (behind the camera or outside the screen) is skipped
/// (<c>CGraphicDevice::ProjectToScreen</c> S 004d45b0: <c>0 &lt; x ≤ width</c>, <c>0 &lt; y ≤ height</c>, <c>0 &lt; z ≤ 1</c>).
/// </summary>
public sealed partial class StreetCursorMarkers : Control
{
    readonly Texture2D? atlas;
    readonly List<StreetCursorMarker> markers = new();
    readonly List<(Rect2 Screen, Rect2 Region)> sprites = new();

    public StreetCursorMarkers() { }

    /// <param name="atlas">the UI texture <see cref="StreetCursorRules.Atlas"/>, or null (nothing is drawn)</param>
    public StreetCursorMarkers(Texture2D? atlas)
    {
        this.atlas = atlas;
        Name = "StreetCursorMarkers";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    /// <summary>
    /// The markers of the last frame (for the tests and the unattended runs' output).
    /// </summary>
    public IReadOnlyList<StreetCursorMarker> Markers => markers;

    /// <summary>
    /// The frame's markers for <paramref name="street"/> and the cursor's cell, placed on the drawn terrain as
    /// <paramref name="camera"/> sees it. Returns whether any is drawn.
    /// </summary>
    public bool Show(Camera3D? camera, MapGeometry? geometry, IMapView? map, StreetBuildMode? street, MapPos cursor, StreetCursorAnswer? answer)
    {
        bool had = sprites.Count > 0;
        markers.Clear();
        sprites.Clear();
        if (atlas is not null && camera is not null && geometry is not null && map is not null)
        {
            if (!ReferenceEquals(rulesMap, map)) (rulesMap, inMap, heightAt) = (map, map.InMap, HeightOf(map));
            StreetCursorRules.Markers(street, cursor, inMap!, heightAt!, answer, markers);
            var right = camera.GlobalBasis.X * (ConstructionIcons.CursorWorldSize * 0.5f);
            var up = camera.GlobalBasis.Y * ConstructionIcons.CursorWorldSize;
            var screen = camera.GetViewport().GetVisibleRect().Size;
            foreach (var m in markers)
            {
                var p = geometry.CellCenter(m.Cell);
                p.Y = geometry.HeightAt(p.X, p.Z);
                if (camera.IsPositionBehind(p)) continue;
                var at = camera.UnprojectPosition(p);
                if (at.X <= 0 || at.X > screen.X || at.Y <= 0 || at.Y > screen.Y) continue;
                var box = ConstructionIcons.CursorScreenRect(camera.UnprojectPosition(p - right), camera.UnprojectPosition(p + right),
                                                             camera.UnprojectPosition(p + right + up));
                if (m.Centred) box.Position = at - box.Size * 0.5f;
                sprites.Add((box, m.Region));
            }
        }
        if (had || sprites.Count > 0) QueueRedraw();
        return sprites.Count > 0;
    }

    // the map's tests as the rules take them, made again only for another map: the markers are worked out every frame, and a
    // lambda over the map would make its closure where Show begins
    IMapView? rulesMap;
    Func<MapPos, bool>? inMap;
    Func<MapPos, int>? heightAt;

    static Func<MapPos, int> HeightOf(IMapView map) => c => map.HeightAt(HexGrid.SampleVertex(c));

    public override void _Draw()
    {
        if (atlas is null) return;
        foreach (var (screen, region) in sprites) DrawTextureRectRegion(atlas, screen, region);
    }
}

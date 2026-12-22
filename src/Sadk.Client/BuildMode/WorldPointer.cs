using Core.Game.ReadModel.Queries;
using Core.Game.Rendering.Selection;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// The build mode's pointer on the world (<see cref="BuildController"/>): the cursor's cell, picked every frame as
/// <c>nGame::Cursor::Update</c> S 0078a2b0 picks it, the game cursor's highlighted icon on that cell
/// (<see cref="CursorCellMarker"/>, <c>Cursor::UpdateCellMarker</c> S 007885e0), what the ray through a screen point hits
/// (<see cref="WorldPicks"/>: the map objects in the original's list order, the ships) and the world hover tooltip's probe
/// (<c>UpdateHoverTooltipIfCellVisible</c> S 005efd60).
/// </summary>
public sealed class WorldPointer
{
    readonly Node owner;
    readonly MapRenderer renderer;
    readonly IMatchHost host;
    // the world's mod set, whose placement classes' looks (PlotLooks) give the cursor's icon
    readonly NamedImplementations? named;
    readonly WatchedAnswer<StreetCursor, StreetCursorAnswer> streetCursor = new();
    readonly WatchedAnswer<HoverQuestion, HoverAnswer> hover = new();
    readonly CurrentMatch match;
    readonly int local;
    readonly Func<MapPos, uint> flags;
    readonly MapObjectPickList picks = new();
    MapPos hovered = MapPos.None;
    (MapPos, int) loggedHover = (MapPos.None, -2);
    string loggedStreet = "";

    /// <param name="owner">the node whose viewport the mouse is read in (the build mode)</param>
    /// <param name="renderer">the match's map renderer (the camera, the picks, the drawn map)</param>
    /// <param name="host">the tick driver whose world's views are read</param>
    /// <param name="match">the game's current match (pause, cinematic screen)</param>
    /// <param name="local">the local player</param>
    /// <param name="flags">the local player's construction flags of a cell</param>
    public WorldPointer(Node owner, MapRenderer renderer, IMatchHost host, CurrentMatch match, int local, Func<MapPos, uint> flags)
    {
        this.owner = owner;
        this.renderer = renderer;
        this.host = host;
        named = host.Named;
        this.match = match;
        this.local = local;
        this.flags = flags;
        CursorMarker = new CursorCellMarker(renderer.Context.Texture(ConstructionIcons.CursorAtlas));
        StreetMarkers = new StreetCursorMarkers(renderer.Context.Texture(StreetCursorRules.Atlas));
    }

    /// <summary>
    /// The map-object layer's objects the picks walk (buildings and route buoys, in the original's list order).
    /// </summary>
    public MapObjectPickList Picks => picks;

    /// <summary>
    /// The ships' feed (their points on the ground for the ship pick); null picks no ships.
    /// </summary>
    public Characters.ShipFeed? Ships { get; set; }

    /// <summary>
    /// The cursor's cell marker (the highlighted construction icon under the mouse).
    /// </summary>
    public CursorCellMarker CursorMarker { get; }

    /// <summary>
    /// The cursor's pictures in street placement (the slope markers and the street marker on its cell).
    /// </summary>
    public StreetCursorMarkers StreetMarkers { get; }

    /// <summary>
    /// The cursor's cell (picked every frame, <see cref="Pick"/>), or <see cref="MapPos.None"/>.
    /// </summary>
    public MapPos Hovered => hovered;

    /// <summary>
    /// A cell taken for the cursor's (unattended runs, <c>core.game.hover</c>): the street preview and the cursor's cell
    /// marker follow it; none follows the mouse.
    /// </summary>
    public MapPos HoverOverride { get; set; } = MapPos.None;

    /// <summary>
    /// The cell under a screen point, or null off the map.
    /// </summary>
    public MapPos? CellUnder(Vector2 screen) =>
        renderer.Pick(screen) is { } p && renderer.CellAt(p.X, p.Z) is { } c ? new MapPos(c.X, c.Y) : null;

    /// <summary>
    /// The cell the cursor stands for now: <see cref="HoverOverride"/>, else the cell under the mouse, else
    /// <see cref="MapPos.None"/>.
    /// </summary>
    public MapPos CursorCell() => !HoverOverride.IsNone ? HoverOverride
        : renderer.Map is not null && CellUnder(owner.GetViewport().GetMousePosition()) is { } h ? h : MapPos.None;

    /// <summary>
    /// The frame's pick of the cursor's cell (<c>nGame::Cursor::Update</c> S 0078a2b0); the cell, also as <see cref="Hovered"/>.
    /// </summary>
    public MapPos Pick() => hovered = CursorCell();

    /// <summary>
    /// What the ray through a screen point hits (<see cref="WorldPicks"/>): the building and the route buoy of the map-object
    /// pick, and the ship.
    /// </summary>
    public WorldHits HitsAt(Vector2 screen)
    {
        var camera = renderer.Camera;
        return Hits(camera.ProjectRayOrigin(screen), camera.ProjectRayNormal(screen));
    }

    /// <summary>
    /// The building the ray through a screen point hits (<c>PickVisibleEntityAtMouse</c> S 00787cc0, <see cref="WorldPicks.Building"/>),
    /// or none.
    /// </summary>
    public EntityId BuildingAt(Vector2 screen)
    {
        var camera = renderer.Camera;
        var origin = camera.ProjectRayOrigin(screen);
        var dir = camera.ProjectRayNormal(screen);
        var hit = WorldPicks.MapObject(picks, renderer, origin, dir);
        return WorldPicks.Building(hit, picks, host.World.Map);
    }

    WorldHits Hits(Vector3 origin, Vector3 dir)
    {
        // every frame (the hover tooltip's probe): the pick without delegates
        var hit = WorldPicks.MapObject(picks, renderer, origin, dir);
        var ship = renderer.Services.Get<Characters.ICharacterPlaces>() is { } characters
            ? WorldPicks.Ship(characters, Ships, origin, dir, Sadk.Presentation.Rendering.PresentationClock.Current.Game) : EntityId.None;
        return new WorldHits(WorldPicks.Building(hit, picks, host.World.Map), ship, WorldPicks.Route(hit));
    }

    /// <summary>
    /// Where a cell's point lies on the screen, or null when it is not in front of the camera.
    /// </summary>
    public Vector2? ScreenOf(MapPos c)
    {
        if (renderer.Map is not { } map || owner.GetViewport().GetCamera3D() is not { } camera) return null;
        var p = map.Geometry.CellCenter(c);
        p.Y = map.Geometry.HeightAt(p.X, p.Z);
        return camera.IsPositionBehind(p) ? null : camera.UnprojectPosition(p);
    }

    /// <summary>
    /// The world hover tooltip's probe (<see cref="WorldTooltip"/>): <c>UpdateHoverTooltipIfCellVisible</c> S 005efd60: no
    /// cinematic, the cursor cell in the map and explored by the local player (as the map's exploration source shows it,
    /// <see cref="FogOfWar.IExplorationSource"/>); then the settler and the building the mouse ray
    /// hits and the cell's flag, building and sign (<see cref="HoverTipRules"/>).
    /// </summary>
    public HoverTip? Probe()
    {
        var w = host.World;
        // nMenu::Game::Update S 005efea0 returns before the tooltip while the game is paused: the tip stays as it was
        // [TODO] S 005efd60 / S 005efea0: the cursor's visibility, the local player's active flag, the system state 3, a focus
        // dialog updated this frame and menu screen slot 1 are not tested
        if (match.Paused || match.CinematicOpen || hovered.IsNone || w.Map is not { } map || !map.InMap(hovered) || !Explored(hovered))
        {
            hover.Dispose();
            return null;
        }
        var camera = renderer.Camera;
        var mouse = owner.GetViewport().GetMousePosition();
        var origin = camera.ProjectRayOrigin(mouse);
        var dir = camera.ProjectRayNormal(mouse);
        var settler = renderer.Services.Get<Characters.ICharacterPlaces>() is { } characters ? HoverPicks.Character(characters, origin, dir) : EntityId.None;
        var hits = Hits(origin, dir);
        // a standing question of what the mouse is over, made anew only when that changes
        var q = hover.Question;
        if (q is null || q.Local != local || q.Cell != hovered || q.Settler != settler || q.Hits != hits) q = new HoverQuestion(local, hovered, settler, hits);
        return hover.TryAnswer(host, w, q, out var answer) ? answer.Pick(buildingDrawn ??= BuildingDrawn) : null;
    }

    // whether the building layer draws a building, as the hover answer's pick asks it: one delegate for every frame (a lambda
    // over a local would make its closure where Probe begins)
    Func<EntityId, bool>? buildingDrawn;

    // the local player's exploration as the map's exploration source shows it (every cell without one)
    bool Explored(MapPos cell) => renderer.Services.Get<FogOfWar.IExplorationSource>()?.IsExplored(cell.X, cell.Y) ?? true;

    bool BuildingDrawn(EntityId id) => renderer.Services.Get<Buildings.IBuildingPlaces>()?.Node(id.Value) is not null;

    /// <summary>
    /// The cursor's pictures after the frame's pick (<c>Cursor::Update</c> S 0078a2b0): in street placement the slope markers
    /// and the street marker on the cell (<see cref="StreetCursorMarkers"/>, S 00788f90 and S 007885e0 in placement mode); in
    /// normal mode <c>Cursor::UpdateCellMarker</c> S 007885e0, the hovered cell's highlighted icon, unless its flags are 0 or a
    /// building is under the mouse (<c>PickVisibleEntityAtMouse</c> S 00787cc0, <see cref="BuildingAt"/>; not tested for a cell
    /// taken for the cursor's, <see cref="HoverOverride"/>, which has no mouse).
    /// </summary>
    /// <param name="street">the street placement while one exists; its <see cref="StreetBuildMode.Placing"/> is the cursor's
    /// placement mode</param>
    public void UpdateCursorMarker(StreetBuildMode? street)
    {
        int icon = -1;
        var ground = Vector3.Zero;
        var camera = owner.GetViewport().GetCamera3D();
        bool placing = street is { Placing: true };
        var w = host.World;
        StreetCursorAnswer? answer = null;
        if (street is { Placing: true } s && !hovered.IsNone && w.Map is { } m && m.InMap(hovered))
        {
            // a standing question of the street's terms and the cursor (sim-boundary.md §4.4), made anew only when they change
            var q = streetCursor.Question;
            if (q is null || !q.Matches(s.Player, s.Anchor, hovered, s.PlacementKind, s.CursorPath))
                q = new StreetCursor(s.Player, s.Anchor, hovered, s.PlacementKind, s.CursorPath.ToArray());
            answer = streetCursor.Answer(host, w, q);
        }
        else streetCursor.Dispose();
        StreetMarkers.Show(camera, renderer.Map?.Geometry, w.Map, placing ? street : null, hovered, answer);
        if (!hovered.IsNone && !placing && renderer.Map is { } map)
        {
            uint f = flags(hovered);
            icon = f == 0 || HoverOverride.IsNone && BuildingAt(owner.GetViewport().GetMousePosition()).IsValid ? -1 : ConstructionIcons.IconIndex(f, PlotLooks.For(named));
            ground = map.Geometry.CellCenter(hovered);
            ground.Y = map.Geometry.HeightAt(ground.X, ground.Z);
        }
        CursorMarker.Show(camera, ground, icon);
        // unattended runs say what the cursor shows on the cell they hover
        if (HoverOverride.IsNone) return;
        if ((hovered, CursorMarker.Icon) != loggedHover)
        {
            loggedHover = (hovered, CursorMarker.Icon);
            GD.Print($"core.game.build: cursor on ({hovered.X}, {hovered.Y}), flags 0x{flags(hovered):x2}: icon {CursorMarker.Icon} at {CursorMarker.Position} size {CursorMarker.Size}");
        }
        string streetText = string.Join(", ", StreetMarkers.Markers.Select(m => $"({m.Cell.X}, {m.Cell.Y}) {m.Region.Position.X},{m.Region.Position.Y}"));
        if (streetText != loggedStreet)
        {
            loggedStreet = streetText;
            if (streetText.Length > 0) GD.Print($"core.game.build: street cursor on ({hovered.X}, {hovered.Y}): {streetText}");
        }
    }
}

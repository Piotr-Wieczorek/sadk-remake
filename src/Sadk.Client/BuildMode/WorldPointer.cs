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
    readonly ISimHost host;
    readonly CurrentMatch match;
    readonly int local;
    readonly Func<MapPos, uint> flags;
    readonly MapObjectPickList picks = new();
    MapPos hovered = MapPos.None;
    (MapPos, int) loggedHover = (MapPos.None, -2);

    /// <param name="owner">the node whose viewport the mouse is read in (the build mode)</param>
    /// <param name="renderer">the match's map renderer (the camera, the picks, the drawn map)</param>
    /// <param name="host">the tick driver whose world's views are read</param>
    /// <param name="match">the game's current match (pause, cinematic screen)</param>
    /// <param name="local">the local player</param>
    /// <param name="flags">the local player's construction flags of a cell</param>
    public WorldPointer(Node owner, MapRenderer renderer, ISimHost host, CurrentMatch match, int local, Func<MapPos, uint> flags)
    {
        this.owner = owner;
        this.renderer = renderer;
        this.host = host;
        this.match = match;
        this.local = local;
        this.flags = flags;
        CursorMarker = new CursorCellMarker(renderer.Context.Texture(ConstructionIcons.CursorAtlas));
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
        var hit = WorldPicks.MapObject(picks, e => WorldPicks.Bounds(renderer, e), e => WorldPicks.OwnTest(renderer, e, origin, dir), origin, dir);
        return WorldPicks.Building(hit, host.World);
    }

    WorldHits Hits(Vector3 origin, Vector3 dir)
    {
        var w = host.World;
        var hit = WorldPicks.MapObject(picks, e => WorldPicks.Bounds(renderer, e), e => WorldPicks.OwnTest(renderer, e, origin, dir), origin, dir);
        var ship = renderer.Services.Get<Characters.ICharacterPlaces>() is { } characters
            ? WorldPicks.Ship(characters, Ships, origin, dir, Sadk.Presentation.Rendering.PresentationClock.Current.Game) : EntityId.None;
        return new WorldHits(WorldPicks.Building(hit, w), ship, WorldPicks.Route(hit, w));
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
    /// cinematic, the cursor cell in the map and explored by the local player; then the settler and the building the mouse ray
    /// hits and the cell's flag, building and sign (<see cref="HoverTipRules"/>).
    /// </summary>
    public HoverTip? Probe()
    {
        var w = host.World;
        // nMenu::Game::Update S 005efea0 returns before the tooltip while the game is paused: the tip stays as it was
        // [TODO] S 005efd60 / S 005efea0: the cursor's visibility, the local player's active flag, the system state 3, a focus
        // dialog updated this frame and menu screen slot 1 are not tested
        if (match.Paused || match.CinematicOpen || hovered.IsNone || w.Map is not { } map || !map.InMap(hovered) || !map.IsExplored(hovered, local)) return null;
        var camera = renderer.Camera;
        var mouse = owner.GetViewport().GetMousePosition();
        var origin = camera.ProjectRayOrigin(mouse);
        var dir = camera.ProjectRayNormal(mouse);
        var settler = renderer.Services.Get<Characters.ICharacterPlaces>() is { } characters ? HoverPicks.Character(characters, origin, dir) : EntityId.None;
        var buildings = renderer.Services.Get<Buildings.IBuildingPlaces>();
        var hits = Hits(origin, dir);
        return HoverTipRules.For(w, local, hovered, settler, hits.Building, id => buildings?.Node(id.Value) is not null, Sadk.Engine.Text.Locale.Fetch,
            hits.Ship);
    }

    /// <summary>
    /// <c>Cursor::UpdateCellMarker</c> S 007885e0 in normal mode: the hovered cell's highlighted icon, unless its flags are 0 or a
    /// building is under the mouse (<c>PickVisibleEntityAtMouse</c> S 00787cc0, <see cref="BuildingAt"/>; not tested for a cell
    /// taken for the cursor's, <see cref="HoverOverride"/>, which has no mouse). In
    /// placement mode (street placement, mode 3) the original shows a placement picture of ui_ingame5 instead; the remake marks
    /// that cell with the street placement's hexagon (<see cref="BuildPlacement"/>), so the icon is hidden then.
    /// </summary>
    /// <param name="mode">the menu selection's mode</param>
    public void UpdateCursorMarker(int mode)
    {
        int icon = -1;
        var ground = Vector3.Zero;
        if (!hovered.IsNone && mode != 3 && renderer.Map is { } map)
        {
            uint f = flags(hovered);
            icon = f == 0 || HoverOverride.IsNone && BuildingAt(owner.GetViewport().GetMousePosition()).IsValid ? -1 : ConstructionIcons.IconIndex(f);
            ground = map.Geometry.CellCenter(hovered);
            ground.Y = map.Geometry.HeightAt(ground.X, ground.Z);
        }
        CursorMarker.Show(owner.GetViewport().GetCamera3D(), ground, icon);
        // unattended runs say what the cursor shows on the cell they hover
        if (!HoverOverride.IsNone && (hovered, CursorMarker.Icon) != loggedHover)
        {
            loggedHover = (hovered, CursorMarker.Icon);
            GD.Print($"core.game.build: cursor on ({hovered.X}, {hovered.Y}), flags 0x{flags(hovered):x2}: icon {CursorMarker.Icon} at {CursorMarker.Position} size {CursorMarker.Size}");
        }
    }
}

using Godot;
using Sadk.Engine.Simulation;
using Core.Game.Rendering.Buildings;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The selection marker's rules (sadk-resurrected docs/sim/rendering.md §3.14): what the scene marks for a selection and how
/// large.
/// <list type="bullet">
/// <item><description><c>MenuSelection::PushSelectionToScene</c> S 00615bb0 (its <c>renderMarker</c>, on in the shipped
/// layout): a flag marks its cell with size 4, a street the clicked cell with size 4, a settler its cell with size 1, a
/// building the building (none: the marker goes); <c>BeginBuildPlacement</c> S 006176d0 and <c>SelectCell</c> S 00617770
/// mark the clicked cell with size 4.</description></item>
/// <item><description><c>CMapRenderer::UpdateSelectionMarkers</c> S 00689500, every frame, up to four markers: a cell gets style
/// 1, a building style 1 or, when its owner is an enemy of the local player, style 2; a ship (the scene's kind 2,
/// <c>PushSelectionToScene</c>'s ship) the ship (<c>SelectionMarker::SetTargetShip</c> S 006b0cd0: size 11) and, while it is on a
/// route, the route's first and last path cells (size 4); a sea route (kind 3) its first and last path cells and then the
/// local player's ships on it (each written into the third marker, so the last in the route's list stays); the style is
/// the index of the texture in <c>settings/decals.xml</c> (<c>DecalRenderer::CreateDecal</c> S 004df1d0): 1
/// <c>buildingselect.dds</c>, 2 <c>catapultTarget.dds</c>. A target that is gone clears the markers
/// (<c>ResetSelectionMarkers</c>). (A selected catapult's target building gets a second marker of style 2; the remake has no
/// catapult target yet.)</description></item>
/// <item><description><c>SelectionMarker::UpdateDecal</c> S 006b0d00: a building's marker lies at the centre of its render
/// instance's box with the larger of the box's x and z sizes (<c>Bounds_GetCenterAndMaxXZExtent</c> S 006b0bc0); the size is
/// the side of the projected square; it turns by <c>time × 0.025132744</c> (2π / 250) about the up axis, the time being the
/// simulation's accumulated seconds (<see cref="TurnPerSecond"/>), and is laid on the terrain 0.3 along the ground's normal, a
/// vertex below the sea level lifted to it with the up normal (<c>CLandscape::ProjectDecal</c> S 0068aad0,
/// <c>DecalProjector::BuildVertices</c> S 004efe20 with the sea level as its minimum height); a ship's marker follows the ship's
/// world matrix (<c>+0x78</c> translation) every frame.</description></item>
/// <item><description>The projection frame [known]: <c>DecalProjector::SetOrientation</c> S 004efb60 with the normal
/// (0, 1, 0) and the start axis (1, 0, 0) turns the axis by <c>SetRotationY</c> S 004efa20, so U = (cos θ, 0, −sin θ), and
/// takes V = U × N = (sin θ, 0, cos θ) (disassembly 004efc70..004efcb6); <c>DecalProjector::BuildVertices</c> S 004efe20
/// writes u = dot(p − c, U) / size + 0.5 and v = 1 − (dot(p − c, V) / size + 0.5) (<see cref="Uv"/>). The footprint is the
/// turned square, the projected triangles clipped to the projector's side planes (<c>GetClipPlanes</c> S 004f0390), which are
/// the lines u = 0, u = 1, v = 0, v = 1.</description></item>
/// </list>
/// </summary>
public static class SelectionRingRules
{
    /// <summary>
    /// The marker size of a flag, a street and a cell (S 00615bb0, S 006176d0, S 00617770).
    /// </summary>
    public const float CellSize = 4;

    /// <summary>
    /// How far the marker lies above the ground, along its normal (S 006b0d00).
    /// </summary>
    public const float NormalOffset = 0.3f;

    /// <summary>
    /// The turn per second of the simulation's accumulated time (S 006b0d00: <c>*(float*)(timeInfo + 4) × 0.025132744</c>,
    /// 2π / 250, or 0 without a time) [known]: <c>CMapRenderer::UpdateSelectionMarkers</c> S 00689500 passes
    /// <c>CMapRenderer +0x50</c>, which <c>CMapRenderer::Update</c> S 006888f0 sets to the scene's <c>gameTime</c>
    /// (<c>Scene::Update</c> S 006805e0, <c>Scene +0x48</c>), so the time is <c>Scene +0x4c</c>, which
    /// <c>Scene::UpdateDetailFlagsAndTime</c> S 0067f6b0 sets to <c>NLogic::System::accumulatedTime</c>: simulation seconds,
    /// scaled by the game speed, standing while the simulation stands, pulled back with it at a lockstep stall, the phase the
    /// absolute game time (not the time since the marker appeared).
    /// </summary>
    public const float TurnPerSecond = 0.025132744f;

    /// <summary>
    /// The marker's turn at a simulation time (<see cref="TurnPerSecond"/>), as the float product the original computes.
    /// </summary>
    public static float Angle(double accumulatedTime) => (float)accumulatedTime * TurnPerSecond;

    /// <summary>
    /// The texture coordinates of a ground point at the offset (dx, dz) from the marker's centre for a turn θ and a size
    /// (<c>DecalProjector::BuildVertices</c> S 004efe20 with U = (cos θ, 0, −sin θ), V = (sin θ, 0, cos θ)):
    /// u = (dx cos θ − dz sin θ) / size + 0.5, v = 0.5 − (dx sin θ + dz cos θ) / size; the point is drawn only where both lie
    /// in 0..1.
    /// </summary>
    public static Vector2 Uv(float dx, float dz, float theta, float size)
    {
        float c = MathF.Cos(theta), s = MathF.Sin(theta);
        return new Vector2((dx * c - dz * s) / size + 0.5f, 0.5f - (dx * s + dz * c) / size);
    }

    /// <summary>
    /// The marker size of a ship (<c>SelectionMarker::SetTargetShip</c> S 006b0cd0: 0xb).
    /// </summary>
    public const float ShipSize = 11;

    /// <summary>
    /// The markers the scene can show at once (<c>CMapRenderer</c>'s four <c>SelectionMarker</c>s).
    /// </summary>
    public const int MaxMarkers = 4;

    /// <summary>
    /// A marker: its centre, size and style, and the ship it follows (none for a fixed one).
    /// </summary>
    public readonly record struct Marker(Vector3 Centre, float Size, int Style, EntityId Ship);

    /// <summary>
    /// The markers of a ship (<c>UpdateSelectionMarkers</c> S 00689500, kind 2): the ship, then, while it is on a route, the
    /// route's first and last path cells; of a sea route (kind 3) its first and last path cells and the local player's last ship
    /// in its list. <paramref name="shipAt"/> gives a ship's drawn place, null for one not drawn (no marker then: the original's
    /// <c>FindShipByUniqueId</c> finds no ship and clears the markers); <paramref name="cellAt"/> a cell's point.
    /// </summary>
    public static List<Marker>? NavyMarkers(IWorldView world, SelectionTarget scene, int local, Func<EntityId, Vector3?> shipAt, Func<MapPos, Vector3> cellAt)
    {
        var markers = new List<Marker>();
        if (scene.Kind == GameSelection.Ship)
        {
            if (shipAt(scene.Id) is not { } at || !world.TryGet<IShipView>(scene.Id, out var ship)) return null;
            markers.Add(new Marker(at, ShipSize, 1, scene.Id));
            if (world.TryGet<IShipRouteView>(ship.Route, out var r) && r.Path.Count > 0)
            {
                markers.Add(new Marker(cellAt(r.Path[0]), CellSize, 1, EntityId.None));
                markers.Add(new Marker(cellAt(r.Path[^1]), CellSize, 1, EntityId.None));
            }
            return markers;
        }
        if (scene.Kind != GameSelection.ShipRoute || !world.TryGet<IShipRouteView>(scene.Id, out var route) || route.Path.Count == 0) return null;
        markers.Add(new Marker(cellAt(route.Path[0]), CellSize, 1, EntityId.None));
        markers.Add(new Marker(cellAt(route.Path[^1]), CellSize, 1, EntityId.None));
        Marker? own = null;
        foreach (var id in route.Ships)
            if (world.TryGet<IShipView>(id, out var s) && s.Owner == local && shipAt(id) is { } at) own = new Marker(at, ShipSize, 1, id);
        if (own is { } m) markers.Add(m);
        return markers;
    }

    /// <summary>
    /// The marker of a building: the centre of its box and the larger of its x and z sizes.
    /// </summary>
    public static (Vector3 Centre, float Size) OfBox(Aabb box) => (box.GetCenter(), MathF.Max(box.Size.X, box.Size.Z));

    /// <summary>
    /// The style (texture index in <c>decals.xml</c>) of a building's marker: 2 for an enemy's, else 1.
    /// </summary>
    public static int Style(bool enemy) => enemy ? 2 : 1;
}

/// <summary>
/// The selection markers on the ground (<c>ai::render::SelectionMarker</c>, up to four): what they mark and how large comes from
/// <see cref="SelectionRingRules"/>; the shaders that draw the ground (the terrain passes, the streets, the ground decals) add
/// each marker's light to their own pixels (<c>shaders/overlay/markers.gdshaderinc</c>), read from core.game's globals
/// <see cref="MarkerGlobals"/> (centre, size, style), <see cref="AngleGlobal"/> (the turn) and <see cref="TexturesGlobal"/>
/// (the textures of <c>settings/decals.xml</c> as the layers of one array). The original lays a decal mesh on its terrain for
/// each marker every frame; here nothing is laid, so a marker costs no work when it moves (a ship's follows it every frame,
/// <c>UpdateDecal</c> S 006b0d00) and lies exactly on every terrain detail. A view without the overlays (the HUD hidden, the
/// mirror, the pictures) draws none.
/// </summary>
public sealed partial class SelectionRing : Node
{
    /// <summary>
    /// The decal textures' list (<c>settings/decals.xml</c>, its <c>&lt;Texture name&gt;</c> entries).
    /// </summary>
    public const string DecalsFile = "game/settings/decals.xml";

    /// <summary>
    /// The four markers' globals: x, z of the centre, the size, the style + 1 (0: no marker).
    /// </summary>
    public static readonly string[] MarkerGlobals = { "sadk_marker_0", "sadk_marker_1", "sadk_marker_2", "sadk_marker_3" };

    /// <summary>
    /// The markers' turn (<see cref="SelectionRingRules.Angle"/>, modulo 2π).
    /// </summary>
    public const string AngleGlobal = "sadk_marker_angle";

    /// <summary>
    /// The decal textures as one array, a layer per entry of <see cref="DecalsFile"/> in its order.
    /// </summary>
    public const string TexturesGlobal = "sadk_marker_textures";

    /// <summary>
    /// The side of the array's layers (the textures are scaled to it).
    /// </summary>
    public const int LayerSize = 256;

    /// <summary>
    /// The globals core.game declares for the markers.
    /// </summary>
    public static IEnumerable<(string Name, RenderingServer.GlobalShaderParameterType Type, Variant Value)> Globals =>
        MarkerGlobals.Select(n => (n, RenderingServer.GlobalShaderParameterType.Vec4, (Variant)Vector4.Zero))
            .Append((AngleGlobal, RenderingServer.GlobalShaderParameterType.Float, (Variant)0f))
            .Append((TexturesGlobal, RenderingServer.GlobalShaderParameterType.Sampler2Darray, default(Variant)));

    readonly MapRenderer renderer = null!;
    readonly MenuSelection selection = null!;
    readonly int local;
    // the styles that have a texture layer
    readonly HashSet<int> styles = new();
    List<SelectionRingRules.Marker> shown = new();

    public SelectionRing() { }

    /// <summary>
    /// The simulation's accumulated seconds (<c>SimClock.Now</c>, the original's <c>accumulatedTime</c>) the turn follows; null:
    /// no turn (S 006b0d00 without a time: 0).
    /// [TODO] S 0067f6b0: while the flag that function tests is set, the scene's time is the HiResTimer's running sum instead.
    /// </summary>
    public Func<double>? SimTime { get; set; }

    /// <param name="renderer">the map renderer (the buildings' boxes, the ships' places, the decal textures)</param>
    /// <param name="selection">the selection marked</param>
    /// <param name="local">the local player (an enemy's building gets style 2)</param>
    public SelectionRing(MapRenderer renderer, MenuSelection selection, int local)
    {
        Name = "SelectionRing";
        this.renderer = renderer;
        this.selection = selection;
        this.local = local;
        var names = (renderer.Context.Document(DecalsFile)?.Root?.Elements("Texture") ?? Enumerable.Empty<System.Xml.Linq.XElement>())
            .Select(t => (string?)t.Attribute("name") ?? "").ToList();
        if (names.Count == 0) GD.PrintErr($"core.game.select: {DecalsFile} has no <Texture>; no selection marker");
        else if (Textures(renderer.Context, names, styles) is { } array) RenderGlobals.Set(TexturesGlobal, array);
        Show(new());
        selection.Changed += Follow;
    }

    // the decal textures as the layers of one array (each decompressed, scaled to LayerSize, with mipmaps); a texture that is
    // missing leaves its layer empty and its style unmarked
    static Texture2DArray? Textures(Sadk.Presentation.Rendering.RenderContext rc, List<string> names, HashSet<int> styles)
    {
        var layers = new Godot.Collections.Array<Image>();
        for (int i = 0; i < names.Count; i++)
        {
            Image image;
            if (rc.Texture(names[i])?.GetImage() is { } source)
            {
                image = (Image)source.Duplicate();
                if (image.IsCompressed()) image.Decompress();
                image.ClearMipmaps();
                image.Convert(Image.Format.Rgba8);
                image.Resize(LayerSize, LayerSize, Image.Interpolation.Lanczos);
                styles.Add(i);
            }
            else
            {
                GD.PrintErr($"core.game.select: decal texture {names[i]} missing; style {i} draws no marker");
                image = Image.CreateEmpty(LayerSize, LayerSize, false, Image.Format.Rgba8);
            }
            image.GenerateMipmaps();
            layers.Add(image);
        }
        var array = new Texture2DArray();
        return array.CreateFromImages(layers) == Error.Ok ? array : null;
    }

    /// <summary>
    /// The first marker shown: its centre, its size and its style, null when none.
    /// </summary>
    public (Vector3 Centre, float Size, int Style)? Shown => shown.Count > 0 ? (shown[0].Centre, shown[0].Size, shown[0].Style) : null;

    /// <summary>
    /// Every marker shown, in the scene's order.
    /// </summary>
    public IReadOnlyList<SelectionRingRules.Marker> Markers => shown;

    // the selection's markers (UpdateSelectionMarkers S 00689500): the object selected, a ship or route as the scene marks it
    // (PushSelectionToScene's object), else the chosen cell of the cell boxes
    void Follow()
    {
        if (renderer.Map is not { } map) return;
        var w = selection;
        var t = w.Target;
        var want = new List<SelectionRingRules.Marker>();
        var world = renderer.Services.Get<IBuildingPlaces>();
        if (w.SceneTarget.Kind is GameSelection.Ship or GameSelection.ShipRoute)
            want = SelectionRingRules.NavyMarkers(w.World, w.SceneTarget, local, ShipAt, c => map.Geometry.CellCenter(c)) ?? new();
        else if (t.Kind == GameSelection.Building && world?.WorldBounds(t.Id.Value) is { } box)
        {
            var (c, size) = SelectionRingRules.OfBox(box);
            want.Add(new(c, size, SelectionRingRules.Style(BuildingOwner(t.Id) is int owner && owner >= 0 && owner != local), EntityId.None));
        }
        else if (t.Kind == GameSelection.Flag && FlagCell(t.Id) is { } fc) want.Add(new(map.Geometry.CellCenter(fc), SelectionRingRules.CellSize, 1, EntityId.None));
        else if (w.Kind is SelectionKind.Street or SelectionKind.CreateFlag or SelectionKind.CreateBuilding && !w.Cell.IsNone)
            want.Add(new(map.Geometry.CellCenter(w.Cell), SelectionRingRules.CellSize, 1, EntityId.None));
        Show(want);
    }

    // a ship's drawn place: its world matrix's translation (the character record's)
    Vector3? ShipAt(EntityId ship) => renderer.Services.Get<Characters.ICharacterPlaces>()?.Get(ship.Value) is { } r ? r.Transform.Origin : null;

    // the markers into the globals (a style without a texture draws none)
    void Show(List<SelectionRingRules.Marker> want)
    {
        if (want.Count > SelectionRingRules.MaxMarkers) want = want.Take(SelectionRingRules.MaxMarkers).ToList();
        if (want.SequenceEqual(shown) && shown.Count > 0) return;
        for (int i = 0; i < MarkerGlobals.Length; i++)
        {
            var m = i < want.Count ? want[i] : default;
            bool drawn = i < want.Count && styles.Contains(m.Style) && m.Size > 0;
            RenderGlobals.Set(MarkerGlobals[i], drawn ? new Vector4(m.Centre.X, m.Centre.Z, m.Size, m.Style + 1) : Vector4.Zero);
        }
        shown = want;
    }

    int? BuildingOwner(EntityId id) => selection.World.TryGet<IBuildingView>(id, out var b) ? b.Owner : null;

    MapPos? FlagCell(EntityId id) => selection.World.TryGet<IFlagView>(id, out var f) ? f.Cell : null;

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        if (shown.Count == 0) return;
        // the float product of S 006b0d00, taken modulo 2π only for the global
        float angle = SimTime is { } now ? SelectionRingRules.Angle(now()) : 0f;
        RenderGlobals.Set(AngleGlobal, (float)(angle % (2 * Math.PI)));
        // a ship's marker follows the ship every frame (UpdateDecal S 006b0d00); a ship gone clears the markers
        if (shown.Any(m => m.Ship.IsValid))
            using (BuildMode.UiFrameProfile.Time("selectionRing.Follow")) Follow();
    }

    // the match closes: no marker stays in the globals
    public override void _ExitTree()
    {
        selection.Changed -= Follow;
        shown = new();
        foreach (var name in MarkerGlobals) RenderGlobals.Set(name, Vector4.Zero);
    }
}

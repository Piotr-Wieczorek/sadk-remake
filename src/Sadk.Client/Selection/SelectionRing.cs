using Godot;
using Sadk.Engine.Simulation;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Terrain;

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

    /// <summary>
    /// Whether a marker's square (side size × √2, which holds it at every turn) lies wholly over the sea, so that
    /// <c>DecalProjector::BuildVertices</c> S 004efe20 lifts every vertex to the sea level with the up normal and the marker is
    /// the flat square there: the grid vertices of the triangles under the square all lie below the sea. No drawn point of a
    /// triangle rises above its highest corner: the flat surface interpolates the corners, and the smooth one's cubic patch
    /// lies in the hull of its controls, each edge control between the edge's two corners (the slopes are limited to keep each
    /// edge monotone, <c>TerrainSurface.Slope</c>) and the centre one clamped to the corners; the levels of detail lie on their
    /// patches. False where the square leaves the map.
    /// </summary>
    public static bool OverSea(TerrainSurface surface, float seaY, Vector3 centre, float size)
    {
        float h = size * MathF.Sqrt(2f) / 2;
        var (min, max) = surface.Extent;
        if (centre.X - h < min.X || centre.X + h > max.X || centre.Z - h < min.Y || centre.Z + h > max.Y) return false;
        var p = surface.ToGrid(centre.X - h, centre.Z + h);
        var q = surface.ToGrid(centre.X + h, centre.Z - h);
        int r0 = Math.Max(0, (int)MathF.Floor(MathF.Min(p.Y, q.Y)));
        int r1 = Math.Min(surface.VertexHeight - 1, (int)MathF.Ceiling(MathF.Max(p.Y, q.Y)));
        // a grid column is the vertex index plus half a step on odd rows
        int c0 = Math.Max(0, (int)MathF.Floor(MathF.Min(p.X, q.X)) - 1);
        int c1 = Math.Min(surface.VertexWidth - 1, (int)MathF.Ceiling(MathF.Max(p.X, q.X)) + 1);
        for (int vy = r0; vy <= r1; vy++)
            for (int vx = c0; vx <= c1; vx++)
                if (surface.Sample(vx, vy) >= seaY) return false;
        return true;
    }
}

/// <summary>
/// The selection marker on the ground (<c>ai::render::SelectionMarker</c>): the square of the marker's texture laid on the
/// terrain under the selected flag, street cell, building or chosen cell (<see cref="SelectionRingRules"/>), turning
/// slowly. A square that holds the marker's square at every turn (side × √2) is laid on the drawn terrain once per selection
/// (<see cref="GroundDecal"/>) with the offsets from the centre over the size as its texture coordinates; the shader turns them
/// (<see cref="SelectionRingRules.Uv"/>, the turn a uniform) and draws only where they fall in the marker's square, which is
/// the original's clipped turned square.
/// <para>
/// A ship's marker, which the original lays again every frame, is the flat square at the sea level over the open sea
/// (<see cref="SelectionRingRules.OverSea"/>), built once and moved with the ship; over the coast the shown mesh moves with the
/// ship while a worker lays the marker for its latest place.
/// </para>
/// </summary>
public sealed partial class SelectionRing : MeshInstance3D
{
    /// <summary>
    /// The marker's shader.
    /// </summary>
    public const string ShaderPath = "shaders/overlay/selectionring.gdshader";

    /// <summary>
    /// The decal textures' list (<c>settings/decals.xml</c>, its <c>&lt;Texture name&gt;</c> entries).
    /// </summary>
    public const string DecalsFile = "game/settings/decals.xml";

    readonly MapRenderer renderer = null!;
    readonly MenuSelection selection = null!;
    readonly int local;
    readonly List<string> textures = new();
    readonly Dictionary<int, ShaderMaterial> materials = new();
    readonly List<MeshInstance3D> rings = new();
    Shader? shader;
    List<SelectionRingRules.Marker> shown = new();

    public SelectionRing() { }

    /// <summary>
    /// The simulation's accumulated seconds (<c>SimClock.Now</c>, the original's <c>accumulatedTime</c>) the turn follows; null:
    /// no turn (S 006b0d00 without a time: 0).
    /// [TODO] S 0067f6b0: while the flag that function tests is set, the scene's time is the HiResTimer's running sum instead.
    /// </summary>
    public Func<double>? SimTime { get; set; }

    /// <param name="renderer">the map renderer (the terrain, the buildings' boxes, the map objects)</param>
    /// <param name="selection">the selection marked</param>
    /// <param name="local">the local player (an enemy's building gets style 2)</param>
    public SelectionRing(MapRenderer renderer, MenuSelection selection, int local)
    {
        Name = "SelectionRing";
        this.renderer = renderer;
        this.selection = selection;
        this.local = local;
        Visible = false;
        CastShadow = ShadowCastingSetting.Off;
        Layers = Sadk.Presentation.Rendering.RenderLayers.Overlays;
        var rc = renderer.Context;
        foreach (var t in rc.Document(DecalsFile)?.Root?.Elements("Texture") ?? Enumerable.Empty<System.Xml.Linq.XElement>())
            textures.Add((string?)t.Attribute("name") ?? "");
        if (textures.Count == 0) GD.PrintErr($"core.game.select: {DecalsFile} has no <Texture>; no selection marker");
        try { shader = rc.Assets.Load<Shader>(ShaderPath, Sadk.Engine.Assets.AssetKinds.Shader); }
        catch (Sadk.Engine.Assets.AssetLoadException e) { GD.PrintErr($"core.game.select: {ShaderPath}: {e.Message}; no selection marker"); }
        selection.Changed += Follow;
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
        Show(map, want);
    }

    // a ship's drawn place: its world matrix's translation (the character record's)
    Vector3? ShipAt(EntityId ship) => renderer.Services.Get<Characters.ICharacterPlaces>()?.Get(ship.Value) is { } r ? r.Transform.Origin : null;

    void Show(MapData map, List<SelectionRingRules.Marker> want)
    {
        if (want.Count > SelectionRingRules.MaxMarkers) want = want.Take(SelectionRingRules.MaxMarkers).ToList();
        if (want.SequenceEqual(shown)) return;
        while (rings.Count < want.Count)
        {
            var ring = new MeshInstance3D { Name = $"Marker{rings.Count}", CastShadow = ShadowCastingSetting.Off, Layers = Layers, Visible = false };
            AddChild(ring);
            rings.Add(ring);
            tracks.Add(null);
        }
        for (int i = 0; i < rings.Count; i++)
        {
            if (i >= want.Count) { rings[i].Visible = false; tracks[i] = null; continue; }
            if (i < shown.Count && shown[i] == want[i]) continue;
            if (want[i].Ship.IsValid) Track(map, i, want[i]);
            else
            {
                tracks[i] = null;
                rings[i].Position = Vector3.Zero;
                Lay(map, rings[i], want[i].Centre, want[i].Size, want[i].Style);
            }
        }
        shown = want;
        Visible = shown.Count > 0;
    }

    int? BuildingOwner(EntityId id) => selection.World.TryGet<IBuildingView>(id, out var b) ? b.Owner : null;

    MapPos? FlagCell(EntityId id) => selection.World.TryGet<IFlagView>(id, out var f) ? f.Cell : null;

    /// <summary>
    /// A marker laid on the ground: its world positions, normals and texture coordinates.
    /// </summary>
    sealed record Laid(Vector3[] Positions, Vector3[] Normals, Vector2[] Uvs);

    // a marker that follows a ship (UpdateDecal S 006b0d00 lays it again every frame): the centre its mesh was laid for (the
    // node moves by the ship's way since), whether that mesh is the flat square at the sea level, and the projection running
    // on a worker for the ship's place over the coast
    sealed class ShipTrack(EntityId ship, float size, int style)
    {
        public readonly EntityId Ship = ship;
        public readonly float Size = size;
        public readonly int Style = style;
        public Vector3 LaidAt;
        public bool HasMesh, Flat;
        public Task<Laid?>? Job;
        public Vector3 JobAt;
    }

    readonly List<ShipTrack?> tracks = new();
    readonly Dictionary<float, ArrayMesh> flatSquares = new();

    // a ship's marker at the ship's place: over the open sea every vertex is lifted to the sea level with the up normal
    // (S 004efe20), so the marker is the flat square there, built once and moved with the ship; over the coast the shown mesh
    // moves with the ship while a worker lays the marker for its latest place, so no frame waits for the projection (which
    // at the finer terrain details took up to 330 ms a frame)
    void Track(MapData map, int i, SelectionRingRules.Marker m)
    {
        var ring = rings[i];
        if (Material(m.Style) is not { } material) { ring.Visible = false; tracks[i] = null; return; }
        var t = tracks[i];
        if (t is null || !t.Ship.Equals(m.Ship) || t.Size != m.Size || t.Style != m.Style) tracks[i] = t = new ShipTrack(m.Ship, m.Size, m.Style);
        var g = map.Geometry;
        ring.MaterialOverride = material;
        var atSea = new Vector3(m.Centre.X, g.WaterY + SelectionRingRules.NormalOffset, m.Centre.Z);
        if (SelectionRingRules.OverSea(g.Surface, g.WaterY, m.Centre, m.Size))
        {
            ring.Mesh = FlatSquare(m.Size);
            ring.Position = atSea;
            ring.Visible = true;
            t.HasMesh = t.Flat = true;
            t.LaidAt = m.Centre;
            return;
        }
        if (t.HasMesh) ring.Position = t.Flat ? atSea : new Vector3(m.Centre.X - t.LaidAt.X, 0, m.Centre.Z - t.LaidAt.Z);
        if (t.Job is not null) return;
        var chain = Chain(map);
        var centre = m.Centre;
        float size = m.Size;
        t.JobAt = centre;
        t.Job = Task.Run(() => Project(map, chain, centre, size));
    }

    // the finished projections of the ship markers in place; a ship that moved on meanwhile gets the next one
    void TakeProjections()
    {
        for (int i = 0; i < tracks.Count; i++)
        {
            if (tracks[i] is not { Job: { IsCompleted: true } job } t) continue;
            t.Job = null;
            if (job.IsFaulted) GD.PrintErr($"core.game.select: a ship marker's projection failed: {job.Exception?.GetBaseException().Message}");
            if (!job.IsCompletedSuccessfully || job.Result is not { } laid || i >= shown.Count || !shown[i].Ship.Equals(t.Ship) || renderer.Map is not { } map)
                continue;
            Apply(rings[i], laid);
            t.HasMesh = true;
            t.Flat = false;
            t.LaidAt = t.JobAt;
            var now = shown[i].Centre;
            rings[i].Position = new Vector3(now.X - t.LaidAt.X, 0, now.Z - t.LaidAt.Z);
            rings[i].Visible = true;
            if (now != t.LaidAt) Track(map, i, shown[i]);
        }
    }

    // the flat square of a marker size around its centre, facing up in Godot's clockwise front-face order, its coordinates the
    // offsets from the centre over the size as the laid marker's (Project)
    ArrayMesh FlatSquare(float size)
    {
        if (flatSquares.TryGetValue(size, out var mesh)) return mesh;
        float h = size * MathF.Sqrt(2f) / 2, r = h / size;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new[] { new Vector3(-h, 0, -h), new Vector3(h, 0, -h), new Vector3(h, 0, h), new Vector3(-h, 0, -h), new Vector3(h, 0, h), new Vector3(-h, 0, h) };
        arrays[(int)Mesh.ArrayType.Normal] = Enumerable.Repeat(Vector3.Up, 6).ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = new[] { new Vector2(-r, -r), new Vector2(r, -r), new Vector2(r, r), new Vector2(-r, -r), new Vector2(r, r), new Vector2(-r, r) };
        mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return flatSquares[size] = mesh;
    }

    TerrainLodChain Chain(MapData map) =>
        TerrainLodChain.For(renderer.Settings.TerrainDetail, map.Settings.LandscapeLodDistance, map.Geometry.StepX, map.Geometry.StepZ, renderer.Settings.GroundDetail);

    void Lay(MapData map, MeshInstance3D ring, Vector3 centre, float size, int style)
    {
        if (Material(style) is not { } material || Project(map, Chain(map), centre, size) is not { } laid) { ring.Visible = false; return; }
        Apply(ring, laid);
        ring.MaterialOverride = material;
        ring.Visible = true;
    }

    // the marker's square laid on the drawn terrain (pure: it reads the map and runs on a worker for a ship's marker); null when
    // no triangle lies under it
    static Laid? Project(MapData map, TerrainLodChain chain, Vector3 centre, float size)
    {
        var g = map.Geometry;
        var mode = chain.Mode;
        var surface = g.Surface;
        // the square that holds the turned square at every turn: half its side is size × √2 / 2; its coordinates are the offsets
        // from the centre over the size, which the shader turns into the projector's u and v
        float h = size * MathF.Sqrt(2f) / 2;
        float r = h / size;
        var a = new Vector3(centre.X - h, 0, centre.Z - h);
        var b = new Vector3(centre.X + h, 0, centre.Z - h);
        var c = new Vector3(centre.X + h, 0, centre.Z + h);
        var d = new Vector3(centre.X - h, 0, centre.Z + h);
        Vector2 ua = new(-r, -r), ub = new(r, -r), uc = new(r, r), ud = new(-r, r);
        // the drawn terrain's triangles under the square, their edge planes leaning along the drawn surface's normals
        Vector3 Normal(float x, float z) { var n = surface.NormalAt(x, z, mode); return new Vector3(n.X, n.Y, n.Z); }
        IReadOnlyList<DecalTerrainTriangle> Ground(Aabb box) => g.TerrainTriangles(box.Position.X, box.Position.Z, box.End.X, box.End.Z)
            .Select(t => new DecalTerrainTriangle(t.A, t.B, t.C, Normal(t.A.X, t.A.Z), Normal(t.B.X, t.B.Z), Normal(t.C.X, t.C.Z)))
            .ToList();
        var geometry = GroundDecal.Build(new[] { a, b, c, a, c, d }, new[] { ua, ub, uc, ua, uc, ud },
            new DecalGround(Ground, p => surface.HeightAt(p.X, p.Z, mode), Normal,
                chain.Resolutions[0] == TerrainLayer.FineResolution ? null : DecalMeshes.Lattice(surface, chain.Resolutions[0])));
        if (geometry.TriangleCount == 0) return null;
        // DecalProjector::BuildVertices S 004efe20: a vertex below the sea level is put on it with the up normal, then every vertex
        // goes 0.3 along its normal
        var normals = geometry.Normals.ToArray();
        var positions = geometry.Positions.Select((p, i) =>
        {
            var n = normals[i].Normalized();
            if (p.Y - n.Y * GroundDecal.Lift < g.WaterY)
            {
                normals[i] = Vector3.Up;
                return new Vector3(p.X - n.X * GroundDecal.Lift, g.WaterY + SelectionRingRules.NormalOffset, p.Z - n.Z * GroundDecal.Lift);
            }
            return p + n * (SelectionRingRules.NormalOffset - GroundDecal.Lift);
        }).ToArray();
        return new Laid(positions, normals, geometry.Uvs);
    }

    static void Apply(MeshInstance3D ring, Laid laid)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = laid.Positions;
        arrays[(int)Mesh.ArrayType.Normal] = laid.Normals;
        arrays[(int)Mesh.ArrayType.TexUV] = laid.Uvs;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        ring.Mesh = mesh;
    }

    ShaderMaterial? Material(int style)
    {
        if (materials.TryGetValue(style, out var m)) return m;
        if (shader is null || style < 0 || style >= textures.Count || renderer.Context.Texture(textures[style]) is not { } texture) return null;
        m = new ShaderMaterial { Shader = shader, RenderPriority = 1 };
        m.SetShaderParameter("albedo_tex", texture);
        materials[style] = m;
        return m;
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        // the float product of S 006b0d00, taken modulo 2π only for the uniform
        float angle = SimTime is { } now ? SelectionRingRules.Angle(now()) : 0f;
        foreach (var m in materials.Values) m.SetShaderParameter("angle", (float)(angle % (2 * Math.PI)));
        // a ship's marker follows the ship every frame (UpdateDecal S 006b0d00); a ship gone clears the markers
        if (shown.Any(m => m.Ship.IsValid))
            using (BuildMode.UiFrameProfile.Time("selectionRing.Follow"))
            {
                TakeProjections();
                Follow();
            }
    }
}

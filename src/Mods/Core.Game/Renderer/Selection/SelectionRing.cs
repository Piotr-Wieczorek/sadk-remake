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
/// <item><description><c>CMapRenderer::UpdateSelectionMarkers</c> S 00689500: a cell gets style 1, a building style 1 or,
/// when its owner is an enemy of the local player, style 2; the style is the index of the texture in
/// <c>settings/decals.xml</c> (<c>DecalRenderer::CreateDecal</c> S 004df1d0): 1 <c>buildingselect.dds</c>, 2
/// <c>catapultTarget.dds</c>. (A selected catapult's target building gets a second marker of style 2; the remake has no
/// catapult target yet.)</description></item>
/// <item><description><c>SelectionMarker::UpdateDecal</c> S 006b0d00: a building's marker lies at the centre of its render
/// instance's box with the larger of the box's x and z sizes (<c>Bounds_GetCenterAndMaxXZExtent</c> S 006b0bc0); the size is
/// the side of the projected square; it turns by <c>time × 0.025132744</c> (2π / 250) about the up axis, the time being the
/// simulation's accumulated seconds (<see cref="TurnPerSecond"/>), and is laid on the terrain 0.3 along the ground's normal
/// (<c>CLandscape::ProjectDecal</c> S 0068aad0).</description></item>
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
    /// The marker of a building: the centre of its box and the larger of its x and z sizes.
    /// </summary>
    public static (Vector3 Centre, float Size) OfBox(Aabb box) => (box.GetCenter(), MathF.Max(box.Size.X, box.Size.Z));

    /// <summary>
    /// The style (texture index in <c>decals.xml</c>) of a building's marker: 2 for an enemy's, else 1.
    /// </summary>
    public static int Style(bool enemy) => enemy ? 2 : 1;
}

/// <summary>
/// The selection marker on the ground (<c>ai::render::SelectionMarker</c>): the square of the marker's texture laid on the
/// terrain under the selected flag, street cell, building or chosen cell (<see cref="SelectionRingRules"/>), turning
/// slowly. A square that holds the marker's square at every turn (side × √2) is laid on the drawn terrain once per selection
/// (<see cref="GroundDecal"/>) with the offsets from the centre over the size as its texture coordinates; the shader turns them
/// (<see cref="SelectionRingRules.Uv"/>, the turn a uniform) and draws only where they fall in the marker's square, which is
/// the original's clipped turned square.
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
    Shader? shader;
    (Vector3 Centre, float Size, int Style)? shown;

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
    /// The marker shown: its centre, its size and its style, null when none.
    /// </summary>
    public (Vector3 Centre, float Size, int Style)? Shown => shown;

    // the selection's marker: the object selected, else the chosen cell of the cell boxes
    void Follow()
    {
        if (renderer.Map is not { } map) return;
        var w = selection;
        var t = w.Target;
        (Vector3, float, int)? want = null;
        var world = renderer.Layer<BuildingLayer>();
        if (t.Kind == GameSelection.Building && world?.WorldBounds(t.Id.Value) is { } box)
        {
            var (c, size) = SelectionRingRules.OfBox(box);
            want = (c, size, SelectionRingRules.Style(BuildingOwner(t.Id) is int owner && owner >= 0 && owner != local));
        }
        else if (t.Kind == GameSelection.Flag && FlagCell(t.Id) is { } fc) want = (map.Geometry.CellCenter(fc), SelectionRingRules.CellSize, 1);
        else if (w.Kind is SelectionKind.Street or SelectionKind.CreateFlag or SelectionKind.CreateBuilding && !w.Cell.IsNone)
            want = (map.Geometry.CellCenter(w.Cell), SelectionRingRules.CellSize, 1);
        if (want == shown) return;
        shown = want;
        if (want is not { } m) { Visible = false; return; }
        Lay(map, m.Item1, m.Item2, m.Item3);
    }

    int? BuildingOwner(EntityId id) => selection.World.TryGet<IBuildingView>(id, out var b) ? b.Owner : null;

    MapPos? FlagCell(EntityId id) => selection.World.TryGet<IFlagView>(id, out var f) ? f.Cell : null;

    void Lay(MapData map, Vector3 centre, float size, int style)
    {
        if (Material(style) is not { } material) { Visible = false; return; }
        var g = map.Geometry;
        var chain = TerrainLodChain.For(renderer.Settings.TerrainDetail, map.Settings.LandscapeLodDistance, g.StepX, g.StepZ);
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
            new DecalGround(Ground, p => surface.HeightAt(p.X, p.Z, mode), Normal, Math.Max(1, chain.Resolutions[0] / 4)));
        if (geometry.TriangleCount == 0) { Visible = false; return; }
        var positions = geometry.Positions.Select((p, i) => p + geometry.Normals[i].Normalized() * (SelectionRingRules.NormalOffset - GroundDecal.Lift)).ToArray();
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = positions;
        arrays[(int)Mesh.ArrayType.Normal] = geometry.Normals;
        arrays[(int)Mesh.ArrayType.TexUV] = geometry.Uvs;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        Mesh = mesh;
        MaterialOverride = material;
        Visible = true;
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
        if (!Visible || MaterialOverride is not ShaderMaterial m) return;
        // the float product of S 006b0d00, taken modulo 2π only for the uniform
        float angle = SimTime is { } now ? SelectionRingRules.Angle(now()) : 0f;
        m.SetShaderParameter("angle", (float)(angle % (2 * Math.PI)));
    }
}

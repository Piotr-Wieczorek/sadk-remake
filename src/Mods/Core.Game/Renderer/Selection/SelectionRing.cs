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
/// the side of the projected square (<c>DecalProjector::BuildVertices</c> S 004efe20: <c>u = dot(p − c, U) / width + 0.5</c>);
/// it turns by <c>time × 0.025132744</c> (2π / 250) about the up axis, and is laid on the terrain 0.3 along the ground's
/// normal (<c>CLandscape::ProjectDecal</c> S 0068aad0).</description></item>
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
    /// The turn per unit of the renderer's time (S 006b0d00: 0.025132744 = 2π / 250) [inferred: the time is in seconds].
    /// </summary>
    public const double TurnPerSecond = 0.025132744;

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
/// slowly. The square is laid on the drawn terrain once per selection (<see cref="GroundDecal"/>); the turn is a shader
/// uniform.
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
    double time;

    public SelectionRing() { }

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
        float h = size / 2;
        var a = new Vector3(centre.X - h, 0, centre.Z - h);
        var b = new Vector3(centre.X + h, 0, centre.Z - h);
        var c = new Vector3(centre.X + h, 0, centre.Z + h);
        var d = new Vector3(centre.X - h, 0, centre.Z + h);
        // u along x, v along z [inferred: the original's axes are U = x turned, V = up × U; the ring is round]
        var geometry = GroundDecal.Build(new[] { a, b, c, a, c, d },
            new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 0), new Vector2(1, 1), new Vector2(0, 1) },
            new DecalGround(g.TerrainTriangles, (x, z) => surface.HeightAt(x, z, mode),
                (x, z) => { var n = surface.NormalAt(x, z, mode); return new Vector3(n.X, n.Y, n.Z); }, Math.Max(1, chain.Resolutions[0] / 4)));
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
        time += delta;
        m.SetShaderParameter("angle", (float)(time * SelectionRingRules.TurnPerSecond % (2 * Math.PI)));
    }
}

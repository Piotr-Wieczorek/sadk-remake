using Godot;
using Core.Game.Rendering.Streets;
using Core.Game.Rendering.Objects;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// Hexagons laid on the drawn terrain (the cell marker of the build mode, ingame-ui.md §3.5: the original marks the clicked cell
/// at <c>x · 4</c> (+2 on odd rows), <c>y · 4</c>, size 4): a pointy-top hexagon around each cell's point whose width is the
/// cell spacing (4 vertex steps), so neighbours' hexagons meet; each of its six triangles split into rings that follow the
/// surface, lifted a little.
/// </summary>
public static class CellMarker
{
    /// <summary>
    /// One mesh of hexagons over the cells, or null for none.
    /// </summary>
    public static ArrayMesh? Hexagons(MapGeometry g, IEnumerable<MapPos> cells, float scale = 1f)
    {
        const int Rings = 4;
        const float Lift = 0.15f;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        bool any = false;
        Vector3 At(float x, float z) => new(x, g.HeightAt(x, z) + Lift, z);
        foreach (var c in cells)
        {
            any = true;
            var centre = g.CellCenter(c);
            float r = 4 * g.StepX / MathF.Sqrt(3) * scale;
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
        }
        return any ? st.Commit() : null;
    }

    /// <summary>
    /// An unshaded, blended material for markers, drawn over the terrain and the streets.
    /// </summary>
    public static StandardMaterial3D Material(Color tint) => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled, DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
        AlbedoColor = tint, RenderPriority = 1,
    };
}

/// <summary>
/// The street placement preview in the world (world-objects-rendering.md §3.6, "Build preview"): the shorter planned path drawn
/// as a street with texture set 0 (preview mode 0, the built look), the longer path's tail with the preview tint multiplied in
/// (<c>STREET_COLOR_MODIFIER</c> of <c>street_shader.fx</c>: <c>alphaStreetColor</c> for mode 1, <c>redStreetColor</c> for mode 2,
/// from <c>graphics.xml &lt;Street&gt;</c>). Built on the CPU with the street layer's mesher when the preview changes. Both
/// previews take the longer path's type (<c>CreatePreviewCasters</c> S 0078b890): a water street is a buoy chain
/// (<c>StreetSet::CreateStreetOrWaterStreet</c>, <see cref="StreetLayer.BuoyPositions"/>) with the streets' buoy
/// (<see cref="IStreetBuoys"/>), the tail
/// drawn in the buoys' preview pass with the same tints (<c>RenderBuoysUnderConstruction</c>, <c>StreetRenderer::Render</c>
/// S 006c3ab0, <c>DrawBuoyList</c> S 006c3570). The preview casts no shadow [TODO] S 006c3570: the original's shadow pass draws
/// the mode-0 preview's buoys with the built ones.
/// </summary>
public sealed partial class StreetPreviewNode : Node3D
{
    readonly MapRenderer renderer = null!;
    readonly MeshInstance3D street = new() { Name = "Street", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    readonly MeshInstance3D tail = new() { Name = "Tail", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    readonly MultiMeshInstance3D streetBuoys = new() { Name = "StreetBuoys", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    readonly MultiMeshInstance3D tailBuoys = new() { Name = "TailBuoys", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    ShaderMaterial? plain, alpha, red, buoyAlpha, buoyRed;
    bool loaded, buoysLoaded;

    public StreetPreviewNode() { }

    public StreetPreviewNode(MapRenderer renderer)
    {
        this.renderer = renderer;
        Name = "StreetPreview";
        AddChild(street);
        AddChild(tail);
        AddChild(streetBuoys);
        AddChild(tailBuoys);
    }

    /// <summary>
    /// The cells drawn as the street and as the tail (for the tests and the debug output).
    /// </summary>
    public (int Street, int Tail) Cells { get; private set; }

    /// <summary>
    /// Draws a preview; <see cref="StreetPreview.Empty"/> clears it.
    /// </summary>
    public void Show(StreetPreview p)
    {
        if (renderer.Map is not { } map || map.Settings.Street is not { } gfx || !Materials(map))
        {
            Cells = (0, 0);
            return;
        }
        Cells = (p.Street.Count >= 2 ? p.Street.Count : 0, p.Tail.Count >= 2 ? p.Tail.Count : 0);
        bool water = p.Type == StreetType.Water;
        Build(street, water ? Array.Empty<MapPos>() : p.Street, plain, map, gfx);
        Build(tail, water ? Array.Empty<MapPos>() : p.Tail, p.TailRed ? red : alpha, map, gfx);
        bool buoys = water && BuoyMaterials();
        BuildBuoys(streetBuoys, buoys ? p.Street : Array.Empty<MapPos>(), map, gfx);
        tailBuoys.MaterialOverride = p.TailRed ? buoyRed : buoyAlpha;
        BuildBuoys(tailBuoys, buoys ? p.Tail : Array.Empty<MapPos>(), map, gfx);
    }

    // StreetBuoy::BuildBuoyChain S 006e1e30 over the preview's cells, the street layer's buoy (built water streets' material
    // for the plain preview, its tinted copies for the tail)
    void BuildBuoys(MultiMeshInstance3D node, IReadOnlyList<MapPos> path, MapData map, Sadk.Formats.Settings.StreetGfx gfx)
    {
        if (path.Count < 2 || renderer.Services.Get<IStreetBuoys>() is not { BuoyMesh: { } mesh })
        {
            node.Multimesh = null;
            return;
        }
        var g = map.Geometry;
        var positions = StreetLayer.BuoyPositions(path.Select(c => g.CellCenter(c)).ToArray(), g.WaterY, gfx.BuoyDistance);
        var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = positions.Length };
        for (int i = 0; i < positions.Length; i++) multi.SetInstanceTransform(i, new Transform3D(Basis.Identity, positions[i]));
        node.Multimesh = multi;
    }

    // the buoy pass's material for the plain preview, copies with the tints for the tail (RenderBuoysUnderConstruction)
    bool BuoyMaterials()
    {
        if (buoysLoaded) return streetBuoys.MaterialOverride is not null;
        if (renderer.Services.Get<IStreetBuoys>() is not { BuoyMaterial: { } material } || renderer.Map?.Settings.Street is not { } gfx) return false;
        buoysLoaded = true;
        streetBuoys.MaterialOverride = material;
        ShaderMaterial Tinted(float[]? tint)
        {
            var m = (ShaderMaterial)material.Duplicate();
            m.SetShaderParameter("color_modifier", tint is { Length: 4 } t ? new Color(t[0], t[1], t[2], t[3]) : Colors.White);
            return m;
        }
        buoyAlpha = Tinted(gfx.AlphaStreetColor);
        buoyRed = Tinted(gfx.RedStreetColor);
        return true;
    }

    static void Build(MeshInstance3D node, IReadOnlyList<MapPos> path, Material? material, MapData map, Sadk.Formats.Settings.StreetGfx gfx)
    {
        if (path.Count < 2 || material is null)
        {
            node.Mesh = null;
            return;
        }
        var g = map.Geometry;
        var points = path.Select(c => g.CellCenter(c)).ToArray();
        var normals = points.Select(p => StreetMesher.GroundNormal(p.X, p.Z, g.HeightAt)).ToArray();
        var data = StreetMesher.Strip(new RouteSpline(points, normals), gfx.NumSegments, gfx.Width, gfx.TexStretch, false, false, g.HeightAt);
        if (data.IsEmpty)
        {
            node.Mesh = null;
            return;
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = data.Positions.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = data.Normals.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = data.Uvs.ToArray();
        arrays[(int)Mesh.ArrayType.Tangent] = data.Tangents.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = data.Indices.ToArray();
        var mesh = new ArrayMesh();
        MeshSurfaces.Add(mesh, Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, material);
        node.Mesh = mesh;
    }

    // the street layer's shader with texture set 0, once per map; the tints from graphics.xml (white when it gives none)
    bool Materials(MapData map)
    {
        if (loaded) return plain is not null;
        loaded = true;
        var rc = renderer.Context;
        var gfx = map.Settings.Street!;
        var path = gfx.Shader is { } fx ? ShaderMap.Of(rc).Find(fx, null)?.ShaderFor(ObjectPass.Blend) : null;
        if (path is null) return false;
        Shader shader;
        try { shader = rc.Assets.Load<Shader>(path, Sadk.Engine.Assets.AssetKinds.Shader); }
        catch (Sadk.Engine.Assets.AssetLoadException x)
        {
            GD.PrintErr($"street preview: {path}: {x.Message}");
            return false;
        }
        var tex = rc.Texture(gfx.Texture0);
        if (tex is null) return false;
        var normal = rc.Texture(gfx.Normal0);
        ShaderMaterial Make(float[]? tint, int priority)
        {
            var m = new ShaderMaterial { Shader = shader, RenderPriority = priority };
            m.SetShaderParameter("albedo_tex", tex);
            m.SetShaderParameter("has_normal", normal is not null);
            if (normal is not null) m.SetShaderParameter("normal_tex", normal);
            m.SetShaderParameter("color_modifier", tint is { Length: 4 } t ? new Color(t[0], t[1], t[2], t[3]) : Colors.White);
            return m;
        }
        // mode 0 is drawn in the kind-0 street list (DrawStreetList S 006c3250 defers only modes 1 and 2), so the crossings
        // drawn after it cover its ends; the tails in RenderStreetUnderConstruction after the crossings (StreetRenderer::Render
        // S 006c3ab0), below the buoys and the ground decals
        plain = Make(null, StreetLayer.PassPriority + 1);
        alpha = Make(gfx.AlphaStreetColor, StreetLayer.PassPriority + 4);
        red = Make(gfx.RedStreetColor, StreetLayer.PassPriority + 4);
        return true;
    }
}

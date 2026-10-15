using Godot;
using Sadk.Formats.Container;
using Sadk.Formats.Kex;
using Sadk.Formats.Map;
using Sadk.Formats.Properties;
using Sadk.Formats.Settings;

namespace Sadk.Viewer.Map;

/// <summary>
/// Water, environment, landscape objects and animals of one map.
/// </summary>
public sealed class MapScene
{
    readonly MapGeometry g;
    readonly S2mMap m;
    readonly GameSettings settings;
    readonly PropertyScripts props;
    readonly GameInstall install;
    public readonly List<string> Log = new();
    public readonly Dictionary<string, int> Missing = new();    // gfx names without a landscape element

    public MapScene(MapGeometry geometry, GameSettings settings, PropertyScripts props, GameInstall install)
    {
        g = geometry; m = geometry.Map; this.settings = settings; this.props = props; this.install = install;
    }

    // ── Water (rendering.md §3.5) ───────────────────────────────────────────────────────────────────────────
    /// <summary>
    /// One flat quad per 4 x 4 block whose lowest vertex is at or below the water level, at the water height.
    /// </summary>
    public MeshInstance3D BuildWater(WaterPreset preset, EnvData env, Func<string?, Texture2D?> texture)
    {
        if (!preset.IsComplete)
        {
            Log.Add($"water preset {preset.Name} is incomplete: no water");
            return new MeshInstance3D { Name = "Water" };
        }
        var verts = new List<Vector3>();
        var idx = new List<int>();
        int W = m.Width, H = m.Height;
        for (int by = 0; by * 4 < H; by++)
            for (int bx = 0; bx * 4 < W; bx++)
            {
                int x0 = bx * 4, y0 = by * 4, x1 = Math.Min(x0 + 4, W - 1), y1 = Math.Min(y0 + 4, H - 1);
                int vx0 = 4 * x0, vx1 = Math.Min(4 * x1 + 2, m.VertexWidth - 1), vy0 = 4 * y0, vy1 = 4 * y1;
                int min = int.MaxValue;
                for (int vy = vy0; vy <= vy1; vy++)
                    for (int vx = vx0; vx <= vx1; vx++) min = Math.Min(min, m.HeightAt(vx, vy));
                if (min > g.SeaLevel) continue;
                // Quads meet edge to edge, so no water is blended twice; the last row and column reach the map edge.
                float minX = g.D3DX(vx0, 0), maxX = x1 == W - 1 ? g.D3DX(4 * (W - 1) + 2, 0) : g.D3DX(4 * x1, 0);
                int vyEnd = vy1;
                float z0 = -g.D3DZ(vy0), z1 = -g.D3DZ(vyEnd), y = g.WaterY;
                int b = verts.Count;
                verts.Add(new(minX, y, z0)); verts.Add(new(maxX, y, z0)); verts.Add(new(maxX, y, z1)); verts.Add(new(minX, y, z1));
                idx.AddRange(new[] { b, b + 1, b + 2, b, b + 2, b + 3 });
            }
        var mesh = new ArrayMesh();
        if (verts.Count > 0)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = verts.Select(_ => Vector3.Up).ToArray();
            arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        }
        // drawn after the blended objects, so that what lies under the water is behind it (rendering.md §3.1:
        // CMapRenderer::RenderObjectsAndWater draws the objects, then the water)
        var mat = new ShaderMaterial { Shader = ShaderFiles.Water, RenderPriority = 10 };
        mat.SetShaderParameter("normal0", texture(preset.NormalMap0));
        mat.SetShaderParameter("normal1", texture(preset.NormalMap1));
        mat.SetShaderParameter("overlay", BuildOverlayTexture());
        mat.SetShaderParameter("water_color", V3(preset.WaterColor!));
        mat.SetShaderParameter("wave_color", V3(preset.WaveColor!));
        mat.SetShaderParameter("opacity", new Vector2(preset.Opacity![0], preset.Opacity[1]));
        mat.SetShaderParameter("reflection_factor", preset.ReflectionFactor!.Value);
        mat.SetShaderParameter("reflection_noise", new Vector2(preset.ReflectionNoise![0], preset.ReflectionNoise[1]));
        float r0 = Mathf.DegToRad(settings.Water.Tex0Rot), r1 = Mathf.DegToRad(settings.Water.Tex1Rot);
        mat.SetShaderParameter("tex_rot", new Vector4(MathF.Cos(r0), MathF.Sin(r0), MathF.Cos(r1), MathF.Sin(r1)));
        mat.SetShaderParameter("phase", new Vector4(settings.Water.PhaseSpeed0[0], settings.Water.PhaseSpeed0[1], settings.Water.PhaseSpeed1[0], settings.Water.PhaseSpeed1[1]));
        mat.SetShaderParameter("overlay_map", new Vector4(1f / (4 * W * g.StepX), 0.5f / (2 * W + 1) + 0.5f, 1f / (4 * H * g.StepZ), 0.5f / H + 0.5f));
        if (mesh.GetSurfaceCount() > 0) mesh.SurfaceSetMaterial(0, mat);
        return new MeshInstance3D { Name = "Water", Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    /// <summary>
    /// The map border skirt (rendering.md §3.5, S 006a7fa0 [inferred]): for every edge block a segment reaching 200
    /// units beyond the map edge at the block's lowest edge height, drawn as flat black ground, with a wall down to it
    /// from the terrain's edge; the water continues over it. Returns the ground; <c>water</c> gets the outer water.
    /// </summary>
    public MeshInstance3D BuildBorder(MeshInstance3D water)
    {
        const float reach = 200;
        int vw = m.VertexWidth, vh = m.VertexHeight;
        var pos = new List<Vector3>(); var idx = new List<int>();
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int k = pos.Count; pos.Add(a); pos.Add(b); pos.Add(c); pos.Add(d);
            idx.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3, k, k + 2, k + 1, k, k + 3, k + 2 });   // both sides
        }
        // one side: the edge vertices in order, the outward direction
        // Riser between two ground heights along the line from an edge point outward.
        void Riser(Vector3 at, Vector3 outward, float h0, float h1)
        {
            if (MathF.Abs(h0 - h1) < 1e-4f) return;
            var a = new Vector3(at.X, h0, at.Z); var b = new Vector3(at.X, h1, at.Z);
            Quad(a, a + outward * reach, b + outward * reach, b);
        }
        // One side: per 16-vertex block the wall down to the block's lowest height and the ground from there outward;
        // the ground follows the edge's zigzag, and risers close the steps between blocks. Returns the end blocks'
        // heights for the corners.
        (float First, float Last) Side(IList<(int vx, int vy)> edge, Vector3 outward)
        {
            float first = 0, prev = float.NaN;
            for (int i0 = 0; i0 + 1 < edge.Count; i0 += 16)
            {
                int i1 = Math.Min(i0 + 16, edge.Count - 1);
                float h = float.MaxValue;
                for (int i = i0; i <= i1; i++) h = MathF.Min(h, m.HeightAt(edge[i].vx, edge[i].vy) * g.HeightScale);
                for (int i = i0; i < i1; i++)
                {
                    var a = g.Vertex(edge[i].vx, edge[i].vy); var b = g.Vertex(edge[i + 1].vx, edge[i + 1].vy);
                    var ah = new Vector3(a.X, h, a.Z); var bh = new Vector3(b.X, h, b.Z);
                    Quad(a, b, bh, ah);
                    Quad(ah, bh, bh + outward * reach, ah + outward * reach);
                }
                if (i0 == 0) first = h; else Riser(g.Vertex(edge[i0].vx, edge[i0].vy), outward, prev, h);
                prev = h;
            }
            return (first, prev);
        }
        // A corner square at the lower of the two neighbouring end blocks, with risers to both.
        void Corner((int vx, int vy) cv, Vector3 outA, float hA, Vector3 outB, float hB)
        {
            var c = g.Vertex(cv.vx, cv.vy);
            float h = MathF.Min(hA, hB);
            var p = new Vector3(c.X, h, c.Z);
            Quad(p, p + outA * reach, p + (outA + outB) * reach, p + outB * reach);
            Riser(c, outA, hB, h);       // along side A's outward line the neighbour is side B's end block
            Riser(c, outB, hA, h);
        }
        // The terrain's boundary: the outermost cells' sample points, joined along the patch subdivision (TerrainBuilder),
        // so it zigzags at cell scale on the west and east sides and ends at row 4(H-1), short of the height grid's edge.
        int W = m.Width, H = m.Height;
        (int, int) Along(int u0, int u1, int row0, int j) { float u = u0 + (u1 - u0) * j / 4f; int row = row0 + j; return ((int)MathF.Round(u - 0.5f * (row & 1)), row); }
        var left = new List<(int, int)>(); var right = new List<(int, int)>();
        for (int y = 0; y + 1 < H; y++)
            for (int jj = y == 0 ? 0 : 1; jj <= 4; jj++)
            {
                left.Add(Along(2 * (y & 1), 2 * ((y + 1) & 1), 4 * y, jj));
                right.Add(Along(4 * (W - 1) + 2 * (y & 1), 4 * (W - 1) + 2 * ((y + 1) & 1), 4 * y, jj));
            }
        int lastRow = 4 * (H - 1), shiftLast = 2 * ((H - 1) & 1);
        var top = Enumerable.Range(0, 4 * (W - 1) + 1).Select(x => (x, 0)).ToList();
        var bottom = Enumerable.Range(shiftLast, 4 * (W - 1) + 1).Select(x => (x, lastRow)).ToList();
        Vector3 north = new(0, 0, 1), south = new(0, 0, -1), west = new(-1, 0, 0), east = new(1, 0, 0);
        var t = Side(top, north); var bo = Side(bottom, south);
        var l = Side(left, west); var r = Side(right, east);
        // corners: top-left joins the top side's first block and the left side's first, and so on
        Corner(left[0], west, l.First, north, t.First);
        Corner(right[0], east, r.First, north, t.Last);
        Corner(left[^1], west, l.Last, south, bo.First);
        Corner(right[^1], east, r.Last, south, bo.Last);
        var mesh = new ArrayMesh();
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = pos.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = Colors.Black });

        // the water over the skirt: a frame around the map at the water height
        if (water.Mesh is ArrayMesh wm && wm.GetSurfaceCount() > 0)
        {
            float x0 = g.OriginX, x1 = g.D3DX(4 * (m.Width - 1) + 2, 0), z0 = -g.D3DZ(0), z1 = -g.D3DZ(4 * (m.Height - 1)), y = g.WaterY;
            var wp = new List<Vector3>(); var wi = new List<int>();
            void WaterQuad(float ax, float az, float bx, float bz)
            {
                int k = wp.Count;
                wp.Add(new(ax, y, az)); wp.Add(new(bx, y, az)); wp.Add(new(bx, y, bz)); wp.Add(new(ax, y, bz));
                wi.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
            }
            WaterQuad(x0 - reach, z0, x1 + reach, z0 + reach); WaterQuad(x0 - reach, z1 - reach, x1 + reach, z1);
            WaterQuad(x0 - reach, z1, x0, z0); WaterQuad(x1, z1, x1 + reach, z0);
            var wa = new Godot.Collections.Array();
            wa.Resize((int)Mesh.ArrayType.Max);
            wa[(int)Mesh.ArrayType.Vertex] = wp.ToArray();
            wa[(int)Mesh.ArrayType.Normal] = wp.Select(_ => Vector3.Up).ToArray();
            wa[(int)Mesh.ArrayType.Index] = wi.ToArray();
            wm.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, wa);
            wm.SurfaceSetMaterial(wm.GetSurfaceCount() - 1, wm.SurfaceGetMaterial(0));
            // the frame's inner edge: beyond it the water shader draws the border water (water.gdshader)
            (wm.SurfaceGetMaterial(0) as ShaderMaterial)?.SetShaderParameter("map_rect", new Vector4(x0, x1, z1, z0));
        }
        return new MeshInstance3D { Name = "Border", Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    /// <summary>
    /// The overlay "WorldElevationMap" (rendering.md §3.7): (2W + 1) x H texels, cell (x, y) owns texels 2x and
    /// 2x + 1 of row y, one texel further right on odd rows; blue = 1 - relative depth below the water level.
    /// </summary>
    ImageTexture BuildOverlayTexture()
    {
        int W = m.Width, H = m.Height, tw = 2 * W + 1;
        var img = Image.CreateEmpty(tw, H, false, Image.Format.Rgba8);
        for (int y = 0; y < H; y++)
            for (int t = 0; t < tw; t++)
            {
                int x = Math.Clamp(((y & 1) != 0 ? t - 1 : t) / 2, 0, W - 1);
                var (vx, vy) = S2mMap.CellVertex(x, y);
                float h = m.HeightAt(vx, vy);
                float blue = 1 - Math.Clamp((h - g.SeaLevel) / (float)(g.DeepWaterLevel - g.SeaLevel), 0, 1);
                img.SetPixel(t, y, new Color(1, 1, blue, 1));
            }
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>
    /// Unit Z rotated by yaw = heading and pitch = elevation (MapEnvData::ApplyToDevice S 006ae3a0 with
    /// Matrix44::RotationYawPitchRoll; D3DX convention [inferred]): the direction the light travels.
    /// </summary>
    public static Vector3 LightDirectionD3D(EnvData env)
    {
        float h = Mathf.DegToRad(env.Heading), e = MathF.Abs(Mathf.DegToRad(env.Elevation));
        return new Vector3(MathF.Cos(e) * MathF.Sin(h), -MathF.Sin(e), MathF.Cos(e) * MathF.Cos(h));
    }

    public static Vector3 V3(float[] c) => new(c[0], c[1], c[2]);

    // ── Landscape objects (rendering.md §3.11) ──────────────────────────────────────────────────────────────
    readonly Dictionary<string, (ArrayMesh? Mesh, Transform3D Import)> meshes = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<(string, int), ArrayMesh> blended = new();

    /// <summary>
    /// The element's blend mode on copies of the mesh's materials (rendering.md §3.11 "Blend modes",
    /// MapObjLayer::RenderEntries S 0068d360): 0 alpha test, 1 alpha test and blending, 2 additive without fog.
    /// The element's materials (rendering.md §3.11): blend mode, culling, the per-shader look and animation, the
    /// water clip of <c>transparent</c> elements.
    /// With <c>shadowCaster</c> the opaque, alpha-tested version for a shadow-only copy of a blended element: Godot
    /// never lets transparent materials cast shadows; the original draws tree shadows in a pass of their own
    /// (<c>forceShadowPass</c>).
    /// </summary>
    ArrayMesh WithMaterial(ArrayMesh mesh, LandscapeElement e, bool shadowCaster = false)
    {
        var key = (e.Mesh + "|" + e.Shader + "|" + e.Transparent + "|" + e.Name + "|" + shadowCaster, e.BlendMode);
        if (blended.TryGetValue(key, out var b)) return b;
        b = (ArrayMesh)mesh.Duplicate();
        var kind = ShaderFiles.KindOf(e.Shader);
        // the original's blended foliage as an opaque cutout (the default) or blended as the original draws it
        bool cutout = IsBlended(e) && !BlendedFoliage;
        int blendMode = cutout ? 0 : e.BlendMode;
        if (cutout && kind == ShaderFiles.ObjectKind.PassBlend) kind = ShaderFiles.ObjectKind.Plain;
        for (int i = 0; i < b.GetSurfaceCount(); i++)
        {
            if (b.SurfaceGetMaterial(i)?.Duplicate() is not ShaderMaterial mat) continue;
            bool alpha = mat.HasMeta("alpha") && (bool)mat.GetMeta("alpha");
            mat.Shader = shadowCaster
                ? ShaderFiles.Object(new ShaderFiles.ObjectStyle(0, true, DoubleSided(e.Shader), ShaderFiles.AnimOf(e.Shader, e.Name)))
                : ShaderFiles.Object(new ShaderFiles.ObjectStyle(blendMode, alpha || cutout, DoubleSided(e.Shader),
                    ShaderFiles.AnimOf(e.Shader, e.Name), kind, e.Transparent, e.ShadowReceive, ShaderFiles.LightOf(e.Shader)));
            if (ShaderFiles.HazeOf(kind) is { } h)
            {
                mat.SetShaderParameter("haze_top", h.Top);
                mat.SetShaderParameter("haze_bottom", h.Bottom);
                mat.SetShaderParameter("haze_max", h.Max);
            }
            b.SurfaceSetMaterial(i, mat);
        }
        blended[key] = b;
        return b;
    }
    readonly Dictionary<string, List<Transform3D>> instances = new(StringComparer.Ordinal);
    /// <summary>
    /// The world bounds (Godot's axes) of every placed gate (<c>map_objects.xml</c> type "gate").
    /// </summary>
    public readonly List<Aabb> GateBoxes = new();
    /// <summary>
    /// The map objects' generator: the static Park-Miller generator S 0088d4ec, seeded 0x5432ace0 at program start
    /// (S 007cab10) and never reseeded; reseeded here per map, which matches the first map after a start.
    /// </summary>
    ParkMiller placementRng = new(0x5432ACE0);
    /// <summary>
    /// The animals' facing and idle phase: the viewer's own (the original's come from AnimalMgr, not traced).
    /// </summary>
    readonly Random random = new(1);

    /// <summary>
    /// Math_Random_NextUnitFloat S 006ec410: (next % 1000001) / 1000000, rounded to float.
    /// </summary>
    float NextUnit() => (float)((placementRng.Next() % 1000001) / 1000000.0);

    /// <summary>
    /// The model of a logic object is the landscape element whose name equals its gfx name exactly
    /// (MapObjLayer::SpawnLandscapeObject S 00690240: case-sensitive compare; no match draws nothing and consumes no
    /// random numbers). The instance as MapObjLayer::AddInstance S 0068dd40 builds it: flags and harbor markers
    /// (kinds 1, 9) shifted by +-1.3 street widths on z by a hash of the vertex, the element's offset, a yaw from
    /// one draw and a per-axis scale from three, world = scale * rotationY * translation (row vectors), the height
    /// sampled at the final position and, with alignOnWater, raised to the water level when below it.
    /// </summary>
    void Place(string? gfxName, int vx, int vy, string what = "")
    {
        if (gfxName is null || !settings.Elements.TryGetValue(gfxName, out var e))
        {
            var k = gfxName ?? $"(no gfx name: {what})";
            Missing[k] = Missing.GetValueOrDefault(k) + 1;
            return;
        }
        vx = Math.Clamp(vx, 0, m.VertexWidth - 1); vy = Math.Clamp(vy, 0, m.VertexHeight - 1);
        float x = g.D3DX(vx, vy), z = g.D3DZ(vy);                     // the original's world
        if (e.Type is "flag" or "harbor")
        {
            uint i = (uint)(vy * m.VertexWidth + vx);
            uint u = unchecked(i * 0x3a ^ i * 0x74000);
            float f = (float)(unchecked((0x3434b6 - (u * u * 0x4bd9 + 0x2e48d) * u) & 0x4b746f)) / 3354521.0f;
            float street = settings.StreetWidth ?? 0;     // absent: no shift (graphics.xml gives no <Street width>)
            z += f <= 0.5f ? -street * 1.3f : street * 1.3f;
        }
        x += e.Offset[0]; z += e.Offset[1];
        float rot0 = (int)e.Rot[0] * 0.017453292f, rot1 = (int)e.Rot[1] * 0.017453292f;   // read as integer degrees
        float yaw = NextUnit() * (rot1 - rot0) + rot0;
        float sx = NextUnit() * (e.ScaleX[1] - e.ScaleX[0]) + e.ScaleX[0];
        float sy = NextUnit() * (e.ScaleY[1] - e.ScaleY[0]) + e.ScaleY[0];
        float sz = NextUnit() * (e.ScaleZ[1] - e.ScaleZ[0]) + e.ScaleZ[0];
        float y = g.HeightAt(x, -z);
        if (e.AlignOnWater && y <= g.WaterY) y = g.WaterY;
        if (e.MeshNone) return;                                      // meshType="none": placed, never drawn
        // D3DX RotationY(a) in the left-handed world is a rotation by -a about Godot's Y; scale in the model's axes
        var basis = new Basis(Vector3.Up, -yaw) * Basis.FromScale(new Vector3(sx, sy, sz));
        if (!instances.TryGetValue(e.Name, out var list)) instances[e.Name] = list = new();
        list.Add(new Transform3D(basis, new Vector3(x, y, -z)));
    }

    public Node3D BuildObjects()
    {
        // The order the map's objects reach the renderer, which fixes the random draws (NLogic::System::PostLoad
        // S 005273d0): the navy (sea routes, then harbors), then the resources (deposits in file order, when grown),
        // then the doodads (the static, temporary and blocking maps, each in ascending id), then the spawns.
        placementRng = new ParkMiller(0x5432ACE0);
        // A route buoy on the first cell of every sea route, and on the last when both harbor ends are set (S 00683040).
        foreach (var r in m.Routes.Where(r => r.Path.Count > 0))
        {
            var (vx, vy) = S2mMap.CellVertex(r.Path[0].X, r.Path[0].Y); Place("RouteBuoy", vx, vy);
            if (r.HarborA is not null && r.HarborB is not null) { (vx, vy) = S2mMap.CellVertex(r.Path[^1].X, r.Path[^1].Y); Place("RouteBuoy", vx, vy); }
        }
        foreach (var h in m.Harbors) { var (vx, vy) = S2mMap.CellVertex(h.Cell.X, h.Cell.Y); Place("z_harbor_00", vx, vy); }
        foreach (var d in m.Deposits.Where(d => d.Growth > 0))
            Place(props.Get("dp", d.PropertyId)?.GfxName, d.FinePos.X, d.FinePos.Y, Describe("dp", d.PropertyId));
        foreach (var list in m.Doodads)
            foreach (var d in list.OrderBy(d => d.Id ?? long.MaxValue))
                Place(props.Get("dd", d.PropertyId)?.GfxName, d.FinePos.X, d.FinePos.Y, Describe("dd", d.PropertyId));
        foreach (var s in m.Spawns) { var (vx, vy) = S2mMap.CellVertex(s.Cell.X, s.Cell.Y); Place(props.Get("sp", s.PropertyId)?.GfxName, vx, vy); }

        var root = new Node3D { Name = "Objects" };
        foreach (var (name, list) in instances.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            var e = settings.Elements[name];
            if (!meshes.TryGetValue(e.Mesh, out var mesh))
            {
                mesh = (null, Transform3D.Identity);
                var path = settings.Resolve(e.Mesh);
                try
                {
                    var f = KexReader.Load(path);
                    mesh = (KexScene.BuildStatic(f, install, Log, KexScene.Import(f)), Transform3D.Identity);
                }
                catch (Exception ex) { Log.Add($"{name}: {Path.GetFileName(path)}: {ex.Message}"); }
                meshes[e.Mesh] = mesh;
            }
            if (mesh.Mesh is null) continue;
            // gates burn a Fire effect at the centre of their world bounds (S2CG::Stargate::CreateFireEffect S 006dc310)
            if (e.Type == "gate")
                foreach (var t in list) GateBoxes.Add(t * mesh.Import * mesh.Mesh.GetAabb());
            var drawn = WithMaterial(mesh.Mesh, e);
            // One batch per region of terrain blocks, so that the view, the shadow map and the reflection leave out
            // what they do not see. Blended elements draw back to front inside their batch: SortBlended orders the
            // instances along the camera's view direction whenever the camera has turned (see there); Godot orders
            // the batches by distance.
            bool casts = e.BlendMode != 2 && e.ShadowCast;
            // cutout foliage is opaque: it casts its own shadow and needs no order
            bool blended = IsBlended(e) && BlendedFoliage;
            foreach (var group in list.GroupBy(RegionOf).Select(gr => gr.Select(t => t * mesh.Import).ToArray()))
            {
                var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = drawn, InstanceCount = group.Length };
                for (int i = 0; i < group.Length; i++) mm.SetInstanceTransform(i, group[i]);
                root.AddChild(new MultiMeshInstance3D
                {
                    Name = name, Multimesh = mm,
                    CastShadow = casts && !blended ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
                });
                if (blended) blendedBatches.Add((mm, group));
                if (casts && blended)
                {
                    // the shadow-only copy needs no order: one batch per region as well
                    var smm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = WithMaterial(mesh.Mesh, e, true), InstanceCount = group.Length };
                    for (int i = 0; i < group.Length; i++) smm.SetInstanceTransform(i, group[i]);
                    root.AddChild(new MultiMeshInstance3D { Name = name + "_shadow", Multimesh = smm, CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly });
                }
            }
        }
        return root;
    }

    /// <summary>
    /// Draw the original's blended foliage blended, as the original does (alpha test and blending, sorted per batch),
    /// instead of as an opaque cutout with alpha to coverage (the default: no sorting, shadows of its own, cheaper).
    /// </summary>
    public static bool BlendedFoliage = App.Args.ContainsKey("blendedfoliage");

    /// <summary>
    /// Blend mode 1, or a shader whose passes blend (tree_shader2, _winter, _willow, weed_shader).
    /// </summary>
    static bool IsBlended(LandscapeElement e) => e.BlendMode == 1 || ShaderFiles.KindOf(e.Shader) == ShaderFiles.ObjectKind.PassBlend;

    /// <summary>
    /// The blended batches with their instances' world transforms, for SortBlended.
    /// </summary>
    readonly List<(MultiMesh Mesh, Transform3D[] Instances)> blendedBatches = new();
    float sortedYaw = float.NaN;

    /// <summary>
    /// Orders the instances of every blended batch back to front along the camera's horizontal view direction, so
    /// overlapping plants of one batch blend in the right order (a MultiMesh draws its instances in buffer order).
    /// The order depends only on the direction, not on the position (far objects first along the view direction is
    /// back to front for the map camera's views), so it is redone only when the camera has turned by more than
    /// <c>step</c> radians: a few thousand instances sorted and uploaded, no work while the camera only moves or zooms.
    /// </summary>
    public void SortBlended(Vector3 cameraForward, float step = 0.17f)
    {
        var f = new Vector2(cameraForward.X, cameraForward.Z);
        if (f.LengthSquared() < 1e-6f || blendedBatches.Count == 0) return;
        float yaw = MathF.Atan2(f.Y, f.X);
        if (!float.IsNaN(sortedYaw) && MathF.Abs(Mathf.AngleDifference(sortedYaw, yaw)) < step) return;
        sortedYaw = yaw;
        f = f.Normalized();
        foreach (var (mm, inst) in blendedBatches)
        {
            if (inst.Length < 2) continue;
            var order = inst.OrderByDescending(t => t.Origin.X * f.X + t.Origin.Z * f.Y).ToArray();
            var buffer = new float[order.Length * 12];
            for (int i = 0; i < order.Length; i++)
            {
                var t = order[i]; int o = i * 12;
                buffer[o] = t.Basis.X.X; buffer[o + 1] = t.Basis.Y.X; buffer[o + 2] = t.Basis.Z.X; buffer[o + 3] = t.Origin.X;
                buffer[o + 4] = t.Basis.X.Y; buffer[o + 5] = t.Basis.Y.Y; buffer[o + 6] = t.Basis.Z.Y; buffer[o + 7] = t.Origin.Y;
                buffer[o + 8] = t.Basis.X.Z; buffer[o + 9] = t.Basis.Y.Z; buffer[o + 10] = t.Basis.Z.Z; buffer[o + 11] = t.Origin.Z;
            }
            mm.Buffer = buffer;
        }
    }

    string Describe(string kind, int id) => props.Get(kind, id) is { } r ? $"{kind} {r.Variable}" : $"{kind} {unchecked((uint)id):x8} unknown";

    /// <summary>
    /// Where the first object of a landscape element stands, for pointing the camera at it.
    /// The position of the first object of a landscape element, or of the first animal of an animals.xml type.
    /// </summary>
    public Vector3? FirstInstance(string element) => instances.TryGetValue(element, out var l) && l.Count > 0 ? l[0].Origin
        : firstAnimal.TryGetValue(element, out var p) ? p : null;
    readonly Dictionary<string, Vector3> firstAnimal = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The object shaders whose passes set <c>Cullmode = None</c> (rendering.md §3.11).
    /// </summary>
    static bool DoubleSided(string shader) => shader.Equals("weed_shader.fx", StringComparison.OrdinalIgnoreCase);

    (int, int) BlockOf(Transform3D t) =>
        ((int)MathF.Floor((t.Origin.X - g.OriginX) / (16 * g.StepX)), (int)MathF.Floor((-t.Origin.Z - g.OriginZ) / (16 * g.StepZ)));
    (int, int) RegionOf(Transform3D t) { var (x, y) = BlockOf(t); return (x / TerrainBuilder.RegionBlocks, y / TerrainBuilder.RegionBlocks); }

    public int InstanceCount => instances.Values.Sum(l => l.Count);

    // ── Animals (animals.xml; rendering.md §3.12) ───────────────────────────────────────────────────────────
    public Node3D BuildAnimals()
    {
        var root = new Node3D { Name = "Animals" };
        var templates = new Dictionary<string, Node3D?>();
        foreach (var a in m.Animals)
        {
            var gfx = props.Get("an", a.PropertyId)?.GfxName;
            if (gfx is null || !settings.Animals.TryGetValue(gfx, out var def)) { Missing[gfx ?? "(animal)"] = Missing.GetValueOrDefault(gfx ?? "(animal)") + 1; continue; }
            if (!templates.TryGetValue(gfx, out var t)) templates[gfx] = t = AnimalTemplate(def);
            if (t is null) continue;
            var n = (Node3D)t.Duplicate();
            var cell = a.CurrentCell.X >= 0 ? a.CurrentCell : a.Home;
            n.Position = g.CellCenter(cell);
            firstAnimal.TryAdd(gfx, n.Position);
            n.Rotate(Vector3.Up, (float)random.NextDouble() * Mathf.Tau);
            root.AddChild(n);
            if (n.GetNodeOrNull<AnimationPlayer>("Model/Player") is { } p && p.HasAnimation("idle"))
            {
                p.Play("idle");
                p.Seek(random.NextDouble() * p.CurrentAnimationLength, true);
                // An animal out of every view keeps its last pose and costs no animation work (Godot animates and
                // skins every playing animal each frame otherwise); the box covers the largest animal (one cell).
                n.AddChild(new VisibleOnScreenEnabler3D
                {
                    Aabb = new Aabb(new Vector3(-4, -1, -4), new Vector3(8, 7, 8)),
                    EnableNodePath = new NodePath("../Model/Player"),
                });
            }
        }
        foreach (var t in templates.Values) t?.Free();
        return root;
    }

    Node3D? AnimalTemplate(AnimalGfx def)
    {
        try
        {
            if (def.Mesh is null || def.Model is null) return null;
            var meshFile = KexReader.Load(settings.Resolve(def.Mesh));
            var modelFile = KexReader.Load(settings.Resolve(def.Model));
            if (modelFile.Skeletons.Count != 1) return null;               // CAnimatedObject::Load S 0076b4a0
            var skel = modelFile.Skeletons[0];
            if (def.Scale is not { } scale) { Log.Add($"animals.xml: {def.Name} has no scale"); return null; }
            var model = KexScene.Build(meshFile, skel, install, Log, scale);
            var holder = new Node3D { Name = def.Name };
            holder.AddChild(model);
            var idle = def.Animations.FirstOrDefault(x => x.Name.StartsWith("Stand"));
            if (idle.File is not null)
            {
                var af = KexReader.Load(settings.Resolve(idle.File));
                // the animation whose name equals the skeleton's name, else the first (AddAnimation S 0076b230)
                var anim = af.Animations.FirstOrDefault(x => x.Name == skel.Name) ?? af.Animations.FirstOrDefault();
                if (anim is not null)
                {
                    var player = new AnimationPlayer { Name = "Player" };
                    model.AddChild(player);
                    var lib = new AnimationLibrary();
                    lib.AddAnimation("idle", KexScene.BuildAnimation(anim, skel, KexScene.SkeletonNode));
                    player.AddAnimationLibrary("", lib);
                }
            }
            return holder;
        }
        catch (Exception e) { Log.Add($"animal {def.Name}: {e.Message}"); return null; }
    }
}

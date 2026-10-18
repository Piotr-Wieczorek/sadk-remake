using Godot;
using Sadk.Formats.Map;
using Sadk.Formats.Properties;
using Sadk.Formats.Settings;

namespace Sadk.Viewer.Map;

/// <summary>
/// Builds the terrain like <c>CLandscape</c> (rendering.md §3.3): per 4 x 4 cell block, solid patches and blend
/// patches per pattern; a patch is one triangle of a cell quad, subdivided four times on the vertex grid.
/// Solid patches are opaque, blend patches are alpha-blended with the pattern's transition mask on top.
/// </summary>
public sealed class TerrainBuilder
{
    /// <summary>
    /// One terrain pattern record (TerrainPatternRecord): a map pattern id with its definition.
    /// </summary>
    public sealed class Record
    {
        public int MapPatternId, Rank = -1, Order;
        public TerrainPattern? Def, TextureDef;    // TextureDef: the aliased pattern for an alias
        public string? GfxName;
    }

    readonly MapGeometry g;
    readonly S2mMap m;
    readonly GameSettings settings;
    readonly GameInstall install;
    public readonly Dictionary<int, Record> Records = new();
    public readonly List<string> Log = new();

    public TerrainBuilder(MapGeometry geometry, GameSettings settings, PropertyScripts props, GameInstall install)
    {
        g = geometry; m = geometry.Map; this.settings = settings; this.install = install;
        // Records from every pattern property in ascending id, non-aliases by rank, then the aliases whose target has a
        // record (CTerrainPatternManager::Init S 006bb3a0, TerrainPatternRecords); Order is the record index.
        var pa = props.Kinds.TryGetValue("pa", out var k) ? k.Values.Select(r => (r.Id, r.GfxName)) : [];
        var built = TerrainPatternRecords.Build(pa, settings.Patterns);
        for (int i = 0; i < built.Count; i++)
        {
            var b = built[i];
            var def = settings.Patterns[b.PatternIndex];
            Records[b.MapPatternId] = new Record
            {
                MapPatternId = b.MapPatternId, Order = i, Def = def, Rank = def.Rank, GfxName = def.Name,
                TextureDef = b.BaseRecord >= 0 ? settings.Patterns[built[b.BaseRecord].PatternIndex] : def,
            };
        }
        foreach (var id in m.Patterns)
            if (!Records.ContainsKey(id))
            {
                var name = props.Get("pa", id)?.GfxName;
                Records[id] = new Record { MapPatternId = id, GfxName = name };
                Log.Add($"pattern {id:x8} ({name ?? "no gfx name"}) has no pattern record: not drawn");
            }
    }

    int Rank(int patternId) => Records[patternId].Rank;

    /// <summary>
    /// Whether the map uses an ice pattern (type 6), which mirrors the planar reflection picture.
    /// </summary>
    public bool HasIce => Records.Values.Any(r => r.Def?.Type == 6);
    /// <summary>
    /// How many of the last MirrorBlocks() hold ice (for the load report).
    /// </summary>
    public int IceBlocks;

    /// <summary>
    /// The world bounds of the terrain blocks that look at the reflection picture: those whose lowest vertex is at
    /// or below the water level (the water over them) and those holding an ice pattern (type 6). The original draws
    /// the reflection scene only while such a block is visible, and the sky alone otherwise (Scene::Render
    /// S 006836b0 with the counters +0x154 and +0x158 of the pattern manager, S 00688f40; it also counts swamp
    /// blocks, whose cube map does not use the mirror).
    /// </summary>
    public List<Aabb> MirrorBlocks()
    {
        IceBlocks = 0;
        var list = new List<Aabb>();
        for (int by = 0; by * 4 < m.Height; by++)
            for (int bx = 0; bx * 4 < m.Width; bx++)
            {
                int x0 = bx * 4, y0 = by * 4, x1 = Math.Min(x0 + 4, m.Width - 1), y1 = Math.Min(y0 + 4, m.Height - 1);
                int vx0 = 4 * x0 + 2 * (y0 & 1), vx1 = Math.Min(4 * x1 + 2 * (y1 & 1), m.VertexWidth - 1);
                int vy0 = 4 * y0, vy1 = Math.Min(4 * y1, m.VertexHeight - 1);
                int lo = int.MaxValue, hi = int.MinValue;
                for (int vy = vy0; vy <= vy1; vy++)
                    for (int vx = vx0; vx <= vx1; vx++) { int h = m.HeightAt(vx, vy); lo = Math.Min(lo, h); hi = Math.Max(hi, h); }
                bool ice = false;
                for (int y = y0; y <= y1 && !ice; y++)
                    for (int x = x0; x <= x1 && !ice; x++)
                        ice = Records.TryGetValue(m.Patterns[m.CellIndex(x, y)], out var r) && r.Def?.Type == 6;
                if (lo > g.SeaLevel && !ice) continue;
                if (ice) IceBlocks++;
                var a = g.Vertex(vx0, vy0); var b = g.Vertex(vx1, vy1);
                var min = new Vector3(Math.Min(a.X, b.X) - g.StepX, lo * g.HeightScale, Math.Min(a.Z, b.Z));
                var max = new Vector3(Math.Max(a.X, b.X) + g.StepX, Math.Max(hi * g.HeightScale, g.WaterY), Math.Max(a.Z, b.Z));
                list.Add(new Aabb(min, max - min));
            }
        return list;
    }

    // Accumulators per record
    sealed class Surface
    {
        public readonly List<Vector3> Pos = new(), Nrm = new();
        public readonly List<Color> Col = new();
        public readonly List<Vector2> Uv2 = new();
        public readonly List<float> Tan = new();
        public readonly List<int> Idx = new();
        public readonly Dictionary<int, int> Remap = new();   // vertex grid index → local index (solid surfaces)
    }

    Vector3[] normals = Array.Empty<Vector3>();
    Color[] tint = Array.Empty<Color>();

    public Node3D Build(WaterPreset preset)
    {
        ComputeNormals();
        ComputeTint(preset);
        // Surfaces per region of RegionBlocks x RegionBlocks terrain blocks and pattern, so that Godot can leave out
        // the regions outside the view, the shadow cascades and the reflection (the remake's own batching)
        var solids = new Dictionary<(int Region, int Pattern), Surface>();
        var blends = new Dictionary<(int Region, int Pattern), Surface>();
        int W = m.Width, H = m.Height;
        int regionsX = (W + 4 * RegionBlocks - 1) / (4 * RegionBlocks);
        for (int by = 0; by * 4 < H; by++)
            for (int bx = 0; bx * 4 < W; bx++)
            {
                int x0 = bx * 4, y0 = by * 4, x1 = Math.Min(x0 + 4, W - 1), y1 = Math.Min(y0 + 4, H - 1);
                int region = by / RegionBlocks * regionsX + bx / RegionBlocks;
                var pats = new SortedSet<int>();
                var distinct = new HashSet<int>();
                for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) distinct.Add(m.Patterns[m.CellIndex(x, y)]);
                var ordered = distinct.OrderBy(Rank).ToList();
                int blockLowest = Rank(ordered[0]);
                foreach (int p in ordered)
                {
                    int rp = Rank(p);
                    if (Records[p].Def is null) continue;
                    for (int y = y0; y < y1; y++)
                        for (int x = x0; x < x1; x++)
                            for (int t = 0; t < 2; t++)
                            {
                                var c = Triangle(x, y, t);
                                int n = 0, minRank = int.MaxValue;
                                foreach (var cc in c)
                                {
                                    int id = m.Patterns[m.CellIndex(cc.X, cc.Y)];
                                    if (id == p) n++;
                                    minRank = Math.Min(minRank, Rank(id));
                                }
                                if (n == 3 || (n is 1 or 2 && rp <= minRank))
                                    AddSolid(Get(solids, (region, p)), c);
                                if (rp != blockLowest && n is 1 or 2)
                                {
                                    int bi = -1;
                                    for (int k = 0; k < 3; k++)
                                    {
                                        bool has = m.Patterns[m.CellIndex(c[k].X, c[k].Y)] == p;
                                        if (n == 1 ? has : !has) bi = k;
                                    }
                                    AddBlend(Get(blends, (region, p)), c, c[bi], n == 1);
                                }
                            }
                }
            }

        var root = new Node3D { Name = "Terrain" };
        var materials = new Dictionary<int, (ShaderMaterial solid, ShaderMaterial blend)>();
        // one mesh per region; inside it the layers in rank order, as the original draws them per block
        foreach (var region in solids.Keys.Select(k => k.Region).Concat(blends.Keys.Select(k => k.Region)).Distinct().Order())
        {
            var mesh = new ArrayMesh();
            foreach (var (k, s) in solids.Where(k => k.Key.Region == region).OrderBy(k => Records[k.Key.Pattern].Order))
                AddSurface(mesh, s, MaterialFor(k.Pattern, materials).solid);
            if (mesh.GetSurfaceCount() > 0) root.AddChild(new MeshInstance3D { Name = $"Solid{region}", Mesh = mesh });
            var bmesh = new ArrayMesh();
            foreach (var (k, s) in blends.Where(k => k.Key.Region == region).OrderBy(k => Records[k.Key.Pattern].Order))
                AddSurface(bmesh, s, MaterialFor(k.Pattern, materials).blend);
            if (bmesh.GetSurfaceCount() > 0)
                root.AddChild(new MeshInstance3D { Name = $"Blend{region}", Mesh = bmesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
        return root;
    }

    /// <summary>
    /// The side of a batching region in terrain blocks (4 x 4 cells each).
    /// </summary>
    public static int RegionBlocks { get; set; } = 4;

    static Surface Get(Dictionary<(int, int), Surface> d, (int, int) key) { if (!d.TryGetValue(key, out var s)) d[key] = s = new Surface(); return s; }

    /// <summary>
    /// The three corner cells of triangle t of quad (x, y), by row parity (tables S 007fad68 / S 007fad80).
    /// </summary>
    static Cell[] Triangle(int x, int y, int t)
    {
        Cell c0 = new(x, y), c1 = new(x + 1, y), c2 = new(x, y + 1), c3 = new(x + 1, y + 1);
        if ((y & 1) == 0) return t == 0 ? new[] { c0, c1, c2 } : new[] { c2, c1, c3 };
        return t == 0 ? new[] { c0, c1, c3 } : new[] { c3, c2, c0 };
    }

    // A corner as (u, row) on the vertex grid, u = vx + 0.5 for odd rows (the true horizontal position).
    static (float u, int row) Corner(Cell c) => (4 * c.X + 2 * (c.Y & 1), 4 * c.Y);

    /// <summary>
    /// The 15 vertex-grid points of a triangle subdivided four times, with the 16 small triangles.
    /// </summary>
    static (int vx, int vy)[] Points(Cell[] c)
    {
        var a = Corner(c[0]); var b = Corner(c[1]); var d = Corner(c[2]);
        var pts = new (int, int)[15];
        int k = 0;
        for (int j = 0; j <= 4; j++)
            for (int i = 0; i <= 4 - j; i++)
            {
                float u = a.u + (b.u - a.u) * i / 4f + (d.u - a.u) * j / 4f;
                int row = a.row + (b.row - a.row) * i / 4 + (d.row - a.row) * j / 4;
                pts[k++] = ((int)MathF.Round(u - 0.5f * (row & 1)), row);
            }
        return pts;
    }

    static int P(int i, int j) => j * (11 - j) / 2 + i;    // index of point (i, j) in Points()

    static IEnumerable<(int, int, int)> SmallTriangles()
    {
        for (int j = 0; j < 4; j++)
            for (int i = 0; i < 4 - j; i++)
            {
                yield return (P(i, j), P(i + 1, j), P(i, j + 1));
                if (i + j < 3) yield return (P(i + 1, j), P(i + 1, j + 1), P(i, j + 1));
            }
    }
    static readonly (int, int, int)[] Small = SmallTriangles().ToArray();

    void AddSolid(Surface s, Cell[] c)
    {
        var pts = Points(c);
        var local = new int[15];
        for (int k = 0; k < 15; k++)
        {
            var (vx, vy) = pts[k];
            int gi = vy * m.VertexWidth + vx;
            if (!s.Remap.TryGetValue(gi, out int li)) { li = s.Pos.Count; s.Remap[gi] = li; AddVertex(s, vx, vy, null); }
            local[k] = li;
        }
        AddTriangles(s, local);
    }

    void AddBlend(Surface s, Cell[] c, Cell blendCorner, bool oneCorner)
    {
        var pts = Points(c);
        var (bvx, bvy) = S2mMap.CellVertex(blendCorner.X, blendCorner.Y);
        var b = (x: g.D3DX(bvx, bvy), z: g.D3DZ(bvy));
        int baseIdx = s.Pos.Count;
        var local = new int[15];
        float inv = 1f / (4 * g.StepX);                           // one over the cell width
        for (int k = 0; k < 15; k++)
        {
            var (vx, vy) = pts[k];
            // Transition mask coordinates (S 006bd940): two masks side by side, centred on the blend vertex.
            float u = ((g.D3DX(vx, vy) - b.x) * inv + 1) * 0.25f + (oneCorner ? 0.5f : 0f);
            float v = ((g.D3DZ(vy) - b.z) * inv + 1) * 0.5f;
            AddVertex(s, vx, vy, new Vector2(u, v));
            local[k] = baseIdx + k;
        }
        AddTriangles(s, local);
    }

    void AddVertex(Surface s, int vx, int vy, Vector2? uv2)
    {
        int gi = vy * m.VertexWidth + vx;
        s.Pos.Add(g.Vertex(vx, vy));
        var n = normals[gi];
        s.Nrm.Add(n);
        // Tangent (n x a) x n with the fixed axis a = unit X (S 006c0410).
        var t = n.Cross(Vector3.Right).Cross(n).Normalized();
        s.Tan.Add(t.X); s.Tan.Add(t.Y); s.Tan.Add(t.Z); s.Tan.Add(1);
        s.Col.Add(tint[gi]);
        if (uv2 is { } u) s.Uv2.Add(u);
    }

    void AddTriangles(Surface s, int[] local)
    {
        foreach (var (a, b, c) in Small)
        {
            int ia = local[a], ib = local[b], ic = local[c];
            // Godot's front faces are clockwise seen from the camera: from above the normal must point down.
            var n = (s.Pos[ib] - s.Pos[ia]).Cross(s.Pos[ic] - s.Pos[ia]);
            if (n.Y > 0) (ib, ic) = (ic, ib);
            s.Idx.Add(ia); s.Idx.Add(ib); s.Idx.Add(ic);
        }
    }

    static void AddSurface(ArrayMesh mesh, Surface s, Material mat)
    {
        if (s.Idx.Count == 0) return;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = s.Pos.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = s.Nrm.ToArray();
        arrays[(int)Mesh.ArrayType.Tangent] = s.Tan.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = s.Col.ToArray();
        if (s.Uv2.Count > 0) arrays[(int)Mesh.ArrayType.TexUV2] = s.Uv2.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = s.Idx.ToArray();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, mat);
    }

    // ── Per-vertex data ─────────────────────────────────────────────────────────────────────────────────────
    void ComputeNormals()
    {
        int vw = m.VertexWidth, vh = m.VertexHeight;
        normals = new Vector3[vw * vh];
        for (int vy = 0; vy < vh; vy++)
            for (int vx = 0; vx < vw; vx++)
            {
                var p = g.Vertex(vx, vy);
                var l = g.Vertex(Math.Max(vx - 1, 0), vy); var r = g.Vertex(Math.Min(vx + 1, vw - 1), vy);
                float zUp = vy > 0 ? g.HeightAt(p.X, -g.D3DZ(vy - 1)) : p.Y, zDn = vy < vh - 1 ? g.HeightAt(p.X, -g.D3DZ(vy + 1)) : p.Y;
                float dx = (r.Y - l.Y) / Math.Max(r.X - l.X, 1e-6f);
                float dzD3d = (zDn - zUp) / (2 * g.StepZ);          // along the original's +z
                normals[vy * vw + vx] = new Vector3(-dx, 1, dzD3d).Normalized();   // Godot z = -D3D z
            }
    }

    /// <summary>
    /// Under-water ground tint of pattern type 1 (TerrainDrawBatch::ComputeUnderwaterTint S 006bd770).
    /// </summary>
    void ComputeTint(WaterPreset preset)
    {
        var shallow = new Color(preset.ShallowColor[0], preset.ShallowColor[1], preset.ShallowColor[2]);
        var deep = new Color(preset.DeepColor[0], preset.DeepColor[1], preset.DeepColor[2]);
        tint = new Color[m.Heights.Length];
        for (int i = 0; i < tint.Length; i++)
        {
            float y = m.Heights[i] * g.HeightScale;
            float d = (y + 0.05f) / 7.0f;
            if (d >= 0) { tint[i] = new Color(1, 1, 1, 1); continue; }
            if (d <= -1) { tint[i] = new Color(0, 0, 0, 0); continue; }
            float t = Math.Clamp(-MathF.Sin(d * MathF.PI / 2), 0, 1);
            if (y > -10) t *= 0.97f;
            if (y < -0.1f) t = Math.Clamp(t, 0.07f, 1);
            var c = shallow.Lerp(deep, t);
            tint[i] = new Color(c.R, c.G, c.B, 1 - t);
        }
    }

    // ── Materials ───────────────────────────────────────────────────────────────────────────────────────────
    (ShaderMaterial solid, ShaderMaterial blend) MaterialFor(int p, Dictionary<int, (ShaderMaterial, ShaderMaterial)> cache)
    {
        if (cache.TryGetValue(p, out var mm)) return mm;
        var r = Records[p];
        var def = r.Def!; var tex = r.TextureDef ?? def;
        ShaderMaterial Make(Shader sh)
        {
            var mat = new ShaderMaterial { Shader = sh };
            mat.SetShaderParameter("diffuse_tex", Texture(tex.Texture));
            var nt = Texture(tex.Normal);
            mat.SetShaderParameter("normal_tex", nt);
            mat.SetShaderParameter("has_normal", nt is not null);
            mat.SetShaderParameter("tex_scale", new Vector2(def.TexScale[0], def.TexScale[1]));
            mat.SetShaderParameter("nrm_scale", new Vector2(def.NrmScale[0], def.NrmScale[1]));
            mat.SetShaderParameter("type", def.Type);
            mat.SetShaderParameter("spec", new Vector2(def.SpecularIntensity, def.SpecularPower));
            return mat;
        }
        if (def.Type == 2)
        {
            envCube ??= TextureLoader.LoadCubemap(settings.Resolve("[data]\\enviroment\\cube_0.dds"), Log);
        }
        var solid = Make(ShaderFiles.TerrainSolid);
        var blend = Make(ShaderFiles.TerrainBlend);
        if (def.Type == 2 && envCube is not null) { solid.SetShaderParameter("env_cube", envCube); blend.SetShaderParameter("env_cube", envCube); }
        var mask = def.Transition >= 0 && def.Transition < settings.Transitions.Count ? Texture(settings.Transitions[def.Transition]) : null;
        blend.SetShaderParameter("mask_tex", mask);
        blend.RenderPriority = Math.Clamp(r.Order - 64, -128, 127);  // blend layers in record order (§3.3 draw order)
        mm = (solid, blend);
        cache[p] = mm;
        return mm;
    }

    /// <summary>
    /// The environment cube map of the swamp patterns (<c>&lt;Enviroment&gt;&lt;Cubemap&gt;</c> in graphics.xml).
    /// </summary>
    static Cubemap? envCube;

    readonly Dictionary<string, Texture2D?> texCache = new(StringComparer.OrdinalIgnoreCase);
    public Texture2D? Texture(string? dataPath)
    {
        if (dataPath is null) return null;
        if (texCache.TryGetValue(dataPath, out var t)) return t;
        t = TextureLoader.Load(settings.Resolve(dataPath), Log);
        texCache[dataPath] = t;
        return t;
    }
}

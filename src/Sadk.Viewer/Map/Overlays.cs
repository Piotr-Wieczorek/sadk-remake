using Godot;
using Sadk.Formats.Map;
using Sadk.Formats.Properties;

namespace Sadk.Viewer.Map;

/// A toggleable view of map data drawn over the terrain.
public sealed class OverlayLayer
{
    public string Key = "", Title = "", Group = "";
    public Node3D Node = null!;
    public List<(Color Color, string Text)> Legend { get; } = new();
}

/// Builds the overlay layers of a map: grid bits (map-format.md §5.4), ground resources, deposits, animals,
/// spawns, ship routes and harbors, start and chest positions, ambient sound emitters, continents, patterns.
public sealed class Overlays
{
    readonly MapGeometry g;
    readonly S2mMap m;
    readonly PropertyScripts props;
    public static readonly List<ShaderMaterial> Materials = new();
    public readonly List<OverlayLayer> Layers = new();

    public Overlays(MapGeometry geometry, PropertyScripts props) { g = geometry; m = geometry.Map; this.props = props; }

    public static readonly (uint Bit, string Key, string Title, Color Color)[] GridBits =
    {
        (0x1, "blocked", "Blocked", new(0.9f, 0.1f, 0.1f)),
        (0x4, "water", "Water", new(0.1f, 0.4f, 1f)),
        (0x8, "shore", "Shore", new(0.2f, 0.9f, 1f)),
        (0x10, "mining", "Mining ground", new(0.6f, 0.6f, 0.6f)),
        (0x40, "cliff", "Cliff cut", new(1f, 0.5f, 0f)),
        (0x80, "depositbit", "Deposit cell", new(0.4f, 0.8f, 0.2f)),
        (0x200, "buildable", "Buildable", new(0.2f, 1f, 0.3f)),
        (0x400, "logicobject", "Logic object (spawn, blocking doodad)", new(1f, 0.2f, 0.8f)),
        (0x800, "dockbit", "Dock", new(1f, 1f, 0.2f)),
        (0x2000, "harborbit", "Harbor", new(1f, 0.6f, 0.1f)),
        (0x4000, "exitbit", "Harbor exit", new(0.9f, 0.3f, 1f)),
        (0x8000, "routebit", "Ship route", new(0.3f, 1f, 0.9f)),
        (0x20000, "shipground", "Ship ground", new(0.7f, 0.4f, 0.1f)),
    };

    public List<OverlayLayer> Build()
    {
        foreach (var (bit, key, title, color) in GridBits)
        {
            int n = 0;
            var l = Hex(key, title, "Grid bits", c => { bool on = (m.GridStates[m.CellIndex(c.X, c.Y)] & bit) != 0; if (on) n++; return on ? color : null; });
            l.Legend.Add((color, $"{title} (bit 0x{bit:x}): {n} cells"));
        }

        // Ground resources (Map Resources, §4.8): per cell a type and an amount; the type is a good id.
        var resTypes = m.GroundResources.Where(r => r.Type != -1).GroupBy(r => r.Type).OrderBy(k => k.Key).ToList();
        var resColor = resTypes.ToDictionary(k => k.Key, k => Hashed(k.Key.ToString()));
        var res = Hex("resources", "Ground resources", "Resources", c =>
        {
            var r = m.GroundResources[m.CellIndex(c.X, c.Y)];
            if (r.Type == -1) return null;
            var col = resColor[r.Type];
            col.A = 0.35f + 0.5f * Math.Clamp(r.Amount / 10f, 0, 1);
            return col;
        });
        foreach (var t in resTypes)
            res.Legend.Add((resColor[t.Key], $"{GoodName(t.Key)}: {t.Count()} cells, amounts {t.Min(x => x.Amount)}-{t.Max(x => x.Amount)}"));

        // Deposits by type
        var depByCell = new Dictionary<Cell, Deposit>();
        foreach (var d in m.Deposits) depByCell[d.Cell] = d;
        var depTypes = m.Deposits.GroupBy(d => d.PropertyId).OrderBy(k => Name("dp", k.Key)).ToList();
        var depColor = depTypes.ToDictionary(k => k.Key, k => Hashed(Name("dp", k.Key)));
        var dep = Hex("deposits", "Deposits (trees, stones, fields)", "Resources",
            c => depByCell.TryGetValue(c, out var d) ? depColor[d.PropertyId] : null);
        foreach (var t in depTypes) dep.Legend.Add((depColor[t.Key], $"{Name("dp", t.Key)} → {props.Get("dp", t.Key)?.GfxName}: {t.Count()}"));

        var blockingDoodads = m.Doodads[2].Select(d => d.NearestCell()).ToHashSet();
        Hex("doodads", "Blocking doodads", "Resources", c => blockingDoodads.Contains(c) ? new Color(1, 0.3f, 0.6f) : null)
            .Legend.Add((new Color(1, 0.3f, 0.6f), $"{m.Doodads[2].Count} blocking doodads (list 2)"));

        // Animals: the cell they stand on; separately a ring of their roam range around home.
        {
            var types = m.Animals.GroupBy(a => a.PropertyId).ToList();
            var col = types.ToDictionary(k => k.Key, k => Hashed(Name("an", k.Key)));
            var l = NewLayer("animals", "Animals", "Creatures");
            var cells = new Dictionary<Cell, Color>();
            foreach (var a in m.Animals) cells[a.CurrentCell.X >= 0 ? a.CurrentCell : a.Home] = col[a.PropertyId];
            l.Node.AddChild(HexMesh(c => cells.TryGetValue(c, out var cc) ? cc : null));
            foreach (var t in types) l.Legend.Add((col[t.Key], $"{Name("an", t.Key)}: {t.Count()}"));
            var r = NewLayer("ranges", "Animal roam ranges (around home)", "Creatures");
            var lines = new LineBuilder();
            foreach (var a in m.Animals)
            {
                int range = props.Get("an", a.PropertyId)?.Int("setRange") ?? -1;
                if (range > 0) lines.Ring(g, g.CellCenter(a.Home), range * 4 * g.StepX, col[a.PropertyId]);
            }
            r.Node.AddChild(lines.Build());
            foreach (var t in types) r.Legend.Add((col[t.Key], $"{Name("an", t.Key)}: range {props.Get("an", t.Key)?.Int("setRange")} cells"));
        }

        // Spawn points (Logic SpawnSystem, §4.16): animal spawns and resource spawns
        {
            var l = NewLayer("spawns", "Spawn points", "Creatures");
            var col = new Dictionary<Cell, Color>();
            foreach (var s in m.Spawns)
            {
                var p = props.Get("sp", s.PropertyId);
                var c = Hashed(Name("sp", s.PropertyId));
                col[s.Cell] = c;
                l.Node.AddChild(Label(g.CellCenter(s.Cell), Name("sp", s.PropertyId), c));
            }
            l.Node.AddChild(HexMesh(c => col.TryGetValue(c, out var cc) ? cc : null));
            foreach (var t in m.Spawns.GroupBy(s => s.PropertyId))
                l.Legend.Add((Hashed(Name("sp", t.Key)), $"{Name("sp", t.Key)} ({props.Get("sp", t.Key)?.Raw("setType")}): {t.Count()}"));
        }

        // Ship routes: a ribbon along each stored path (routes are stored, never computed: §6.1)
        {
            var l = NewLayer("routes", "Ship routes", "Navy");
            var lines = new LineBuilder();
            int i = 0;
            foreach (var r in m.Routes)
            {
                var c = Hashed("route" + i++);
                c.A = 1;
                lines.Ribbon(r.Path.Select(p => Lift(g.CellCenter(p), 0.35f)).ToList(), 2.5f, c);
                l.Legend.Add((c, $"route {r.Id}: {r.Path.Count} cells, harbors {r.HarborA} ↔ {r.HarborB}"));
            }
            l.Node.AddChild(lines.Build());
        }
        {
            var l = NewLayer("harbors", "Harbors, exits and docks", "Navy");
            var cells = new Dictionary<Cell, Color>();
            Color hc = new(1, 0.6f, 0.1f), ec = new(0.9f, 0.3f, 1f), dc = new(1, 1, 0.2f);
            foreach (var h in m.Harbors)
            {
                cells[h.Cell] = hc;
                foreach (var e in h.Exits) { cells[e.Cell] = ec; foreach (var d in e.Docks) cells[d.Cell] = dc; }
                l.Node.AddChild(Label(g.CellCenter(h.Cell), props.Get("hp", unchecked((int)h.PropertyId))?.Name ?? $"{h.PropertyId:x8}", hc));
            }
            l.Node.AddChild(HexMesh(c => cells.TryGetValue(c, out var cc) ? cc : null));
            l.Legend.Add((hc, $"{m.Harbors.Count} harbors (label: facing)"));
            l.Legend.Add((ec, $"{m.Harbors.Sum(h => h.Exits.Count)} exits"));
            l.Legend.Add((dc, $"{m.Harbors.Sum(h => h.Exits.Sum(e => e.Docks.Count))} docks"));
        }

        // MapInfo positions
        {
            var l = NewLayer("starts", "Start positions", "Players");
            var cells = new Dictionary<Cell, Color>();
            for (int i = 0; i < m.Info.StartPositions.Count; i++)
            {
                var c = Hashed("player" + i);
                cells[m.Info.StartPositions[i]] = c;
                l.Node.AddChild(Label(g.CellCenter(m.Info.StartPositions[i]), $"Start {i + 1}", c, 44));
                l.Legend.Add((c, $"start {i + 1} at {m.Info.StartPositions[i]}"));
            }
            l.Node.AddChild(HexMesh(c => cells.TryGetValue(c, out var cc) ? cc : null, 3));
        }
        {
            var chests = m.Info.ChestPositions.ToHashSet();
            var c = new Color(1, 0.85f, 0.2f);
            Hex("chests", "Chest positions", "Players", x => chests.Contains(x) ? c : null)
                .Legend.Add((c, $"{chests.Count} chest candidate cells (filled at match start)"));
        }

        // Ambient sound emitters (Logic Ambients, §4.14)
        {
            var l = NewLayer("ambients", "Ambient sounds", "Other");
            var cells = new Dictionary<Cell, Color>();
            foreach (var a in m.Ambients)
            {
                var c = Hashed(Name("sn", a.Type));
                cells[a.Cell] = c;
                l.Node.AddChild(Label(g.CellCenter(a.Cell), Name("sn", a.Type), c));
            }
            l.Node.AddChild(HexMesh(c => cells.TryGetValue(c, out var cc) ? cc : null));
            l.Legend.Add((new Color(1, 1, 1), $"{m.Ambients.Count} emitters (label: sounds.lua name)"));
        }

        {
            var info = m.Continents.ToDictionary(c => c.Id);
            var l = Hex("continents", "Continents", "Other", c =>
            {
                int id = m.Continent[m.CellIndex(c.X, c.Y)];
                if (id < 0) return null;
                var col = Hashed("continent" + id);
                if (info.TryGetValue(id, out var ci) && ci.IsWater) col = new Color(0.1f, 0.2f + 0.1f * (id % 5), 0.8f);
                col.A = 0.5f;
                return col;
            });
            l.Legend.Add((new Color(1, 1, 1), $"{m.Continents.Count(c => !c.IsWater)} land masses, {m.Continents.Count(c => c.IsWater)} water bodies, "
                + $"{m.Continent.Count(c => c < 0)} cells in none"));
        }

        {
            var ids = m.Patterns.Distinct().OrderBy(id => props.Get("pa", id)?.GfxName).ToList();
            var col = ids.ToDictionary(id => id, id => Hashed(props.Get("pa", id)?.GfxName ?? id.ToString()));
            var l = Hex("patterns", "Terrain patterns", "Other", c => { var x = col[m.Patterns[m.CellIndex(c.X, c.Y)]]; x.A = 0.55f; return x; });
            foreach (var id in ids)
                l.Legend.Add((col[id], $"{props.Get("pa", id)?.GfxName ?? $"{id:x8}"} ({props.Get("pa", id)?.Name}): {m.Patterns.Count(p => p == id)}"));
        }
        return Layers;
    }

    string Name(string kind, int id) => props.Get(kind, id)?.Name ?? $"{unchecked((uint)id):x8}";
    string GoodName(int id) => props.Get("gp", id)?.Name ?? props.Get("dp", id)?.Name ?? $"{unchecked((uint)id):x8}";
    static Vector3 Lift(Vector3 p, float dy) => new(p.X, p.Y + dy, p.Z);

    OverlayLayer NewLayer(string key, string title, string group)
    {
        var l = new OverlayLayer { Key = key, Title = title, Group = group, Node = new Node3D { Name = key, Visible = false } };
        Layers.Add(l);
        return l;
    }

    OverlayLayer Hex(string key, string title, string group, Func<Cell, Color?> colorOf)
    {
        var l = NewLayer(key, title, group);
        l.Node.AddChild(HexMesh(colorOf));
        return l;
    }

    /// One flat hexagon per coloured cell, following the terrain (or the water surface) slightly above it.
    MeshInstance3D HexMesh(Func<Cell, Color?> colorOf, float scale = 1f)
    {
        var pos = new List<Vector3>(); var col = new List<Color>(); var idx = new List<int>();
        float r = 0.93f * scale * 4 * g.StepX / MathF.Sqrt(3);         // pointy-top hexagon one cell wide
        var corners = Enumerable.Range(0, 6).Select(k => { float a = Mathf.DegToRad(30 + 60 * k); return new Vector2(MathF.Cos(a), MathF.Sin(a)) * r; }).ToArray();
        for (int y = 0; y < m.Height; y++)
            for (int x = 0; x < m.Width; x++)
            {
                if (colorOf(new Cell(x, y)) is not { } c) continue;
                var ctr = g.CellCenter(new Cell(x, y));
                int b = pos.Count;
                Vector3 At(Vector2 o) { float px = ctr.X + o.X, pz = ctr.Z + o.Y; return new(px, MathF.Max(g.HeightAt(px, pz), g.WaterY) + 0.12f, pz); }
                pos.Add(At(Vector2.Zero));                                       // b: centre
                for (int k = 0; k < 6; k++) pos.Add(At(corners[k]));             // b+1..6: corners
                for (int k = 0; k < 6; k++) pos.Add(At(corners[k] * 0.5f));      // b+7..12: half-way to the corners
                for (int k = 0; k < 6; k++) pos.Add(At((corners[k] + corners[(k + 1) % 6]) * 0.5f));   // b+13..18: edge middles
                for (int k = 0; k < 19; k++) col.Add(c);
                for (int k = 0; k < 6; k++)
                {
                    int k1 = (k + 1) % 6, K = b + 1 + k, K1 = b + 1 + k1, M = b + 7 + k, M1 = b + 7 + k1, E = b + 13 + k;
                    idx.AddRange(new[] { b, M, M1, M, K, E, M, E, M1, M1, E, K1 });
                }
            }
        return MakeMesh(pos, col, idx, Godot.Mesh.PrimitiveType.Triangles);
    }

    static MeshInstance3D MakeMesh(List<Vector3> pos, List<Color> col, List<int>? idx, Mesh.PrimitiveType type)
    {
        var mesh = new ArrayMesh();
        if (pos.Count > 0)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Godot.Mesh.ArrayType.Max);
            arrays[(int)Godot.Mesh.ArrayType.Vertex] = pos.ToArray();
            arrays[(int)Godot.Mesh.ArrayType.Color] = col.ToArray();
            if (idx is not null) arrays[(int)Godot.Mesh.ArrayType.Index] = idx.ToArray();
            mesh.AddSurfaceFromArrays(type, arrays);
            mesh.SurfaceSetMaterial(0, OverlayMaterial());
        }
        return new MeshInstance3D { Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    static string OverlayCode(bool onTop) => $$"""
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled{{(onTop ? ", depth_test_disabled" : "")}};
void fragment() { ALBEDO = COLOR.rgb; ALPHA = COLOR.a * 0.75; }
""";
    public static readonly Shader OverlayShader = new() { Code = OverlayCode(false) };
    public static readonly Shader OverlayShaderOnTop = new() { Code = OverlayCode(true) };

    /// Draw every overlay through the terrain (or hidden by it again).
    public static void SetOnTop(bool onTop) { foreach (var mat in Materials) mat.Shader = onTop ? OverlayShaderOnTop : OverlayShader; }
    static ShaderMaterial OverlayMaterial()
    {
        var mat = new ShaderMaterial { Shader = OverlayShader, RenderPriority = 100 };
        Materials.Add(mat);
        return mat;
    }

    /// A label of constant screen size above a point.
    Label3D Label(Vector3 at, string text, Color color, int size = 32) => new()
    {
        Text = text, Position = Lift(at, 1.5f), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true,
        FixedSize = true, FontSize = size, PixelSize = 0.00035f, Modulate = new Color(color.Lightened(0.4f), 1),
        OutlineSize = 10, OutlineModulate = new Color(0, 0, 0), RenderPriority = 120,
    };

    /// A colour from a name, stable between runs.
    public static Color Hashed(string key)
    {
        uint h = Sadk.Formats.Container.Crc32.Compute(System.Text.Encoding.UTF8.GetBytes(key));
        return Color.FromHsv((h % 360) / 360f, 0.55f + (h >> 9) % 40 / 100f, 0.85f + (h >> 17) % 15 / 100f, 0.6f);
    }

    sealed class LineBuilder
    {
        readonly List<Vector3> pos = new(); readonly List<Color> col = new(); readonly List<int> idx = new();

        public void Ring(MapGeometry g, Vector3 centre, float radius, Color c)
        {
            int b = pos.Count, n = 48;
            for (int k = 0; k < n; k++)
            {
                float a = Mathf.Tau * k / n, x = centre.X + radius * MathF.Cos(a), z = centre.Z + radius * MathF.Sin(a);
                var p = new Vector3(x, MathF.Max(g.HeightAt(x, z), g.WaterY) + 0.2f, z);
                var o = new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * 0.25f;
                pos.Add(p - o); pos.Add(p + o); col.Add(c); col.Add(c);
            }
            for (int k = 0; k < n; k++)
            {
                int a0 = b + 2 * k, a1 = b + 2 * ((k + 1) % n);
                idx.AddRange(new[] { a0, a0 + 1, a1, a1, a0 + 1, a1 + 1 });
            }
        }

        public void Ribbon(List<Vector3> pts, float width, Color c)
        {
            if (pts.Count < 2) return;
            int b = pos.Count;
            for (int i = 0; i < pts.Count; i++)
            {
                var d = (pts[Math.Min(i + 1, pts.Count - 1)] - pts[Math.Max(i - 1, 0)]); d.Y = 0;
                var side = new Vector3(-d.Z, 0, d.X).Normalized() * (width / 2);
                pos.Add(pts[i] - side); pos.Add(pts[i] + side); col.Add(c); col.Add(c);
            }
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                int a0 = b + 2 * i, a1 = a0 + 2;
                idx.AddRange(new[] { a0, a0 + 1, a1, a1, a0 + 1, a1 + 1 });
            }
        }

        public MeshInstance3D Build() => MakeMesh(pos, col, idx, Godot.Mesh.PrimitiveType.Triangles);
    }
}

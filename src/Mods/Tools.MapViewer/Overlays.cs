using Core.Game.Rendering;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Text;
using Sadk.Formats.Map;
using Sadk.Presentation.Rendering;

namespace Tools.MapViewer;

/// <summary>
/// A view of map data drawn over the terrain, switched on and off by the viewer. Its node and legend are made the first
/// time it is shown (<see cref="Overlays.Show"/>), so a map opens without paying for the layers nobody looks at.
/// </summary>
public sealed class OverlayLayer
{
    /// <summary>
    /// The layer's name in the <c>overlay</c> parameter and in its text key <c>!tools.mapviewer.layer.&lt;key&gt;</c>.
    /// </summary>
    public required string Key { get; init; }

    /// <summary>
    /// The group the layer is listed under (text key <c>!tools.mapviewer.group.&lt;group&gt;</c>).
    /// </summary>
    public required string Group { get; init; }

    /// <summary>
    /// The layer's meshes and labels once built, null before.
    /// </summary>
    public Node3D? Node { get; internal set; }

    /// <summary>
    /// The legend lines (a colour and a text) once built.
    /// </summary>
    public List<(Color Color, string Text)> Legend { get; } = new();

    internal Action<OverlayLayer> Build { get; init; } = null!;
}

/// <summary>
/// The overlay layers of a map: the grid bits (map-format.md §5.4), ground resources, deposits, blocking doodads, animals
/// and their roam ranges, spawn points, ship routes, harbours with their exits and docks, start and chest positions,
/// ambient sound emitters, continents and terrain patterns. Each layer is baked once into static meshes (one hexagon per
/// coloured cell, following the terrain or the water surface) and a few billboard labels; nothing is recomputed per frame.
/// Names come from the registry (the property scripts of the installation), by original id.
/// </summary>
public sealed class Overlays
{
    readonly MapGeometry g;
    readonly S2mMap m;
    readonly Registry registry;
    readonly Node3D parent;
    readonly Shader normal, onTop;
    readonly List<ShaderMaterial> materials = new();
    bool drawnOnTop;

    /// <summary>
    /// The layers in their listing order (by group).
    /// </summary>
    public IReadOnlyList<OverlayLayer> Layers { get; }

    /// <summary>
    /// The grid bits a cell of <c>S2mMap.GridStates</c> carries (map-format.md §5.4), each a layer named by its key.
    /// </summary>
    public static readonly (uint Bit, string Key, Color Color)[] GridBits =
    {
        (0x1, "blocked", new(0.9f, 0.1f, 0.1f)),
        (0x4, "water", new(0.1f, 0.4f, 1f)),
        (0x8, "shore", new(0.2f, 0.9f, 1f)),
        (0x10, "mining", new(0.6f, 0.6f, 0.6f)),
        (0x40, "cliff", new(1f, 0.5f, 0f)),
        (0x80, "depositbit", new(0.4f, 0.8f, 0.2f)),
        (0x200, "buildable", new(0.2f, 1f, 0.3f)),
        (0x400, "logicobject", new(1f, 0.2f, 0.8f)),
        (0x800, "dockbit", new(1f, 1f, 0.2f)),
        (0x2000, "harborbit", new(1f, 0.6f, 0.1f)),
        (0x4000, "exitbit", new(0.9f, 0.3f, 1f)),
        (0x8000, "routebit", new(0.3f, 1f, 0.9f)),
        (0x20000, "shipground", new(0.7f, 0.4f, 0.1f)),
    };

    /// <summary>
    /// The layers of <paramref name="map"/>, none built yet; their nodes go under <paramref name="parent"/>.
    /// </summary>
    public Overlays(MapData map, Node3D parent, Shader normal, Shader onTop)
    {
        g = map.Geometry;
        m = map.Map;
        registry = map.Registry;
        this.parent = parent;
        this.normal = normal;
        this.onTop = onTop;
        var layers = new List<OverlayLayer>();
        void Add(string key, string group, Action<OverlayLayer> build) => layers.Add(new OverlayLayer { Key = key, Group = group, Build = build });
        foreach (var (bit, key, color) in GridBits)
            Add(key, "grid", l => GridBit(l, bit, key, color));
        Add("resources", "resources", Resources);
        Add("deposits", "resources", Deposits);
        Add("doodads", "resources", BlockingDoodads);
        Add("animals", "creatures", Animals);
        Add("ranges", "creatures", Ranges);
        Add("spawns", "creatures", Spawns);
        Add("routes", "navy", Routes);
        Add("harbors", "navy", Harbours);
        Add("starts", "players", Starts);
        Add("chests", "players", Chests);
        Add("ambients", "other", Ambients);
        Add("continents", "other", Continents);
        Add("patterns", "other", Patterns);
        Layers = layers;
    }

    /// <summary>
    /// Shows or hides a layer, building it the first time it is shown.
    /// </summary>
    public void Show(OverlayLayer layer, bool shown)
    {
        if (layer.Node is null)
        {
            if (!shown) return;
            layer.Node = new Node3D { Name = layer.Key };
            layer.Build(layer);
            parent.AddChild(layer.Node);
        }
        layer.Node.Visible = shown;
    }

    /// <summary>
    /// Draws every layer through the terrain (visible behind hills), or hidden by it again.
    /// </summary>
    public bool OnTop
    {
        get => drawnOnTop;
        set
        {
            drawnOnTop = value;
            foreach (var mat in materials) mat.Shader = value ? onTop : normal;
        }
    }

    // ── the layers ───────────────────────────────────────────────────────────────────────────────────────────────

    void GridBit(OverlayLayer l, uint bit, string key, Color color)
    {
        int n = 0;
        l.Node!.AddChild(HexMesh(c => { bool on = (m.GridStates[m.CellIndex(c.X, c.Y)] & bit) != 0; if (on) n++; return on ? color : null; }));
        l.Legend.Add((color, T("!tools.mapviewer.legend.bit", Locale.Fetch($"!tools.mapviewer.layer.{key}"), bit.ToString("x"), n)));
    }

    // ground resources (map-format.md §4.8): per cell a type (a good's id) and an amount
    void Resources(OverlayLayer l)
    {
        var types = m.GroundResources.Where(r => r.Type != -1).GroupBy(r => r.Type).OrderBy(k => k.Key).ToList();
        var colour = types.ToDictionary(k => k.Key, k => Hashed(k.Key.ToString()));
        l.Node!.AddChild(HexMesh(c =>
        {
            var r = m.GroundResources[m.CellIndex(c.X, c.Y)];
            if (r.Type == -1) return null;
            var col = colour[r.Type];
            col.A = 0.35f + 0.5f * Math.Clamp(r.Amount / 10f, 0, 1);
            return col;
        }));
        foreach (var t in types)
            l.Legend.Add((colour[t.Key], T("!tools.mapviewer.legend.resource", GoodName(t.Key), t.Count(), t.Min(x => x.Amount), t.Max(x => x.Amount))));
    }

    void Deposits(OverlayLayer l)
    {
        var byCell = new Dictionary<Cell, Deposit>();
        foreach (var d in m.Deposits) byCell[d.Cell] = d;
        var types = m.Deposits.GroupBy(d => d.PropertyId).OrderBy(k => Name(BaseKinds.Deposit, k.Key)).ToList();
        var colour = types.ToDictionary(k => k.Key, k => Hashed(Name(BaseKinds.Deposit, k.Key)));
        l.Node!.AddChild(HexMesh(c => byCell.TryGetValue(c, out var d) ? colour[d.PropertyId] : null));
        foreach (var t in types)
            l.Legend.Add((colour[t.Key], T("!tools.mapviewer.legend.deposit", Name(BaseKinds.Deposit, t.Key),
                Def<DepositDef>(BaseKinds.Deposit, t.Key)?.GfxName, t.Count())));
    }

    void BlockingDoodads(OverlayLayer l)
    {
        var cells = m.Doodads[2].Select(d => CellInspector.DoodadCell(m, d)).ToHashSet();
        var c = new Color(1, 0.3f, 0.6f);
        l.Node!.AddChild(HexMesh(x => cells.Contains(x) ? c : null));
        l.Legend.Add((c, T("!tools.mapviewer.legend.doodads", m.Doodads[2].Count)));
    }

    Dictionary<int, Color> AnimalColours() =>
        m.Animals.Select(a => a.PropertyId).Distinct().ToDictionary(id => id, id => Hashed(Name(BaseKinds.Animal, id)));

    // the cell each animal stands on (its home when it stands nowhere)
    void Animals(OverlayLayer l)
    {
        var colour = AnimalColours();
        var cells = new Dictionary<Cell, Color>();
        foreach (var a in m.Animals) cells[a.CurrentCell.X >= 0 ? a.CurrentCell : a.Home] = colour[a.PropertyId];
        l.Node!.AddChild(HexMesh(c => cells.TryGetValue(c, out var cc) ? cc : null));
        foreach (var t in m.Animals.GroupBy(a => a.PropertyId))
            l.Legend.Add((colour[t.Key], T("!tools.mapviewer.legend.count", Name(BaseKinds.Animal, t.Key), t.Count())));
    }

    // a ring of each animal's roam range (an_setRange, in cells) around its home
    void Ranges(OverlayLayer l)
    {
        var colour = AnimalColours();
        var lines = new LineBuilder(this);
        foreach (var a in m.Animals)
        {
            int range = Def<AnimalDef>(BaseKinds.Animal, a.PropertyId)?.Range ?? -1;
            if (range > 0) lines.Ring(g.CellCenter(a.Home), range * 4 * g.StepX, colour[a.PropertyId]);
        }
        l.Node!.AddChild(lines.Build());
        foreach (var id in colour.Keys)
            l.Legend.Add((colour[id], T("!tools.mapviewer.legend.range", Name(BaseKinds.Animal, id), Def<AnimalDef>(BaseKinds.Animal, id)?.Range)));
    }

    // spawn points (map-format.md §4.16): animal and resource spawns
    void Spawns(OverlayLayer l)
    {
        var cells = new Dictionary<Cell, Color>();
        foreach (var s in m.Spawns)
        {
            var c = Hashed(Name(BaseKinds.SpawnPointType, s.PropertyId));
            cells[s.Cell] = c;
            l.Node!.AddChild(Label(g.CellCenter(s.Cell), Name(BaseKinds.SpawnPointType, s.PropertyId), c));
        }
        l.Node!.AddChild(HexMesh(c => cells.TryGetValue(c, out var cc) ? cc : null));
        foreach (var t in m.Spawns.GroupBy(s => s.PropertyId))
            l.Legend.Add((Hashed(Name(BaseKinds.SpawnPointType, t.Key)), T("!tools.mapviewer.legend.spawn", Name(BaseKinds.SpawnPointType, t.Key),
                Def<SpawnPointTypeDef>(BaseKinds.SpawnPointType, t.Key)?.Type, t.Count())));
    }

    // a ribbon along each stored route (routes are stored, never computed: map-format.md §6.1)
    void Routes(OverlayLayer l)
    {
        var lines = new LineBuilder(this);
        int i = 0;
        foreach (var r in m.Routes)
        {
            var c = Hashed("route" + i++);
            c.A = 1;
            lines.Ribbon(r.Path.Select(p => Lift(g.CellCenter(p), 0.35f)).ToList(), 2.5f, c);
            l.Legend.Add((c, T("!tools.mapviewer.legend.route", r.Id, r.Path.Count, r.HarborA, r.HarborB)));
        }
        l.Node!.AddChild(lines.Build());
    }

    void Harbours(OverlayLayer l)
    {
        var cells = new Dictionary<Cell, Color>();
        Color hc = new(1, 0.6f, 0.1f), ec = new(0.9f, 0.3f, 1f), dc = new(1, 1, 0.2f);
        foreach (var h in m.Harbors)
        {
            cells[h.Cell] = hc;
            foreach (var e in h.Exits) { cells[e.Cell] = ec; foreach (var d in e.Docks) cells[d.Cell] = dc; }
            l.Node!.AddChild(Label(g.CellCenter(h.Cell), Name(BaseKinds.Harbour, unchecked((int)h.PropertyId)), hc));
        }
        l.Node!.AddChild(HexMesh(c => cells.TryGetValue(c, out var cc) ? cc : null));
        l.Legend.Add((hc, T("!tools.mapviewer.legend.harbours", m.Harbors.Count)));
        l.Legend.Add((ec, T("!tools.mapviewer.legend.exits", m.Harbors.Sum(h => h.Exits.Count))));
        l.Legend.Add((dc, T("!tools.mapviewer.legend.docks", m.Harbors.Sum(h => h.Exits.Sum(e => e.Docks.Count)))));
    }

    void Starts(OverlayLayer l)
    {
        var cells = new Dictionary<Cell, Color>();
        for (int i = 0; i < m.Info.StartPositions.Count; i++)
        {
            var c = Hashed("player" + i);
            var at = m.Info.StartPositions[i];
            cells[at] = c;
            l.Node!.AddChild(Label(g.CellCenter(at), T("!tools.mapviewer.label.start", i + 1), c, 44));
            l.Legend.Add((c, T("!tools.mapviewer.legend.start", i + 1, at)));
        }
        l.Node!.AddChild(HexMesh(c => cells.TryGetValue(c, out var cc) ? cc : null, 3));
    }

    void Chests(OverlayLayer l)
    {
        var chests = m.Info.ChestPositions.ToHashSet();
        var c = new Color(1, 0.85f, 0.2f);
        l.Node!.AddChild(HexMesh(x => chests.Contains(x) ? c : null));
        l.Legend.Add((c, T("!tools.mapviewer.legend.chests", chests.Count)));
    }

    // ambient sound emitters (map-format.md §4.14)
    void Ambients(OverlayLayer l)
    {
        var cells = new Dictionary<Cell, Color>();
        foreach (var a in m.Ambients)
        {
            var c = Hashed(Name(BaseKinds.Sound, a.Type));
            cells[a.Cell] = c;
            l.Node!.AddChild(Label(g.CellCenter(a.Cell), Name(BaseKinds.Sound, a.Type), c));
        }
        l.Node!.AddChild(HexMesh(c => cells.TryGetValue(c, out var cc) ? cc : null));
        l.Legend.Add((new Color(1, 1, 1), T("!tools.mapviewer.legend.ambients", m.Ambients.Count)));
    }

    void Continents(OverlayLayer l)
    {
        var info = m.Continents.ToDictionary(c => c.Id);
        l.Node!.AddChild(HexMesh(c =>
        {
            int id = m.Continent[m.CellIndex(c.X, c.Y)];
            if (id < 0) return null;
            var col = Hashed("continent" + id);
            if (info.TryGetValue(id, out var ci) && ci.IsWater) col = new Color(0.1f, 0.2f + 0.1f * (id % 5), 0.8f);
            col.A = 0.5f;
            return col;
        }));
        l.Legend.Add((new Color(1, 1, 1), T("!tools.mapviewer.legend.continents", m.Continents.Count(c => !c.IsWater),
            m.Continents.Count(c => c.IsWater), m.Continent.Count(c => c < 0))));
    }

    void Patterns(OverlayLayer l)
    {
        string Gfx(int id) => Def<PatternDef>(BaseKinds.Pattern, id)?.GfxName ?? $"{unchecked((uint)id):x8}";
        var ids = m.Patterns.Distinct().OrderBy(Gfx).ToList();
        var colour = ids.ToDictionary(id => id, id => Hashed(Gfx(id)));
        l.Node!.AddChild(HexMesh(c => { var x = colour[m.Patterns[m.CellIndex(c.X, c.Y)]]; x.A = 0.55f; return x; }));
        foreach (var id in ids)
            l.Legend.Add((colour[id], T("!tools.mapviewer.legend.pattern", Gfx(id), Name(BaseKinds.Pattern, id), m.Patterns.Count(p => p == id))));
    }

    // ── names ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The definition of a kind with an original id, null when the registry has none.
    /// </summary>
    internal T? Def<T>(string kind, int id) where T : class =>
        registry.TryGetById(kind, id, out var e) ? e.Definition as T : null;

    /// <summary>
    /// The property script's name (<c>xx_setName</c>) of a kind's original id; the id in hex when the registry has none.
    /// </summary>
    internal string Name(string kind, int id)
    {
        if (!registry.TryGetById(kind, id, out var e)) return $"{unchecked((uint)id):x8}";
        return e.Definition switch
        {
            DepositDef d => d.Name,
            PatternDef d => d.Name,
            DoodadDef d => d.Name,
            AnimalDef d => d.Name,
            SpawnPointTypeDef d => d.Name,
            GoodDef d => d.Name,
            HarbourDef d => d.Name,
            SoundDef d => d.Name,
            _ => e.Key,
        };
    }

    /// <summary>
    /// A ground resource's name: its type is a good's id (a deposit's in some maps).
    /// </summary>
    internal string GoodName(int id) =>
        registry.TryGetById(BaseKinds.Good, id, out _) ? Name(BaseKinds.Good, id) : Name(BaseKinds.Deposit, id);

    /// <summary>
    /// A text of the mod's tables with its <c>{0}</c>.. filled in.
    /// </summary>
    internal static string T(string key, params object?[] args) => string.Format(Locale.Fetch(key), args);

    // ── meshes ───────────────────────────────────────────────────────────────────────────────────────────────────

    static Vector3 Lift(Vector3 p, float dy) => new(p.X, p.Y + dy, p.Z);

    float Ground(float x, float z) => MathF.Max(g.HeightAt(x, z), g.WaterY);

    /// <summary>
    /// One flat hexagon per coloured cell, following the terrain (or the water surface) slightly above it: 19 vertices a
    /// cell (centre, corners, half-way points, edge middles), so it drapes over the cell's four height steps.
    /// </summary>
    internal MeshInstance3D HexMesh(Func<Cell, Color?> colorOf, float scale = 1f) => HexMesh(Coloured(colorOf), scale);

    IEnumerable<(Cell, Color)> Coloured(Func<Cell, Color?> colorOf)
    {
        for (int y = 0; y < m.Height; y++)
            for (int x = 0; x < m.Width; x++)
                if (colorOf(new Cell(x, y)) is { } c) yield return (new Cell(x, y), c);
    }

    /// <summary>
    /// The hexagons of the given cells only.
    /// </summary>
    internal MeshInstance3D HexMesh(IEnumerable<(Cell Cell, Color Color)> cells, float scale = 1f)
    {
        var pos = new List<Vector3>(); var col = new List<Color>(); var idx = new List<int>();
        float r = 0.93f * scale * 4 * g.StepX / MathF.Sqrt(3);         // pointy-top hexagon one cell wide
        var corners = Enumerable.Range(0, 6).Select(k => { float a = Mathf.DegToRad(30 + 60 * k); return new Vector2(MathF.Cos(a), MathF.Sin(a)) * r; }).ToArray();
        foreach (var (cell, c) in cells)
        {
            var ctr = g.CellCenter(cell);
            int b = pos.Count;
            Vector3 At(Vector2 o) { float px = ctr.X + o.X, pz = ctr.Z + o.Y; return new(px, Ground(px, pz) + 0.12f, pz); }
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
        return MakeMesh(pos, col, idx);
    }

    MeshInstance3D MakeMesh(List<Vector3> pos, List<Color> col, List<int> idx)
    {
        var mesh = new ArrayMesh();
        if (pos.Count > 0)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = pos.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = col.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
            MeshSurfaces.Add(mesh, Mesh.PrimitiveType.Triangles, arrays);
            var mat = new ShaderMaterial { Shader = drawnOnTop ? onTop : normal, RenderPriority = 100 };
            materials.Add(mat);
            mesh.SurfaceSetMaterial(0, mat);
        }
        return new MeshInstance3D { Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    /// <summary>
    /// A label of constant screen size above a point, drawn through the terrain.
    /// </summary>
    static Label3D Label(Vector3 at, string text, Color color, int size = 32) => new()
    {
        Text = text, Position = Lift(at, 1.5f), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true,
        FixedSize = true, FontSize = size, PixelSize = 0.00035f, Modulate = new Color(color.Lightened(0.4f), 1),
        OutlineSize = 10, OutlineModulate = new Color(0, 0, 0), RenderPriority = 120,
        AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
    };

    /// <summary>
    /// A colour from a name, the same in every run.
    /// </summary>
    public static Color Hashed(string key)
    {
        uint h = Sadk.Formats.Container.Crc32.Compute(System.Text.Encoding.UTF8.GetBytes(key));
        return Color.FromHsv((h % 360) / 360f, 0.55f + (h >> 9) % 40 / 100f, 0.85f + (h >> 17) % 15 / 100f, 0.6f);
    }

    /// <summary>
    /// Ribbons and rings laid over the ground, one mesh for all of them.
    /// </summary>
    sealed class LineBuilder(Overlays o)
    {
        readonly List<Vector3> pos = new(); readonly List<Color> col = new(); readonly List<int> idx = new();

        public void Ring(Vector3 centre, float radius, Color c)
        {
            int b = pos.Count, n = 48;
            for (int k = 0; k < n; k++)
            {
                float a = Mathf.Tau * k / n, x = centre.X + radius * MathF.Cos(a), z = centre.Z + radius * MathF.Sin(a);
                var p = new Vector3(x, o.Ground(x, z) + 0.2f, z);
                var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * 0.25f;
                pos.Add(p - d); pos.Add(p + d); col.Add(c); col.Add(c);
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
                var d = pts[Math.Min(i + 1, pts.Count - 1)] - pts[Math.Max(i - 1, 0)]; d.Y = 0;
                var side = new Vector3(-d.Z, 0, d.X).Normalized() * (width / 2);
                pos.Add(pts[i] - side); pos.Add(pts[i] + side); col.Add(c); col.Add(c);
            }
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                int a0 = b + 2 * i, a1 = a0 + 2;
                idx.AddRange(new[] { a0, a0 + 1, a1, a1, a0 + 1, a1 + 1 });
            }
        }

        public MeshInstance3D Build() => o.MakeMesh(pos, col, idx);
    }
}

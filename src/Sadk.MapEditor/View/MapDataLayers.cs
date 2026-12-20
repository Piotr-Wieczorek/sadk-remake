using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Formats.Map;

namespace Core.MapEditor;

/// <summary>
/// What a layer of the map's data draws: into the mesh, labels under the node, its legend lines (a colour and a text).
/// </summary>
public delegate void MapDataDraw(EditorContext c, S2mMap map, OverlayMesh mesh, Node3D labels, List<(Color Colour, string Text)> legend);

/// <summary>
/// A layer of the Map data window (<see cref="MapDataLayers.Registry"/>).
/// </summary>
/// <param name="Key">its key (the text key <c>!core.mapeditor.data.layer.&lt;key&gt;</c>)</param>
/// <param name="Group">its group (the text key <c>!core.mapeditor.data.group.&lt;group&gt;</c>)</param>
/// <param name="Draw">what draws it</param>
[ModApi(Since = "0.4")]
public sealed record MapDataLayer(string Key, string Group, MapDataDraw Draw);

/// <summary>
/// The layers of what the map stores (docs/remake/map-editor.md §1, §3 View, Map data): the grid bits (map-format.md §5.4), ground resources, deposits, blocking doodads, animals and their
/// roam ranges, spawn points, ship routes, harbours with their exits and docks, start and chest positions, ambient sounds,
/// continents and patterns. Each is an overlay <c>core.mapeditor.overlay.data.&lt;key&gt;</c> (<see cref="MapEditorParts.Overlays"/>)
/// drawn from the map as Save would write it (<see cref="EditorContext.Snapshot"/>), again a moment after each edit
/// (<see cref="SnapshotOverlay"/>); View, Map data switches them, with their legend and the cell under the cursor
/// (<see cref="MapDataWindow"/>). Names come from the registry by original id.
/// </summary>
[ModApi(Since = "0.3")]
public static class MapDataLayers
{
    /// <summary>
    /// The prefix of the layers' overlay ids.
    /// </summary>
    public const string Prefix = "core.mapeditor.overlay.data.";

    /// <summary>
    /// The grid bits a cell carries (map-format.md §5.4), each a layer named by its key.
    /// </summary>
    public static readonly (uint Bit, string Key, Color Colour)[] GridBits =
    [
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
    ];

    /// <summary>
    /// The layers of the Map data window (docs/remake/mods.md §14.5), by their key, in the order of their listing:
    /// core.mapeditor's own, and a mod's (<see cref="Register(Sadk.Engine.Mods.Registrar, MapDataLayer, int)"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public static readonly Sadk.Engine.Mods.RegistryKey<MapDataLayer> Registry = new("core.mapeditor.dataLayers", Sadk.Engine.Mods.RegistryTie.Registration);

    /// <summary>
    /// The layers in their listing order.
    /// </summary>
    public static IReadOnlyList<MapDataLayer> All
    {
        get
        {
            var entries = Registry.Current.Entries;
            var all = new MapDataLayer[entries.Count];
            for (int i = 0; i < all.Length; i++) all[i] = entries[i].Value;
            return all;
        }
    }

    /// <summary>
    /// Registers a layer for the registrar's owner: its row in the Map data window, at <paramref name="order"/> of the listing
    /// (core.mapeditor's own count from 0), and the overlay that draws it (<see cref="MapEditorParts.Overlays"/>,
    /// <see cref="Prefix"/> + key).
    /// <code><![CDATA[
    /// MapDataLayers.Register(ctx.Registrar, new MapDataLayer("mymod.beacons", "other", DrawBeacons), order: 100);
    /// ]]></code>
    /// </summary>
    [ModApi(Since = "0.4")]
    public static void Register(Sadk.Engine.Mods.Registrar to, MapDataLayer layer, int order)
    {
        to.Register(Registry, layer.Key, layer, order);
        to.Register(MapEditorParts.Overlays, new EditorOverlay(Prefix + layer.Key, $"!core.mapeditor.data.layer.{layer.Key}",
            5000 + order, false, c => new SnapshotOverlay(c, layer.Key, layer.Draw)));
    }

    internal static void Register(Sadk.Engine.Mods.Registrar to)
    {
        int order = 0;
        foreach (var (bit, key, colour) in GridBits)
            Register(to, new MapDataLayer(key, "grid", (c, m, mesh, _, legend) => GridBit(c, m, mesh, legend, bit, key, colour)), order++);
        Register(to, new MapDataLayer("resources", "resources", Resources), order++);
        Register(to, new MapDataLayer("deposits", "resources", Deposits), order++);
        Register(to, new MapDataLayer("doodads", "resources", BlockingDoodads), order++);
        Register(to, new MapDataLayer("animals", "creatures", Animals), order++);
        Register(to, new MapDataLayer("ranges", "creatures", Ranges), order++);
        Register(to, new MapDataLayer("spawns", "creatures", Spawns), order++);
        Register(to, new MapDataLayer("routes", "navy", Routes), order++);
        Register(to, new MapDataLayer("harbors", "navy", Harbours), order++);
        Register(to, new MapDataLayer("starts", "players", Starts), order++);
        Register(to, new MapDataLayer("chests", "players", Chests), order++);
        Register(to, new MapDataLayer("ambients", "other", Ambients), order++);
        Register(to, new MapDataLayer("continents", "other", Continents), order++);
        Register(to, new MapDataLayer("patterns", "other", Patterns), order++);
    }

    // ── the layers ───────────────────────────────────────────────────────────────────────────────────────────────────

    static void GridBit(EditorContext c, S2mMap m, OverlayMesh mesh, List<(Color, string)> legend, uint bit, string key, Color colour)
    {
        int n = 0;
        colour.A = 0.6f;
        for (int y = 0; y < m.Height; y++)
            for (int x = 0; x < m.Width; x++)
                if ((m.GridStates[m.CellIndex(x, y)] & bit) != 0)
                {
                    n++;
                    mesh.Hex(new MapPos(x, y), colour);
                }
        legend.Add((colour, T("!core.mapeditor.data.legend.bit", Locale.Fetch($"!core.mapeditor.data.layer.{key}"), bit.ToString("x"), n)));
    }

    /// <summary>
    /// Ground resources (map-format.md §4.8): per cell a type (a good's id) and an amount.
    /// </summary>
    public static void Resources(EditorContext c, S2mMap m, OverlayMesh mesh, Node3D labels, List<(Color, string)> legend)
    {
        var types = m.GroundResources.Where(r => r.Type != -1).GroupBy(r => r.Type).OrderBy(k => k.Key).ToList();
        var colour = types.ToDictionary(k => k.Key, k => ResourceColour(c, k.Key));
        for (int y = 0; y < m.Height; y++)
            for (int x = 0; x < m.Width; x++)
            {
                var r = m.GroundResources[m.CellIndex(x, y)];
                if (r.Type == -1) continue;
                var col = colour[r.Type];
                col.A = 0.35f + 0.5f * Math.Clamp(r.Amount / 10f, 0, 1);
                mesh.Hex(new MapPos(x, y), col);
            }
        foreach (var t in types)
            legend.Add((colour[t.Key], T("!core.mapeditor.data.legend.resource", GoodName(c.Registry, t.Key), t.Count(), t.Min(x => x.Amount), t.Max(x => x.Amount))));
    }

    static void Deposits(EditorContext c, S2mMap m, OverlayMesh mesh, Node3D labels, List<(Color, string)> legend)
    {
        var types = m.Deposits.GroupBy(d => d.PropertyId).OrderBy(k => Name(c.Registry, BaseKinds.Deposit, k.Key)).ToList();
        var colour = types.ToDictionary(k => k.Key, k => OverlayMesh.Hashed(Name(c.Registry, BaseKinds.Deposit, k.Key)));
        foreach (var d in m.Deposits) mesh.Hex(Pos(d.Cell), colour[d.PropertyId]);
        foreach (var t in types)
            legend.Add((colour[t.Key], T("!core.mapeditor.data.legend.deposit", Name(c.Registry, BaseKinds.Deposit, t.Key),
                Def<DepositDef>(c.Registry, BaseKinds.Deposit, t.Key)?.GfxName, t.Count())));
    }

    static void BlockingDoodads(EditorContext c, S2mMap m, OverlayMesh mesh, Node3D labels, List<(Color, string)> legend)
    {
        var colour = new Color(1, 0.3f, 0.6f, 0.6f);
        foreach (var cell in m.Doodads[2].Select(d => DoodadCell(m, d)).Distinct()) mesh.Hex(cell, colour);
        legend.Add((colour, T("!core.mapeditor.data.legend.doodads", m.Doodads[2].Count)));
    }

    static Dictionary<int, Color> AnimalColours(EditorContext c, S2mMap m) =>
        m.Animals.Select(a => a.PropertyId).Distinct().ToDictionary(id => id, id => OverlayMesh.Hashed(Name(c.Registry, BaseKinds.Animal, id)));

    // the cell each animal stands on (its home when it stands nowhere)
    static void Animals(EditorContext c, S2mMap m, OverlayMesh mesh, Node3D labels, List<(Color, string)> legend)
    {
        var colour = AnimalColours(c, m);
        foreach (var a in m.Animals) mesh.Hex(Pos(a.CurrentCell.X >= 0 ? a.CurrentCell : a.Home), colour[a.PropertyId]);
        foreach (var t in m.Animals.GroupBy(a => a.PropertyId))
            legend.Add((colour[t.Key], T("!core.mapeditor.data.legend.count", Name(c.Registry, BaseKinds.Animal, t.Key), t.Count())));
    }

    // a ring of each animal's roam range (an_setRange, in cells) around its home
    static void Ranges(EditorContext c, S2mMap m, OverlayMesh mesh, Node3D labels, List<(Color, string)> legend)
    {
        var colour = AnimalColours(c, m);
        var g = c.Geometry;
        foreach (var a in m.Animals)
        {
            int range = Def<AnimalDef>(c.Registry, BaseKinds.Animal, a.PropertyId)?.Range ?? -1;
            if (range > 0) mesh.Ring(g.CellCenter(Pos(a.Home)), range * 4 * g.StepX, colour[a.PropertyId] with { A = 0.9f });
        }
        foreach (var id in colour.Keys)
            legend.Add((colour[id], T("!core.mapeditor.data.legend.range", Name(c.Registry, BaseKinds.Animal, id), Def<AnimalDef>(c.Registry, BaseKinds.Animal, id)?.Range)));
    }

    // spawn points (map-format.md §4.16): animal and resource spawns
    static void Spawns(EditorContext c, S2mMap m, OverlayMesh mesh, Node3D labels, List<(Color, string)> legend)
    {
        foreach (var s in m.Spawns)
        {
            var colour = OverlayMesh.Hashed(Name(c.Registry, BaseKinds.SpawnPointType, s.PropertyId));
            mesh.Hex(Pos(s.Cell), colour);
            labels.AddChild(OverlayMesh.Label(mesh.OnGround(c.Geometry.CellCenter(Pos(s.Cell))), Name(c.Registry, BaseKinds.SpawnPointType, s.PropertyId), colour));
        }
        foreach (var t in m.Spawns.GroupBy(s => s.PropertyId))
            legend.Add((OverlayMesh.Hashed(Name(c.Registry, BaseKinds.SpawnPointType, t.Key)), T("!core.mapeditor.data.legend.spawn",
                Name(c.Registry, BaseKinds.SpawnPointType, t.Key), Def<SpawnPointTypeDef>(c.Registry, BaseKinds.SpawnPointType, t.Key)?.Type, t.Count())));
    }

    // a ribbon along each stored route (routes are stored, never computed: map-format.md §6.1)
    static void Routes(EditorContext c, S2mMap m, OverlayMesh mesh, Node3D labels, List<(Color, string)> legend)
    {
        int i = 0;
        foreach (var r in m.Routes)
        {
            var colour = OverlayMesh.Hashed("route" + i++, 1);
            mesh.Ribbon(r.Path.Select(p => c.Geometry.CellCenter(Pos(p))).ToList(), 2.5f, colour, OverlayMesh.Lift * 3);
            legend.Add((colour, T("!core.mapeditor.data.legend.route", r.Id, r.Path.Count, r.HarborA, r.HarborB)));
        }
    }

    static void Harbours(EditorContext c, S2mMap m, OverlayMesh mesh, Node3D labels, List<(Color, string)> legend)
    {
        Color hc = new(1, 0.6f, 0.1f, 0.6f), ec = new(0.9f, 0.3f, 1f, 0.6f), dc = new(1, 1, 0.2f, 0.6f);
        foreach (var h in m.Harbors)
        {
            mesh.Hex(Pos(h.Cell), hc);
            foreach (var e in h.Exits)
            {
                mesh.Hex(Pos(e.Cell), ec);
                foreach (var d in e.Docks) mesh.Hex(Pos(d.Cell), dc);
            }
            labels.AddChild(OverlayMesh.Label(mesh.OnGround(c.Geometry.CellCenter(Pos(h.Cell))), Name(c.Registry, BaseKinds.Harbour, unchecked((int)h.PropertyId)), hc));
        }
        legend.Add((hc, T("!core.mapeditor.data.legend.harbours", m.Harbors.Count)));
        legend.Add((ec, T("!core.mapeditor.data.legend.exits", m.Harbors.Sum(h => h.Exits.Count))));
        legend.Add((dc, T("!core.mapeditor.data.legend.docks", m.Harbors.Sum(h => h.Exits.Sum(e => e.Docks.Count)))));
    }

    static void Starts(EditorContext c, S2mMap m, OverlayMesh mesh, Node3D labels, List<(Color, string)> legend)
    {
        for (int i = 0; i < m.Info.StartPositions.Count; i++)
        {
            var colour = OverlayMesh.Hashed("player" + i);
            var at = Pos(m.Info.StartPositions[i]);
            mesh.Hex(at, colour, 3);
            labels.AddChild(OverlayMesh.Label(mesh.OnGround(c.Geometry.CellCenter(at)), T("!core.mapeditor.view.start", i + 1), colour, OverlayMesh.StartLabelSize));
            legend.Add((colour, T("!core.mapeditor.data.legend.start", i + 1, $"({at.X}, {at.Y})")));
        }
    }

    static void Chests(EditorContext c, S2mMap m, OverlayMesh mesh, Node3D labels, List<(Color, string)> legend)
    {
        var colour = new Color(1, 0.85f, 0.2f, 0.6f);
        foreach (var cell in m.Info.ChestPositions.Distinct()) mesh.Hex(Pos(cell), colour);
        legend.Add((colour, T("!core.mapeditor.data.legend.chests", m.Info.ChestPositions.Distinct().Count())));
    }

    /// <summary>
    /// How far apart two emitters of one sound may lie to share a label, in cells (<see cref="Ambients"/>).
    /// </summary>
    public const int AmbientLabelReach = 8;

    /// <summary>
    /// Ambient sound emitters (map-format.md §4.14): each one's cell and the ring of its 3D range (<c>sn_set3DMaxDistance</c>,
    /// <see cref="SoundDef.MaxDistance3D"/>) where the sound has one; their sound's name once for a group of emitters of the same
    /// sound within <see cref="AmbientLabelReach"/> cells of the group's first (in the map's order), with their number when there
    /// are several ("Strong desert wind ×5"), at the group's middle (the maintainer's tester, 2026-12-11: a name per emitter piled up).
    /// </summary>
    public static void Ambients(EditorContext c, S2mMap m, OverlayMesh mesh, Node3D labels, List<(Color, string)> legend)
    {
        var emitters = new List<(int Type, Vector3 At)>();
        foreach (var a in m.Ambients)
        {
            var colour = OverlayMesh.Hashed(Name(c.Registry, BaseKinds.Sound, a.Type));
            var at = c.Geometry.CellCenter(Pos(a.Cell));
            mesh.Hex(Pos(a.Cell), colour);
            if (Def<SoundDef>(c.Registry, BaseKinds.Sound, a.Type) is { MaxDistance3D: > 0 } sound) mesh.Ring(at, sound.MaxDistance3D, colour with { A = 0.8f });
            emitters.Add((a.Type, at));
        }
        foreach (var (type, middle, count) in LabelGroups(emitters, AmbientLabelReach * 4 * c.Geometry.StepX))
        {
            string name = Name(c.Registry, BaseKinds.Sound, type);
            labels.AddChild(OverlayMesh.Label(mesh.OnGround(middle), count > 1 ? T("!core.mapeditor.data.label.many", name, count) : name,
                OverlayMesh.Hashed(name)));
        }
        legend.Add((new Color(1, 1, 1), T("!core.mapeditor.data.legend.ambients", m.Ambients.Count)));
    }

    /// <summary>
    /// Emitters grouped for their labels (<see cref="Ambients"/>): in their order, each joins the first group of its type whose
    /// first emitter lies within <paramref name="reach"/> on the ground (x and z), else starts one; a group's label stands at
    /// its emitters' middle.
    /// </summary>
    public static List<(int Type, Vector3 Middle, int Count)> LabelGroups(IEnumerable<(int Type, Vector3 At)> emitters, float reach)
    {
        var groups = new List<(int Type, Vector3 First, Vector3 Sum, int Count)>();
        foreach (var (type, at) in emitters)
        {
            int g = groups.FindIndex(x => x.Type == type && new Vector2(x.First.X - at.X, x.First.Z - at.Z).Length() <= reach);
            if (g < 0) groups.Add((type, at, at, 1));
            else groups[g] = groups[g] with { Sum = groups[g].Sum + at, Count = groups[g].Count + 1 };
        }
        return groups.Select(x => (x.Type, x.Sum / x.Count, x.Count)).ToList();
    }

    static void Continents(EditorContext c, S2mMap m, OverlayMesh mesh, Node3D labels, List<(Color, string)> legend)
    {
        var info = m.Continents.ToDictionary(x => x.Id);
        for (int y = 0; y < m.Height; y++)
            for (int x = 0; x < m.Width; x++)
            {
                int id = m.Continent[m.CellIndex(x, y)];
                if (id < 0) continue;
                var col = OverlayMesh.Hashed("continent" + id, 0.5f);
                if (info.TryGetValue(id, out var ci) && ci.IsWater) col = new Color(0.1f, 0.2f + 0.1f * (id % 5), 0.8f, 0.5f);
                mesh.Hex(new MapPos(x, y), col);
            }
        legend.Add((new Color(1, 1, 1), T("!core.mapeditor.data.legend.continents", m.Continents.Count(x => !x.IsWater),
            m.Continents.Count(x => x.IsWater), m.Continent.Count(x => x < 0))));
    }

    static void Patterns(EditorContext c, S2mMap m, OverlayMesh mesh, Node3D labels, List<(Color, string)> legend)
    {
        string Gfx(int id) => Def<PatternDef>(c.Registry, BaseKinds.Pattern, id)?.GfxName ?? $"{unchecked((uint)id):x8}";
        var ids = m.Patterns.Distinct().OrderBy(Gfx).ToList();
        var colour = ids.ToDictionary(id => id, id => OverlayMesh.Hashed(Gfx(id), 0.55f));
        for (int y = 0; y < m.Height; y++)
            for (int x = 0; x < m.Width; x++)
                mesh.Hex(new MapPos(x, y), colour[m.Patterns[m.CellIndex(x, y)]]);
        foreach (var id in ids)
            legend.Add((colour[id], T("!core.mapeditor.data.legend.pattern", Gfx(id), Name(c.Registry, BaseKinds.Pattern, id), m.Patterns.Count(p => p == id))));
    }

    // ── names ────────────────────────────────────────────────────────────────────────────────────────────────────────

    internal static MapPos Pos(Cell c) => new(c.X, c.Y);

    /// <summary>
    /// The cell a doodad belongs to: the nearest cell to its vertex, the original's rule (<see cref="HexGrid.NearestCell"/>).
    /// </summary>
    internal static MapPos DoodadCell(S2mMap map, Doodad d) => HexGrid.NearestCell(new FinePos(d.FinePos.X, d.FinePos.Y), map.Width, map.Height);

    /// <summary>
    /// The definition of a kind with an original id, null when the registry has none.
    /// </summary>
    internal static T? Def<T>(Registry registry, string kind, int id) where T : class =>
        registry.TryGetById(kind, id, out var e) ? e.Definition as T : null;

    /// <summary>
    /// The property script's name (<c>xx_setName</c>) of a kind's original id (a text key, as a mod's <c>!mod.key</c>, looked up);
    /// the id in hex when the registry has none.
    /// </summary>
    public static string Name(Registry registry, string kind, int id)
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
        } is { Length: > 0 } name ? Locale.Localize(name) : e.Key;
    }

    /// <summary>
    /// A ground resource's colour: its good's in <c>mapeditor/objects.xml</c> (<see cref="Objects.ObjectData.ColourOf"/>), else
    /// a colour of its own made from its name.
    /// </summary>
    public static Color ResourceColour(EditorContext c, int type) =>
        c.Registry.TryGetById(BaseKinds.Good, type, out var good) && c.ObjectData.ColourOf(good.Key) is { } colour
            ? colour : OverlayMesh.Hashed(GoodName(c.Registry, type));

    /// <summary>
    /// A ground resource's name: its type is a good's id (a deposit's in some maps).
    /// </summary>
    public static string GoodName(Registry registry, int id) =>
        registry.TryGetById(BaseKinds.Good, id, out _) ? Name(registry, BaseKinds.Good, id) : Name(registry, BaseKinds.Deposit, id);

    /// <summary>
    /// A text of the tables with its <c>{0}</c>.. filled in.
    /// </summary>
    internal static string T(string key, params object?[] args) => string.Format(Locale.Fetch(key), args);
}

/// <summary>
/// An overlay drawn from the map as Save would write it (<see cref="EditorContext.Snapshot"/>): drawn when it is switched on and
/// again a moment after the last edit (<see cref="Delay"/>), so a stroke does not export the map at every step. Its legend is
/// what the Map data window shows.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class SnapshotOverlay : IEditorOverlay
{
    /// <summary>
    /// How long after the last edit the overlay is drawn again, in seconds.
    /// </summary>
    public const double Delay = 0.4;

    readonly EditorContext c;
    readonly MapDataDraw draw;
    readonly OverlayNode node;
    int drawn = -1;
    double wait;

    public SnapshotOverlay(EditorContext c, string name, MapDataDraw draw)
    {
        this.c = c;
        this.draw = draw;
        node = new OverlayNode { Name = name };
        node.Frame = Frame;
    }

    public Node3D Node => node;

    /// <summary>
    /// The legend of what was drawn last.
    /// </summary>
    public List<(Color Colour, string Text)> Legend { get; } = new();

    /// <summary>
    /// How often the overlay was drawn (the legend changes with it).
    /// </summary>
    public int Draws { get; private set; }

    public void MapChanged(GridRect cells) => wait = Delay;

    void Frame(double delta)
    {
        if (drawn == c.SnapshotVersion) return;
        if (drawn >= 0 && (wait -= delta) > 0) return;
        drawn = c.SnapshotVersion;
        foreach (var child in node.GetChildren()) child.QueueFree();
        Legend.Clear();
        var mesh = new OverlayMesh(c.Geometry);
        var labels = new Node3D { Name = "labels" };
        try { draw(c, c.Snapshot, mesh, labels, Legend); }
        catch (Exception e) when (e is KeyNotFoundException or IndexOutOfRangeException or ArgumentException or InvalidOperationException)
        {
            GD.PushError($"core.mapeditor: the overlay {node.Name} failed: {e.Message}");
        }
        if (mesh.Build() is { } m) node.AddChild(m);
        node.AddChild(labels);
        Draws++;
    }

    public void Dispose() => node.Frame = null;
}

using Godot;
using Sadk.Engine.Simulation;
using Sadk.Formats.Settings;
using Core.Game.Rendering.Objects;

namespace Core.Game.Rendering.Streets;

/// <summary>
/// A street as the layer draws it: its id, owner, cell path and type.
/// </summary>
public sealed record StreetSpawn(long Id, int Owner, IReadOnlyList<MapPos> Path, StreetType Type);

/// <summary>
/// A building's path from its entrance flag to its door as the layer draws it (<c>Building::CreateEntranceStreet</c>
/// S 006aa7b0): the building's id, its owner, the entrance flag's cell (<c>NNet::Flag +0x28</c> through the building's
/// <c>entranceFlagRef</c> +0xa0) and the building's anchor cell (<c>NVillage::Building +0x20</c>).
/// </summary>
public sealed record DoorPathSpawn(long Building, int Owner, MapPos Flag, MapPos Anchor);

/// <summary>
/// The street layer's input (<see cref="StreetLayer"/>), in the simulation's terms only. Calls are made on the main thread
/// in event order; a call for an unknown id changes nothing.
/// </summary>
public interface IStreetSink
{
    /// <summary>
    /// A street was attached (<see cref="StreetAdded"/>).
    /// </summary>
    void Add(StreetSpawn street);

    /// <summary>
    /// A street went (<see cref="EntityRemoved"/> of a street).
    /// </summary>
    void Remove(long id);

    /// <summary>
    /// A street became an upgraded street (<see cref="StreetUpgraded"/>).
    /// </summary>
    void Upgrade(long id);

    /// <summary>
    /// The drawn terrain changed under a vertex rectangle (<see cref="MapChanged"/> of <see cref="MapLayer.Heights"/>).
    /// </summary>
    void HeightsChanged(GridRect vertices);

    /// <summary>
    /// A building's door path: made once the building has its entrance flag (<c>Building::ctor</c> S 006ac810, else its first
    /// <c>Update</c> S 006abcf0 with a valid <c>entranceFlagRef</c>).
    /// </summary>
    void AddDoorPath(DoorPathSpawn path) { }

    /// <summary>
    /// A building with a door path went: at once (<paramref name="demolished"/> false: no remains, an upgrade's type change),
    /// or once its demolition sink has run (the path belongs to the render building, <c>Building::dtor</c> S 006ab040, which
    /// <c>BuildingRenderer</c> deletes when the demolition progress reaches 1).
    /// </summary>
    void RemoveDoorPath(long building, bool demolished) { }
}

/// <summary>
/// What feeds the street layer: the simulation's adapter in a match (<see cref="SimulationStreets"/>), an editor later.
/// </summary>
public interface IStreetSource
{
    /// <summary>
    /// Hands the sink every street the source has, then every change, until the result is disposed.
    /// </summary>
    IDisposable Connect(IStreetSink sink);
}

/// <summary>
/// The streets of a map (docs/remake/renderer.md §15.1; the original's <c>ai::rendering::StreetSet</c> and
/// <c>ai::gfx::StreetRenderer</c>, world-objects-rendering.md §2.2, §3.5-§3.8): one <c>MeshInstance3D</c> per street (named
/// after its id), one per flag node (a crossing, named after its cell) and one per building's door path, built on the CPU
/// when a street is added, removed, upgraded or the terrain under it changes, static otherwise.
/// <list type="bullet">
/// <item><description>Streets of type 0 draw with <c>texture0</c>/<c>normal0</c>, upgraded ones (type 1) with set 1: the
/// upgrade only moves the street to the kind-1 list (<c>StreetRenderer::PromoteStreetToKind1</c> S 006c39f0), with no
/// transition.</description></item>
/// <item><description>A flag node, and so a crossing, exists only where a land, upgraded or water street ends
/// (<c>StreetSet::AttachFlagNodes</c> S 0069eeb0, its only maker <c>AddStreetFromRoute</c> S 0069f570, on the street's
/// "street added", which a sea street never raises, <c>Street::NotifyAddedIfConnected</c> S 00668c70); it goes with its last
/// street (<c>DetachFlagNodes</c> S 0069e880). A lone flag, and a harbour flag reached only by its sea routes, has none;
/// the flag models have no ground piece of their own (<c>Scene::OnFlagCreated</c> S 00682ca0). A crossing is kind 1 once
/// any of its streets is (it stays so); its corners in a water street's direction keep the centre's height
/// (<c>StreetFlagNode::GetCornerPoint</c> S 006d1310).</description></item>
/// <item><description>Every building has a door path, a straight strip from its entrance flag's cell to its anchor cell
/// (<c>Building::CreateEntranceStreet</c> S 006aa7b0, <c>StreetDecal::BuildStraight</c> S 006e0e30), drawn with the
/// kind-0 streets; it belongs to no flag node, so it neither makes a crossing nor trims a street. It is shown while its
/// building is (<c>CStreet::IsVisibleOrFlag4C</c> S 006ccdf0: <c>flag4C</c> = not hidden, <c>Building::SetHidden</c>
/// S 006aa320; hidden is the anchor's block not revealed), and it outlives the building's removal by the demolition sink
/// (<see cref="Buildings.BuildingRules.DemolitionRate"/>).</description></item>
/// </list>
/// The order is the original's pass: kind-1 streets, kind-0 streets (and door paths), kind-1 crossings, kind-0 crossings. The
/// original's configuration (<c>graphics.xml &lt;Street&gt;</c>) and its effect file through the shader map
/// (<c>street_shader.fx</c>). The water streets' buoy chains and the sea routes are not drawn yet.
/// </summary>
public sealed class StreetLayer : IMapLayer, IStreetSink, IMapChangeListener
{
    sealed class StreetRecord(StreetSpawn spawn)
    {
        public StreetSpawn Spawn = spawn;
        public MeshInstance3D? Node;
        public GridRect Cells = spawn.Path.Aggregate(GridRect.Empty, (r, c) => r.Include(c));
    }

    sealed class FlagNode
    {
        public readonly List<long> Streets = new();
        public bool Kind1;
        public MeshInstance3D? Node;
    }

    sealed class DoorRecord(DoorPathSpawn spawn)
    {
        public readonly DoorPathSpawn Spawn = spawn;
        public MeshInstance3D? Node;
        public GridRect Cells = GridRect.Empty.Include(spawn.Flag).Include(spawn.Anchor);
        // the demolition sink the path outlives (-1: the building stands); gone the frame after it reached 1
        public float Demolition = -1;
        public bool Gone;
    }

    readonly Dictionary<long, StreetRecord> streets = new();
    readonly Dictionary<MapPos, FlagNode> nodes = new();
    readonly Dictionary<long, DoorRecord> doors = new();
    readonly List<DoorRecord> leavingDoors = new();
    readonly List<string> log = new();
    readonly ShaderMaterial?[] materials = new ShaderMaterial?[4];
    MapRenderer? renderer;
    MapData? map;
    StreetGfx? gfx;
    IStreetSource? source;
    IDisposable? connection;
    int skippedWater;

    public string Name => "core.game.streets";

    /// <summary>
    /// The street and crossing nodes' root (<c>Streets</c>).
    /// </summary>
    public Node3D? Root { get; private set; }

    /// <summary>
    /// What feeds the layer; set before or after a map is shown.
    /// </summary>
    public IStreetSource? Source
    {
        get => source;
        set
        {
            if (source == value) return;
            connection?.Dispose();
            connection = null;
            source = value;
            if (map is not null && source is not null) connection = source.Connect(this);
        }
    }

    public int Count => streets.Count;

    /// <summary>
    /// The node of a street, or null.
    /// </summary>
    public MeshInstance3D? Node(long id) => streets.GetValueOrDefault(id)?.Node;

    /// <summary>
    /// The node of a building's door path (one still shown during the building's demolition included), or null.
    /// </summary>
    public MeshInstance3D? DoorPathNode(long building) =>
        doors.GetValueOrDefault(building)?.Node ?? leavingDoors.Find(d => d.Spawn.Building == building)?.Node;

    /// <summary>
    /// The door paths drawn now (the leaving ones included).
    /// </summary>
    public int DoorPathCount => doors.Count + leavingDoors.Count;

    /// <summary>
    /// The cells that hold a crossing.
    /// </summary>
    public IEnumerable<MapPos> Crossings => nodes.Where(n => n.Value.Streets.Count > 0).Select(n => n.Key);

    public void Show(MapRenderer renderer, MapData map)
    {
        this.renderer = renderer;
        this.map = map;
        var rc = renderer.Context;
        gfx = map.Settings.Street;
        Root = new Node3D { Name = "Streets" };
        renderer.AddChild(Root);
        if (gfx is null || gfx.NumSegments < 1 || gfx.Width <= 0)
            log.Add("graphics.xml: no usable <Street>: streets are not drawn");
        else
        {
            var shaderMap = ShaderMap.Parse(rc.Document("shaders/fx-map.xml"));
            var path = gfx.Shader is { } fx ? shaderMap.Find(fx, null)?.ShaderFor(ObjectPass.Blend) : null;
            Shader? shader = null;
            if (path is null) log.Add($"shaders/fx-map.xml: no blended shader for {gfx.Shader ?? "<Street shader>"}: streets are not drawn");
            else
                try { shader = rc.Assets.Load<Shader>(path, Sadk.Engine.Assets.AssetKinds.Shader); }
                catch (Sadk.Engine.Assets.AssetLoadException x) { log.Add($"{path}: {x.Message}"); }
            if (shader is not null)
            {
                // the original's order in pass RenderStreet: kind-1 streets, kind-0 streets, kind-1 crossings, kind-0 crossings
                materials[0] = Material(rc, shader, gfx.Texture0, gfx.Normal0, 1);
                materials[1] = Material(rc, shader, gfx.Texture1, gfx.Normal1, 0);
                materials[2] = Material(rc, shader, gfx.CrossingTexture0, gfx.CrossingNormal0, 3);
                materials[3] = Material(rc, shader, gfx.CrossingTexture1, gfx.CrossingNormal1, 2);
            }
        }
        if (source is not null) connection = source.Connect(this);
    }

    ShaderMaterial? Material(Sadk.Presentation.Rendering.RenderContext rc, Shader shader, string? texture, string? normal, int priority)
    {
        var tex = rc.Texture(texture);
        if (tex is null)
        {
            log.Add($"street texture {texture ?? "(none)"} missing: not drawn");
            return null;
        }
        var m = new ShaderMaterial { Shader = shader, RenderPriority = priority };
        m.SetShaderParameter("albedo_tex", tex);
        var n = rc.Texture(normal);
        m.SetShaderParameter("has_normal", n is not null);
        if (n is not null) m.SetShaderParameter("normal_tex", n);
        else log.Add($"street normal map {normal ?? "(none)"} missing: drawn flat");
        return m;
    }

    public void Clear()
    {
        connection?.Dispose();
        connection = null;
        streets.Clear();
        nodes.Clear();
        doors.Clear();
        leavingDoors.Clear();
        if (Root is not null)
        {
            Root.GetParent()?.RemoveChild(Root);
            Root.QueueFree();
            Root = null;
        }
        Array.Clear(materials);
        map = null;
        renderer = null;
        skippedWater = 0;
    }

    public void Report(List<string> lines)
    {
        lines.Add($"streets: {streets.Count}, crossings: {nodes.Count(n => n.Value.Streets.Count > 0)}, door paths: {doors.Count}" +
                  (skippedWater > 0 ? $", {skippedWater} water streets without their buoys" : ""));
        lines.AddRange(log);
    }

    /// <summary>
    /// The door paths of demolished buildings stay while the building sinks (<c>BuildingRenderer</c> keeps the render building
    /// until its demolition progress reaches 1, the same rate as the building layer's sink); each goes the frame after.
    /// </summary>
    public void Frame(double delta)
    {
        for (int i = leavingDoors.Count - 1; i >= 0; i--)
        {
            var d = leavingDoors[i];
            if (d.Gone)
            {
                d.Node?.QueueFree();
                leavingDoors.RemoveAt(i);
                continue;
            }
            d.Demolition = Math.Min(1, d.Demolition + (float)delta * Buildings.BuildingRules.DemolitionRate);
            if (d.Demolition >= 1) d.Gone = true;
        }
    }

    public void ApplySettings()
    {
        foreach (var d in doors.Values) ApplyHidden(d);
        foreach (var d in leavingDoors) ApplyHidden(d);
    }

    /// <summary>
    /// The viewing player's exploration changed: the door paths follow their buildings' hidden state (the anchor's block).
    /// The heights come through the source (<see cref="HeightsChanged"/>).
    /// </summary>
    public void MapChanged(IReadOnlyList<MapChange> changes)
    {
        if (!changes.Any(c => c.Layer == MapLayer.Exploration)) return;
        ApplySettings();
    }

    // CStreet::IsVisibleOrFlag4C S 006ccdf0: a door path has no spline, so it is drawn exactly while flag4C, i.e. while its
    // building is not hidden (Building::SetHidden S 006aa320), whatever the frustum; a building is hidden while its anchor's
    // block is (TerrainCell::SetVisible S 006b4f80, the building layer's rule)
    void ApplyHidden(DoorRecord d)
    {
        if (d.Node is null) return;
        var fog = renderer?.Layer<FogOfWar.FogOfWarLayer>();
        d.Node.Visible = fog is null || fog.ShowsBlockOf(d.Spawn.Anchor.X, d.Spawn.Anchor.Y);
    }

    // ── IStreetSink ───────────────────────────────────────────────────────────────────────────────────────────────

    public void Add(StreetSpawn street)
    {
        if (map is null || Root is null || street.Path.Count < 2 || streets.ContainsKey(street.Id)) return;
        // a sea street raises no "street added"; one that came anyway has neither a strip nor flag nodes
        if (street.Type == StreetType.Sea) return;
        var r = new StreetRecord(street);
        streets[street.Id] = r;
        // StreetSet::AttachFlagNodes S 0069eeb0: the node on the first and the last cell, made by the first street ending there
        foreach (var cell in new[] { street.Path[0], street.Path[^1] })
        {
            if (!nodes.TryGetValue(cell, out var node)) nodes[cell] = node = new FlagNode();
            node.Streets.Add(street.Id);
            if (street.Type == StreetType.Upgraded) node.Kind1 = true;
        }
        if (street.Type == StreetType.Water) skippedWater++;
        Rebuild(r);
        RefreshNodes(street.Path[0], street.Path[^1], street.Id);
    }

    public void Remove(long id)
    {
        if (!streets.Remove(id, out var r)) return;
        if (r.Spawn.Type == StreetType.Water) skippedWater--;
        r.Node?.QueueFree();
        var ends = new[] { r.Spawn.Path[0], r.Spawn.Path[^1] };
        foreach (var cell in ends)
            if (nodes.TryGetValue(cell, out var node)) node.Streets.Remove(id);
        RefreshNodes(ends[0], ends[1], id);
    }

    public void Upgrade(long id)
    {
        if (!streets.TryGetValue(id, out var r)) return;
        r.Spawn = r.Spawn with { Type = StreetType.Upgraded };
        Rebuild(r);
        // StreetSet::PromoteStreetToKind1 S 0067f1a0: both flag nodes become kind-1 crossings
        foreach (var cell in new[] { r.Spawn.Path[0], r.Spawn.Path[^1] })
            if (nodes.TryGetValue(cell, out var node) && !node.Kind1)
            {
                node.Kind1 = true;
                RebuildCrossing(cell, node);
            }
    }

    public void HeightsChanged(GridRect vertices)
    {
        if (map is null || vertices.IsEmpty) return;
        // the cells whose drawn surface the vertices touch, one cell around
        var cells = new GridRect(vertices.X0 / 4 - 1, vertices.Y0 / 4 - 1, vertices.X1 / 4 + 1, vertices.Y1 / 4 + 1);
        foreach (var r in streets.Values)
            if (Overlaps(r.Cells, cells)) Rebuild(r);
        foreach (var (cell, node) in nodes)
            if (cells.Contains(cell) && node.Streets.Count > 0) RebuildCrossing(cell, node);
        // CStreet::OnTerrainRegionChanged S 006ccaf0: the door path's cell bounds
        foreach (var d in doors.Values.Concat(leavingDoors))
            if (Overlaps(d.Cells, cells)) RebuildDoor(d);
    }

    public void AddDoorPath(DoorPathSpawn path)
    {
        if (map is null || Root is null || doors.ContainsKey(path.Building)) return;
        var d = new DoorRecord(path);
        doors[path.Building] = d;
        RebuildDoor(d);
    }

    public void RemoveDoorPath(long building, bool demolished)
    {
        if (!doors.Remove(building, out var d)) return;
        if (!demolished || d.Node is null)
        {
            d.Node?.QueueFree();
            return;
        }
        d.Demolition = 0;
        leavingDoors.Add(d);
    }

    static bool Overlaps(GridRect a, GridRect b) => !(a.X1 < b.X0 || b.X1 < a.X0 || a.Y1 < b.Y0 || b.Y1 < a.Y0);

    // a node's crossing again, and the other streets at it, whose trimming depends on how many streets the node has
    void RefreshNodes(MapPos a, MapPos b, long except)
    {
        foreach (var cell in new[] { a, b })
        {
            if (!nodes.TryGetValue(cell, out var node)) continue;
            if (node.Streets.Count == 0)
            {
                node.Node?.QueueFree();
                nodes.Remove(cell);
                continue;
            }
            RebuildCrossing(cell, node);
            foreach (var id in node.Streets)
                if (id != except && streets.TryGetValue(id, out var other)) Rebuild(other);
        }
    }

    void Rebuild(StreetRecord r)
    {
        if (map is null || Root is null || gfx is null) return;
        // a water street is a buoy chain (StreetBuoy::BuildBuoyChain S 006e1e30), not a strip: not drawn yet
        if (r.Spawn.Type == StreetType.Water) return;
        var g = map.Geometry;
        var path = r.Spawn.Path;
        var points = path.Select(c => g.CellCenter(c)).ToArray();
        var normals = points.Select(p => StreetMesher.GroundNormal(p.X, p.Z, g.HeightAt)).ToArray();
        var spline = new RouteSpline(points, normals);
        bool trimStart = nodes.TryGetValue(path[0], out var s) && s.Streets.Count > 1;
        bool trimEnd = nodes.TryGetValue(path[^1], out var e) && e.Streets.Count > 1;
        var data = StreetMesher.Strip(spline, gfx.NumSegments, gfx.Width, gfx.TexStretch, trimStart, trimEnd, g.HeightAt);
        var material = materials[r.Spawn.Type == StreetType.Upgraded ? 1 : 0];
        r.Node = Place(r.Node, $"Street {r.Spawn.Id}", data, material);
        if (r.Node is not null)
        {
            r.Node.SetMeta("owner", r.Spawn.Owner);
            r.Node.SetMeta("street_type", (int)r.Spawn.Type);
        }
    }

    void RebuildCrossing(MapPos cell, FlagNode node)
    {
        if (map is null || Root is null || gfx is null) return;
        var g = map.Geometry;
        var data = StreetMesher.Crossing(g.CellCenter(cell), gfx.CrossingRadius, g.HeightAt, WaterDirections(cell, node));
        node.Node = Place(node.Node, $"Crossing {cell}", data, materials[node.Kind1 ? 3 : 2]);
    }

    // the hex directions in which a water street leaves the node (StreetFlagNode +0x40 streets[direction], the direction to the
    // street's second or second-to-last cell, CStreet::GetDirectionToPathPoint S 006ccd70)
    int WaterDirections(MapPos cell, FlagNode node)
    {
        int mask = 0;
        foreach (var id in node.Streets)
        {
            if (!streets.TryGetValue(id, out var r) || r.Spawn.Type != StreetType.Water) continue;
            var path = r.Spawn.Path;
            var next = path[0] == cell ? path[1] : path[^2];
            for (int dir = 0; dir < HexGrid.Directions; dir++)
                if (HexGrid.Step(cell, dir) == next) mask |= 1 << dir;
        }
        return mask;
    }

    void RebuildDoor(DoorRecord d)
    {
        if (map is null || Root is null || gfx is null) return;
        var g = map.Geometry;
        var from = g.CellCenter(d.Spawn.Flag);
        var to = g.CellCenter(d.Spawn.Anchor);
        var data = StreetMesher.Straight(from, to, StreetMesher.GroundNormal(from.X, from.Z, g.HeightAt),
            StreetMesher.GroundNormal(to.X, to.Z, g.HeightAt), gfx.Width, gfx.TexStretch, g.HeightAt);
        d.Node = Place(d.Node, $"DoorPath {d.Spawn.Building}", data, materials[0]);
        if (d.Node is not null) d.Node.SetMeta("owner", d.Spawn.Owner);
        ApplyHidden(d);
    }

    MeshInstance3D? Place(MeshInstance3D? node, string name, StreetMeshData data, Material? material)
    {
        if (material is null || data.IsEmpty)
        {
            node?.QueueFree();
            return null;
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = data.Positions.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = data.Normals.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = data.Uvs.ToArray();
        arrays[(int)Mesh.ArrayType.Tangent] = data.Tangents.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = data.Indices.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, material);
        if (node is null)
        {
            node = new MeshInstance3D { Name = name, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            Root!.AddChild(node);
        }
        node.Mesh = mesh;
        return node;
    }
}

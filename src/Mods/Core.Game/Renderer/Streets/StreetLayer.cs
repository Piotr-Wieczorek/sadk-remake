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
/// after its id) and one per flag node with streets (a crossing, named after its cell), built on the CPU when a street is
/// added, removed, upgraded or the terrain under it changes, static otherwise. Streets of type 0 draw with
/// <c>texture0</c>/<c>normal0</c>, upgraded ones with set 1; a crossing is kind 1 once any of its streets is (it stays so);
/// the order is the original's pass: kind-1 streets, kind-0 streets, kind-1 crossings, kind-0 crossings. The original's
/// configuration (<c>graphics.xml &lt;Street&gt;</c>) and its effect file through the shader map (<c>street_shader.fx</c>).
/// Water streets (type 2: buoy chains) and sea routes are not drawn yet.
/// </summary>
public sealed class StreetLayer : IMapLayer, IStreetSink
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

    readonly Dictionary<long, StreetRecord> streets = new();
    readonly Dictionary<MapPos, FlagNode> nodes = new();
    readonly List<string> log = new();
    readonly ShaderMaterial?[] materials = new ShaderMaterial?[4];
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

    public void Show(MapRenderer renderer, MapData map)
    {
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
        if (Root is not null)
        {
            Root.GetParent()?.RemoveChild(Root);
            Root.QueueFree();
            Root = null;
        }
        Array.Clear(materials);
        map = null;
        skippedWater = 0;
    }

    public void Report(List<string> lines)
    {
        lines.Add($"streets: {streets.Count}, crossings: {nodes.Count(n => n.Value.Streets.Count > 0)}" +
                  (skippedWater > 0 ? $", {skippedWater} water streets not drawn" : ""));
        lines.AddRange(log);
    }

    // ── IStreetSink ───────────────────────────────────────────────────────────────────────────────────────────────

    public void Add(StreetSpawn street)
    {
        if (map is null || Root is null || street.Path.Count < 2 || streets.ContainsKey(street.Id)) return;
        if (street.Type is StreetType.Water or StreetType.Sea)
        {
            skippedWater++;
            return;
        }
        var r = new StreetRecord(street);
        streets[street.Id] = r;
        // StreetSet::AttachFlagNodes S 0069eeb0: the node on the first and the last cell, made by the first street ending there
        foreach (var cell in new[] { street.Path[0], street.Path[^1] })
        {
            if (!nodes.TryGetValue(cell, out var node)) nodes[cell] = node = new FlagNode();
            node.Streets.Add(street.Id);
            if (street.Type == StreetType.Upgraded) node.Kind1 = true;
        }
        Rebuild(r);
        RefreshNodes(street.Path[0], street.Path[^1], street.Id);
    }

    public void Remove(long id)
    {
        if (!streets.Remove(id, out var r)) return;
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
        var data = StreetMesher.Crossing(g.CellCenter(cell), gfx.CrossingRadius, g.HeightAt);
        node.Node = Place(node.Node, $"Crossing {cell}", data, materials[node.Kind1 ? 3 : 2]);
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

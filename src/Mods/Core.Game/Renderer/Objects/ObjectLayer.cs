using Sadk.Engine.Content;
using Godot;

namespace Core.Game.Rendering.Objects;

/// <summary>
/// A map object's render object (docs/remake/renderer.md §4.1): identity, landscape element and render kind, its
/// visual (null for an element with <c>meshType="none"</c>, which is placed but never drawn), its transform and instance
/// data, its region, and the batches holding its slots.
/// </summary>
public sealed class MapObjectRecord
{
    public required ObjectId Id { get; init; }
    public required string Element { get; init; }
    public required string Kind { get; init; }
    public ObjectVisual? Visual { get; init; }

    /// <summary>
    /// Where the object comes from ("Doodad 12" while the map provides the objects).
    /// </summary>
    public string Source { get; init; } = "";

    public Transform3D Transform { get; internal set; }
    public (int X, int Y) Region { get; internal set; }

    /// <summary>
    /// <c>COLOR</c> of the instance (renderer.md §7.4): rgb owner colour, a level fade.
    /// </summary>
    public Color Colour { get; internal set; } = Colors.White;

    /// <summary>
    /// <c>INSTANCE_CUSTOM</c> (renderer.md §7.4): x growth, y fall angle or sway phase, z flags, w free.
    /// </summary>
    public Color Custom { get; internal set; } = new(1, 0, 0, 0);

    internal ObjectBatch? Batch, ShadowBatch;
}

/// <summary>
/// core.game's map objects layer (docs/remake/renderer.md §4, §12): the map's deposits, doodads, spawns, harbour places
/// and sea route buoys, placed as the original's MapObjLayer places them, in a render object table keyed by
/// <see cref="ObjectId"/>, drawn in region batches with stable slots, with a proxy node per region (§4.6). Objects are
/// added, removed and changed one by one without rebuilding any batch, so the simulation's events (and a map editor)
/// drive it the same way the map's initial objects do:
/// <code><![CDATA[
/// var objects = renderer.Layer<ObjectLayer>()!;
/// objects.AddObject(id, "a_tree_birch01", transform);
/// objects.UpdateObject(id, newTransform);
/// objects.RemoveObject(id);
/// ]]></code>
/// Changes reach the GPU once per frame, batch by batch. Everything about how an element is drawn comes from data:
/// <c>map_objects.xml</c>, <c>shaders/fx-map.xml</c> and <c>visuals/map-objects.xml</c>. Animals are characters and come
/// with the GPU skinning (renderer.md §9); they are not drawn here.
/// </summary>
public sealed class ObjectLayer : IMapLayer
{
    readonly Dictionary<ObjectId, MapObjectRecord> records = new();
    readonly Dictionary<(ObjectVisual Visual, (int, int) Region, bool Shadow), ObjectBatch> batches = new();
    readonly Dictionary<(int, int), MapObjectRegion> regions = new();
    readonly Dictionary<ObjectId, MapObjectNode> inspected = new();
    MapRenderer? renderer;
    MapData? map;
    ObjectVisuals? visuals;
    MapObjectVisuals? objectVisuals;
    int regionBlocks = 1;
    bool blendedFoliage;
    int placed;
    float sortedYaw = float.NaN;
    bool regionsDirty, mirrorDirty;

    public string Name => "core.game.objects";

    /// <summary>
    /// The proxy nodes' root (<c>Objects</c>, a child of the renderer while a map is shown).
    /// </summary>
    public Node3D? Root { get; private set; }

    /// <summary>
    /// Objects that were not added, by landscape element or gfx name, with their counts.
    /// </summary>
    public Dictionary<string, int> Missing { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// What could not be drawn and why (elements, models, textures, shaders), each once.
    /// </summary>
    public IReadOnlyList<string> Log => visuals?.Log ?? (IReadOnlyList<string>)Array.Empty<string>();

    public int Count => records.Count;
    public IEnumerable<MapObjectRecord> Records => records.Values;
    public int BatchCount => batches.Count;
    public int RegionCount => regions.Count;

    public void Show(MapRenderer renderer, MapData map)
    {
        this.renderer = renderer;
        this.map = map;
        var rc = renderer.Context;
        blendedFoliage = renderer.Settings.BlendedFoliage;
        regionBlocks = Math.Max(1, renderer.Settings.RegionBlocks);
        objectVisuals = MapObjectVisuals.Parse(rc.Document("visuals/map-objects.xml"));
        visuals = new ObjectVisuals(rc, map.Settings, ShaderMap.Parse(rc.Document("shaders/fx-map.xml")), objectVisuals, blendedFoliage,
            renderer.Settings.Reflections);
        Root = new Node3D { Name = "Objects" };
        renderer.AddChild(Root);

        var registry = map.Registry;
        string? Gfx<T>(string kind, int id, Func<T, string> gfx) where T : class =>
            registry.TryGetByOriginalId(kind, id, out var e) && e.Definition is T d ? gfx(d) : null;
        var names = new PlacementNames(
            id => Gfx<DepositDef>(BaseKinds.Deposit, id, d => d.GfxName),
            id => Gfx<DoodadDef>(BaseKinds.Doodad, id, d => d.GfxName),
            id => Gfx<SpawnPointTypeDef>(BaseKinds.SpawnPointType, id, d => d.GfxName),
            objectVisuals.Fixed("seaRouteEnd"), objectVisuals.Fixed("harbor"));
        var g = map.Geometry;
        var grid = new PlacementGrid(map.Map.VertexWidth, map.Map.VertexHeight, g.StepX, g.StepZ, g.OriginX, g.OriginZ, g.WaterY, g.HeightAt);
        var result = MapObjectPlacement.Place(map.Map, map.Settings.Elements, names, grid, map.Settings.StreetWidth);
        foreach (var (name, count) in result.Missing) Missing[name] = Missing.GetValueOrDefault(name) + count;
        placed = result.Objects.Count;
        foreach (var o in result.Objects)
        {
            // D3DX RotationY(yaw) in the left-handed world is a turn by -yaw about Godot's y; the scale is in the model's axes
            var basis = new Basis(Vector3.Up, -o.Yaw) * Basis.FromScale(new Vector3(o.ScaleX, o.ScaleY, o.ScaleZ));
            AddObject(o.Id, o.Element, new Transform3D(basis, new Vector3(o.X, o.Y, o.Z)), $"{o.List} {o.Index}");
        }
    }

    public void Clear()
    {
        foreach (var b in batches.Values) b.Free();
        batches.Clear();
        visuals?.Free();
        visuals = null;
        records.Clear();
        inspected.Clear();
        regions.Clear();
        Missing.Clear();
        if (Root is not null)
        {
            Root.GetParent()?.RemoveChild(Root);
            Root.Free();
            Root = null;
        }
        renderer?.Mirror.Remove(this);
        sortedYaw = float.NaN;
        map = null;
    }

    public void Frame(double delta)
    {
        if (renderer is null || map is null) return;
        SortBlended(-renderer.Camera.GlobalTransform.Basis.Z);
        var scenario = renderer.GetWorld3D().Scenario;
        foreach (var b in batches.Values) b.Flush(scenario);
        if (regionsDirty) RefreshRegions();
        if (mirrorDirty) RequestMirror();
    }

    public void ApplySettings()
    {
        // what changes the batches rebuilds them
        if (renderer is null || map is null) return;
        // a new reflection mode swaps the reflecting materials' shaders
        visuals?.ApplyReflections(renderer.Settings.Reflections);
        if (renderer.Settings.BlendedFoliage == blendedFoliage && Math.Max(1, renderer.Settings.RegionBlocks) == regionBlocks) return;
        var (r, m) = (renderer, map);
        Clear();
        Show(r, m);
    }

    public void Report(List<string> lines)
    {
        if (map is null) return;
        int drawn = records.Values.Count(r => r.Visual is not null);
        lines.Add($"map objects: {placed} placed, {drawn} drawn in {batches.Count} batches over {regions.Count} regions"
                  + $", {records.Count - drawn} without a mesh (meshType none)");
        lines.Add("  by kind: " + string.Join(", ", records.Values.GroupBy(r => r.Kind).OrderBy(k => k.Key, StringComparer.Ordinal)
            .Select(k => $"{k.Key} {k.Count()}")));
        if (Missing.Count > 0)
            lines.Add("  not drawn: " + string.Join(", ", Missing.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal)
                .Select(k => $"{k.Key} ×{k.Value}")));
        foreach (var l in Log) lines.Add("  " + l);
    }

    public MapObjectRecord? Get(ObjectId id) => records.GetValueOrDefault(id);

    /// <summary>
    /// Adds an object drawn by a landscape element. False when no map is shown, the id is taken or the element cannot
    /// be drawn (the reason is in <see cref="Log"/>, the element counted in <see cref="Missing"/>). An element with
    /// <c>meshType="none"</c> gets a render object without batch slots.
    /// </summary>
    public bool AddObject(ObjectId id, string element, Transform3D transform, string source = "")
    {
        if (map is null || visuals is null || records.ContainsKey(id)) return false;
        bool none = map.Settings.Elements.TryGetValue(element, out var e) && e.MeshNone;
        var visual = none ? null : visuals.Get(element);
        if (!none && visual is null)
        {
            Missing[element] = Missing.GetValueOrDefault(element) + 1;
            return false;
        }
        var r = new MapObjectRecord
        {
            Id = id, Element = element, Visual = visual, Source = source,
            Kind = visual?.Kind ?? objectVisuals?.KindOfType(e?.Type) ?? ShaderMap.PlainKind,
        };
        records[id] = r;
        Place(r, transform);
        return true;
    }

    /// <summary>
    /// Removes an object; false when there is none with this id.
    /// </summary>
    public bool RemoveObject(ObjectId id)
    {
        if (!records.Remove(id, out var r)) return false;
        Unslot(r);
        Release(id);
        regionsDirty = true;
        return true;
    }

    /// <summary>
    /// Moves an object; it changes batch when it crosses into another region.
    /// </summary>
    public bool UpdateObject(ObjectId id, Transform3D transform)
    {
        if (!records.TryGetValue(id, out var r)) return false;
        if (RegionOf(transform.Origin) != r.Region)
        {
            Unslot(r);
            Place(r, transform);
        }
        else
        {
            r.Transform = transform;
            r.Batch?.Update(id, transform, r.Colour, r.Custom);
            r.ShadowBatch?.Update(id, transform, r.Colour, r.Custom);
            if (r.Visual?.Fx.Mirror == true) mirrorDirty = true;
        }
        if (inspected.TryGetValue(id, out var node)) PutNode(node, r);
        return true;
    }

    /// <summary>
    /// Changes an object's instance data (renderer.md §7.4).
    /// </summary>
    public bool UpdateObject(ObjectId id, Color colour, Color custom)
    {
        if (!records.TryGetValue(id, out var r)) return false;
        r.Colour = colour;
        r.Custom = custom;
        r.Batch?.Update(id, r.Transform, colour, custom);
        r.ShadowBatch?.Update(id, r.Transform, colour, custom);
        return true;
    }

    /// <summary>
    /// The node of one object, made under its region's proxy on first call (renderer.md §4.6); null when there is no
    /// such object.
    /// </summary>
    public MapObjectNode? Inspect(ObjectId id)
    {
        if (inspected.TryGetValue(id, out var n)) return n;
        if (!records.TryGetValue(id, out var r)) return null;
        n = new MapObjectNode
        {
            Name = $"Object {id}", Entity = id.Entity, Sub = id.Sub, Element = r.Element, Kind = r.Kind, Source = r.Source,
        };
        PutNode(n, r);
        inspected[id] = n;
        return n;
    }

    /// <summary>
    /// Frees an inspected object's node.
    /// </summary>
    public void Release(ObjectId id)
    {
        if (!inspected.Remove(id, out var n)) return;
        n.GetParent()?.RemoveChild(n);
        n.Free();
    }

    // the node under its region's proxy, at the object's transform (the proxies sit at their region's centre, unturned)
    void PutNode(MapObjectNode n, MapObjectRecord r)
    {
        var region = RegionNode(r.Region);
        if (n.GetParent() != region)
        {
            n.GetParent()?.RemoveChild(n);
            region.AddChild(n);
        }
        n.Transform = new Transform3D(r.Transform.Basis, r.Transform.Origin - region.Position);
    }

    void Place(MapObjectRecord r, Transform3D transform)
    {
        r.Transform = transform;
        r.Region = RegionOf(transform.Origin);
        if (r.Visual is { } v)
        {
            r.Batch = BatchOf(v, r.Region, false);
            r.Batch.Add(r.Id, transform, r.Colour, r.Custom);
            if (v.ShadowMesh.IsValid)
            {
                r.ShadowBatch = BatchOf(v, r.Region, true);
                r.ShadowBatch.Add(r.Id, transform, r.Colour, r.Custom);
            }
            if (v.Fx.Mirror) mirrorDirty = true;
        }
        RegionNode(r.Region);
        regionsDirty = true;
    }

    void Unslot(MapObjectRecord r)
    {
        Take(r.Batch);
        Take(r.ShadowBatch);
        r.Batch = r.ShadowBatch = null;
        if (r.Visual?.Fx.Mirror == true) mirrorDirty = true;

        void Take(ObjectBatch? b)
        {
            if (b is null) return;
            b.Remove(r.Id);
            if (b.Count > 0) return;
            b.Free();
            batches.Remove((b.Visual, b.Region, b.ShadowOnly));
        }
    }

    ObjectBatch BatchOf(ObjectVisual v, (int, int) region, bool shadow)
    {
        if (!batches.TryGetValue((v, region, shadow), out var b))
            batches[(v, region, shadow)] = b = new ObjectBatch(v, region, shadow);
        return b;
    }

    /// <summary>
    /// The region of a Godot position: its terrain block (4 × 4 cells = 16 × 16 vertex steps) divided by the region size.
    /// </summary>
    (int X, int Y) RegionOf(Vector3 p)
    {
        var g = map!.Geometry;
        int bx = (int)MathF.Floor((p.X - g.OriginX) / (16 * g.StepX));
        int by = (int)MathF.Floor((-p.Z - g.OriginZ) / (16 * g.StepZ));
        return (Math.Max(0, bx) / regionBlocks, Math.Max(0, by) / regionBlocks);
    }

    MapObjectRegion RegionNode((int X, int Y) region)
    {
        if (regions.TryGetValue(region, out var n)) return n;
        var g = map!.Geometry;
        float side = regionBlocks * 16;
        n = new MapObjectRegion
        {
            Name = $"Region {region.X}_{region.Y}", Region = new Vector2I(region.X, region.Y),
            Position = new Vector3(g.OriginX + (region.X + 0.5f) * side * g.StepX, 0, -(g.OriginZ + (region.Y + 0.5f) * side * g.StepZ)),
        };
        Root!.AddChild(n);
        regions[region] = n;
        return n;
    }

    void RefreshRegions()
    {
        regionsDirty = false;
        var byRegion = records.Values.GroupBy(r => r.Region).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var (key, node) in regions)
        {
            var inRegion = byRegion.GetValueOrDefault(key) ?? new List<MapObjectRecord>();
            node.Objects = inRegion.Count;
            node.Batches = batches.Keys.Count(k => k.Region == key);
            node.Elements = inRegion.GroupBy(r => r.Element).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => $"{g.Key}: {g.Count()}").ToArray();
        }
    }

    /// <summary>
    /// Asks the renderer for the mirror picture over the batches whose shaders read it (shader map <c>mirror="true"</c>).
    /// </summary>
    void RequestMirror()
    {
        mirrorDirty = false;
        var boxes = batches.Values.Where(b => b.Visual.Fx.Mirror && !b.ShadowOnly && b.Count > 0).Select(b => b.Box).ToList();
        renderer!.Mirror.Set(this, boxes);
    }

    /// <summary>
    /// Reorders every blended batch when the view direction has turned by more than about 10° since the last sort: a
    /// few thousand instances sorted and uploaded, no work while the camera only moves or zooms (the remake's own
    /// threshold).
    /// </summary>
    void SortBlended(Vector3 forward)
    {
        var f = new Vector2(forward.X, forward.Z);
        if (f.LengthSquared() < 1e-6f) return;
        float yaw = MathF.Atan2(f.Y, f.X);
        if (!float.IsNaN(sortedYaw) && MathF.Abs(Mathf.AngleDifference(sortedYaw, yaw)) < 0.17f) return;
        sortedYaw = yaw;
        f = f.Normalized();
        foreach (var b in batches.Values)
            if (b.Visual.Blended && !b.ShadowOnly) b.SortBackToFront(f);
    }
}

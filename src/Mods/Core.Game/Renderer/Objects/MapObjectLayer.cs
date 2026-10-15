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
    /// Where the object comes from ("doodad 12" while the map provides the objects).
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
/// The map objects of a renderer (docs/remake/renderer.md §4, §12): the render object table keyed by
/// <see cref="ObjectId"/>, the region batches with stable slots, and the proxy nodes per region (§4.6). Objects are added,
/// removed and changed one by one without rebuilding any batch, so the simulation's events (and a map editor) drive
/// it the same way the map's initial objects do:
/// <code><![CDATA[
/// var objects = renderer.Objects!;
/// objects.AddObject(id, "a_tree_birch01", transform);
/// objects.UpdateObject(id, newTransform);
/// objects.RemoveObject(id);
/// ]]></code>
/// Changes reach the GPU once per frame, batch by batch.
/// </summary>
public sealed class MapObjectLayer
{
    readonly MapRenderer renderer;
    readonly MapData map;
    readonly ObjectVisuals visuals;
    readonly int regionBlocks;
    readonly Dictionary<ObjectId, MapObjectRecord> records = new();
    readonly Dictionary<(ObjectVisual Visual, (int, int) Region, bool Shadow), ObjectBatch> batches = new();
    readonly Dictionary<(int, int), MapObjectRegion> regions = new();
    readonly Dictionary<ObjectId, MapObjectNode> inspected = new();
    float sortedYaw = float.NaN;
    bool regionsDirty;

    /// <summary>
    /// The proxy nodes' root (<c>Objects</c>, a child of the renderer).
    /// </summary>
    public Node3D Root { get; } = new() { Name = "Objects" };

    /// <summary>
    /// Objects that were not added, by landscape element or gfx name, with their counts.
    /// </summary>
    public Dictionary<string, int> Missing { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// What could not be drawn and why (elements, models, textures, shaders), each once.
    /// </summary>
    public IReadOnlyList<string> Log => visuals.Log;

    public int Count => records.Count;
    public IEnumerable<MapObjectRecord> Records => records.Values;
    public int BatchCount => batches.Count;
    public int RegionCount => regions.Count;

    /// <param name="renderer">the renderer the objects belong to</param>
    /// <param name="map">the map (its geometry decides the regions)</param>
    /// <param name="visuals">the resolver of landscape elements</param>
    /// <param name="regionBlocks">the side of a region in terrain blocks of 4 × 4 cells (renderer.md §4.3)</param>
    public MapObjectLayer(MapRenderer renderer, MapData map, ObjectVisuals visuals, int regionBlocks)
    {
        this.renderer = renderer;
        this.map = map;
        this.visuals = visuals;
        this.regionBlocks = Math.Max(1, regionBlocks);
    }

    public MapObjectRecord? Get(ObjectId id) => records.GetValueOrDefault(id);

    /// <summary>
    /// Adds an object drawn by a landscape element. False when the id is taken or the element cannot be drawn (the
    /// reason is in <see cref="Log"/>, the element counted in <see cref="Missing"/>). An element with
    /// <c>meshType="none"</c> gets a render object without batch slots.
    /// </summary>
    public bool AddObject(ObjectId id, string element, Transform3D transform, string source = "")
    {
        if (records.ContainsKey(id)) return false;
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
            Kind = visual?.Kind ?? ShaderMap.KindOfType(e?.Type) ?? "mapobject.plain",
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
        var region = RegionOf(transform.Origin);
        if (region != r.Region)
        {
            Unslot(r);
            Place(r, transform);
        }
        else
        {
            r.Transform = transform;
            r.Batch?.Update(id, transform, r.Colour, r.Custom);
            r.ShadowBatch?.Update(id, transform, r.Colour, r.Custom);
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

    /// <summary>
    /// Once per frame: orders the blended batches when the view has turned, uploads changed batches, refreshes the
    /// region proxies' figures.
    /// </summary>
    /// <param name="cameraForward">the main camera's view direction</param>
    /// <param name="scenario">the scenario the batches draw in</param>
    public void Frame(Vector3 cameraForward, Rid scenario)
    {
        SortBlended(cameraForward);
        foreach (var b in batches.Values) b.Flush(scenario);
        if (regionsDirty) RefreshRegions();
    }

    /// <summary>
    /// Frees the batches, the visuals and the proxy nodes.
    /// </summary>
    public void Free()
    {
        foreach (var b in batches.Values) b.Free();
        batches.Clear();
        visuals.Free();
        records.Clear();
        inspected.Clear();
        regions.Clear();
        Root.GetParent()?.RemoveChild(Root);
        Root.Free();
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
        }
        RegionNode(r.Region);
        regionsDirty = true;
    }

    void Unslot(MapObjectRecord r)
    {
        Take(r.Batch);
        Take(r.ShadowBatch);
        r.Batch = r.ShadowBatch = null;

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
        var g = map.Geometry;
        int bx = (int)MathF.Floor((p.X - g.OriginX) / (16 * g.StepX));
        int by = (int)MathF.Floor((-p.Z - g.OriginZ) / (16 * g.StepZ));
        return (Math.Max(0, bx) / regionBlocks, Math.Max(0, by) / regionBlocks);
    }

    MapObjectRegion RegionNode((int X, int Y) region)
    {
        if (regions.TryGetValue(region, out var n)) return n;
        var g = map.Geometry;
        float side = regionBlocks * 16;
        n = new MapObjectRegion
        {
            Name = $"Region {region.X}_{region.Y}", Region = new Vector2I(region.X, region.Y),
            Position = new Vector3(g.OriginX + (region.X + 0.5f) * side * g.StepX, 0, -(g.OriginZ + (region.Y + 0.5f) * side * g.StepZ)),
        };
        Root.AddChild(n);
        regions[region] = n;
        return n;
    }

    void RefreshRegions()
    {
        regionsDirty = false;
        foreach (var (key, node) in regions)
        {
            var inRegion = records.Values.Where(r => r.Region == key).ToList();
            node.Objects = inRegion.Count;
            node.Batches = batches.Keys.Count(k => k.Region == key);
            node.Elements = inRegion.GroupBy(r => r.Element).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => $"{g.Key}: {g.Count()}").ToArray();
        }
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

using System.Diagnostics;
using Core.Game.Rendering.Buildings;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Godot;

namespace Core.Game.Rendering.Objects;

/// <summary>
/// A map object's render object (docs/remake/renderer.md §4.1): identity, landscape element and render kind, its
/// visual (null for an element with <c>meshType="none"</c>, which is placed but never drawn), its transform and instance
/// data, its region, the batches it belongs to, and its visibility (§4.7).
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

    /// <summary>
    /// Its visibility as its notifier reports it (renderer.md §4.7); null for an object without a visual, and for every
    /// object while the switch <c>RenderSettings.ObjectVisibility</c> is off (then drawn whenever it has a visual).
    /// </summary>
    public ObjectView? View { get; internal set; }

    internal ObjectBatch? Batch, ShadowBatch;

    // its visibility notifier and the notifier's instance in the world's scenario (renderer.md §4.7)
    internal Rid Notifier, NotifierInstance;
}

/// <summary>
/// core.game's map objects layer (docs/remake/renderer.md §4, §12): the map's deposits, doodads, spawns, harbour places
/// and sea route buoys, placed as the original's MapObjLayer places them, from the map's lists (the map view) or from the
/// simulation's entity events (a match, <see cref="MapData.Objects"/>), in a render object table keyed by
/// <see cref="ObjectId"/>, drawn in region batches with stable slots, with a proxy node per region (§4.6). Objects are
/// added, removed and changed one by one without rebuilding any batch, so the simulation's events (and a map editor)
/// drive it the same way the map's initial objects do:
/// <code><![CDATA[
/// var objects = renderer.Layer<ObjectLayer>()!;
/// objects.AddObject(id, "a_tree_birch01", transform);
/// objects.UpdateObject(id, newTransform);
/// objects.RemoveObject(id);
/// ]]></code>
/// Changes reach the GPU once per frame, batch by batch. Every drawn object has a Godot visibility notifier (the
/// rendering server's, as objects have no node each): out of view of every camera its slots leave its batches, so it is
/// not drawn at all, and they return when it comes back (§4.7). Everything about how an element is drawn comes from data:
/// <c>map_objects.xml</c>, <c>shaders/fx-map.xml</c> and <c>visuals/map-objects.xml</c>. An object whose element type has a
/// ground decal there (<see cref="MapObjectVisuals.GroundDecalOf"/>: the harbour places' plots, <c>Harborplace</c>
/// S 006db7a0) gets it laid on the terrain under it, drawn with the buildings' ground decals whether the object has a mesh
/// or not (<see cref="HouseDecalSet{TKey}"/>). Animals are characters and come with the GPU skinning (renderer.md §9);
/// they are not drawn here.
/// </summary>
public sealed class ObjectLayer : IMapLayer, IMapChangeListener
{
    readonly Dictionary<ObjectId, MapObjectRecord> records = new();
    readonly Dictionary<(ObjectVisual Visual, (int, int) Region, bool Shadow), ObjectBatch> batches = new();
    readonly Dictionary<(int, int), MapObjectRegion> regions = new();
    readonly Dictionary<ObjectId, MapObjectNode> inspected = new();
    // notifiers not yet in the world's scenario (it is known once the renderer is in the tree), and objects whose
    // notifier has not answered yet
    readonly List<MapObjectRecord> unplaced = new(), unsettled = new();
    MapRenderer? renderer;
    MapData? map;
    MapObjectPlacer? placer;
    IMapObjectSource? source;
    ObjectVisuals? visuals;
    MapObjectVisuals? objectVisuals;
    // the ground decals of the objects whose type has one, and the terrain block each owner is attached to
    HouseDecalSet<ObjectId>? decals;
    readonly Dictionary<ObjectId, (int X, int Y)> decalBlocks = new();
    readonly List<string> decalLog = new();
    int regionBlocks = 1;
    bool blendedFoliage, useVisibility;
    // the ground's baked occlusion, told what each object occludes (renderer.md §25 item 1)
    Terrain.GroundOcclusionLayer? occlusion;
    const string OcclusionSource = "objects";
    // the terrain surface the objects were placed on (the terrain layer sets it from the terrain detail)
    Terrain.SurfaceMode heightMode;
    int placed;
    float sortedYaw = float.NaN;
    Vector2 sortedDirection;
    bool regionsDirty, mirrorDirty;
    // the direction the sunlight travels that the notifier boxes were made for
    Vector3 lightTravel;
    // this frame's visibility changes, batch uploads and bookkeeping time (Stopwatch ticks), for the statistics
    int changes, uploads;
    long bookkeeping;
    // holds of every object in its batches (HoldAll): while one is held the notifiers' reports wait
    int holds;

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
        heightMode = map.Geometry.HeightMode;
        regionBlocks = Math.Max(1, renderer.Settings.RegionBlocks);
        useVisibility = renderer.Settings.ObjectVisibility;
        objectVisuals = MapObjectVisuals.Parse(rc.Document("visuals/map-objects.xml"));
        visuals = new ObjectVisuals(rc, map.Settings, ShaderMap.Parse(rc.Document("shaders/fx-map.xml")), objectVisuals, blendedFoliage,
            renderer.Settings.Reflections);
        Root = new Node3D { Name = "Objects" };
        renderer.AddChild(Root);
        occlusion = renderer.Layer<Terrain.GroundOcclusionLayer>();
        lightTravel = LightTravel();
        // the decals take the buildings' decal shader: the original draws them in the same HouseDecalRenderer
        decals = new HouseDecalSet<ObjectId>(rc, map, Root, BuildingLooks.Parse(rc.Document("visuals/buildings.xml")).DecalShader,
            renderer.Settings.TerrainDetail, renderer.Settings.DecalClip, decalLog.Add);

        var registry = map.Registry;
        string? Gfx<T>(string kind, int id, Func<T, string> gfx) where T : class =>
            registry.TryGetByOriginalId(kind, id, out var e) && e.Definition is T d ? gfx(d) : null;
        var names = new PlacementNames(
            id => Gfx<DepositDef>(BaseKinds.Deposit, id, d => d.GfxName),
            id => Gfx<DoodadDef>(BaseKinds.Doodad, id, d => d.GfxName),
            id => Gfx<SpawnPointTypeDef>(BaseKinds.SpawnPointType, id, d => d.GfxName),
            objectVisuals.Fixed("seaRouteEnd"), objectVisuals.Fixed("harbor"), objectVisuals.Fixed("flag"), objectVisuals.Fixed("harborFlag"));
        var g = map.Geometry;
        var grid = new PlacementGrid(map.Map.VertexWidth, map.Map.VertexHeight, g.StepX, g.StepZ, g.OriginX, g.OriginZ, g.WaterY, g.HeightAt);
        // the objects: the simulation's (a match) or the map's own lists (the map view), placed in their order with one
        // stream of draws; a source's later changes come one by one
        placer = new MapObjectPlacer(map.Settings.Elements, names, grid, map.Settings.StreetWidth, Missing);
        source = map.Objects;
        foreach (var r in source?.Current ?? MapObjectPlacement.Requests(map.Map)) Put(r);
        if (source is not null)
        {
            source.Added += Put;
            source.Removed += Take;
        }
    }

    // a request placed and added
    void Put(PlacementRequest request)
    {
        if (placer?.Place(request) is not { } o) return;
        placed++;
        // D3DX RotationY(yaw) in the left-handed world is a turn by -yaw about Godot's y; the scale is in the model's axes
        var basis = new Basis(Vector3.Up, -o.Yaw) * Basis.FromScale(new Vector3(o.ScaleX, o.ScaleY, o.ScaleZ));
        // an owned object (a flag) carries its owner's colour in COLOR (S 00682ca0: Player::GetColorEntry)
        Color? colour = request.Owner >= 0 && source is not null ? source.ColourOf(request.Owner) : null;
        AddObject(o.Id, o.Element, new Transform3D(basis, new Vector3(o.X, o.Y, o.Z)), $"{o.List} {o.Index}", colour,
            new FinePos(request.Vx, request.Vy));
    }

    void Take(ObjectId id)
    {
        if (RemoveObject(id)) placed--;
    }

    public void Clear()
    {
        if (source is not null)
        {
            source.Added -= Put;
            source.Removed -= Take;
            source = null;
        }
        placer = null;
        placed = 0;
        occlusion?.RemoveOccluders(OcclusionSource);
        occlusion = null;
        decals?.Clear();
        decals = null;
        decalBlocks.Clear();
        decalLog.Clear();
        foreach (var r in records.Values) FreeNotifier(r);
        unplaced.Clear();
        unsettled.Clear();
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
        long start = Stopwatch.GetTimestamp();
        var scenario = renderer.GetWorld3D().Scenario;
        FollowLight();
        PlaceNotifiers(scenario);
        SettleViews();
        SortBlended(-renderer.Camera.GlobalTransform.Basis.Z);
        decals?.Finish();
        foreach (var b in batches.Values)
            if (b.Flush(scenario)) uploads++;
        if (regionsDirty) RefreshRegions();
        if (mirrorDirty) RequestMirror();
        bookkeeping += Stopwatch.GetTimestamp() - start;
    }

    // the map objects cast while the shadow mask has their bit (ShadowCasters.Objects, S 006884a0)
    bool ShadowsAllowed => ShadowCasters.Casts(renderer?.Settings.ShadowQuality ?? ShadowCasters.MaxLevel, ShadowCasters.Objects);

    public void ApplySettings()
    {
        // what changes the batches rebuilds them
        if (renderer is null || map is null) return;
        bool shadows = ShadowsAllowed;
        foreach (var b in batches.Values) b.ShadowsAllowed = shadows;
        // a new reflection mode swaps the reflecting materials' shaders
        visuals?.ApplyReflections(renderer.Settings.Reflections);
        // another terrain detail draws another surface, another clip mode cuts them otherwise: the decals are laid again
        decals?.SetGround(renderer.Settings.TerrainDetail, renderer.Settings.DecalClip);
        if (renderer.Settings.BlendedFoliage == blendedFoliage && Math.Max(1, renderer.Settings.RegionBlocks) == regionBlocks
            && renderer.Settings.ObjectVisibility == useVisibility && map.Geometry.HeightMode == heightMode) return;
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
        var (withVisual, inView, inBatches) = Visibility();
        lines.Add(useVisibility
            ? $"  visibility (a notifier each, renderer.md §4.7): {inView} of {withVisual} in view, {inBatches} in batches"
              + (unsettled.Count + unplaced.Count > 0 ? $", {unsettled.Count + unplaced.Count} not answered yet" : "")
            : $"  visibility: off, all {inBatches} in batches");
        lines.Add("  by kind: " + string.Join(", ", records.Values.GroupBy(r => r.Kind).OrderBy(k => k.Key, StringComparer.Ordinal)
            .Select(k => $"{k.Key} {k.Count()}")));
        if (Missing.Count > 0)
            lines.Add("  not drawn: " + string.Join(", ", Missing.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal)
                .Select(k => $"{k.Key} ×{k.Value}")));
        if (decals is not null)
        {
            var (laid, ms) = decals.Laid;
            lines.Add($"  ground decals: {decals.Count} objects with one, {laid} laid in {ms:0.0} ms");
        }
        foreach (var l in Log) lines.Add("  " + l);
        foreach (var l in decalLog) lines.Add("  " + l);
    }

    /// <summary>
    /// The objects with a visual, those their notifier reports in view (none while the switch is off), and those in their
    /// batches (drawn) now.
    /// </summary>
    public (int WithVisual, int InView, int InBatches) Visibility()
    {
        int withVisual = 0, inView = 0, drawn = 0;
        foreach (var r in records.Values)
        {
            if (r.Visual is null) continue;
            withVisual++;
            if (r.View?.InView == true) inView++;
            if (Drawn(r)) drawn++;
        }
        return (withVisual, inView, drawn);
    }

    /// <summary>
    /// How many objects a camera would see but which are not in their batches: those whose drawn bounds lie in its
    /// frustum while they hold no slots (the statistics' check that the notifiers answer in time; a loop over every
    /// object, for measuring only).
    /// </summary>
    public int Missed(IReadOnlyList<Plane> frustum)
    {
        int missed = 0;
        foreach (var r in records.Values)
            if (r.Visual is { } v && !Drawn(r) && MirrorRequests.InFrustum(frustum, r.Transform * v.Bounds)) missed++;
        return missed;
    }

    /// <summary>
    /// What the layer did for the visibility since the last call: objects that entered or left their batches, batch
    /// uploads, and the time spent on the notifiers, slots and uploads in milliseconds (the map view's statistics).
    /// </summary>
    public (int Changes, int Uploads, double Milliseconds) TakeCounters()
    {
        var result = (changes, uploads, bookkeeping * 1000.0 / Stopwatch.Frequency);
        changes = uploads = 0;
        bookkeeping = 0;
        return result;
    }

    public MapObjectRecord? Get(ObjectId id) => records.GetValueOrDefault(id);

    /// <summary>
    /// Heights changed (renderer.md §10.1): every object standing in a changed rectangle takes the ground's height at its
    /// position again, raised to the water for <c>alignOnWater</c> as when it was placed (the original updates its objects'
    /// ground height on the height callback, slot 0, S 006882e0). Objects move only up or down; their draws stay. Every
    /// ground decal of an object attached to a terrain block the change touches is laid again at the object's matrix
    /// (<c>CTerrainCellMgr::UpdateCellHeightsInRegion</c> S 006b7220 calls slot 5 of each object of those blocks,
    /// <c>Harborplace::UpdateGroundHeight</c> S 006db8d0 takes the ground's height and adds its decal again).
    /// </summary>
    public void MapChanged(IReadOnlyList<MapChange> changes)
    {
        if (map is null) return;
        var g = map.Geometry;
        var heights = changes.Where(c => c.Layer == Sadk.Engine.Simulation.MapLayer.Heights).ToList();
        var boxes = heights.Select(c => g.VertexBox(c.Rect)).ToList();
        if (boxes.Count == 0) return;
        try
        {
            relayDecals = false;
            MoveToGround(boxes, g);
        }
        finally { relayDecals = true; }
        RelayDecals(heights);
    }

    // with the decals laid again by MapChanged for whole blocks, a move there does not lay them again
    bool relayDecals = true;

    void MoveToGround(List<(float X0, float Z0, float X1, float Z1)> boxes, MapGeometry g)
    {
        List<(ObjectId, Transform3D)>? moved = null;
        foreach (var r in records.Values)
        {
            var o = r.Transform.Origin;
            if (!boxes.Any(b => o.X >= b.X0 && o.X <= b.X1 && o.Z >= b.Z0 && o.Z <= b.Z1)) continue;
            float y = g.HeightAt(o.X, o.Z);
            if (map!.Settings.Elements.TryGetValue(r.Element, out var e) && e.AlignOnWater && y <= g.WaterY) y = g.WaterY;
            if (MathF.Abs(y - o.Y) < 1e-6f) continue;
            (moved ??= new()).Add((r.Id, new Transform3D(r.Transform.Basis, new Vector3(o.X, y, o.Z))));
        }
        if (moved is null) return;
        foreach (var (id, t) in moved) UpdateObject(id, t);
        Regrounded += moved.Count;
    }

    // UpdateCellHeightsInRegion S 006b7220: the elevation rectangle's corners to map cells (MapPos::SetFromFinePos
    // S 00675160), those to terrain blocks (cell / 4, DAT_00881e7c = DAT_00881e80 = 4), every block of that range
    // inclusive; each decal owner attached to one of them lays its decal again
    void RelayDecals(List<MapChange> heights)
    {
        if (decals is null || decalBlocks.Count == 0) return;
        var blocks = heights.Select(c =>
        {
            var lo = HexGrid.CellOfVertex(new FinePos(c.Rect.X0, c.Rect.Y0));
            var hi = HexGrid.CellOfVertex(new FinePos(c.Rect.X1, c.Rect.Y1));
            return (X0: lo.X / BlockCells, Y0: lo.Y / BlockCells, X1: hi.X / BlockCells, Y1: hi.Y / BlockCells);
        }).ToList();
        foreach (var (id, b) in decalBlocks)
            if (blocks.Any(r => b.X >= r.X0 && b.X <= r.X1 && b.Y >= r.Y0 && b.Y <= r.Y1) && records.TryGetValue(id, out var rec))
                decals.Relay(id, rec.Transform);
    }

    /// <summary>
    /// The map cells per terrain block along each axis (<c>DAT_00881e7c</c>, <c>DAT_00881e80</c>, both 4 in the image;
    /// <c>CTerrainCellMgr::CreateTerrainCells</c> S 006b73b0).
    /// </summary>
    public const int BlockCells = 4;

    // the terrain block an object is attached to: InstanceMeshRenderer::AddInstance S 006b90a0 hands its listener (the
    // terrain cell manager, CTerrainCellMgr::AddObject S 007fad9c slot 0 = S 006b7070) the cell of
    // InstanceMesh::GetClampedMapCell S 006db650, its vertex as a map cell clamped to the map, and the manager keeps the
    // object in the block cell / 4; without a vertex, the cell under the object's position
    (int X, int Y) BlockOf(FinePos? vertex, Vector3 origin)
    {
        var m = map!.Map;
        MapPos cell;
        if (vertex is { } v) cell = HexGrid.CellOfVertex(v);
        else
        {
            var g = map.Geometry;
            int vy = (int)MathF.Round((-origin.Z - g.OriginZ) / g.StepZ);
            int vx = (int)MathF.Round((origin.X - g.OriginX - ((vy & 1) != 0 ? g.StepX / 2 : 0)) / g.StepX);
            cell = HexGrid.CellOfVertex(new FinePos(vx, vy));
        }
        int cx = Math.Clamp(cell.X, 0, m.Width - 1), cy = Math.Clamp(cell.Y, 0, m.Height - 1);
        return (cx / BlockCells, cy / BlockCells);
    }

    /// <summary>
    /// How many objects took a new ground height since the map was shown.
    /// </summary>
    public int Regrounded { get; private set; }

    /// <summary>
    /// Adds an object drawn by a landscape element. False when no map is shown, the id is taken or the element cannot
    /// be drawn (the reason is in <see cref="Log"/>, the element counted in <see cref="Missing"/>). An element with
    /// <c>meshType="none"</c> gets a render object without batch slots. A new object is drawn until its notifier has
    /// answered (renderer.md §4.7). When the element's type has a ground decal, the object gets it at its transform;
    /// <paramref name="vertex"/>, the vertex the object was placed at, decides which terrain block's height changes lay
    /// it again (without it, the cell under the object's position).
    /// </summary>
    public bool AddObject(ObjectId id, string element, Transform3D transform, string source = "", Color? colour = null,
        FinePos? vertex = null)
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
            View = visual is null || !useVisibility ? null : new ObjectView(),
        };
        if (colour is { } c) r.Colour = c;
        records[id] = r;
        Place(r, transform);
        Occlude(r);
        // Harborplace::ctor S 006db7a0: the decal is added with the instance, at its world matrix, mesh or not
        if (objectVisuals?.GroundDecalOf(e?.Type) is { } decal && decals?.Add(id, decal, transform) == true)
            decalBlocks[id] = BlockOf(vertex, transform.Origin);
        return true;
    }

    /// <summary>
    /// Removes an object; false when there is none with this id.
    /// </summary>
    public bool RemoveObject(ObjectId id)
    {
        if (!records.Remove(id, out var r)) return false;
        Leave(r);
        FreeNotifier(r);
        occlusion?.RemoveOccluder(new(OcclusionSource, id.Entity, id.Sub));
        // Harborplace::dtor S 006db700: the decal goes with the instance
        if (decals?.Remove(id) == true) decalBlocks.Remove(id);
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
            Leave(r);
            Place(r, transform);
        }
        else
        {
            r.Transform = transform;
            if (Slotted(r))
            {
                r.Batch?.Update(id, transform, r.Colour, r.Custom);
                r.ShadowBatch?.Update(id, transform, r.Colour, r.Custom);
            }
            if (r.Notifier.IsValid) RenderingServer.VisibilityNotifierSetAabb(r.Notifier, NotifierBox(r));
            if (r.Visual?.Fx.Mirror == true) mirrorDirty = true;
        }
        if (inspected.TryGetValue(id, out var node)) PutNode(node, r);
        Occlude(r);
        // a moved object's decal follows it (Harborplace::UpdateGroundHeight S 006db8d0 lays it again at the new matrix)
        if (relayDecals) decals?.Relay(id, transform);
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
        if (!Slotted(r)) return true;
        r.Batch?.Update(id, r.Transform, colour, custom);
        r.ShadowBatch?.Update(id, r.Transform, colour, custom);
        return true;
    }

    /// <summary>
    /// The node of one object, made under its region's proxy on first call (renderer.md §4.6); null when there is no
    /// such object. Objects out of view have one as well: the record keeps everything.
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

    // the object joins its region's batches, holds slots there while it is drawn, and its notifier follows it
    void Place(MapObjectRecord r, Transform3D transform)
    {
        r.Transform = transform;
        r.Region = RegionOf(transform.Origin);
        if (r.Visual is { } v)
        {
            r.Batch = BatchOf(v, r.Region, false);
            r.Batch.Join(transform);
            if (v.ShadowMesh.IsValid)
            {
                r.ShadowBatch = BatchOf(v, r.Region, true);
                r.ShadowBatch.Join(transform);
            }
            if (Slotted(r)) Slot(r);
            if (r.View is not null) PlaceNotifier(r);
            if (v.Fx.Mirror) mirrorDirty = true;
        }
        RegionNode(r.Region);
        regionsDirty = true;
    }

    // the object leaves its batches (a batch without members goes)
    void Leave(MapObjectRecord r)
    {
        if (Slotted(r)) Unslot(r);
        Drop(r.Batch);
        Drop(r.ShadowBatch);
        r.Batch = r.ShadowBatch = null;
        if (r.Visual?.Fx.Mirror == true) mirrorDirty = true;

        void Drop(ObjectBatch? b)
        {
            if (b is null) return;
            b.Leave();
            if (b.Members > 0) return;
            b.Free();
            batches.Remove((b.Visual, b.Region, b.ShadowOnly));
        }
    }

    // what the object hides of the sky around it: the sphere of its world box over its origin's ground (an object only
    // following the ground keeps it); none without a visual or a shadow (the element's shadowCast, never an additive one:
    // fog and glow hide no sky)
    void Occlude(MapObjectRecord r)
    {
        if (occlusion is null || r.Visual is not { } v || !(v.CastsShadow || v.ShadowMesh.IsValid)) return;
        occlusion.SetOccluder(new(OcclusionSource, r.Id.Entity, r.Id.Sub), Terrain.Occluder.Of(r.Transform * v.Bounds, r.Transform.Origin.Y));
    }

    // whether the object is drawn: it has a visual and is in view, or has no notifier
    static bool Drawn(MapObjectRecord r) => r.Visual is not null && (r.View?.Drawn ?? true);

    // whether the object holds its slots: it is drawn, or every object is held (HoldAll)
    bool Slotted(MapObjectRecord r) => r.Visual is not null && (holds > 0 || Drawn(r));

    /// <summary>
    /// Puts every object with a visual into its batches until <see cref="ReleaseAll"/>, whether the main camera sees it or not:
    /// for a view that draws the whole map once (the minimap's overview, <c>Scene::RenderOverviewTexture</c> S 00680d90, whose
    /// <c>CLandscape::PrepareFullCellPass</c> S 0068a270 shows every cell's objects). The batches take them at the next
    /// <see cref="Frame"/>. Holds nest. The notifiers keep reporting meanwhile; what they report is applied at the release.
    /// </summary>
    public void HoldAll()
    {
        if (holds++ > 0) return;
        foreach (var r in records.Values)
            if (r.Visual is not null && !Drawn(r)) Slot(r);
    }

    /// <summary>
    /// Ends a <see cref="HoldAll"/>: the objects not in view leave their batches again.
    /// </summary>
    public void ReleaseAll()
    {
        if (holds == 0 || --holds > 0) return;
        foreach (var r in records.Values)
            if (r.Visual is not null && !Drawn(r)) Unslot(r);
    }

    // the object's slots in its batches: drawn
    void Slot(MapObjectRecord r)
    {
        r.Batch?.Add(r.Id, r.Transform, r.Colour, r.Custom);
        r.ShadowBatch?.Add(r.Id, r.Transform, r.Colour, r.Custom);
    }

    // its slots go: not drawn
    void Unslot(MapObjectRecord r)
    {
        r.Batch?.Remove(r.Id);
        r.ShadowBatch?.Remove(r.Id);
    }

    ObjectBatch BatchOf(ObjectVisual v, (int, int) region, bool shadow)
    {
        if (!batches.TryGetValue((v, region, shadow), out var b))
            batches[(v, region, shadow)] = b = new ObjectBatch(v, region, shadow) { ShadowsAllowed = ShadowsAllowed };
        return b;
    }

    // ── Visibility (renderer.md §4.7) ───────────────────────────────────────────────────────────────────────────────

    // an object's notifier: made once, its box set wherever the object goes; it reaches the world's scenario in Frame
    void PlaceNotifier(MapObjectRecord r)
    {
        if (!r.Notifier.IsValid)
        {
            r.Notifier = RenderingServer.VisibilityNotifierCreate();
            RenderingServer.VisibilityNotifierSetCallbacks(r.Notifier,
                Callable.From(() => Changed(r, r.View!.Enter())), Callable.From(() => Changed(r, r.View!.Exit())));
            unplaced.Add(r);
        }
        RenderingServer.VisibilityNotifierSetAabb(r.Notifier, NotifierBox(r));
    }

    void FreeNotifier(MapObjectRecord r)
    {
        if (r.NotifierInstance.IsValid) RenderingServer.FreeRid(r.NotifierInstance);
        if (r.Notifier.IsValid) RenderingServer.FreeRid(r.Notifier);
        r.NotifierInstance = r.Notifier = default;
    }

    // notifiers made since the last frame join the world (on the objects' layer, which the main and the mirror camera
    // both see); each is settled once a frame has been drawn with it
    void PlaceNotifiers(Rid scenario)
    {
        if (unplaced.Count == 0) return;
        ulong settleAfter = (ulong)Godot.Engine.GetFramesDrawn() + 2;
        foreach (var r in unplaced)
        {
            if (!r.Notifier.IsValid || r.NotifierInstance.IsValid) continue;
            r.NotifierInstance = RenderingServer.InstanceCreate2(r.Notifier, scenario);
            RenderingServer.InstanceSetLayerMask(r.NotifierInstance, RenderLayers.Objects);
            r.View!.SettleAfter = settleAfter;
            unsettled.Add(r);
        }
        unplaced.Clear();
    }

    // an object whose notifier was tested in a drawn frame without reporting it in view leaves its batches
    void SettleViews()
    {
        if (unsettled.Count == 0) return;
        ulong drawn = (ulong)Godot.Engine.GetFramesDrawn();
        unsettled.RemoveAll(r =>
        {
            if (r.View is not { } v || !r.Notifier.IsValid) return true;
            Apply(r, v.Settle(drawn));
            return v.Settled;
        });
    }

    // a notifier's report, after the frame was drawn
    void Changed(MapObjectRecord r, ViewChange change)
    {
        if (!records.TryGetValue(r.Id, out var current) || current != r) return;
        long start = Stopwatch.GetTimestamp();
        Apply(r, change);
        bookkeeping += Stopwatch.GetTimestamp() - start;
    }

    void Apply(MapObjectRecord r, ViewChange change)
    {
        // while every object is held, the view's state alone changes; ReleaseAll slots by it
        if (change == ViewChange.None || holds > 0) return;
        changes++;
        if (change == ViewChange.Show) Slot(r);
        else Unslot(r);
    }

    Aabb NotifierBox(MapObjectRecord r) =>
        NotifierBoxes.For(r.Transform * r.Visual!.Bounds, r.Transform.Origin.Y, lightTravel);

    Vector3 LightTravel()
    {
        var sun = renderer!.Environment.Sun;
        var basis = sun.IsInsideTree() ? sun.GlobalTransform.Basis : sun.Transform.Basis;
        return -basis.Z;
    }

    // the boxes reach along the shadows: a turned sun rebuilds them
    void FollowLight()
    {
        var travel = LightTravel();
        if (travel.DistanceSquaredTo(lightTravel) < 1e-4f) return;
        lightTravel = travel;
        foreach (var r in records.Values)
            if (r.Notifier.IsValid) RenderingServer.VisibilityNotifierSetAabb(r.Notifier, NotifierBox(r));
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
    /// Asks the renderer for the mirror picture over the batches whose shaders read it (shader map <c>mirror="true"</c>),
    /// by their members, drawn or not: the mirror's request does not change as objects come and go from view.
    /// </summary>
    void RequestMirror()
    {
        mirrorDirty = false;
        var boxes = batches.Values.Where(b => b.Visual.Fx.Mirror && !b.ShadowOnly && b.Members > 0).Select(b => b.Box).ToList();
        renderer!.Mirror.Set(this, boxes);
    }

    /// <summary>
    /// Reorders every blended batch when the view direction has turned by more than about 10° since the last sort: a
    /// few thousand instances sorted and uploaded, no work while the camera only moves or zooms (the remake's own
    /// threshold). A blended batch that got instances back since (they go to the end) is sorted again along the last
    /// direction.
    /// </summary>
    void SortBlended(Vector3 forward)
    {
        var f = new Vector2(forward.X, forward.Z);
        if (f.LengthSquared() < 1e-6f) return;
        float yaw = MathF.Atan2(f.Y, f.X);
        if (!float.IsNaN(sortedYaw) && MathF.Abs(Mathf.AngleDifference(sortedYaw, yaw)) < 0.17f)
        {
            foreach (var b in batches.Values)
                if (b.AddedSinceSort) b.SortBackToFront(sortedDirection);
            return;
        }
        sortedYaw = yaw;
        sortedDirection = f.Normalized();
        foreach (var b in batches.Values)
            if (b.Visual.Blended && !b.ShadowOnly) b.SortBackToFront(sortedDirection);
    }
}

using System.Diagnostics;
using Core.Game.Rendering.Buildings;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Godot;
using Sadk.Presentation.Rendering;
using GlobalType = Godot.RenderingServer.GlobalShaderParameterType;

namespace Core.Game.Rendering.Objects;

/// <summary>
/// A map object's render object (docs/remake/renderer.md §4.1): identity, landscape element and render kind, its
/// visual (null for an element with <c>meshType="none"</c>, which is placed but never drawn), its transform and instance
/// data, its region, the batches it belongs to, and its visibility (§4.7).
/// </summary>
[ModApi]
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

    /// <summary>
    /// The map list the object belongs to (a deposit, a doodad, a spawn point, …), or null for one added with a transform
    /// (<see cref="ObjectLayer.AddObject"/>).
    /// </summary>
    [ModApi(Since = "0.3")]
    public MapObjectList? List { get; internal set; }

    /// <summary>
    /// The original id of its type (a deposit's, doodad's or spawn point type's registry id), or −1.
    /// </summary>
    [ModApi(Since = "0.3")]
    public int TypeId { get; internal set; } = -1;

    /// <summary>
    /// Whether a hide (<see cref="ObjectLayer.Hide"/>) keeps it out of its batches: not drawn, wherever the camera looks.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool Hidden { get; internal set; }

    public Transform3D Transform { get; internal set; }
    public (int X, int Y) Region { get; internal set; }

    /// <summary>
    /// The yaw a placed object stands with, in radians as the original draws it (a Godot turn by its negative): the direction the map
    /// gives it (<see cref="PlacementRequest.Direction"/>), else its draw's. 0 for one added with a transform.
    /// </summary>
    [ModApi(Since = "0.3")]
    public float Yaw { get; internal set; }

    // the yaw of its draw, which it takes again when its direction goes
    internal float DrawnYaw;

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
/// not drawn at all, and they return when it comes back (§4.7). A batch none of whose terrain blocks the fog of war shows as
/// revealed is hidden whole, and the shaders hide each object of a drawn batch by its own block (§4.5, <see cref="ObjectBatch.Blocks"/>).
/// Everything about how an element is drawn comes from data:
/// <c>map_objects.xml</c>, <c>shaders/fx-map.xml</c> and <c>visuals/map-objects.xml</c>. An object whose element type has a
/// ground decal there (<see cref="MapObjectVisuals.GroundDecalOf"/>: the harbour places' plots, <c>Harborplace</c>
/// S 006db7a0) gets it laid on the terrain under it, drawn with the buildings' ground decals whether the object has a mesh
/// or not (<see cref="HouseDecalSet{TKey}"/>). Animals are characters and come with the GPU skinning (renderer.md §9);
/// they are not drawn here.
/// </summary>
public sealed class ObjectLayer : IMapLayer, IMapChangeListener, IObjectPlaces
{
    readonly Dictionary<ObjectId, MapObjectRecord> records = new();
    // the records by the region their origin lies in (Place, Leave): a height change visits the regions its box touches, not
    // every object of the map
    readonly Dictionary<(int X, int Y), HashSet<MapObjectRecord>> byRegion = new();
    // the regions a frame's height changes touch (MoveToGround), kept for the next
    readonly HashSet<(int X, int Y)> touchedRegions = new();
    readonly Dictionary<(ObjectVisual Visual, (int, int) Region, bool Shadow), ObjectBatch> batches = new();
    readonly Dictionary<(int, int), MapObjectRegion> regions = new();
    readonly Dictionary<ObjectId, MapObjectNode> inspected = new();
    // the objects' visibility notifiers (renderer.md §4.7)
    NotifierSet<MapObjectRecord>? notifiers;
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
    Terrain.IGroundOcclusion? occlusion;
    const string OcclusionSource = "objects";
    // the terrain surface the objects were placed on (the terrain layer sets it from the terrain detail)
    Terrain.SurfaceMode heightMode;
    int placed;
    float sortedYaw = float.NaN;
    Vector2 sortedDirection;
    bool regionsDirty, mirrorDirty;
    // this frame's visibility changes, batch uploads and bookkeeping time (Stopwatch ticks), for the statistics
    int changes, uploads;
    long bookkeeping;
    // holds of every object in its batches (HoldAll): while one is held the notifiers' reports wait
    int holds;
    // the fog of war the batches are hidden by (renderer.md §4.5) and whether it was drawn when they were last tested
    FogOfWar.IFogOfWar? fog;
    bool fogActive;
    // the far pictures (renderer.md §12 "Impostors") and the band they are drawn over now (ObjectImpostors.RangeGlobal:
    // scale, width; scale 0: meshes only)
    ObjectImpostors? impostors;
    (float Scale, float Width) band;
    // the hides: each picks objects that are not drawn while it stands (Hide); kept across Clear and Show
    readonly List<Func<MapObjectRecord, bool>> hides = new();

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

    /// <summary>
    /// The map's objects as drawn: element, kind (<c>mapobject.tree</c>, <c>mapobject.stone</c>, … from
    /// <c>shaders/fx-map.xml</c>), transform and visual with its mesh bounds.
    /// </summary>
    [ModApi]
    public IEnumerable<MapObjectRecord> Records => records.Values;

    /// <summary>
    /// The global shader parameter of <see cref="NearFade"/>, read by every map object shader (<c>objects/common.gdshaderinc</c>).
    /// </summary>
    public const string NearFadeGlobal = "sadk_objects_near_fade";

    /// <summary>
    /// The map objects' own globals (<see cref="NearFadeGlobal"/>), declared by core.game when it loads; their far pictures'
    /// are <see cref="ObjectImpostors.Globals"/>.
    /// </summary>
    public static IReadOnlyList<RenderGlobals.Global> Globals => new RenderGlobals.Global[] { new(NearFadeGlobal, GlobalType.Float, 0f) };

    /// <summary>
    /// The distance from the camera within which the map objects fade out (the remake's own, in world units; 0, the default,
    /// draws them whole as the original does): a pixel nearer than it is dropped in an ordered dither, all of it inside a
    /// third of it, so a camera among the trees (a mod's first person) sees through a crown instead of its cut at the near
    /// plane. It holds for every view of the renderer while it is set; the setter of a mod puts 0 back when it is done.
    /// </summary>
    [ModApi]
    public float NearFade
    {
        get => nearFade;
        set
        {
            nearFade = MathF.Max(0f, value);
            RenderingServer.GlobalShaderParameterSet(NearFadeGlobal, nearFade);
        }
    }

    float nearFade;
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
        objectVisuals = MapObjectVisuals.Of(rc);
        visuals = new ObjectVisuals(rc, map.Settings, ShaderMap.Of(rc), objectVisuals, blendedFoliage,
            renderer.Settings.Reflections);
        Root = new Node3D { Name = "Objects" };
        renderer.AddChild(Root);
        occlusion = renderer.Services.Get<Terrain.IGroundOcclusion>();
        fog = renderer.Services.Get<FogOfWar.IFogOfWar>();
        if (fog is not null)
        {
            fogActive = fog.Active;
            fog.Changed += FogChanged;
        }
        notifiers = new NotifierSet<MapObjectRecord>(RenderLayers.Objects, renderer.Environment.Sun,
            r => (WorldBoxes.Transformed(r.Transform, r.Visual!.Bounds), r.Transform.Origin.Y), Apply);
        // the harbour places' decals are drawn as the buildings': the original draws them in the same HouseDecalRenderer
        decals = new HouseDecalSet<ObjectId>(rc, map, Root, decalLog.Add);

        var registry = map.Registry;
        string? Gfx<T>(string kind, int id, Func<T, string> gfx) where T : class =>
            registry.TryGetById(kind, id, out var e) && e.Definition is T d ? gfx(d) : null;
        var names = new PlacementNames(
            id => Gfx<DepositDef>(BaseKinds.Deposit, id, d => d.GfxName),
            id => Gfx<DoodadDef>(BaseKinds.Doodad, id, d => d.GfxName),
            id => Gfx<SpawnPointTypeDef>(BaseKinds.SpawnPointType, id, d => d.GfxName),
            objectVisuals.Fixed("seaRouteEnd"), objectVisuals.Fixed("harbor"), objectVisuals.Fixed("flag"), objectVisuals.Fixed("harborFlag"));
        // the far pictures are made only while the setting asks for them (0: nothing baked, no memory)
        if (renderer.Settings.Impostors > 0f) StartImpostors(rc);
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
            source.Turned += Turn;
        }
        WarmUnusedShaders();
    }

    /// <summary>
    /// How many object looks the layer handed to the renderer's warm-up at its last <see cref="Show"/>.
    /// </summary>
    public int Warmed { get; private set; }

    // one object of every object shader the map does not use is drawn once while the first picture is made
    // (PipelineWarmup): the first crop or planted tree of a match then builds no pipelines in the middle of play. A map
    // without a source of changes (the map view) shows what it has and nothing later
    void WarmUnusedShaders()
    {
        Warmed = 0;
        if (source is null || visuals is null || renderer is null) return;
        var sw = Stopwatch.StartNew();
        foreach (var v in visuals.BuildUnused())
        {
            renderer.Warmup.Add(v.Mesh, RenderLayers.Objects, batched: true);
            if (v.ShadowMesh.IsValid) renderer.Warmup.Add(v.ShadowMesh, RenderLayers.Objects, batched: true);
            Warmed++;
        }
        if (Warmed > 0)
            GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"objects: {Warmed} looks of shaders the map does not use built in {sw.Elapsed.TotalMilliseconds:0} ms, drawn once ahead of their use"));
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
        if (!AddObject(o.Id, o.Element, new Transform3D(basis, new Vector3(o.X, o.Y, o.Z)), $"{o.List} {o.Index}", colour,
            new FinePos(request.Vx, request.Vy))) return;
        var r = records[o.Id];
        r.Yaw = o.Yaw;
        r.DrawnYaw = o.DrawnYaw;
        r.List = request.List;
        r.TypeId = request.TypeId;
        if (hides.Count > 0) SetHidden(r, IsHidden(r));
    }

    // a placed object turned to the direction the map gives it, or back to its draw's: its instance alone changes
    void Turn(ObjectId id, int? direction)
    {
        if (!records.TryGetValue(id, out var r)) return;
        r.Yaw = direction is { } d ? MapObjectPlacer.YawOf(d) : r.DrawnYaw;
        UpdateObject(id, Facing(r.Transform, r.Yaw));
    }

    /// <summary>
    /// A placed object's transform with another yaw (<see cref="MapObjectRecord.Yaw"/>), its place and its scales kept.
    /// </summary>
    public static Transform3D Facing(Transform3D t, float yaw) =>
        new(new Basis(Vector3.Up, -yaw) * Basis.FromScale(t.Basis.Scale), t.Origin);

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
            source.Turned -= Turn;
            source = null;
        }
        placer = null;
        placed = 0;
        if (nearFade != 0) NearFade = 0;
        occlusion?.RemoveOccluders(OcclusionSource);
        occlusion = null;
        if (fog is not null) fog.Changed -= FogChanged;
        fog = null;
        decals?.Clear();
        decals = null;
        decalBlocks.Clear();
        decalLog.Clear();
        notifiers?.Clear();
        notifiers = null;
        foreach (var b in batches.Values) b.Free();
        batches.Clear();
        impostors?.Free();
        impostors = null;
        band = default;
        RenderGlobals.Set(ObjectImpostors.RangeGlobal, Vector2.Zero);
        visuals?.Free();
        visuals = null;
        records.Clear();
        byRegion.Clear();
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
        notifiers?.Frame(scenario);
        SortBlended(-renderer.Camera.GlobalTransform.Basis.Z);
        impostors?.Frame();
        Band();
        foreach (var b in batches.Values)
        {
            if (b.FogStale) ApplyFog(b);
            if (b.Flush(scenario)) uploads++;
        }
        // the region nodes' figures are for the remote inspector alone: kept current while a debugger is attached (a game
        // started from the editor), which Godot decides at the start
        if (regionsDirty && EngineDebugger.IsActive()) RefreshRegions();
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
        // the far pictures: switched on, the elements shown so far are baked; switched off, the made ones stay until the
        // map is shown again (the band is off)
        if (renderer.Settings.Impostors > 0f && impostors is null)
        {
            StartImpostors(renderer.Context);
            foreach (var rec in records.Values)
                if (rec.Visual is { } v) impostors?.Ask(v);
        }
        if (renderer.Settings.BlendedFoliage == blendedFoliage && Math.Max(1, renderer.Settings.RegionBlocks) == regionBlocks
            && renderer.Settings.ObjectVisibility == useVisibility && map.Geometry.HeightMode == heightMode) return;
        var (r, m) = (renderer, map);
        Clear();
        Show(r, m);
    }

    void StartImpostors(RenderContext rc)
    {
        if (Root is null) return;
        impostors = new ObjectImpostors(rc, Root);
        impostors.Ready += ImpostorReady;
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
              + (notifiers is { Pending: > 0 } n ? $", {n.Pending} not answered yet" : "")
            : $"  visibility: off, all {inBatches} in batches");
        if (fog is { Active: true })
            lines.Add($"  fog of war (renderer.md §4.5): {FogHiddenBatches} of {batches.Count} batches hidden whole");
        lines.Add("  by kind: " + string.Join(", ", records.Values.GroupBy(r => r.Kind).OrderBy(k => k.Key, StringComparer.Ordinal)
            .Select(k => $"{k.Key} {k.Count()}")));
        if (Missing.Count > 0)
            lines.Add("  not drawn: " + string.Join(", ", Missing.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal)
                .Select(k => $"{k.Key} ×{k.Value}")));
        if (decals is not null)
        {
            var (split, triangles) = decals.Split;
            lines.Add($"  ground decals: {decals.Count} objects with one, {split} meshes of {triangles} triangles");
        }
        if (impostors is not null)
        {
            var (made, waiting, ms, mb) = impostors.State;
            lines.Add($"  far pictures: {made} made ({mb:0.0} MB), {waiting} waiting, {ms:0} ms on the main thread"
                      + (band.Scale > 0 ? $", from {band.Scale:0} × an element's texel" : ", off"));
            foreach (var l in impostors.Log) lines.Add("  " + l);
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
    public int Missed(ReadOnlySpan<Plane> frustum)
    {
        int missed = 0;
        foreach (var r in records.Values)
            if (r.Visual is { } v && !Drawn(r) && MirrorRequests.InFrustum(frustum, WorldBoxes.Transformed(r.Transform, v.Bounds))) missed++;
        return missed;
    }

    /// <summary>
    /// What the layer did for the visibility since the last call: objects that entered or left their batches, batch
    /// uploads, and the time spent on the notifiers, slots and uploads in milliseconds (the map view's statistics).
    /// </summary>
    public (int Changes, int Uploads, double Milliseconds) TakeCounters()
    {
        bookkeeping += notifiers?.TakeReportTicks() ?? 0;
        var result = (changes, uploads, bookkeeping * 1000.0 / Stopwatch.Frequency);
        changes = uploads = 0;
        bookkeeping = 0;
        return result;
    }

    public MapObjectRecord? Get(ObjectId id) => records.GetValueOrDefault(id);

    /// <inheritdoc/>
    public Aabb? WorldBounds(ObjectId id) => Get(id) is { Visual: { } v } r ? WorldBoxes.Transformed(r.Transform, v.Bounds) : null;

    public void ProvideServices(RenderServices services) => services.Provide<IObjectPlaces>(this);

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
        var heights = heightChanges;
        var boxes = heightBoxes;
        heights.Clear();
        boxes.Clear();
        foreach (var c in changes)
            if (c.Layer == Sadk.Engine.Simulation.MapLayer.Heights)
            {
                heights.Add(c);
                boxes.Add(g.VertexBox(c.Rect));
            }
        if (boxes.Count == 0) return;
        try
        {
            relayDecals = false;
            using (Sadk.Presentation.Simulation.FrameProfile.Time("objects.toGround")) MoveToGround(boxes, g);
        }
        finally { relayDecals = true; }
        using (Sadk.Presentation.Simulation.FrameProfile.Time("objects.decals")) RelayDecals(heights);
    }

    // a frame's height changes and their boxes (MapChanged), kept for the next
    readonly List<MapChange> heightChanges = new();
    readonly List<(float X0, float Z0, float X1, float Z1)> heightBoxes = new();

    // with the decals laid again by MapChanged for whole blocks, a move there does not lay them again
    bool relayDecals = true;

    // the objects whose origin lies in a box take the ground's height again; only the regions the boxes touch are visited (a
    // region is a pure function of the origin, MapGeometry.RegionOf, monotonic in x and in z, so the boxes' corners bound them)
    void MoveToGround(List<(float X0, float Z0, float X1, float Z1)> boxes, MapGeometry g)
    {
        touchedRegions.Clear();
        foreach (var b in boxes)
        {
            var (x0, y0) = RegionOf(new Vector3(b.X0, 0, b.Z1));
            var (x1, y1) = RegionOf(new Vector3(b.X1, 0, b.Z0));
            for (int y = Math.Min(y0, y1); y <= Math.Max(y0, y1); y++)
                for (int x = Math.Min(x0, x1); x <= Math.Max(x0, x1); x++)
                    touchedRegions.Add((x, y));
        }
        moving.Clear();
        foreach (var key in touchedRegions)
        {
            if (!byRegion.TryGetValue(key, out var members)) continue;
            foreach (var r in members)
            {
                var o = r.Transform.Origin;
                if (!InAny(boxes, o)) continue;
                float y = g.HeightAt(o.X, o.Z);
                if (map!.Settings.Elements.TryGetValue(r.Element, out var e) && e.AlignOnWater && y <= g.WaterY) y = g.WaterY;
                if (MathF.Abs(y - o.Y) < 1e-6f) continue;
                moving.Add((r.Id, new Transform3D(r.Transform.Basis, new Vector3(o.X, y, o.Z))));
            }
        }
        if (moving.Count == 0) return;
        using var _ = Sadk.Presentation.Simulation.FrameProfile.Time("objects.moved");
        // moved after the walk: a move can take an object into another region's set
        foreach (var (id, t) in moving) UpdateObject(id, t);
        Regrounded += moving.Count;
    }

    // the objects a height change moves (MoveToGround), kept for the next
    readonly List<(ObjectId Id, Transform3D To)> moving = new();

    // whether a point lies in one of the changed boxes (a loop per object: no closure)
    static bool InAny(List<(float X0, float Z0, float X1, float Z1)> boxes, Vector3 o)
    {
        foreach (var b in boxes)
            if (o.X >= b.X0 && o.X <= b.X1 && o.Z >= b.Z0 && o.Z <= b.Z1) return true;
        return false;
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
            return (X0: lo.X / MapGeometry.BlockCells, Y0: lo.Y / MapGeometry.BlockCells, X1: hi.X / MapGeometry.BlockCells, Y1: hi.Y / MapGeometry.BlockCells);
        }).ToList();
        foreach (var (id, b) in decalBlocks)
        {
            bool inRange = false;
            foreach (var r in blocks)
                if (b.X >= r.X0 && b.X <= r.X1 && b.Y >= r.Y0 && b.Y <= r.Y1) { inRange = true; break; }
            if (inRange && records.TryGetValue(id, out var rec)) decals.Relay(id, rec.Transform);
        }
    }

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
        return (cx / MapGeometry.BlockCells, cy / MapGeometry.BlockCells);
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
        notifiers?.Untrack(r);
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
            notifiers?.Refit(r);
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
        if (!byRegion.TryGetValue(r.Region, out var members)) byRegion[r.Region] = members = new HashSet<MapObjectRecord>();
        members.Add(r);
        if (r.Visual is { } v)
        {
            r.Batch = BatchOf(v, r.Region, false);
            r.Batch.Join(transform);
            if (v.ShadowMesh.IsValid)
            {
                r.ShadowBatch = BatchOf(v, r.Region, true);
                r.ShadowBatch.Join(transform);
            }
            if (hides.Count > 0) r.Hidden = IsHidden(r);
            if (Slotted(r)) Slot(r);
            if (useVisibility && notifiers is not null) r.View = notifiers.Track(r);
            if (v.Fx.Mirror) mirrorDirty = true;
            impostors?.Ask(v);
        }
        RegionNode(r.Region);
        regionsDirty = true;
    }

    // the object leaves its batches (a batch without members goes)
    void Leave(MapObjectRecord r)
    {
        if (byRegion.TryGetValue(r.Region, out var members)) members.Remove(r);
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
        occlusion.SetOccluder(new(OcclusionSource, r.Id.Entity, r.Id.Sub), Terrain.Occluder.Of(WorldBoxes.Transformed(r.Transform, v.Bounds), r.Transform.Origin.Y));
    }

    // whether the object is drawn: it has a visual, no hide picks it, and it is in view or has no notifier
    static bool Drawn(MapObjectRecord r) => r.Visual is not null && !r.Hidden && (r.View?.Drawn ?? true);

    // whether the object holds its slots: it is drawn, or every object is held (HoldAll) and no hide picks it
    bool Slotted(MapObjectRecord r) => r.Visual is not null && !r.Hidden && (holds > 0 || Drawn(r));

    /// <summary>
    /// Hides the objects <paramref name="which"/> picks (a kind of map object, docs/remake/map-editor.md §3, View: the editor's
    /// Deposits and Doodads), wherever the camera looks, until the returned handle is disposed: they leave their batches as objects
    /// out of view do (renderer.md §4.7) and keep everything else (their place, their notifier, their decal). Objects added later
    /// are asked too. Hides stack: an object is drawn when none picks it. The test sees the record (<see cref="MapObjectRecord.List"/>,
    /// <see cref="MapObjectRecord.TypeId"/>, <see cref="MapObjectRecord.Kind"/>, …), so no kind is named here:
    /// <code><![CDATA[
    /// ctx.Own(objects.Hide(r => r.List == MapObjectList.Deposit));
    /// ]]></code>
    /// </summary>
    [ModApi(Since = "0.3")]
    public IDisposable Hide(Func<MapObjectRecord, bool> which)
    {
        hides.Add(which);
        Rehide();
        return new HideHandle(this, which);
    }

    sealed class HideHandle(ObjectLayer layer, Func<MapObjectRecord, bool> which) : IDisposable
    {
        bool done;

        public void Dispose()
        {
            if (done) return;
            done = true;
            layer.hides.Remove(which);
            layer.Rehide();
        }
    }

    bool IsHidden(MapObjectRecord r)
    {
        foreach (var h in hides)
            if (h(r)) return true;
        return false;
    }

    void Rehide()
    {
        foreach (var r in records.Values) SetHidden(r, IsHidden(r));
    }

    // a record hidden or shown again: its slots follow
    void SetHidden(MapObjectRecord r, bool hidden)
    {
        if (r.Hidden == hidden) return;
        bool was = Slotted(r);
        r.Hidden = hidden;
        bool now = Slotted(r);
        if (was && !now) Unslot(r);
        else if (!was && now) Slot(r);
    }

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
            if (r.Visual is not null && !r.Hidden && !Drawn(r)) Slot(r);
        foreach (var b in batches.Values) ApplyFog(b);
    }

    /// <summary>
    /// Ends a <see cref="HoldAll"/>: the objects not in view leave their batches again.
    /// </summary>
    public void ReleaseAll()
    {
        if (holds == 0 || --holds > 0) return;
        foreach (var r in records.Values)
            if (r.Visual is not null && !r.Hidden && !Drawn(r)) Unslot(r);
        foreach (var b in batches.Values) ApplyFog(b);
    }

    // ── Fog of war (renderer.md §4.5) ───────────────────────────────────────────────────────────────────────────────────

    // A batch is drawn while any terrain block its objects stand on is drawn as revealed, and hidden whole otherwise: the
    // original hides each object attached to a block (CTerrainCellMgr::AddObject S 006b7070) while the block is not revealed
    // (TerrainCell::SetVisible S 006b4f80, called each frame by the main view's cull GridQuadTree::Cull S 006db440); within a
    // drawn batch the shaders hide each object by its own block (fow_block_shown). While every object is held (HoldAll, the
    // overview, which reveals every block: CLandscape::PrepareFullCellPass S 0068a270) no batch is hidden. An object whose
    // hidden state is 2 keeps it through the block's switch (S 006b4f80 skips it; slot 1 is InstanceMesh's GetHidden +0x6c,
    // S 006db5f0): the remake's hides (Hide) stand beside the fog in the same way, as the record's own flag.
    void ApplyFog(ObjectBatch b) => b.SetFogHidden(fog is { Active: true } f && holds == 0 && !b.Blocks.AnyShown(f));

    // blocks were revealed (only hidden batches can change) or the fog of war was switched (every batch)
    void FogChanged()
    {
        if (fog is null) return;
        bool all = fog.Active != fogActive;
        fogActive = fog.Active;
        foreach (var b in batches.Values)
            if (all || b.FogHidden) ApplyFog(b);
    }

    /// <summary>
    /// The batches the fog of war hides whole now (renderer.md §4.5), of <see cref="BatchCount"/>.
    /// </summary>
    public int FogHiddenBatches => batches.Values.Count(b => b.FogHidden);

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
        {
            batches[(v, region, shadow)] = b = new ObjectBatch(v, region, shadow, map!.Geometry.FogBlocksAt)
                { ShadowsAllowed = ShadowsAllowed };
            if (!shadow && impostors?.Of(v) is { } imp)
            {
                b.SetImpostor(imp.Mesh, imp.Radius, imp.Texel);
                b.SetBand(band.Scale, band.Width);
            }
        }
        return b;
    }

    // ── Far pictures (renderer.md §12 "Impostors") ──────────────────────────────────────────────────────────────────

    // an element's picture is made: its batches draw it beside the mesh, and its materials give way to it in the band
    void ImpostorReady(ObjectVisual v, Impostor imp)
    {
        foreach (var m in v.Materials)
            if (m is ShaderMaterial sm)
            {
                sm.SetShaderParameter("impostor_far", true);
                sm.SetShaderParameter("impostor_texel", imp.Texel);
            }
        foreach (var b in batches.Values)
        {
            if (b.Visual != v || b.ShadowOnly) continue;
            b.SetImpostor(imp.Mesh, imp.Radius, imp.Texel);
            b.SetBand(band.Scale, band.Width);
        }
    }

    // the band of the setting (RenderSettings.Impostors, the screen pixels a texel may cover): an object changes where a texel
    // of its picture covers that many pixels, from the main camera's position for every pass; none while every object is held
    // for a view of the whole map (the minimap's overview, which measures from its own camera)
    void Band()
    {
        var camera = renderer!.Camera;
        float pixels = holds > 0 ? 0f : renderer.Settings.Impostors;
        // the screen pixels one unit covers at distance 1: the projection's vertical scale times half the view's height
        float unit = camera.GetCameraProjection().Y.Y * 0.5f * camera.GetViewport().GetVisibleRect().Size.Y;
        var now = pixels > 0f && unit > 0f ? (unit / pixels, ObjectImpostors.BandWidth) : (0f, 0f);
        RenderGlobals.Set(ObjectImpostors.EyeGlobal, camera.GlobalPosition);
        // a band that moves by less than 2 % keeps the batches' ranges (the window's size changes it)
        if (now.Item1 > 0f && band.Scale > 0f && MathF.Abs(now.Item1 / band.Scale - 1f) < 0.02f) return;
        if (now == band) return;
        band = now;
        RenderGlobals.Set(ObjectImpostors.RangeGlobal, new Vector2(band.Scale, band.Width));
        foreach (var b in batches.Values)
            if (b.HasImpostor) b.SetBand(band.Scale, band.Width);
    }

    // ── Visibility (renderer.md §4.7) ───────────────────────────────────────────────────────────────────────────────

    void Apply(MapObjectRecord r, ViewChange change)
    {
        // while every object is held, the view's state alone changes; ReleaseAll slots by it; a hidden object stays out
        if (change == ViewChange.None || holds > 0 || r.Hidden) return;
        changes++;
        if (change == ViewChange.Show) Slot(r);
        else Unslot(r);
    }

    (int X, int Y) RegionOf(Vector3 p) => map!.Geometry.RegionOf(p, regionBlocks);

    MapObjectRegion RegionNode((int X, int Y) region)
    {
        if (regions.TryGetValue(region, out var n)) return n;
        var g = map!.Geometry;
        float side = regionBlocks * MapGeometry.BlockVertexSteps;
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

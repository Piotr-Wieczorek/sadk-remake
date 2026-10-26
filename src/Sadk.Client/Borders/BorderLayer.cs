using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Simulation;
using Sadk.Formats.Gltf;
using Sadk.Presentation.Assets;

namespace Core.Game.Rendering.Borders;

/// <summary>
/// core.game's territory border layer (docs/remake/renderer.md §15.2; sadk-resurrected docs/sim/rendering.md §3.8): the
/// border posts of every player (<see cref="TerritoryBorders"/>), the land posts with the <c>limes</c> model and the water
/// posts with the <c>buoy</c> model (<c>BorderMgr::ctor</c> S 006b3290), one instance per post without rotation or scale,
/// tinted with the owner's colour (<c>Render_GetPlayerColorOrWhite</c> S 006d8d00, <see cref="MapData.Players"/>). Drawn as
/// one MultiMesh per region and set, the owner's colour per instance (INSTANCE_CUSTOM), on the objects' render layer.
/// The posts cast shadows only from shadow quality level 5 (<see cref="ShadowCasters.Borders"/>) [known]:
/// <c>BorderMgr::RenderWithEffect</c> S 006b2d80 draws both sets into the shadow map, called only by
/// <c>CMapRenderer::RenderWithExternalEffect</c> S 006884a0 (the <c>IShadowCaster</c> face, called by
/// <c>ShadowManager::RenderCasters</c> S 0069e2a0) when bit 0x20 is in the shadow mask that
/// <c>Scene::RenderShadowMapPass</c> S 006810b0 copies in, and <c>Scene::ApplyShadowQuality</c> S 0067f420 sets that bit only
/// from level 5 (0x3FF; 8 at level 2, 0xC at 3 and 4).
/// <para>
/// The original clears and rebuilds every player's list on every territory change (slot 3 of <c>NMap::CallbackReceiver</c>,
/// S 0067f010, S 006883c0). The remake rebuilds only the regions a change touches: <c>MapChanged(Territory, rect)</c>, and
/// heights, since the land posts stand at their cell's height. The original's posts keep the height they had when their
/// list was built until the next territory change (its height callback leaves them alone): a presentation quirk the
/// remake does not keep.
/// </para>
/// <para>
/// The models are the original's code constants (<see cref="OriginalLand"/>, <see cref="OriginalWater"/>); a mod replaces
/// them with <c>&lt;Border land water/&gt;</c> in <c>visuals/map-objects.xml</c>.
/// </para>
/// </summary>
public sealed class BorderLayer : IMapLayer, IMapChangeListener
{
    /// <summary>
    /// The land posts' model (S 006b3290; a <c>.GR2</c> name is loaded as the <c>.KEX</c> of the same base name).
    /// </summary>
    public const string OriginalLand = @"[data]\map\objects\limes.GR2";

    /// <summary>
    /// The water posts' model (S 006b3290).
    /// </summary>
    public const string OriginalWater = @"[data]\map\objects\buoy.GR2";

    /// <summary>
    /// The shaders of the two sets.
    /// </summary>
    public const string LandShader = "shaders/objects/border.gdshader", WaterShader = "shaders/objects/border_water.gdshader";

    const int Stride = 12 + 4;

    sealed class Set
    {
        public Rid Mesh;
        public Aabb Bounds;
        public readonly List<Material> Materials = new();
    }

    sealed class Batch
    {
        public Rid Multimesh, Instance;
        public int Count;
    }

    readonly Set?[] sets = new Set?[2];
    readonly Dictionary<(int X, int Y, int Set), Batch> batches = new();
    readonly HashSet<(int X, int Y)> dirty = new();
    readonly List<string> log = new();
    MapRenderer? renderer;
    MapData? map;
    PlayerColours? colours;
    int regionBlocks = 1, regionsX, regionsY;
    int rebuilt;
    double rebuildMs;
    bool castShadows;

    public string Name => "core.game.borders";

    /// <summary>
    /// The posts drawn now: land and water.
    /// </summary>
    public (int Land, int Water) Posts => (batches.Where(b => b.Key.Set == 0).Sum(b => b.Value.Count), batches.Where(b => b.Key.Set == 1).Sum(b => b.Value.Count));

    /// <summary>
    /// The regions rebuilt since the map was shown, and the milliseconds that took.
    /// </summary>
    public (int Regions, double Milliseconds) Rebuilt => (rebuilt, rebuildMs);

    public void Show(MapRenderer r, MapData m)
    {
        renderer = r;
        map = m;
        regionBlocks = Math.Max(1, r.Settings.RegionBlocks);
        int side = MapGeometry.BlockCells * regionBlocks;
        regionsX = (m.Map.Width + side - 1) / side;
        regionsY = (m.Map.Height + side - 1) / side;
        var doc = r.Context.Document("visuals/map-objects.xml")?.Root?.Element("Border");
        sets[0] = Load((string?)doc?.Attribute("land") ?? OriginalLand, LandShader);
        sets[1] = Load((string?)doc?.Attribute("water") ?? OriginalWater, WaterShader);
        colours = m.Players;
        if (colours is not null) colours.Changed += ColourChanged;
        castShadows = ShadowCasters.Casts(r.Settings.ShadowQuality, ShadowCasters.Borders);
        r.Settings.Changed += SettingsChanged;
        for (int y = 0; y < regionsY; y++)
            for (int x = 0; x < regionsX; x++) dirty.Add((x, y));
    }

    public void Clear()
    {
        if (colours is not null) colours.Changed -= ColourChanged;
        colours = null;
        if (renderer is not null) renderer.Settings.Changed -= SettingsChanged;
        foreach (var b in batches.Values) Free(b);
        batches.Clear();
        dirty.Clear();
        foreach (var s in sets)
            if (s is not null && s.Mesh.IsValid) RenderingServer.FreeRid(s.Mesh);
        Array.Clear(sets);
        log.Clear();
        rebuilt = 0;
        rebuildMs = 0;
        map = null;
        renderer = null;
    }

    // the shadow quality level decides whether the posts are drawn into the shadow map (S 0067f420, S 006884a0)
    void SettingsChanged()
    {
        if (renderer is null) return;
        bool casts = ShadowCasters.Casts(renderer.Settings.ShadowQuality, ShadowCasters.Borders);
        if (casts == castShadows) return;
        castShadows = casts;
        foreach (var b in batches.Values) RenderingServer.InstanceGeometrySetCastShadowsSetting(b.Instance, CastSetting);
    }

    RenderingServer.ShadowCastingSetting CastSetting => castShadows ? RenderingServer.ShadowCastingSetting.On : RenderingServer.ShadowCastingSetting.Off;

    void ColourChanged(int player)
    {
        for (int y = 0; y < regionsY; y++)
            for (int x = 0; x < regionsX; x++) dirty.Add((x, y));
    }

    /// <summary>
    /// Territory or heights changed: the regions the rectangles touch are built again in the next frame.
    /// </summary>
    public void MapChanged(IReadOnlyList<MapChange> changes)
    {
        if (map is null) return;
        foreach (var c in changes)
        {
            GridRect cells;
            if (c.Layer == MapLayer.Territory) cells = c.Rect;
            // the cells whose sample vertices lie in the rectangle of vertices
            else if (c.Layer == MapLayer.Heights) cells = new GridRect((c.Rect.X0 - 2) / 4, c.Rect.Y0 / 4, (c.Rect.X1 + 3) / 4, (c.Rect.Y1 + 3) / 4);
            else continue;
            var r = cells.Clamp(map.Map.Width, map.Map.Height);
            if (r.IsEmpty) continue;
            int side = MapGeometry.BlockCells * regionBlocks;
            for (int y = r.Y0 / side; y <= r.Y1 / side; y++)
                for (int x = r.X0 / side; x <= r.X1 / side; x++) dirty.Add((x, y));
        }
    }

    public void Frame(double delta)
    {
        if (renderer is null || map is null || dirty.Count == 0 || !renderer.IsInsideTree()) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var scenario = renderer.GetWorld3D().Scenario;
        foreach (var region in dirty) Build(region, scenario);
        rebuilt += dirty.Count;
        dirty.Clear();
        rebuildMs += sw.Elapsed.TotalMilliseconds;
    }

    // one region's posts of both sets, in place of what it had
    void Build((int X, int Y) region, Rid scenario)
    {
        var m = map!;
        var g = m.Geometry;
        int side = MapGeometry.BlockCells * regionBlocks;
        var cells = new GridRect(region.X * side, region.Y * side, region.X * side + side - 1, region.Y * side + side - 1);
        var posts = new List<(Vector3 Position, Color Colour)>[] { new(), new() };
        foreach (var p in TerritoryBorders.Points(m.Map, cells))
        {
            var at = g.CellCenter(new MapPos(p.X, p.Y));
            // the water posts stand at the water level (TerrainGrid::GetSeaLevelHeight S 00687050), bobbing in the shader
            if (p.Water) at.Y = g.WaterY;
            posts[p.Water ? 1 : 0].Add((at, colours?.Of(p.Owner) ?? Colors.White));
        }
        for (int s = 0; s < 2; s++)
        {
            var key = (region.X, region.Y, s);
            if (posts[s].Count == 0 || sets[s] is not { } set)
            {
                if (batches.Remove(key, out var gone)) Free(gone);
                continue;
            }
            if (!batches.TryGetValue(key, out var b))
            {
                b = new Batch { Multimesh = RenderingServer.MultimeshCreate() };
                RenderingServer.MultimeshSetMesh(b.Multimesh, set.Mesh);
                b.Instance = RenderingServer.InstanceCreate2(b.Multimesh, scenario);
                RenderingServer.InstanceSetLayerMask(b.Instance, RenderLayers.Objects);
                RenderingServer.InstanceGeometrySetCastShadowsSetting(b.Instance, CastSetting);
                batches[key] = b;
            }
            var list = posts[s];
            var buffer = new float[list.Count * Stride];
            Aabb? box = null;
            for (int i = 0; i < list.Count; i++)
            {
                var (pos, c) = list[i];
                int o = i * Stride;
                buffer[o] = 1; buffer[o + 3] = pos.X;
                buffer[o + 5] = 1; buffer[o + 7] = pos.Y;
                buffer[o + 10] = 1; buffer[o + 11] = pos.Z;
                buffer[o + 12] = c.R; buffer[o + 13] = c.G; buffer[o + 14] = c.B; buffer[o + 15] = 1;
                var bb = new Aabb(set.Bounds.Position + pos, set.Bounds.Size);
                box = box is { } a ? a.Merge(bb) : bb;
            }
            RenderingServer.MultimeshAllocateData(b.Multimesh, list.Count, RenderingServer.MultimeshTransformFormat.Transform3D, false, true);
            RenderingServer.MultimeshSetBuffer(b.Multimesh, buffer);
            // the water posts bob 0.05 up and down
            if (box is { } bx) RenderingServer.MultimeshSetCustomAabb(b.Multimesh, bx.Grow(0.1f));
            b.Count = list.Count;
        }
    }

    static void Free(Batch b)
    {
        if (b.Instance.IsValid) RenderingServer.FreeRid(b.Instance);
        if (b.Multimesh.IsValid) RenderingServer.FreeRid(b.Multimesh);
    }

    // a set's model with its materials (every mesh of the file with a diffuse texture, as the map objects); null when it
    // cannot be drawn (reported)
    Set? Load(string reference, string shaderPath)
    {
        var rc = renderer!.Context;
        if (rc.Find(reference, AssetKinds.Model) is not { } entry) { Note($"borders: model {reference} not found: those posts are not drawn"); return null; }
        ModelAsset model;
        Shader shader;
        try
        {
            if (rc.Assets.Load<object>(entry.Path, AssetKinds.Model) is not ModelAsset ma) { Note($"borders: {entry.Path} is not a model"); return null; }
            model = ma;
            shader = rc.Assets.Load<Shader>(shaderPath, AssetKinds.Shader);
        }
        catch (AssetLoadException x) { Note($"borders: {x.Message}"); return null; }
        var set = new Set();
        int surfaces = 0;
        bool first = true;
        foreach (var m in model.Data.Meshes)
        {
            if (!model.Meshes.TryGetValue(m.Name, out var arrayMesh)) continue;
            int surface = 0;
            foreach (var p in m.Primitives.Where(p => p.Indices.Length > 0))
            {
                int si = surface++;
                if (p.Material?.Texture(SadkTextureUsage.DiffuseColor)?.Path is not { } path || rc.Texture(path) is not { } tex)
                {
                    Note($"borders: {entry.Path}: {m.Name} has no diffuse texture: not drawn");
                    continue;
                }
                var mat = new ShaderMaterial { Shader = shader };
                mat.SetShaderParameter("albedo_tex", tex);
                mat.SetShaderParameter("normal_scale", model.Data.Source?.UnitScale ?? 1f);
                mat.SetShaderParameter("receive_shadow", true);
                set.Materials.Add(mat);
                if (!set.Mesh.IsValid) set.Mesh = RenderingServer.MeshCreate();
                RenderingServer.MeshAddSurface(set.Mesh, RenderingServer.MeshGetSurface(arrayMesh.GetRid(), si));
                RenderingServer.MeshSurfaceSetMaterial(set.Mesh, surfaces++, mat.GetRid());
                set.Bounds = first ? arrayMesh.GetAabb() : set.Bounds.Merge(arrayMesh.GetAabb());
                first = false;
            }
        }
        if (set.Mesh.IsValid) return set;
        Note($"borders: nothing of {entry.Path} can be drawn");
        return null;
    }

    public void Report(List<string> lines)
    {
        if (map is null) return;
        var (land, water) = Posts;
        var c = System.Globalization.CultureInfo.InvariantCulture;
        lines.Add(string.Create(c, $"territory borders: {land} land and {water} water posts in {batches.Count} batches; {rebuilt} regions built in {rebuildMs:0.0} ms"));
        lines.AddRange(log);
    }

    void Note(string line)
    {
        if (!log.Contains(line)) log.Add(line);
    }
}

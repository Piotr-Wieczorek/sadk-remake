using System.Runtime.InteropServices;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Formats.Settings;
using Core.Game.Rendering.Objects;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Streets;

/// <summary>
/// A street as the layer draws it: its id, owner, cell path and type.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record StreetSpawn(long Id, int Owner, IReadOnlyList<MapPos> Path, StreetType Type);

/// <summary>
/// A building's path from its entrance flag to its door as the layer draws it (<c>Building::CreateEntranceStreet</c>
/// S 006aa7b0): the building's id, its owner, the entrance flag's cell (<c>NNet::Flag +0x28</c> through the building's
/// <c>entranceFlagRef</c> +0xa0) and the building's anchor cell (<c>NVillage::Building +0x20</c>).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record DoorPathSpawn(long Building, int Owner, MapPos Flag, MapPos Anchor);

/// <summary>
/// The street layer's input (<see cref="StreetLayer"/>), in the simulation's terms only. Calls are made on the main thread
/// in event order; a call for an unknown id changes nothing.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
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
[Sadk.Engine.ModApi(Since = "0.4")]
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
/// <item><description>A street draws by the look of its kind (<see cref="StreetLooks"/>, <c>visuals/streets.xml</c>; by its
/// number through the match's kinds, <see cref="StreetLookTable"/>): the base game's land street (type 0) with
/// <c>texture0</c>/<c>normal0</c>, the upgraded one (type 1) with set 1, the water street (type 2) as buoys, the sea street
/// (type 3) not at all; a kind without a look with the document's default. The upgrade only moves the street to its
/// kind's upgrade, the kind-1 list for the base game's (<c>StreetRenderer::PromoteStreetToKind1</c> S 006c39f0), with no
/// transition.</description></item>
/// <item><description>A flag node, and so a crossing, exists only where a land, upgraded or water street ends [known:
/// <c>CreateFlagNode</c> S 0069ecc0 is called only by <c>StreetSet::AttachFlagNodes</c> S 0069eeb0, whose only caller is
/// <c>AddStreetFromRoute</c> S 0069f570 (a route of fewer than 2 tiles returns early), whose only caller is
/// <c>Scene::OnStreetAdded</c> S 0067f150, raised by <c>NotifyStreet_Slot3C</c> S 005309a0 from <c>Street::AppendCell</c>
/// S 006695a0, <c>NotifyAddedIfConnected</c> S 00668c70 and <c>PostLoad</c> S 00668d60, all three only for a street type other
/// than 3 (the sea street) with valid end flags]; it goes with its last
/// street (<c>DetachFlagNodes</c> S 0069e880). A lone flag, and a harbour flag reached only by its sea routes, has none;
/// the flag models have no ground piece of their own (<c>Scene::OnFlagCreated</c> S 00682ca0). A crossing becomes kind 1
/// (drawn paved) when one of its streets is upgraded (<c>StreetSet::PromoteStreetToKind1</c> S 0067f1a0) and stays so; one
/// made by an upgraded street stays plain in the original (<c>AttachFlagNodes</c> registers the node before attaching the
/// street, <c>RegisterCrossing</c> S 006c3160), or turns kind 1 at once with the look setting
/// <see cref="RenderSettings.StreetCrossings"/> <see cref="StreetCrossingMode.Paved"/> (the nodes and their kinds:
/// <see cref="FlagNodes"/>); its corners in a water street's direction keep the centre's height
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
/// (<c>street_shader.fx</c>). A water street is a buoy chain, not a strip (<c>StreetBuoy::BuildBuoyChain</c> S 006e1e30):
/// per segment of its spline at the sea level two copies of <c>street_buoy</c> beside the frame at <c>t</c> = 0.5, drawn in
/// the pass <c>RenderBuoys</c> (one <c>MultiMeshInstance3D</c> per street).
/// The sea routes' ribbon (<c>RenderRoutes</c>, <c>StreetRenderer::DrawRoutes</c> S 006c29a0) is not drawn: the original's is
/// practically invisible (the maintainer's decision 2026-10-25); the routes' buoys are map objects.
/// <para>
/// The remake's own timing: a street, crossing or door path that an event touches is laid once at the end of the frame
/// however many of the frame's ticks touched it, and on the workers (the strips sample the drawn surface thousands of times a
/// street, which at the finer terrain details took the main thread 65–120 ms for one street on a big map); the main thread
/// swaps the finished meshes in, so a change shows a frame or a few later. The original lays them in the event.
/// </para>
/// </summary>
public sealed class StreetLayer : IMapLayer, IStreetSink, IMapChangeListener, IStreetBuoys
{
    sealed class StreetRecord(StreetSpawn spawn)
    {
        public StreetSpawn Spawn = spawn;
        public MeshInstance3D? Node;
        public MultiMeshInstance3D? Buoys;
        public GridRect Cells = spawn.Path.Aggregate(GridRect.Empty, (r, c) => r.Include(c));
        // the node's world box as it stands since its last lay (WorldBounds); known: asked since the lay
        public Aabb World;
        public bool WorldKnown;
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
    // the flag nodes with their streets and crossing kinds (the look set by Show), and each one's drawn crossing
    readonly FlagNodes nodes = new(StreetCrossingMode.Paved);
    readonly Dictionary<MapPos, MeshInstance3D> crossingNodes = new();
    // the cells whose crossing kind an upgrade or a look change changed
    readonly List<MapPos> changedKinds = new();
    readonly Dictionary<long, DoorRecord> doors = new();
    readonly List<DoorRecord> leavingDoors = new();
    readonly List<string> log = new();
    readonly ShaderMaterial?[] materials = new ShaderMaterial?[4];
    // the strips of looks with textures of their own, by their textures and set; the street shader they are made with
    readonly Dictionary<(string? Texture, string? Normal, bool Paved), ShaderMaterial?> ownMaterials = new();
    Shader? stripShader;
    // the looks of the shown map's street kinds (visuals/streets.xml), by street number
    StreetLookTable? looks;
    ShaderMaterial? buoyMaterial;
    Mesh? buoyMesh;
    MapRenderer? renderer;
    // the fog of war the door paths hide with, resolved when a map is shown
    FogOfWar.IFogOfWar? fog;
    GeometryInstance3D.ShadowCastingSetting buoyCast = GeometryInstance3D.ShadowCastingSetting.On;

    // the buoys' casting at the shadow quality level (ShadowCasters.Buoys)
    GeometryInstance3D.ShadowCastingSetting BuoyCast =>
        ShadowCasters.CastSetting(renderer?.Settings.ShadowQuality ?? ShadowCasters.MaxLevel, ShadowCasters.Buoys);
    MapData? map;
    StreetGfx? gfx;
    // the layer's sources in the order they came (AddSource), each with its connection while a map is shown
    readonly List<SourceLink> sources = new();

    sealed class SourceLink(IStreetSource source)
    {
        public readonly IStreetSource Source = source;
        public IDisposable? Connection;
    }
    // the terrain surface the meshes lie on (MapGeometry.HeightMode when they were built) and the levels they follow
    // (MapGeometry.Lod)
    Terrain.SurfaceMode heightMode;
    Terrain.TerrainLodChain? lod;

    // the streets, crossings and door paths to lay again: gathered from the events of a frame's ticks, so each is laid once a
    // frame however many changes touched it, and laid on the workers (LayPending); the main thread only swaps the meshes in
    readonly HashSet<long> dirtyStreets = new();
    readonly HashSet<MapPos> dirtyCrossings = new();
    readonly HashSet<DoorRecord> dirtyDoors = new();
    enum LayKind : byte { Street, Crossing, Door }

    // one lay: what its geometry needs, read on the main thread when the batch starts (StreetLay, CrossingLay, DoorLay); the
    // geometry is built on a worker and copied into Godot's form there (Build), then put in place on the main thread if its
    // record is still the shown one (Apply). A value in the batch's array: a lay makes no object of its own
    struct Lay
    {
        public LayKind Kind;
        // a street: its record and the spawn it had when the lay started, the trims at shared flag nodes
        public StreetRecord? Street;
        public StreetSpawn? Spawn;
        public bool TrimStart, TrimEnd;
        // a crossing: its cell and node, its centre (From) and the directions water streets leave it in
        public MapPos Cell;
        public FlagNodes.Node? Node;
        public int Water;
        // a door path: its record, from the flag (From) to the anchor (To)
        public DoorRecord? Door;
        public Vector3 From, To;
        public ShaderMaterial? Material;
    }

    // the running batch: its lays, and per lay the arrays or the error its worker left. The arrays are kept from batch to
    // batch and grown as needed (layCount of them in use); a batch dropped while it runs (Clear) keeps the ones it writes
    Lay[] laying = [];
    StreetArrays?[] laid = [];
    string?[] layErrors = [];
    int layCount;
    // lays started since the map was shown, by kind (Report)
    readonly long[] laysStarted = new long[3];
    // the batch running on .NET's pool (Godot's pool wants every group task waited for, also at exit)
    Task? layWork;

    /// <summary>
    /// Whether lays wait or run: a change shows once its lay has run (a frame or a few later).
    /// </summary>
    public bool Pending => layWork is not null || dirtyStreets.Count > 0 || dirtyCrossings.Count > 0 || dirtyDoors.Count > 0;

    public string Name => "core.game.streets";

    /// <summary>
    /// The street and crossing nodes' root (<c>Streets</c>).
    /// </summary>
    public Node3D? Root { get; private set; }

    /// <summary>
    /// Adds a source the layer draws streets and door paths from (docs/remake/mod-api.md §5.5): in a match the match's
    /// <see cref="IStreetSource"/> (core.game's feed of the tick records, or what a mod's match service put over it), and any of
    /// a mod's own beside it, each with ids of its own. Added before or after a map is shown; the layer connects to every source
    /// while a map is shown, in the order they came. Disposing the result disconnects the source and takes it away.
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4")]
    public IDisposable AddSource(IStreetSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var link = new SourceLink(source);
        sources.Add(link);
        if (map is not null) link.Connection = source.Connect(this);
        return new Undo(() =>
        {
            link.Connection?.Dispose();
            link.Connection = null;
            sources.Remove(link);
        });
    }

    /// <summary>
    /// The sources the layer draws from now, in their order.
    /// </summary>
    public IReadOnlyList<IStreetSource> Sources => sources.ConvertAll(l => l.Source);

    public int Count => streets.Count;

    /// <summary>
    /// The node of a street, or null.
    /// </summary>
    public MeshInstance3D? Node(long id) => streets.GetValueOrDefault(id)?.Node;

    /// <summary>
    /// The world box of a street's drawn strip (its node's global transform times its mesh's box), or null for no such street
    /// or none drawn. A strip stands still between two lays, so the box is asked of Godot once after each lay and kept
    /// (the characters' street pass asks it for every street in view every frame, <see cref="Characters.CharacterEvasion.StreetBounds"/>);
    /// a moved root asks again (<see cref="Frame"/>).
    /// </summary>
    public Aabb? WorldBounds(long id)
    {
        if (!streets.TryGetValue(id, out var r) || r.Node is not { } n) return null;
        if (!r.WorldKnown)
        {
            r.World = n.GlobalTransform * n.GetAabb();
            r.WorldKnown = true;
        }
        return r.World;
    }

    // the root's global transform the kept street boxes were made with (WorldBounds)
    Transform3D rootTransform = Transform3D.Identity;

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
    public IEnumerable<MapPos> Crossings => nodes.Cells;

    public void Show(MapRenderer renderer, MapData map)
    {
        this.renderer = renderer;
        this.map = map;
        fog = renderer.Services.Get<FogOfWar.IFogOfWar>();
        if (fog is not null) fog.Changed += FogChanged;
        var rc = renderer.Context;
        gfx = map.Settings.Street;
        var lookDocument = StreetLooks.Of(rc);
        log.AddRange(lookDocument.Problems);
        looks = new StreetLookTable(lookDocument, map.StreetKinds, log.Add);
        heightMode = map.Geometry.HeightMode;
        lod = map.Geometry.Lod;
        nodes.SetLook(renderer.Settings.StreetCrossings, null);
        Root = new Node3D { Name = "Streets" };
        renderer.AddChild(Root);
        if (gfx is null || gfx.NumSegments < 1 || gfx.Width <= 0)
            log.Add("graphics.xml: no usable <Street>: streets are not drawn");
        else
        {
            var shaderMap = ShaderMap.Of(rc);
            var path = gfx.Shader is { } fx ? shaderMap.Find(fx, null)?.ShaderFor(ObjectPass.Blend) : null;
            Shader? shader = null;
            if (path is null) log.Add($"shaders/fx-map.xml: no blended shader for {gfx.Shader ?? "<Street shader>"}: streets are not drawn");
            else
                try { shader = rc.Assets.Load<Shader>(path, Sadk.Engine.Assets.AssetKinds.Shader); }
                catch (Sadk.Engine.Assets.AssetLoadException x) { log.Add($"{path}: {x.Message}"); }
            stripShader = shader;
            if (shader is not null)
            {
                // the original's order in pass RenderStreet: kind-1 streets, kind-0 streets, kind-1 crossings, kind-0 crossings,
                // then the buoys (StreetRenderer::Render S 006c3ab0); all of it before the buildings' ground decals and the
                // map objects (CMapRenderer::Render S 006898f0: streets are layer 2, buildings with their decals layer 4, map
                // objects layer 5), whose materials keep Godot's default priority 0, and after the terrain's blend layers
                materials[0] = Material(rc, shader, gfx.Texture0, gfx.Normal0, PassPriority + 1);
                materials[1] = Material(rc, shader, gfx.Texture1, gfx.Normal1, PassPriority);
                materials[2] = Material(rc, shader, gfx.CrossingTexture0, gfx.CrossingNormal0, PassPriority + 3);
                materials[3] = Material(rc, shader, gfx.CrossingTexture1, gfx.CrossingNormal1, PassPriority + 2);
            }
            LoadBuoy(rc, shaderMap);
        }
        // a source may add another while it connects: the list is walked by index
        for (int i = 0; i < sources.Count; i++) sources[i].Connection ??= sources[i].Source.Connect(this);
    }

    /// <summary>
    /// The render priority of the first street pass, the kind-1 streets; the passes of <c>StreetRenderer::Render</c>
    /// S 006c3ab0 follow in its order: + 1 the kind-0 streets and the door paths, + 2 the kind-1 crossings, + 3 the kind-0
    /// crossings, + 4 the previews of a street under construction (<c>RenderStreetUnderConstruction</c>), + 5 the buoys. All after
    /// the terrain's blend layers and below Godot's default 0, which the buildings' ground decals and the map objects keep
    /// (<see cref="DrawOrder.Streets"/>).
    /// </summary>
    public static int PassPriority => DrawOrder.Streets;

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

    /// <summary>
    /// The water streets' buoy: the model the original loads by a literal path at scale 1 (<c>StreetBuoy::ctor</c>
    /// S 006e2350, <c>[data]\map\objects\street_buoy.GR2</c>, an executable default), <c>graphics.xml &lt;Street
    /// buoyTexture&gt;</c>, and the buoy pass's shader through the shader map (<c>street_shader.fx</c>, type <c>buoy</c>).
    /// </summary>
    public static string BuoyModel => @"[data]\map\objects\street_buoy.GR2";

    /// <summary>
    /// The loaded buoy mesh (<see cref="BuoyModel"/>), null while none could be loaded (<see cref="IStreetBuoys"/>).
    /// </summary>
    public Mesh? BuoyMesh => buoyMesh;

    /// <summary>
    /// The buoy pass's material (<c>RenderBuoys</c>, white <c>color_modifier</c>), null while the buoy could not be loaded.
    /// </summary>
    public ShaderMaterial? BuoyMaterial => buoyMaterial;

    public void ProvideServices(RenderServices services) => services.Provide<IStreetBuoys>(this);

    void LoadBuoy(Sadk.Presentation.Rendering.RenderContext rc, ShaderMap shaderMap)
    {
        var path = gfx?.Shader is { } fx ? shaderMap.Find(fx, "buoy")?.ShaderFor(ObjectPass.Blend) : null;
        if (path is null) { log.Add("shaders/fx-map.xml: no buoy shader for the street shader: water streets are not drawn"); return; }
        Shader shader;
        try { shader = rc.Assets.Load<Shader>(path, Sadk.Engine.Assets.AssetKinds.Shader); }
        catch (Sadk.Engine.Assets.AssetLoadException x) { log.Add($"{path}: {x.Message}"); return; }
        if (rc.Texture(gfx!.BuoyTexture) is not { } texture) { log.Add($"buoy texture {gfx.BuoyTexture ?? "(none)"} missing: water streets are not drawn"); return; }
        if (rc.Find(BuoyModel, Sadk.Engine.Assets.AssetKinds.Model) is not { } entry) { log.Add($"{BuoyModel}: not found: water streets are not drawn"); return; }
        try
        {
            if (rc.Assets.Load<object>(entry.Path, Sadk.Engine.Assets.AssetKinds.Model) is Sadk.Presentation.Assets.ModelAsset m
                && m.Data.Meshes.FirstOrDefault() is { } first && m.Meshes.TryGetValue(first.Name, out var mesh))
                buoyMesh = mesh;
            else log.Add($"{entry.Path}: no mesh: water streets are not drawn");
        }
        catch (Sadk.Engine.Assets.AssetLoadException x) { log.Add($"{entry.Path}: {x.Message}"); return; }
        buoyMaterial = new ShaderMaterial { Shader = shader, RenderPriority = PassPriority + 5 };
        buoyMaterial.SetShaderParameter("albedo_tex", texture);
    }

    public void Clear()
    {
        if (fog is not null) fog.Changed -= FogChanged;
        foreach (var link in sources)
        {
            link.Connection?.Dispose();
            link.Connection = null;
        }
        // a running lay finishes unseen: its results are not read, and it keeps the arrays it writes to itself
        if (layWork is not null)
        {
            laying = [];
            laid = [];
            layErrors = [];
        }
        else
        {
            Array.Clear(laying, 0, layCount);
            Array.Clear(laid, 0, layCount);
        }
        layWork = null;
        layCount = 0;
        Array.Clear(laysStarted);
        dirtyStreets.Clear();
        dirtyCrossings.Clear();
        dirtyDoors.Clear();
        streets.Clear();
        nodes.Clear();
        crossingNodes.Clear();
        doors.Clear();
        leavingDoors.Clear();
        if (Root is not null)
        {
            Root.GetParent()?.RemoveChild(Root);
            Root.QueueFree();
            Root = null;
        }
        Array.Clear(materials);
        ownMaterials.Clear();
        stripShader = null;
        looks = null;
        buoyMaterial = null;
        buoyMesh = null;
        map = null;
        renderer = null;
        fog = null;
    }

    public void Report(List<string> lines)
    {
        lines.Add($"streets: {streets.Count} ({streets.Values.Count(r => LookOf(r.Spawn.Type).Buoys)} with buoys), " +
                  $"crossings: {nodes.Count}, door paths: {doors.Count}");
        lines.Add($"street lays: {laysStarted[(int)LayKind.Street]} streets, {laysStarted[(int)LayKind.Crossing]} crossings, " +
                  $"{laysStarted[(int)LayKind.Door]} door paths");
        // the crossings as drawn, by their mesh's material: all of them and those where an upgraded street ends
        int paved = 0, plain = 0, upgradedPaved = 0, upgradedPlain = 0;
        foreach (var (cell, shown) in crossingNodes)
        {
            if (!nodes.TryGet(cell, out var node) || shown.Mesh is not { } mesh || mesh.GetSurfaceCount() == 0) continue;
            ulong drawn = mesh.SurfaceGetMaterial(0)?.GetInstanceId() ?? 0;
            bool isPaved = drawn != 0 && drawn == materials[3]?.GetInstanceId(), isPlain = drawn != 0 && drawn == materials[2]?.GetInstanceId();
            bool upgraded = nodes.HasUpgraded(node);
            if (isPaved) { paved++; if (upgraded) upgradedPaved++; }
            if (isPlain) { plain++; if (upgraded) upgradedPlain++; }
        }
        lines.Add($"crossings drawn ({nodes.Look}): {paved} paved, {plain} plain; where an upgraded street ends: {upgradedPaved} paved, " +
                  $"{upgradedPlain} plain");
        lines.AddRange(log);
    }

    /// <summary>
    /// The door paths of demolished buildings stay while the building sinks (<c>BuildingRenderer</c> keeps the render building
    /// until its demolition progress reaches 1, the same rate as the building layer's sink); each goes the frame after.
    /// </summary>
    public void Frame(double delta)
    {
        // the kept street boxes are the root's; a moved root makes them again
        if (Root is { } root && root.IsInsideTree() && root.GlobalTransform is var t && t != rootTransform)
        {
            rootTransform = t;
            foreach (var r in streets.Values) r.WorldKnown = false;
        }
        LayPending();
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

    /// <summary>
    /// The door paths follow their buildings' hidden state; another terrain surface or chain of levels (the terrain detail's
    /// <see cref="MapGeometry.HeightMode"/> and <see cref="MapGeometry.Lod"/>, which the terrain layer sets before this layer's
    /// turn) lays every street, crossing and door path on it again; another crossing look (<see cref="RenderSettings.StreetCrossings"/>) draws each crossing whose
    /// kind it changes again: kind 1 when promoted, or with paved crossings when one of its streets is upgraded.
    /// </summary>
    public void ApplySettings()
    {
        if (renderer?.Settings.StreetCrossings is { } look && look != nodes.Look)
        {
            changedKinds.Clear();
            nodes.SetLook(look, changedKinds);
            foreach (var cell in changedKinds) RebuildCrossing(cell);
        }
        if (BuoyCast is var cast && cast != buoyCast)
        {
            buoyCast = cast;
            foreach (var r in streets.Values)
                if (r.Buoys is { } buoys) buoys.CastShadow = cast;
        }
        if (map is not null && (map.Geometry.HeightMode != heightMode || map.Geometry.Lod != lod))
        {
            heightMode = map.Geometry.HeightMode;
            lod = map.Geometry.Lod;
            foreach (var r in streets.Values) Rebuild(r);
            foreach (var cell in nodes.Cells) RebuildCrossing(cell);
            foreach (var d in doors.Values.Concat(leavingDoors)) RebuildDoor(d);
        }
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
    // blocks were revealed or the fog of war was switched on or off: the door paths follow their buildings' blocks
    void FogChanged()
    {
        foreach (var d in doors.Values) ApplyHidden(d);
        foreach (var d in leavingDoors) ApplyHidden(d);
    }

    void ApplyHidden(DoorRecord d)
    {
        if (d.Node is null) return;
        d.Node.Visible = fog is null || fog.ShowsBlockOf(d.Spawn.Anchor.X, d.Spawn.Anchor.Y);
    }

    // ── IStreetSink ───────────────────────────────────────────────────────────────────────────────────────────────

    public void Add(StreetSpawn street)
    {
        if (map is null || Root is null || street.Path.Count < 2 || streets.ContainsKey(street.Id)) return;
        // a sea street raises no "street added"; one that came anyway, or of another kind whose look is not drawn, has
        // neither a strip nor flag nodes
        var look = LookOf(street.Type);
        if (!look.Drawn) return;
        var r = new StreetRecord(street);
        streets[street.Id] = r;
        // StreetSet::AttachFlagNodes S 0069eeb0: the nodes on the first and the last cell and their kinds (FlagNodes.Add)
        nodes.Add(street.Id, street.Path[0], street.Path[^1], look.Paved);
        Rebuild(r);
        RefreshNodes(street.Path[0], street.Path[^1], street.Id);
    }

    public void Remove(long id)
    {
        if (!streets.Remove(id, out var r)) return;
        r.Node?.QueueFree();
        r.Buoys?.QueueFree();
        // DetachFlagNodes S 0069e880: a node goes with its last street
        nodes.Remove(id);
        RefreshNodes(r.Spawn.Path[0], r.Spawn.Path[^1], id);
    }

    public void Upgrade(long id)
    {
        if (!streets.TryGetValue(id, out var r)) return;
        r.Spawn = r.Spawn with { Type = looks?.UpgradeOf(r.Spawn.Type) ?? StreetType.Upgraded };
        Rebuild(r);
        // StreetSet::PromoteStreetToKind1 S 0067f1a0: both flag nodes become kind-1 crossings
        changedKinds.Clear();
        nodes.Upgrade(id, changedKinds);
        foreach (var cell in changedKinds) RebuildCrossing(cell);
    }

    public void HeightsChanged(GridRect vertices)
    {
        if (map is null || vertices.IsEmpty) return;
        // the cells whose drawn surface the vertices touch, one cell around
        var cells = new GridRect(vertices.X0 / 4 - 1, vertices.Y0 / 4 - 1, vertices.X1 / 4 + 1, vertices.Y1 / 4 + 1);
        foreach (var r in streets.Values)
            if (Overlaps(r.Cells, cells)) Rebuild(r);
        foreach (var cell in nodes.Cells)
            if (cells.Contains(cell)) RebuildCrossing(cell);
        // CStreet::OnTerrainRegionChanged S 006ccaf0: the door path's cell bounds
        foreach (var d in doors.Values)
            if (Overlaps(d.Cells, cells)) RebuildDoor(d);
        foreach (var d in leavingDoors)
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
        RefreshNode(a, except);
        RefreshNode(b, except);
    }

    void RefreshNode(MapPos cell, long except)
    {
        // a node gone with its last street takes its crossing along
        if (!nodes.TryGet(cell, out var node))
        {
            if (crossingNodes.Remove(cell, out var shown)) shown.QueueFree();
            return;
        }
        RebuildCrossing(cell);
        foreach (var id in node.Streets)
            if (id != except && streets.TryGetValue(id, out var other)) Rebuild(other);
    }

    void Rebuild(StreetRecord r)
    {
        if (map is null || Root is null || gfx is null) return;
        var look = LookOf(r.Spawn.Type);
        if (look.Buoys) BuildBuoys(r);
        if (look.Strip) dirtyStreets.Add(r.Spawn.Id);
        // an upgrade to a kind of another look takes what the old one drew away
        if (!look.Buoys && r.Buoys is not null)
        {
            r.Buoys.QueueFree();
            r.Buoys = null;
        }
        if (!look.Strip && r.Node is not null)
        {
            r.Node.QueueFree();
            r.Node = null;
            r.WorldKnown = false;
        }
    }

    // the look of a street number (a plain land strip before a map is shown)
    StreetLook LookOf(StreetType type) => looks?.Of(type) ?? PlainStrip;

    static readonly StreetLook PlainStrip = new("");

    // a look's strip material: the set's, or one of its own textures over the set's place in the pass order
    ShaderMaterial? StripMaterial(StreetLook look)
    {
        if (look.Texture is null && look.Normal is null) return materials[look.Paved ? 1 : 0];
        var key = (look.Texture, look.Normal, look.Paved);
        if (ownMaterials.TryGetValue(key, out var made)) return made;
        made = renderer is null || stripShader is null ? null
            : Material(renderer.Context, stripShader, look.Texture ?? (look.Paved ? gfx!.Texture1 : gfx!.Texture0),
                look.Normal ?? (look.Paved ? gfx!.Normal1 : gfx!.Normal0), PassPriority + (look.Paved ? 0 : 1));
        ownMaterials[key] = made;
        return made;
    }

    // a street's strip: what the lay needs is read here, on the main thread (the trims at shared flag nodes, the
    // look's material; the spawn holds the path); the spline and the strip on the drawn surface are built on a worker (Build)
    Lay StreetLay(StreetRecord r)
    {
        var spawn = r.Spawn;
        var path = spawn.Path;
        return new Lay
        {
            Kind = LayKind.Street,
            Street = r,
            Spawn = spawn,
            TrimStart = nodes.TryGet(path[0], out var s) && s.Streets.Count > 1,
            TrimEnd = nodes.TryGet(path[^1], out var e) && e.Streets.Count > 1,
            Material = StripMaterial(LookOf(spawn.Type)),
        };
    }

    /// <summary>
    /// <c>StreetBuoy::BuildBuoyChain</c> S 006e1e30: the spline through the cells at the sea level
    /// (<c>CStreet::BuildSpline</c> S 006cd320 with <c>TerrainGrid::GetSeaLevelHeight</c>; its normals straight up), and per
    /// segment the frame at <c>t</c> = 0.5 with two buoys at <c>mid ∓ side · buoyDistance</c>, <c>side</c> = normal ×
    /// tangent; the copies are moved, not turned.
    /// </summary>
    public static Vector3[] BuoyPositions(IReadOnlyList<Vector3> cells, float seaLevel, float buoyDistance)
    {
        var points = cells.Select(c => new Vector3(c.X, seaLevel, c.Z)).ToArray();
        var spline = new RouteSpline(points, points.Select(_ => Vector3.Up).ToArray());
        var result = new Vector3[2 * Math.Max(0, points.Length - 1)];
        for (int seg = 0; seg < points.Length - 1; seg++)
        {
            var (mid, tangent, normal) = spline.Frame(seg, 0.5f);
            // normal x tangent in the original's axes is tangent x normal in Godot's (z negated); the right buoy first
            var side = tangent.Cross(normal);
            result[2 * seg] = mid + side * buoyDistance;
            result[2 * seg + 1] = mid - side * buoyDistance;
        }
        return result;
    }

    void BuildBuoys(StreetRecord r)
    {
        if (map is null || Root is null || gfx is null || buoyMesh is null || buoyMaterial is null) return;
        var g = map.Geometry;
        var positions = BuoyPositions(r.Spawn.Path.Select(c => g.CellCenter(c)).ToArray(), g.WaterY, gfx.BuoyDistance);
        var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = buoyMesh, InstanceCount = positions.Length };
        for (int i = 0; i < positions.Length; i++) multi.SetInstanceTransform(i, new Transform3D(Basis.Identity, positions[i]));
        if (r.Buoys is null)
        {
            // the buoys cast while the shadow mask has their bit (StreetSet::RenderBuoysWithEffect from S 006884a0)
            r.Buoys = new MultiMeshInstance3D { Name = $"Buoys {r.Spawn.Id}", MaterialOverride = buoyMaterial, CastShadow = BuoyCast };
            Root.AddChild(r.Buoys);
        }
        OwnedMeshes.Replace(r.Buoys, multi);
    }

    void RebuildCrossing(MapPos cell)
    {
        if (map is null || Root is null || gfx is null) return;
        dirtyCrossings.Add(cell);
    }

    Lay CrossingLay(MapPos cell, FlagNodes.Node node) => new()
    {
        Kind = LayKind.Crossing,
        Cell = cell,
        Node = node,
        From = map!.Geometry.CellCenter(cell),
        Water = WaterDirections(cell, node),
        Material = materials[node.Kind1 ? 3 : 2],
    };

    // the hex directions in which a water street leaves the node (StreetFlagNode +0x40 streets[direction], the direction to the
    // street's second or second-to-last cell, CStreet::GetDirectionToPathPoint S 006ccd70)
    int WaterDirections(MapPos cell, FlagNodes.Node node)
    {
        int mask = 0;
        foreach (var id in node.Streets)
        {
            if (!streets.TryGetValue(id, out var r) || !LookOf(r.Spawn.Type).AtSeaLevel) continue;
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
        dirtyDoors.Add(d);
    }

    Lay DoorLay(DoorRecord d) => new()
    {
        Kind = LayKind.Door,
        Door = d,
        From = map!.Geometry.CellCenter(d.Spawn.Flag),
        To = map.Geometry.CellCenter(d.Spawn.Anchor),
    };

    // a lay's geometry on the drawn surface with its levels. On a worker: it reads the lay, the geometry and the settings only
    static StreetMeshData Build(in Lay lay, MapGeometry g, StreetGfx street, Terrain.TerrainLodChain? chain)
    {
        var heightAt = g.HeightSampler;
        StreetMeshData data;
        switch (lay.Kind)
        {
            case LayKind.Street:
                var path = lay.Spawn!.Path;
                // the spline keeps the two arrays (RouteSpline.Over)
                var points = new Vector3[path.Count];
                var normals = new Vector3[path.Count];
                for (int i = 0; i < points.Length; i++)
                {
                    points[i] = g.CellCenter(path[i]);
                    normals[i] = StreetMesher.GroundNormal(points[i].X, points[i].Z, heightAt);
                }
                data = StreetMesher.Strip(RouteSpline.Over(points, normals), street.NumSegments, street.Width, street.TexStretch,
                    lay.TrimStart, lay.TrimEnd, heightAt);
                break;
            case LayKind.Crossing:
                // a land corner's normal: the plane normal of the terrain triangle under it (SampleHeightAndNormal S 00687e60)
                data = StreetMesher.Crossing(lay.From, street.CrossingRadius, heightAt, lay.Water, StreetMesher.CrossingPieces,
                    g.PlaneNormalSampler);
                break;
            default:
                data = StreetMesher.Straight(lay.From, lay.To, StreetMesher.GroundNormal(lay.From.X, lay.From.Z, heightAt),
                    StreetMesher.GroundNormal(lay.To.X, lay.To.Z, heightAt), street.Width, street.TexStretch, heightAt, street.NumSegments);
                break;
        }
        return FollowLevels(data, g, chain);
    }

    // a finished lay put in place, if its record is still the shown one. A node gets its name when it is made
    void Apply(in Lay lay, StreetArrays arrays)
    {
        switch (lay.Kind)
        {
            case LayKind.Street:
            {
                var r = lay.Street!;
                var spawn = lay.Spawn!;
                if (!streets.TryGetValue(spawn.Id, out var shown) || shown != r) return;
                // upgraded while the lay ran to a kind whose look has no strip (Rebuild took the node away)
                if (!LookOf(r.Spawn.Type).Strip) return;
                r.Node = Place(r.Node, r.Node is null ? $"Street {spawn.Id}" : null, arrays, lay.Material);
                r.WorldKnown = false;
                if (r.Node is not null)
                {
                    r.Node.SetMeta(OwnerMeta, spawn.Owner);
                    r.Node.SetMeta(StreetTypeMeta, (int)spawn.Type);
                }
                break;
            }
            case LayKind.Crossing:
            {
                var cell = lay.Cell;
                if (!nodes.TryGet(cell, out var current) || current != lay.Node) return;
                var had = crossingNodes.GetValueOrDefault(cell);
                if (Place(had, had is null ? $"Crossing {cell}" : null, arrays, lay.Material) is { } placed) crossingNodes[cell] = placed;
                else crossingNodes.Remove(cell);
                break;
            }
            default:
            {
                var d = lay.Door!;
                bool shown = doors.TryGetValue(d.Spawn.Building, out var current) && current == d || leavingDoors.Contains(d) && !d.Gone;
                if (!shown) return;
                d.Node = Place(d.Node, d.Node is null ? $"DoorPath {d.Spawn.Building}" : null, arrays, materials[0]);
                if (d.Node is not null) d.Node.SetMeta(OwnerMeta, d.Spawn.Owner);
                ApplyHidden(d);
                break;
            }
        }
    }

    // the finished lays put in place, then the ones gathered since started on the workers (one batch at a time; a record
    // changed again while its lay runs is laid again by the next batch). No lambda in here: its closure would be made at
    // every call, and this runs every frame (StartLays holds the batch's)
    void LayPending()
    {
        if (layWork is not null)
        {
            if (!layWork.IsCompleted) return;
            for (int i = 0; i < layCount; i++)
            {
                if (layErrors[i] is { } why) GD.PrintErr($"core.game.streets: a lay failed: {why}");
                else if (laid[i] is { } arrays)
                {
                    Apply(in laying[i], arrays);
                    arrays.Dispose();
                }
            }
            // the batch's records, nodes and arrays are let go; the arrays themselves stay for the next batch
            Array.Clear(laying, 0, layCount);
            Array.Clear(laid, 0, layCount);
            Array.Clear(layErrors, 0, layCount);
            layCount = 0;
            layWork = null;
        }
        if (map is null || Root is null || gfx is null || !Pending) return;
        int most = dirtyStreets.Count + dirtyCrossings.Count + dirtyDoors.Count;
        if (laying.Length < most)
        {
            int room = Math.Max(most, 2 * laying.Length);
            laying = new Lay[room];
            laid = new StreetArrays?[room];
            layErrors = new string?[room];
        }
        int n = 0;
        foreach (var id in dirtyStreets)
            if (streets.TryGetValue(id, out var r) && LookOf(r.Spawn.Type).Strip) laying[n++] = StreetLay(r);
        foreach (var cell in dirtyCrossings)
            if (nodes.TryGet(cell, out var node)) laying[n++] = CrossingLay(cell, node);
        foreach (var d in dirtyDoors)
            if (doors.TryGetValue(d.Spawn.Building, out var current) && current == d || leavingDoors.Contains(d)) laying[n++] = DoorLay(d);
        dirtyStreets.Clear();
        dirtyCrossings.Clear();
        dirtyDoors.Clear();
        if (n == 0) return;
        for (int i = 0; i < n; i++) laysStarted[(int)laying[i].Kind]++;
        layCount = n;
        layWork = StartLays(laying, laid, layErrors, n, map.Geometry, gfx, map.Geometry.Lod);
    }

    static Task<ParallelLoopResult> StartLays(Lay[] batch, StreetArrays?[] results, string?[] errors, int count, MapGeometry g, StreetGfx street,
        Terrain.TerrainLodChain? chain) =>
        Task.Run(() => Parallel.For(0, count, ParallelWork.Options, i =>
        {
            try
            {
                var data = Build(in batch[i], g, street, chain);
                results[i] = StreetArrays.Of(data);
                data.Return();
            }
            catch (Exception x) { errors[i] = x.Message; }
        }));

    // the streets' metadata names as Godot's StringName, made once: a string passed where Godot takes a StringName makes a new
    // one per call, a tracked object with a finalizer, and every lay sets them
    static readonly StringName OwnerMeta = "owner", StreetTypeMeta = "street_type";

    // name: for a node that is made here (null with a node)
    MeshInstance3D? Place(MeshInstance3D? node, string? name, StreetArrays arrays, Material? material)
    {
        if (material is null || arrays.IsEmpty)
        {
            if (node is not null) OwnedMeshes.Free(node);
            return null;
        }
        // a node laid again keeps its mesh and takes the new surface into it: no new mesh object per lay
        if (node?.Mesh is ArrayMesh held)
        {
            arrays.Into(held, material);
            return node;
        }
        var mesh = arrays.ToMesh(material);
        if (node is null)
        {
            node = new MeshInstance3D { Name = name ?? "Street", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            Root!.AddChild(node);
        }
        OwnedMeshes.Replace(node, mesh);
        return node;
    }

    /// <summary>
    /// Gives every vertex of a laid mesh what it carries to lie on the level of detail the terrain draws under it
    /// (<see cref="Terrain.GroundLevels"/>, <see cref="StreetMeshData.Levels"/>); nothing without a chain (no terrain shown).
    /// Thread-safe: a lay runs on a worker, and the levels are made there in the form the mesh takes them. Returns
    /// <paramref name="data"/>.
    /// </summary>
    public static StreetMeshData FollowLevels(StreetMeshData data, MapGeometry g, Terrain.TerrainLodChain? chain)
    {
        data.Levels = null;
        if (chain is null) return data;
        var levels = data.LevelArrays(data.Positions.Count);
        for (int i = 0; i < data.Positions.Count; i++)
        {
            var p = data.Positions[i];
            levels.Set(i, g.LevelsAt(chain, p.X, p.Z));
        }
        data.Levels = levels;
        return data;
    }

    /// <summary>
    /// A street mesh for the street shader (streets/street.gdshader): its levels (<see cref="StreetMeshData.Levels"/>) in
    /// <c>CUSTOM0</c> to <c>CUSTOM3</c>, its bounds grown by how far they move it. The lists are copied straight from their
    /// spans into Godot's packed arrays; <paramref name="data"/> can be returned (<see cref="StreetMeshData.Return"/>) after.
    /// </summary>
    public static ArrayMesh MeshOf(StreetMeshData data, Material material)
    {
        using var arrays = StreetArrays.Of(data);
        return arrays.ToMesh(material);
    }
}

/// <summary>
/// A laid street mesh in Godot's form: the surface's arrays copied straight from a <see cref="StreetMeshData"/>'s spans into
/// Godot's packed arrays (its levels in <c>CUSTOM0</c> to <c>CUSTOM3</c>), their formats and how far the shader moves a vertex.
/// Made where the lay ran, a worker (copying needs no rendering server), so the data goes back to its pool at once and a
/// batch of lays holds no more data than ran at once; made into a mesh on the main thread (<see cref="ToMesh"/>) and disposed
/// there.
/// </summary>
public sealed class StreetArrays : IDisposable
{
    readonly Godot.Collections.Array? arrays;
    readonly Mesh.ArrayFormat flags;
    readonly float below, above;

    StreetArrays(Godot.Collections.Array? arrays, Mesh.ArrayFormat flags, float below, float above)
    {
        this.arrays = arrays;
        this.flags = flags;
        this.below = below;
        this.above = above;
    }

    /// <summary>
    /// The arrays of <paramref name="data"/>, which can be returned (<see cref="StreetMeshData.Return"/>) after; none for
    /// empty data (<see cref="IsEmpty"/>). Thread-safe.
    /// </summary>
    public static StreetArrays Of(StreetMeshData data)
    {
        if (data.IsEmpty) return new StreetArrays(null, 0, 0, 0);
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        Terrain.GroundLevelMeshes.Put(arrays, Mesh.ArrayType.Vertex, CollectionsMarshal.AsSpan(data.Positions));
        Terrain.GroundLevelMeshes.Put(arrays, Mesh.ArrayType.Normal, CollectionsMarshal.AsSpan(data.Normals));
        Terrain.GroundLevelMeshes.Put(arrays, Mesh.ArrayType.TexUV, CollectionsMarshal.AsSpan(data.Uvs));
        Terrain.GroundLevelMeshes.Put(arrays, Mesh.ArrayType.Tangent, CollectionsMarshal.AsSpan(data.Tangents));
        Terrain.GroundLevelMeshes.Put(arrays, Mesh.ArrayType.Index, CollectionsMarshal.AsSpan(data.Indices));
        var flags = (Mesh.ArrayFormat)0;
        var (below, above) = data.Levels is { } levels && levels.Vertices == data.Positions.Count
            ? Terrain.GroundLevelMeshes.Add(arrays, levels, ref flags) : (0f, 0f);
        return new StreetArrays(arrays, flags, below, above);
    }

    /// <summary>
    /// Whether the lay made no triangles.
    /// </summary>
    public bool IsEmpty => arrays is null;

    /// <summary>
    /// The mesh, its one surface drawn with <paramref name="material"/>, its culling box grown by how far the vertex shader moves
    /// the vertices. Main thread; not for empty arrays.
    /// </summary>
    public ArrayMesh ToMesh(Material material)
    {
        var mesh = new ArrayMesh();
        if (arrays is null) return mesh;
        Fill(mesh, material);
        return mesh;
    }

    /// <summary>
    /// The arrays as the one surface of <paramref name="mesh"/>, a mesh of an earlier lay (<see cref="ToMesh"/>): its surface
    /// and its culling box are replaced, the mesh object stays. Main thread; not for empty arrays.
    /// </summary>
    public void Into(ArrayMesh mesh, Material material)
    {
        if (arrays is null) return;
        mesh.ClearSurfaces();
        // the box of the earlier lay (Grow sets one only when the vertices move)
        mesh.CustomAabb = new Aabb();
        Fill(mesh, material);
    }

    void Fill(ArrayMesh mesh, Material material)
    {
        MeshSurfaces.Add(mesh, Mesh.PrimitiveType.Triangles, arrays!, flags);
        mesh.SurfaceSetMaterial(0, material);
        // the vertex shader moves the vertices up and down by their offsets: the culling box holds every place they can take
        Terrain.GroundLevelMeshes.Grow(mesh, below, above);
    }

    /// <summary>
    /// Frees Godot's copy of the arrays.
    /// </summary>
    public void Dispose() => arrays?.Dispose();
}

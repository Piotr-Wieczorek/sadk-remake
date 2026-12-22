using Core.Game.Rendering.Audio;
using Core.Game.Rendering.Clips;
using Core.Game.Rendering.Objects;
using Core.Game.Rendering.Particles;
using Core.Game.Rendering.Terrain;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// core.game's building layer (docs/remake/renderer.md §13; sadk-resurrected docs/sim/rendering.md §3.9): every building
/// and ruin is a node tree of its own (<see cref="BuildingNode"/>) under <c>Buildings</c>, made, changed and freed through
/// <see cref="IBuildingSink"/> by the layer's sources (<see cref="AddSource"/>: the simulation's adapter in a match, the building
/// gallery now). What it draws comes from data: <c>buildings.xml</c> (models, frames, clips), the registry (gfx and tribe
/// names), core.game's <c>visuals/buildings.xml</c> (shaders, military flags).
/// <list type="bullet">
/// <item><description>House: LOD part 0 on the type's skeleton, the house shader (light map, colour map of the building's
/// variation slot, alpha test &gt; 127); the <c>…LOD0</c> part switched by Godot's visibility ranges
/// (<see cref="LodMode"/>).</description></item>
/// <item><description>Construction (<see cref="BuildingConstruction"/>): the frame's stages <c>0 .. stage − 1</c>, the rising building cut in model space with
/// both sides drawn, opaque and alpha-tested as a finished house; an upgrade cuts the old type away from below while the
/// target rises, the plane at the base from the upgrade's start (<see cref="BuildingRules.HasClipProgress"/>).</description></item>
/// <item><description>Ground decal laid on the drawn terrain surface (<see cref="HouseDecalSet{TKey}"/>), laid again when the
/// terrain detail changes the surface.</description></item>
/// <item><description>Door and work clips on two animation players with their events (<see cref="BuildingClips"/>), switched
/// off by the building's visibility notifier (<see cref="NotifierSet{TKey}"/>) while no camera sees it and set to the clock's
/// point when it comes back.</description></item>
/// <item><description>Military flag at the <c>MILFLAG</c> bone (<see cref="BuildingFlag"/>); demolition sink with its dust; the fires at the fire points
/// by the hit points, and the work clip's particle events (chimney smoke, sparkles), through the particle layer
/// (renderer.md §16).</description></item>
/// <item><description>Fog of war (renderer.md §4.5): the node is shown while its anchor cell's block is revealed and its
/// fog flag is set (<see cref="FogOfWar.FogOfWarLayer"/>); the shaders darken it.</description></item>
/// </list>
/// </summary>
public sealed class BuildingLayer : IMapLayer, IBuildingSink, IMapChangeListener, IBuildingPlaces, Characters.IWorkplaceAnimations,
    Characters.IBuildingEntrances
{
    sealed class Record
    {
        public required long Id;
        public required BuildingVisual Visual;
        public required BuildingNode Node;
        public required BuildingParts Parts;
        public required Vector3 Base;
        public BuildingSpawn? Spawn;
        public BuildingState State = BuildingState.Finished;
        public int Slot;
        public readonly BuildingConstruction Construction = new();
        public BuildingClips? Clips;
        public readonly BuildingFlag Flag = new();
        // CatapultBuilding +firing: a shot's sound was played (CatapultBuilding::Update S 006d6000)
        public bool Firing;
        public float Demolition = -1;
        public bool Gone;
        // the fire points in the node's space (InitFirePoints S 006ac510) and their emitters (UpdateFireEffects S 006abbb0)
        public Vector3[] FirePoints = Array.Empty<Vector3>();
        public IEffectHandle?[] Fires = Array.Empty<IEffectHandle?>();
        // the fog flag (Building +0xc4): set when the building is made, then the anchor's explored state at every exploration
        // change of the viewing player over it (renderer.md §4.5)
        public bool FogVisible = true;
    }

    readonly Dictionary<long, Record> records = new();
    readonly List<Record> leaving = new();
    readonly HashSet<string> reported = new(StringComparer.Ordinal);
    readonly List<string> log = new();
    VariationSlots slots = new();
    MapRenderer? renderer;
    // the shown renderer's clock (WorldRenderer.Clock): the clips' and the door's presentation time
    IPresentationClock clock = new PresentationClock();
    // the services the buildings' effects and fog go to (renderer.md §2.2), resolved when a map is shown
    IParticles? particles;
    // what the clips' events are made with, for the map shown
    ClipEventContext? clipContext;
    FogOfWar.IFogOfWar? fog;
    // the buildings' visibility notifiers (renderer.md §4.7) and ground decals (HouseDecalRenderer)
    NotifierSet<Record>? notifiers;
    HouseDecalSet<Record>? decals;
    // whether the buildings cast shadows (ShadowCasters.Buildings at the shadow quality level)
    GeometryInstance3D.ShadowCastingSetting cast = GeometryInstance3D.ShadowCastingSetting.On;
    MapData? map;
    BuildingDescriptors? descriptors;
    BuildingLooks? looks;
    BuildingVisuals? visuals;
    // the layer's sources in the order they came (AddSource), each with its connection while a map is shown
    readonly List<SourceLink> sources = new();

    sealed class SourceLink(IBuildingSource source)
    {
        public readonly IBuildingSource Source = source;
        public IDisposable? Connection;
    }
    double tick = 0.1;
    BuildingLodMode lodMode = BuildingLodMode.Part0, settingLod = BuildingLodMode.Part0;
    float objectDetails;
    // g_AnimTimeScale S 00884a6c
    float animationSpeed = 1;
    // the fallback fire points' stream (S 0088da38, seeded 0x5432ace0 on first use and advanced in creation order)
    ParticleRandom fireStream = new(BuildingRules.FireStreamSeed);
    int added, refused;

    public string Name => "core.game.buildings";

    /// <summary>
    /// The buildings' sounds (the door, the collapse, the catapult's shot, the clips' <c>&lt;Sound&gt;</c> events); the shown map's
    /// mod set through the run's audio unless set before.
    /// </summary>
    public WorldSounds? Sounds { get; set; }

    /// <summary>
    /// The logic clock the doors run on (<c>timeInfo[0]</c>, the time of the next tick: <c>Building::TriggerWorkCycle</c>
    /// S 006aa640 and the door step of the per-tick <c>Building::Update</c> S 006abcf0); null: the renderer's presentation clock
    /// (<see cref="WorldRenderer.Clock"/>; the gallery).
    /// </summary>
    public Func<double>? LogicTime { get; set; }

    bool ownSounds;

    float LogicNow() => (float)(LogicTime?.Invoke() ?? clock.Game);

    /// <summary>
    /// The building nodes' root (<c>Buildings</c>, under the renderer's pausable <see cref="WorldRenderer.Animated"/> node, so
    /// the clips stop with the game).
    /// </summary>
    public Node3D? Root { get; private set; }

    /// <summary>
    /// The looks of the match's placement classes (the demolition's dust by a type's classes, <see cref="BuildMode.PlotLooks"/>);
    /// null: the base game's classes alone.
    /// </summary>
    public BuildMode.PlotLookSet? Looks { get; set; }

    /// <summary>
    /// Adds a source the layer draws buildings from (docs/remake/mod-api.md §5.5): in a match the match's
    /// <see cref="IBuildingSource"/> (core.game's feed of the tick records, or what a mod's match service put over it), and any
    /// of a mod's own beside it, each with ids of its own. Added before or after a map is shown; the layer connects to every
    /// source while a map is shown, in the order they came. Disposing the result disconnects the source and takes it away (the
    /// buildings it handed stay until the map is closed or the source's own removals take them).
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4")]
    public IDisposable AddSource(IBuildingSource source)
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
    public IReadOnlyList<IBuildingSource> Sources => sources.ConvertAll(l => l.Source);

    /// <summary>
    /// How the LOD parts switch: the setting <c>&lt;Buildings lod&gt;</c> when a map is shown and whenever the setting
    /// changes; set directly, it holds until then (the building gallery's switch).
    /// </summary>
    public BuildingLodMode LodMode
    {
        get => lodMode;
        set
        {
            lodMode = value;
            foreach (var r in records.Values) ApplyLod(r);
        }
    }

    /// <summary>
    /// The original's <c>objectDetails</c> of the quality preset the distance switch follows: 0, 0.25, 0.5, 0.75 or 1 for
    /// the presets 0 to 4 (S 00695860); <see cref="RenderSettings.ObjectDetails"/> when a map is shown (0 by default, the lowest
    /// preset, where part 1 starts at 66.7 units with the shipped values).
    /// </summary>
    public float ObjectDetails
    {
        get => objectDetails;
        set
        {
            objectDetails = Math.Clamp(value, 0, 1);
            foreach (var r in records.Values) ApplyLod(r);
        }
    }

    /// <summary>
    /// The model-space bounds a building type draws (its parts and frame at rest), or null when it has no visual
    /// (reported); the building gallery spaces its grid by them.
    /// </summary>
    public Aabb? TypeBounds(string type, string tribe) =>
        map is not null && visuals is not null && DescriptorName(BaseKinds.Building, type, tribe) is { } n && visuals.Get(n) is { } v
            ? v.Bounds : null;

    public int Count => records.Count;
    public IEnumerable<BuildingNode> Nodes => records.Values.Select(r => r.Node);
    public BuildingNode? Node(long id) => records.GetValueOrDefault(id)?.Node;

    Node3D? IBuildingPlaces.Node(long id) => Node(id);

    /// <summary>
    /// A building's box in world space (its parts and frame at rest on its node), or null when there is no such building; a
    /// projectile aims at it (<c>Projectile::ComputeImpactPoint</c> S 006a3610).
    /// </summary>
    public Aabb? WorldBounds(long id) => records.TryGetValue(id, out var r) ? WorldBoxes.Transformed(r.Node.Transform, r.Visual.Bounds) : null;

    /// <summary>
    /// A building's box as the world picks test it (<c>Building::GetWorldBounds</c> S 006ab270, vtable slot 2): the box of LOD
    /// part 0 (<c>Building +0xa8</c>, <c>CMesh::ComputeAABB</c> of the part <c>BuildingDesc +0x58</c> names when the building is
    /// made, <c>Building::ctor</c> S 006ac810; 0 after <c>LoadResources</c> S 006d4060 [inferred: no other writer read]), while an
    /// upgrade runs the target type's box (<c>BuildingDesc +0x64</c>, the last LOD part loaded), turned by the building's matrix;
    /// null when there is no such building.
    /// </summary>
    public Aabb? PickBounds(long id)
    {
        if (!records.TryGetValue(id, out var r)) return null;
        var local = r.Construction.Target is { } target ? target.Parts[^1].Bounds : r.Visual.Parts[0].Bounds;
        return r.Node.Transform * local;
    }

    /// <summary>
    /// The building's own ray test (<c>S2CG::Building::Render</c> S 006aae60, vtable slot 9, which the map-object pick calls after
    /// the box): with the building's matrix (slot 8, <c>+0x54</c>) and no outputs, <see cref="BuildingPickMesh.IntersectRay"/> on
    /// <list type="bullet">
    /// <item><description>while the building is under construction (<c>+0xd8</c>) and its frame stage
    /// (<c>GetConstructionStageIndex</c> S 006aa1b0: 0 while it is demolished) is above 0 with triangles drawn
    /// (<c>BuildingDesc +0xa8[stage] &gt; 0</c>): the frame's pick mesh, those triangles only;</description></item>
    /// <item><description>else while it is under construction: nothing when <c>constrProgress</c> is 0 or below, else LOD part
    /// 0's pick mesh cut by the construction plane (<see cref="BuildingPickMesh.ConstructionPlane"/>);</description></item>
    /// <item><description>otherwise, also while an upgrade runs: LOD part 0's pick mesh of the building's own type,
    /// whole.</description></item>
    /// </list>
    /// False for no such building or one without a pick mesh.
    /// </summary>
    public bool RayHits(long id, Vector3 origin, Vector3 dir) =>
        PickOf(id) is var (mesh, world, plane, count) && mesh.IntersectRay(origin, dir, world, plane, count);

    public float? HitDistance(long id, Vector3 origin, Vector3 dir, float max) =>
        PickOf(id) is var (mesh, world, plane, count) ? mesh.NearestHit(origin, dir, world, plane, count, max) : null;

    public bool Contains(long id, Vector3 point) =>
        PickOf(id) is var (mesh, world, plane, count) && records.TryGetValue(id, out var r)
        && mesh.Encloses(point, world, plane, count, WorldBoxes.Transformed(world, r.Visual.Bounds).Size.Length());

    public (Transform3D World, Aabb Local)? TurnedBounds(long id) =>
        records.TryGetValue(id, out var r) ? (r.Node.Transform, r.Visual.Bounds) : null;

    // the pick mesh the building's ray test uses now (see RayHits), with its clip plane and triangle count; null for none
    (BuildingPickMesh Mesh, Transform3D World, PickPlane? Plane, int Count)? PickOf(long id)
    {
        if (!records.TryGetValue(id, out var r) || r.Visual.Pick is not { } pick) return null;
        var world = r.Node.Transform;
        if (r.State.UnderConstruction)
        {
            int stage = r.Demolition >= 0 ? 0 : BuildingRules.Stage(r.Visual.StageCount, r.State.Frame);
            if (stage > 0 && r.Visual.FramePick is { } frame && stage < r.Visual.FrameTriangles.Count
                && r.Visual.FrameTriangles[stage] is var count and > 0)
                return (frame, world, null, count);
            float progress = r.Construction.BuildCurrent;
            if (!(progress > 0f)) return null;
            return (pick, world, BuildingPickMesh.ConstructionPlane(world.Origin.Y, r.Visual.ModelHeight, progress), -1);
        }
        return (pick, world, null, -1);
    }

    /// <summary>
    /// Where a bone of a building's model is now and how it is turned, in the building node's space (an effect movie's
    /// <c>link</c>, <c>EffectMovieElement::ctor</c> S 006c69a0: <c>CAnimatedObject::GetBoneIndex</c> by name, its current node
    /// matrix, which <c>GetWorldRotationAndPosition</c> S 006c6a60 multiplies with the building's matrix); the node's own
    /// transform (identity) when the model has no such bone or no name is given. Null when there is no such building.
    /// </summary>
    public Transform3D? LinkTransform(long id, string? bone)
    {
        if (!records.TryGetValue(id, out var r)) return null;
        if (string.IsNullOrEmpty(bone) || r.Parts.Skeleton is not { } sk || sk.FindBone(bone) is not (int i and >= 0)) return Transform3D.Identity;
        if (!sk.IsInsideTree() || !r.Node.IsInsideTree()) return sk.Transform * sk.GetBoneGlobalPose(i);
        var inNode = r.Node.GlobalTransform.AffineInverse() * sk.GlobalTransform;
        return inNode * sk.GetBoneGlobalPose(i);
    }

    /// <summary>
    /// What could not be drawn and why, each once.
    /// </summary>
    public IReadOnlyList<string> Log => visuals is null ? log : log.Concat(visuals.Log).ToList();

    public void ProvideServices(RenderServices services)
    {
        services.Provide<IBuildingPlaces>(this);
        services.Provide<Characters.IWorkplaceAnimations>(this);
        services.Provide<Characters.IBuildingEntrances>(this);
    }

    public void Show(MapRenderer renderer, MapData map)
    {
        this.renderer = renderer;
        this.map = map;
        clock = renderer.Clock;
        var rc = renderer.Context;
        if (Sounds is null)
        {
            Sounds = WorldSounds.Of(rc);
            ownSounds = true;
        }
        descriptors = BuildingDescriptors.Of(rc);
        looks = BuildingLooks.Of(rc);
        animationSpeed = rc.GameSettings().AnimationSpeed;
        visuals = new BuildingVisuals(rc, descriptors, looks, animationSpeed);
        tick = TickSeconds(map.Registry);
        slots = new VariationSlots();
        fireStream = new ParticleRandom(BuildingRules.FireStreamSeed);
        lodMode = settingLod = renderer.Settings.BuildingLod;
        // the distance switch's preset value (the options panel's cObjectDetails, RenderSettings.ObjectDetails)
        objectDetails = Math.Clamp(renderer.Settings.ObjectDetails, 0, 1);
        cast = ShadowCasters.CastSetting(renderer.Settings.ShadowQuality, ShadowCasters.Buildings);
        Root = new Node3D { Name = "Buildings" };
        renderer.Animated.AddChild(Root);
        occlusion = renderer.Services.Get<IGroundOcclusion>();
        particles = renderer.Services.Get<IParticles>();
        clipContext = new ClipEventContext(Sounds, particles, renderer.Services, Report);
        fog = renderer.Services.Get<FogOfWar.IFogOfWar>();
        if (fog is not null)
        {
            fogActive = fog.Active;
            fog.Changed += FogChanged;
        }
        notifiers = new NotifierSet<Record>(RenderLayers.Objects, renderer.Environment.Sun,
            r => (WorldBoxes.Transformed(r.Node.Transform, r.Visual.Bounds), r.Base.Y), ViewChanged);
        decals = new HouseDecalSet<Record>(rc, map, Root, Report);
        Connect();
    }

    public void Clear()
    {
        if (fog is not null) fog.Changed -= FogChanged;
        Disconnect();
        occlusion?.RemoveOccluders(OcclusionSource);
        occlusion = null;
        foreach (var r in records.Values.Concat(leaving))
        {
            r.Clips?.EndEvents();
            r.Node.QueueFree();
        }
        decals?.Clear();
        decals = null;
        notifiers?.Clear();
        notifiers = null;
        particles = null;
        clipContext = null;
        fog = null;
        if (ownSounds)
        {
            Sounds = null;
            ownSounds = false;
        }
        records.Clear();
        leaving.Clear();
        if (Root is not null)
        {
            Root.GetParent()?.RemoveChild(Root);
            Root.QueueFree();
            Root = null;
        }
        visuals = null;
        map = null;
        added = refused = 0;
    }

    public void Frame(double delta)
    {
        if (renderer is null || map is null) return;
        double now = clock.Game;
        // this frame's view for the hidden flag (the cull runs in the frame, before the next logic tick reads the flag), read
        // when a hidden flag is first asked for
        frustumRead = false;
        notifiers?.Frame(renderer.GetWorld3D().Scenario);
        foreach (var r in records.Values) Step(r, now, delta);
        for (int i = leaving.Count - 1; i >= 0; i--)
        {
            var r = leaving[i];
            if (r.Gone)
            {
                // the instance goes on the frame after the sink ended (the original: on the next logic tick); its clips' events
                // and its notifier with it
                r.Clips?.EndEvents();
                notifiers?.Untrack(r);
                if (r.Slot > 0) slots.Return(r.Slot);
                r.Node.QueueFree();
                leaving.RemoveAt(i);
                continue;
            }
            // the sinking model is still updated (Building::UpdateTransform S 006aaab0), and with it its clips' events
            TickClipEvents(r, now);
            r.Demolition = Math.Min(1, r.Demolition + (float)delta * BuildingRules.DemolitionRate);
            r.Node.Demolition = r.Demolition;
            r.Node.Position = r.Base - new Vector3(0, BuildingRules.DemolitionDepth(r.Visual.ModelHeight, r.Demolition), 0);
            if (r.Demolition >= 1) r.Gone = true;
        }
    }

    public void ApplySettings()
    {
        if (renderer is null || map is null) return;
        if (renderer.Settings.BuildingLod != settingLod) LodMode = settingLod = renderer.Settings.BuildingLod;
        if (Math.Clamp(renderer.Settings.ObjectDetails, 0, 1) != objectDetails) ObjectDetails = renderer.Settings.ObjectDetails;
        // BuildingRenderer::RenderWithExternalEffect S 006a0cc0 draws the frames, the ruins, the houses with their animated parts
        // and the military flags into the shadow map while the mask has the buildings' bit (S 006884a0)
        var c = ShadowCasters.CastSetting(renderer.Settings.ShadowQuality, ShadowCasters.Buildings);
        if (c != cast)
        {
            cast = c;
            foreach (var r in records.Values.Concat(leaving))
            {
                r.Parts.CastShadow = c;
                r.Construction.SetCastShadow(c);
                r.Flag.SetCastShadow(c);
            }
        }
        foreach (var r in records.Values) ApplyFog(r);
    }

    public void Report(List<string> lines)
    {
        if (map is null) return;
        int ruins = records.Values.Count(r => r.Visual.Ruin);
        lines.Add($"buildings: {records.Count - ruins} buildings, {ruins} ruins shown ({added} added, {refused} refused), "
                  + $"{visuals?.Resolved.Count() ?? 0} types resolved, colour slots in use {slots.InUse}, LOD {lodMode}");
        var all = records.Values.ToList();
        var (decalMeshes, decalTriangles) = decals?.Split ?? (0, 0);
        lines.Add($"  in view {all.Count(r => r.Node.InView)}; clips: {all.Count(r => r.Clips?.DoorPlayer is not null)} door players "
                  + $"({all.Count(r => r.Clips?.DoorPlayer?.IsPlaying() == true)} playing), {all.Count(r => r.Clips?.WorkPlayer is not null)} work players "
                  + $"({all.Count(r => r.Clips?.WorkPlayer?.IsPlaying() == true)} playing); under construction {all.Count(r => r.State.UnderConstruction)}, "
                  + $"upgrading {all.Count(r => r.Construction.Target is not null)}, demolishing {leaving.Count}, burning fire points {all.Sum(r => r.Node.BurningFires)}, "
                  + $"flags {all.Count(r => r.Node.FlagMesh >= 0)}; {decals?.Count ?? 0} ground decals, {decalMeshes} meshes of {decalTriangles} triangles");
        if (visuals is { UnitScales.Count: > 0 } v)
            lines.Add("  model unit scales (normal lengths): " + string.Join(", ", v.UnitScales.Order()));
        foreach (var l in Log) lines.Add("  " + l);
    }

    // ── the sink ─────────────────────────────────────────────────────────────────────────────────────────────────

    public bool Add(BuildingSpawn spawn)
    {
        if (map is null || visuals is null || Root is null || records.ContainsKey(spawn.Id)) { refused++; return false; }
        var name = DescriptorName(BaseKinds.Building, spawn.Type, spawn.Tribe);
        if (name is null || visuals.Get(name) is not { } v) { refused++; return false; }
        var r = Make(spawn.Id, v, spawn.Cell, spawn.Heading, spawn.Type, spawn.Tribe);
        r.Spawn = spawn;
        r.FirePoints = FirePointsOf(r);
        r.Fires = new IEffectHandle?[r.FirePoints.Length];
        r.Node.FirePoints = r.FirePoints.Length;
        r.Node.OwnerSlot = spawn.Owner;
        r.Node.OwnerColour = spawn.OwnerColour;
        r.Slot = slots.Take();
        r.Parts.ColourOffset = VariationSlots.Offset(r.Slot, descriptors!.Variations);
        r.Node.ColourSlot = r.Slot;
        r.Node.ColourOffset = r.Parts.ColourOffset;
        r.Construction.Frame = FrameNode(r.Node, v, "Frame");
        r.Clips = new BuildingClips(r.Node, r.Parts, v, animationSpeed,
            clip => clipContext is { } c ? ClipEventRunner.Of(clip.Events, c, r.Clips!, r.Id) : null);
        r.Construction.Begin(spawn.State);
        Apply(r, spawn.State, clock.Game);
        added++;
        return true;
    }

    // BuildingRenderer::AddRuin S 006a19b0: the ruin is the remains type's descriptor '<tribe>_<remains gfx>' (the primary), drawn
    // at LOD part 0 (S 006a1d21..S 006a1d4a: lodIndex = 0 for every part count; RenderRuins S 006a06d0 draws that part), turned by
    // that descriptor's heading at its cell (S2CG::Ruin::ctor S 006d4e00: RotationY(heading · 0.017453292), CellToWorldPos); its
    // ground decal is the GROUND of the mesh of '<tribe>_<building gfx>' (the secondary, the dead building's), laid with the
    // ruin's matrix (HouseDecalRenderer::AddDecal with "GROUND"), none when that name is empty. A ruin has no clips, fires,
    // effects or sounds (its vftable S 007fbfa4 has none).
    public bool AddRemains(RemainsSpawn spawn)
    {
        if (map is null || visuals is null || Root is null || records.ContainsKey(spawn.Id)) { refused++; return false; }
        var name = DescriptorName(BaseKinds.Remains, spawn.Remains, spawn.Tribe);
        if (name is null || visuals.GetRuin(name) is not { } v) { refused++; return false; }
        var r = Make(spawn.Id, v, spawn.Cell, spawn.Heading, spawn.Remains, spawn.Tribe);
        r.Node.Ruin = true;
        // the secondary descriptor not found: the original passes the mesh path of the entry before the type table (index −1
        // into types + idx · 0xc0 − 0xa4, S 006a19b0), undefined memory; here no decal, reported
        if (spawn.Building is { } building && DescriptorName(BaseKinds.Building, building, spawn.Tribe) is { } decalName)
        {
            if (visuals.Get(decalName) is { } dead) LayDecal(r, dead, r.Node.Transform);
        }
        else if (spawn.Building is not null) Report($"ruin {spawn.Remains}: the dead building {spawn.Building} has no descriptor: no ground decal");
        Occlude(r);
        added++;
        return true;
    }

    public bool Update(long id, BuildingState state)
    {
        if (!records.TryGetValue(id, out var r) || r.Visual.Ruin) return false;
        double now = clock.Game;
        // Building::Update S 006abcf0 keeps the previous tick's logic value and the new one, and moves between them over the
        // next tick
        r.Construction.Write(state, now);
        Apply(r, state, now);
        return true;
    }

    public bool Remove(long id, BuildingExit exit)
    {
        if (!records.Remove(id, out var r)) return false;
        occlusion?.RemoveOccluder(new(OcclusionSource, id));
        // a vanished building, a ruin and a demolition take their decal along: the terrain blends its ground again and the
        // streets show there again
        decals?.Remove(r);
        if (exit == BuildingExit.Vanish || r.Visual.Ruin)
        {
            r.Clips?.EndEvents();
            notifiers?.Untrack(r);
            if (r.Slot > 0) slots.Return(r.Slot);
            r.Node.QueueFree();
            return true;
        }
        // the dust (StartDemolition S 006ab840); the decal, the frame and the flag go, the building sinks with its fires
        if (r.Spawn is { } sp && map!.Registry.TryGet(BaseKinds.Building, sp.Type, out var entry) && entry.Definition is BuildingDef def)
            particles?.OneShot(BuildingRules.DemolitionDust(def.Size, Looks), r.Base);
        // the collapse at the building's position, unless it is hidden (vftable slot 1, S 006ab260; Hidden)
        if (!Hidden(r)) Sounds?.Play(WorldSounds.Collapse, WorldPosition(r));
        r.Construction.Drop();
        r.Flag.Drop();
        r.Demolition = 0;
        r.Node.Demolition = 0;
        leaving.Add(r);
        return true;
    }

    public bool Door(long id)
    {
        if (!records.TryGetValue(id, out var r) || r.Demolition >= 0) return false;
        // Building::TriggerWorkCycle S 006aa640: the close time moves out; the door opens only when no cycle is pending, and only
        // its clip and sound wait for a finished building (the cycle is pending under construction too)
        if (r.Clips is not { } clips || !clips.Door.Trigger(LogicNow()) || r.State.UnderConstruction) return true;
        clips.PlayDoor(BuildingClip.DoorOpen, clock.Game);
        // unless the building is hidden (vftable slot 1, S 006ab260; Hidden)
        if (!Hidden(r)) Sounds?.Play(WorldSounds.DoorOpen, WorldPosition(r));
        TraceDoor(r, "opens");
        return true;
    }

    /// <summary>
    /// A drawn building's <c>enterDistance</c> and <c>leaveDistance</c> (<c>BuildingDesc +0x90</c>, <c>+0x94</c>), read by a
    /// settler passing its door (<c>CharacterSettler::UpdateBuildingEntrancePass</c> S 006c7510); null for none (a ruin, or a
    /// type without a visual, which the original's tile grid would not hold either).
    /// </summary>
    public (float Enter, float Leave)? EntranceDistances(long id) =>
        records.TryGetValue(id, out var r) && !r.Visual.Ruin ? (r.Visual.Descriptor.EnterDistance, r.Visual.Descriptor.LeaveDistance) : null;

    // --trace-audio: which building's door moves, and where
    static void TraceDoor(Record r, string what)
    {
        if (Sadk.Presentation.Audio.AudioService.Trace)
            GD.Print($"buildings: the door of {r.Node.Name} ({r.Node.Descriptor}, cell {r.Node.Cell}) {what} at {WorldPosition(r)}");
    }

    // Building +0x9c worldPos: the node's place (the cell's centre vertex; it sinks while demolished)
    static Vector3 WorldPosition(Record r) => r.Node.IsInsideTree() ? r.Node.GlobalPosition : r.Node.Position;

    /// <summary>
    /// Whether the building's <c>Working</c> clip runs (<c>Building +0x2c</c>, which <c>CharacterWorker::UpdateWorkplaceWork</c>
    /// S 006c88c0 tests before it starts the clip); false for no such building.
    /// </summary>
    public bool IsWorking(long id) => records.TryGetValue(id, out var r) && r.Clips?.WorkRunning == true;

    /// <summary>
    /// The building's yaw (<c>Building +0x28</c>, which <c>CharacterWorker::UpdateWorkplaceWork</c> S 006c88c0 gives the worker's
    /// figure, into <c>CharacterMovement +0xe8</c>): its heading in degrees as a <c>RotationY</c> angle in radians [known:
    /// <c>S2CG::Building::ctor</c> S 006ac810 stores <c>(float)((float)π / 180.0 × heading)</c>, the int heading being
    /// <c>BuildingDesc.heading</c> passed by <c>BuildingRenderer::AddBuilding</c> S 006a2bf0; the x87 product may differ from
    /// <c>DegToRad</c> by about one ulp, presentation only]; null for no such building. The original always takes the
    /// descriptor's heading; a heading per spawn is the remake's own.
    /// </summary>
    public float? Yaw(long id) => records.TryGetValue(id, out var r) ? Mathf.DegToRad(r.Node.Heading) : null;

    // Building::PlayOneShotAnimation S 006aa6f0 (BuildingClips.StartWork). The catapult's override (S 006d6510: the shot's
    // projectile) is SceneEffects' business.
    public bool Work(long id, float duration, float offset = 0, float speed = 1)
    {
        if (!records.TryGetValue(id, out var r) || r.Demolition >= 0 || r.Clips is not { } clips) return false;
        clips.StartWork(clock.Game, duration, offset, speed, r.State.UnderConstruction);
        return true;
    }

    /// <inheritdoc/>
    public bool PlayClip(long id, string clip, float duration, float speed = 1)
    {
        if (!records.TryGetValue(id, out var r) || r.Demolition >= 0 || r.Clips is not { } clips
            || r.Visual.Descriptor.Clip(clip) is not { } c) return false;
        if (c.Door) clips.PlayDoor(clip, clock.Game);
        else clips.StartWork(clock.Game, duration, 0, speed, r.State.UnderConstruction, clip);
        return true;
    }

    // ── building nodes ──────────────────────────────────────────────────────────────────────────────────────────

    Record Make(long id, BuildingVisual v, Sadk.Formats.Map.Cell cell, float? heading, string type, string tribe)
    {
        var g = map!.Geometry;
        float h = heading ?? v.Descriptor.Heading;
        var basePos = g.CellCenter(cell);
        var node = new BuildingNode
        {
            Name = $"Building {id}", Entity = id, Type = type, Tribe = tribe, Descriptor = v.Descriptor.Name,
            Cell = new Vector2I(cell.X, cell.Y), Heading = h, StageCount = v.StageCount,
            FirePoints = v.FireBones.Count, Parts = v.Parts.Select(p => p.File).ToArray(),
            // the original's RotationY(heading) in its left-handed world is a turn by −heading about Godot's y
            Transform = new Transform3D(new Basis(Vector3.Up, -Mathf.DegToRad(h)), basePos),
        };
        Root!.AddChild(node);
        var parts = new BuildingParts(v, node) { CastShadow = cast };
        var r = new Record { Id = id, Visual = v, Node = node, Parts = parts, Base = basePos };
        records[id] = r;
        ApplyLod(r);
        if (!v.Ruin) LayDecal(r, v, node.Transform);
        notifiers?.Track(r);
        ApplyFog(r);
        return r;
    }

    /// <summary>
    /// The visuals of every building type <paramref name="tribes"/> can build (their tribe lists, with the types their
    /// upgrades lead to) and of those types' ruins, built now: models, LOD parts, construction frames with their stages'
    /// materials, animation clips, shaders and ground decals (their meshes split), then the military flag meshes. Without it a type is
    /// built the first time one is placed, reading and decoding its files in the middle of a frame. The original has every type in memory before the match: <c>Scene_LoadBuildingsXml</c>
    /// S 006821b0 registers each <c>&lt;Building&gt;</c> of <c>buildings.xml</c> under "Loading building configs"
    /// (<c>RegisterBuildingType</c> S 006a2860 → <c>BuildingDesc::LoadFromXml</c> S 006d3880, which loads its animation files
    /// through <c>LoadAnimation</c> S 004de400) [known]. The remake prepares the match's tribes' types only, the ones a match
    /// can show. Yields each descriptor name as it is prepared, so the load can draw its progress between them. The upgrades
    /// followed are the types' own; a type a mod's <c>village.upgradeTarget</c> answers outside the tribes' lists and those
    /// chains is built when its first upgrade starts (the upgrade drawn is the one <see cref="Sadk.Engine.Simulation.UpgradeStarted"/>
    /// names).
    /// </summary>
    public IEnumerable<string> Prepare(IEnumerable<RegistryEntry> tribes)
    {
        if (map is null || visuals is null) yield break;
        var seen = new HashSet<RegistryEntry>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in tribes)
        {
            if (t.Definition is not TribeDef tribe) continue;
            var queue = new Queue<RegistryEntry>(tribe.Buildings.Select(r => r.Entry).OfType<RegistryEntry>());
            while (queue.TryDequeue(out var e))
            {
                if (!seen.Add(e) || e.Definition is not BuildingDef d) continue;
                if (d.Military.Upgrade?.Entry is { } up) queue.Enqueue(up);
                if (DescriptorName(BaseKinds.Building, e.Key, t.Key) is { } name && names.Add(name))
                {
                    PrepareDecal(visuals.Get(name), name);
                    yield return name;
                }
                if (d.Remains?.Entry is { } remains && DescriptorName(BaseKinds.Remains, remains.Key, t.Key) is { } ruin
                    && names.Add("ruin " + ruin))
                {
                    PrepareDecal(visuals.GetRuin(ruin), ruin);
                    yield return ruin;
                }
            }
            seen.Clear();
        }
        visuals.PrepareFlags();
    }

    // a prepared type's ground decal mesh, split now (HouseDecalSet.Prepare), and its construction frame's stage materials
    void PrepareDecal(BuildingVisual? visual, string name)
    {
        if (visual?.Decal is { } decal) decals?.Prepare(decal, name);
        visual?.PrepareFrames();
    }

    // the type's descriptor name [known]: the placement tribe's TribeProperty name (ResourceDb_GetNameCStr S 00687340 on
    // building +0x34), "_", BuildingProperty.gfxName (+0x20, bp_setGfxName S 0054d160), compared exactly
    // (BuildingRenderer::AddBuilding S 006a2bf0; ruins the same with the remains' gfx name, AddRuin S 006a19b0); a miss
    // leaves the building undrawn in the original; here it is drawn with the default look of visuals/buildings.xml
    // (<Default building ruin>, the same tribe's descriptor of that gfx name) and reported once, and left undrawn only
    // without one
    string? DescriptorName(string kind, string key, string tribeKey)
    {
        var registry = map!.Registry;
        if (!registry.TryGet(BaseKinds.Tribe, tribeKey, out var te) || te.Definition is not TribeDef tribe)
        {
            Report($"tribe {tribeKey} is not in the registry: its buildings are not drawn");
            return null;
        }
        if (!registry.TryGet(kind, key, out var e)) { Report($"{kind} {key} is not in the registry: not drawn"); return null; }
        string? gfx = e.Definition switch
        {
            BuildingDef b => b.GfxName,
            RemainsDef rm => rm.GfxName,
            _ => null,
        };
        if (gfx is null) { Report($"{kind} {key} has no gfx name: not drawn"); return null; }
        var name = $"{tribe.Name}_{gfx}";
        if (visuals is null || visuals.Describes(name)) return name;
        var stand = kind == BaseKinds.Remains ? visuals.Looks.DefaultRuin : visuals.Looks.DefaultBuilding;
        if (stand is not null && $"{tribe.Name}_{stand}" is var standIn && visuals.Describes(standIn))
        {
            Report($"{name}: no <Building> in buildings.xml: drawn as {standIn} (visuals/buildings.xml <Default>)");
            return standIn;
        }
        return name;
    }

    MeshInstance3D? FrameNode(Node3D holder, BuildingVisual v, string name)
    {
        if (v.Frame is null) return null;
        var mi = new MeshInstance3D
        {
            Name = name, Mesh = v.Frame, Layers = RenderLayers.Buildings, Visible = false,
            CastShadow = cast,
        };
        holder.AddChild(mi);
        return mi;
    }

    void ApplyLod(Record r)
    {
        var d = r.Visual.Descriptor;
        // a type without LOD values draws part 0 only; a ruin always does (AddRuin S 006a19b0 sets lodIndex 0, RenderRuins
        // S 006a06d0 draws it, and no per-frame LOD choice touches ruins)
        var mode = d.LodBias is null || d.LodScale is null || r.Visual.Ruin ? BuildingLodMode.Part0 : lodMode;
        r.Parts.SetLod(mode, d.LodBias ?? 0, d.LodScale ?? 1, objectDetails, looks?.LodMargin ?? 0);
        // an upgrade's target is drawn with the building's own LOD index, clamped to the target's parts (the index comes from
        // the building's type entry, BuildingRenderer::Update S 0069ff70; DrawInstance S 0069fb10 clamps it to the part count
        // of the type entry it draws): the old type's switch distances, the target's last part beyond its count
        r.Construction.TargetParts?.SetLod(mode, d.LodBias ?? 0, d.LodScale ?? 1, objectDetails, looks?.LodMargin ?? 0);
    }

    // a state of the tick: frame stages, the cut, the upgrade's parts, fires, the flag, the selection
    void Apply(Record r, BuildingState state, double now)
    {
        var old = r.State;
        r.State = state;
        var n = r.Node;
        n.Health = state.Health;
        n.Selected = state.Selected;
        n.BurningFires = BuildingRules.BurningFires(state.Health, r.FirePoints.Length);
        if (state.Upgrade?.Target != old.Upgrade?.Target)
        {
            if (state.Upgrade is { } up) BeginUpgrade(r, up);
            else EndUpgrade(r);
        }
        n.UpgradeTarget = state.Upgrade?.Target ?? "";
        if (state.UnderConstruction && r.Clips is { } clips && (clips.Door.Pending || clips.WorkRunning)) clips.Stop();
        if (Site(state) != Site(old)) decals?.CoverStreets(r, Site(state));
        if (r.Demolition < 0) r.Construction.Shape(n, r.Parts, r.Visual, state, now, tick);
        // drawn for a building whose own construction is done and which has one
        r.Flag.Set(n, r.Parts, r.Visual, visuals, state.UnderConstruction || r.Demolition >= 0 ? null : state.Flag,
            r.Spawn?.OwnerColour ?? Colors.White, cast);
        UpdateFires(r);
        // CatapultBuilding::Update S 006d6000: the first update of a shot (the logic catapult's fire stamp +0x18 above 0, the
        // building's firing flag clear) plays the shot at the building's position, with no hidden test; a stamp of 0 clears
        // the flag
        if (state.CatapultFiring && !r.Firing) Sounds?.Play(WorldSounds.CatapultShot, WorldPosition(r));
        r.Firing = state.CatapultFiring;
        Occlude(r);
    }

    // a building site (under construction, or an upgrade under way)
    static bool Site(BuildingState s) => s.UnderConstruction || s.Upgrade is not null;

    // the ground's baked occlusion (renderer.md §25 item 1), told what each building occludes
    IGroundOcclusion? occlusion;
    const string OcclusionSource = "buildings";

    // what the building hides of the sky around it: the sphere of its model's box, as high as the site has grown (the mean
    // of its frame and main phase, in quarters, so a rising site composes its texels again four times, not every tick)
    void Occlude(Record r)
    {
        if (occlusion is null) return;
        float grown = r.State.UnderConstruction ? MathF.Floor((r.State.Frame + r.State.Build) / 2 * 4) / 4 : 1;
        occlusion.SetOccluder(new(OcclusionSource, r.Id), Terrain.Occluder.Of(WorldBoxes.Transformed(r.Node.Transform, r.Visual.Bounds), r.Base.Y, grown));
    }

    // "upgrade started": the target's parts and frame join the node, its decal replaces the building's (S 006ab5b0)
    void BeginUpgrade(Record r, BuildingUpgrade up)
    {
        EndUpgrade(r);
        var tribe = r.Spawn?.Tribe ?? "";
        if (DescriptorName(BaseKinds.Building, up.Target, tribe) is not { } name || visuals!.Get(name) is not { } v) return;
        var holder = new Node3D { Name = "Upgrade" };
        r.Node.AddChild(holder);
        var parts = new BuildingParts(v, holder) { ColourOffset = r.Parts.ColourOffset, Visible = false, CastShadow = cast };
        r.Construction.BeginUpgrade(v, parts, FrameNode(holder, v, "Frame"));
        ApplyLod(r);
        LayDecal(r, v, r.Node.Transform);
    }

    // "upgrade cancelled" (S 006ab710): the old decal back, the target dropped
    void EndUpgrade(Record r)
    {
        if (r.Construction.EndUpgrade() && r.Demolition < 0) LayDecal(r, r.Visual, r.Node.Transform);
    }

    // ── per frame ──────────────────────────────────────────────────────────────────────────────────────────────

    void Step(Record r, double now, double delta)
    {
        var s = r.State;
        // the cut moves within the tick after each write
        if (r.Demolition < 0 && r.Construction.Gliding(s, now, tick)) r.Construction.Shape(r.Node, r.Parts, r.Visual, s, now, tick);
        if (r.Clips is not { } clips) return;
        // Building::Update S 006abcf0: a pending door closes once its time has come (PlayStateAnimation(1) S 006aa3b0: the
        // closing clip and its sound, neither under construction)
        if (clips.Door.Close(LogicNow()) && !s.UnderConstruction)
        {
            clips.PlayDoor(BuildingClip.DoorClose, now);
            // unless the building is hidden (vftable slot 1, S 006ab260; Hidden)
            if (!Hidden(r)) Sounds?.Play(WorldSounds.DoorClose, WorldPosition(r));
            TraceDoor(r, "closes");
        }
        // without a logic clock (the gallery) the work countdown runs on the frames
        if (LogicTime is null) clips.CountDown((float)delta);
        TickClipEvents(r, now);
    }

    /// <summary>
    /// The logic tick's part of <c>Building::Update</c> S 006abcf0 (vftable slot 11, every building that is not being
    /// demolished, from <c>BuildingRenderer::UpdateInstances</c> in <c>CMapRenderer::SyncLogicTick</c> S 006882c0, which
    /// <c>Scene::SyncLogicTick</c> S 00680550 runs before the characters' logic of the tick): the work clip's countdown loses
    /// one tick length (<c>timeInfo[2]</c>, <c>Scene +0x50</c>). Call it once per logic tick, before the settlers' work of
    /// that tick.
    /// </summary>
    public void LogicTick(float tickLength)
    {
        foreach (var r in records.Values) r.Clips?.CountDown(tickLength);
    }

    // ── the clips' events (EventBase::Tick S 006b00f0; audio.md §3.9, particles.md §3.13) ──────────────────────────────

    // every frame for every building, in view or not (BuildingRenderer::Update S 0069ff70 updates every active building's
    // model, whose animation callback S 006d8570 ticks the events), the sinking ones too: started only while the model is
    // enabled (+0x50: not hidden and fog-visible, Building::SetHidden S 006aa320)
    void TickClipEvents(Record r, double now)
    {
        if (r.Clips is not { HasEvents: true } clips) return;
        clips.TickEvents(now, clips.Due(now) && r.FogVisible && !Hidden(r));
    }

    // the building's view changed: its players stop while no camera sees it and are set to the clock's point when it comes back
    // (renderer.md §4.7, §13)
    void ViewChanged(Record r, ViewChange change)
    {
        if (change == ViewChange.None) return;
        r.Node.InView = change == ViewChange.Show;
        if (change == ViewChange.Show) r.Clips?.Resume(clock.Game);
        else r.Clips?.Pause();
    }

    // ── particles (renderer.md §16) ─────────────────────────────────────────────────────────────────────────────

    // InitFirePoints S 006ac510: the FIRE_03, FIRE_06, ... nodes of the model at rest, else five points of the stream over the
    // building's world bounds; kept in the node's space, so they sink with a demolished building
    Vector3[] FirePointsOf(Record r)
    {
        if (r.Visual.FireBones.Count > 0 && r.Parts.Skeleton is { } sk)
            return r.Visual.FireBones.Select(b => sk.FindBone(b) is int i and >= 0 ? sk.Transform * sk.GetBoneGlobalRest(i).Origin : Vector3.Zero)
                .ToArray();
        var toNode = r.Node.Transform.AffineInverse();
        return BuildingRules.FallbackFirePoints(WorldBoxes.Transformed(r.Node.Transform, r.Visual.Bounds), fireStream.Unit).Select(p => toNode * p).ToArray();
    }

    // UpdateFireEffects S 006abbb0: the first `burning` fire points run BuildingFire (a running one is kept), the others are
    // stopped and fade out
    void UpdateFires(Record r)
    {
        if (particles is null) return;
        int burning = r.Node.BurningFires;
        for (int i = 0; i < r.Fires.Length; i++)
        {
            var f = r.Fires[i];
            bool live = f is { Alive: true, Emits: true };
            if (i < burning)
            {
                if (!live) r.Fires[i] = particles.Start(BuildingRules.FireEffect, r.Node, r.FirePoints[i]);
            }
            else if (f is not null)
            {
                particles.Stop(f, immediate: true);
                r.Fires[i] = null;
            }
        }
    }

    // ── ground decal ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Heights changed (renderer.md §10.1, §13): a building over a changed rectangle stands on its cell's vertex at the new
    /// height; its ground decal reads the new heights as it is drawn, and its claims and cull box follow
    /// (<see cref="HouseDecalSet{TKey}.Relay"/>).
    /// </summary>
    public void MapChanged(IReadOnlyList<MapChange> changes)
    {
        if (map is null) return;
        ExplorationChanged(changes);
        var g = map.Geometry;
        var boxes = heightBoxes;
        boxes.Clear();
        foreach (var c in changes)
            if (c.Layer == Sadk.Engine.Simulation.MapLayer.Heights) boxes.Add(g.VertexBox(c.Rect));
        if (boxes.Count == 0) return;
        // a building and a ruin alike: vftable slot 5, Building::RefreshGroundPlacement S 006ab420 and
        // Ruin::RefreshGroundPlacement S 006d4f90 (the cell's position again, the GROUND decal removed and laid again)
        foreach (var r in records.Values)
        {
            if (r.Gone) continue;
            var box = WorldBoxes.Transformed(r.Node.Transform, r.Visual.Bounds);
            if (!Touches(boxes, box)) continue;
            var basePos = g.CellCenter(new Sadk.Formats.Map.Cell(r.Node.Cell.X, r.Node.Cell.Y));
            // a building lays its decal again at its world matrix as last built (Building::RefreshGroundPlacement S 006ab420
            // writes worldPos.y, +0xa0, and hands the matrix at +0x54 to AddDecal; Building::UpdateTransform S 006aaab0 rebuilds
            // that matrix from worldPos only in the next frame), so at the height before this change; a ruin sets its matrix's
            // translation first (Ruin::RefreshGroundPlacement S 006d4f90) and lays it at the new height
            var lastBuilt = r.Node.Transform;
            if (MathF.Abs(basePos.Y - r.Base.Y) > 1e-6f)
            {
                r.Base = basePos;
                if (r.Demolition < 0) r.Node.Position = basePos;
            }
            if (r.Demolition < 0) decals?.Relay(r, r.Visual.Ruin ? r.Node.Transform : lastBuilt);
            Relaid++;
        }
    }

    // the boxes of a frame's height changes (MapChanged), kept for the next
    readonly List<(float X0, float Z0, float X1, float Z1)> heightBoxes = new();

    // whether a building's world box overlaps one of the changed boxes in x and z (a loop: no closure per building)
    static bool Touches(List<(float X0, float Z0, float X1, float Z1)> boxes, Aabb box)
    {
        foreach (var b in boxes)
            if (box.Position.X <= b.X1 && box.End.X >= b.X0 && box.Position.Z <= b.Z1 && box.End.Z >= b.Z0) return true;
        return false;
    }

    // ── hidden ───────────────────────────────────────────────────────────────────────────────────────────────────

    // the planes of this frame's camera, facing out, read once a frame when first asked for (Godot is asked again only when
    // the camera moved, FrustumPlanes); none without a camera
    readonly Sadk.Presentation.Rendering.FrustumPlanes frustum = new();
    bool frustumRead, frustumKnown;

    // The building's hidden flag (Building +0xc0, written by Building::SetHidden S 006aa320, vftable slot 0, read back by slot 1
    // S 006ab260) [known]: its only writer is TerrainCell::SetVisible S 006b4f80, which hides every object attached to a terrain
    // block (CTerrainCellMgr::AddObject S 006b7070: the block of the anchor, cells 4b .. 4b + 4) unless the block is both
    // revealed and visible this frame; the main view's cull marks it visible (GridQuadTree::Cull S 006db440 → CullNode
    // S 006db220 → CollectVisible S 006daff0) when its box, the terrain's merged with the boxes of the objects attached to it,
    // touches the view frustum, and hides it (HideSubtree S 006da740) otherwise. A hidden building plays none of its three
    // sounds (the door S 006aa640, the door closing S 006aa3b0, the collapse S 006ab840) and its model is disabled (+0x50), so
    // its clips' events do not start. Its drawing is Godot's (the view) and the fog layer's.
    // [TODO] S 006db220: the horizon occlusion (on while the frustum plane 4's normal has y > −0.2, S 006db440), the cull's
    // budget, and the boxes of the block's other objects (map objects, goods, flags, other buildings) are not built; the block's
    // terrain box is taken from its cells' vertices.
    bool Hidden(Record r)
    {
        var c = r.Node.Cell;
        if (fog is not null && !fog.ShowsBlockOf(c.X, c.Y)) return true;
        if (!FrustumKnown() || map is null) return false;
        return !Sadk.Presentation.Rendering.MirrorRequests.InFrustum(frustum.Planes, BlockBox(r));
    }

    bool FrustumKnown()
    {
        if (frustumRead) return frustumKnown;
        frustumRead = true;
        if (renderer?.Camera is not { } camera || !camera.IsInsideTree()) return frustumKnown = false;
        frustum.Read(camera);
        return frustumKnown = true;
    }

    // the anchor block's box: its cells' vertices, merged with the building's own box at rest
    Aabb BlockBox(Record r)
    {
        var g = map!.Geometry;
        const int block = MapGeometry.BlockCells;
        int x0 = r.Node.Cell.X / block * block, y0 = r.Node.Cell.Y / block * block;
        int x1 = Math.Min(x0 + block, g.Map.Width - 1), y1 = Math.Min(y0 + block, g.Map.Height - 1);
        var box = WorldBoxes.Transformed(r.Node.Transform, r.Visual.Bounds);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                box = box.Expand(g.CellCenter(new Sadk.Formats.Map.Cell(x, y)));
        return box;
    }

    // ── fog of war ───────────────────────────────────────────────────────────────────────────────────────────────

    // The viewing player's exploration changed (renderer.md §4.5): a building whose anchor lies in a changed rectangle takes
    // the anchor's explored state as its fog flag (BuildingRenderer::ApplyVisibilityMaskToTiles S 0069fe80,
    // Building::SetFogVisible S 006aa150), and every building is tested again, since blocks may have been revealed.
    void ExplorationChanged(IReadOnlyList<MapChange> changes)
    {
        if (fog is not { HasViewer: true } explored) return;
        bool any = false;
        foreach (var c in changes)
        {
            if (c.Layer != Sadk.Engine.Simulation.MapLayer.Exploration) continue;
            any = true;
            foreach (var r in records.Values)
                if (c.Rect.Contains(r.Node.Cell.X, r.Node.Cell.Y)) r.FogVisible = explored.IsExplored(r.Node.Cell.X, r.Node.Cell.Y);
        }
        if (!any) return;
        foreach (var r in records.Values) ApplyFog(r);
    }

    // whether the fog of war was drawn when the buildings were last tested against it
    bool fogActive;

    // the fog of war switched on or off (the setting, a cinematic's Suspend: CLandscape::SetFogOfWarOverlay S 0068a120 shows
    // the whole map): every building is tested again; a reveal reaches them through ExplorationChanged
    void FogChanged()
    {
        if (fog is null || fog.Active == fogActive) return;
        fogActive = fog.Active;
        foreach (var r in records.Values) ApplyFog(r);
    }

    // A building is drawn while its anchor's block is revealed (it is one of the block's objects: TerrainCell::AddObject
    // S 006b6400, hidden by TerrainCell::SetVisible S 006b4f80) and its fog flag is set; the flag is set when the building is
    // made (BuildingRenderer::AddBuilding S 006a2bf0 calls SetFogVisible(true) for a building that is not hidden), so a new
    // building on an unexplored cell of a revealed block is drawn, dark, until an exploration change over its anchor.
    void ApplyFog(Record r)
    {
        if (fog is null) return;
        var c = r.Node.Cell;
        r.Node.Visible = fog.ShowsBlockOf(c.X, c.Y) && (r.FogVisible || !fog.Active);
    }

    /// <summary>
    /// How many buildings were laid again on changed ground since the map was shown.
    /// </summary>
    public int Relaid { get; private set; }

    /// <summary>
    /// Lays the decal of a type under the building at <paramref name="toWorld"/> (renderer.md §13,
    /// <see cref="HouseDecalSet{TKey}"/>); its node joins the building's, so it is hidden with the building. The plot of a building site cuts the streets off at its edge (<see cref="PlotCover"/>,
    /// renderer.md §8.2; the maintainer's choice); a finished building's lets them show through its rim, as the original draws
    /// every plot over the streets.
    /// </summary>
    void LayDecal(Record r, BuildingVisual v, Transform3D toWorld) =>
        decals?.Put(r, v.Decal, v.Descriptor.Name, toWorld, r.Node, coversStreets: Site(r.State));

    // ── helpers ──────────────────────────────────────────────────────────────────────────────────────────────────

    void Connect()
    {
        // a source may add another while it connects: the list is walked by index
        for (int i = 0; i < sources.Count; i++) sources[i].Connection ??= sources[i].Source.Connect(this);
    }

    void Disconnect()
    {
        foreach (var link in sources)
        {
            link.Connection?.Dispose();
            link.Connection = null;
        }
    }

    internal static void Free(Node3D? n)
    {
        if (n is null || !GodotObject.IsInstanceValid(n)) return;
        n.GetParent()?.RemoveChild(n);
        n.QueueFree();
    }

    /// <summary>
    /// Seconds per logic tick, over which a progress moves between two ticks: <c>GameConfig.GameSpeed</c>
    /// (<c>cfg_setGameSpeed</c>; <c>constrProgressRate = 1 / gameSpeed</c>, rendering.md §3.9); without a game config in the
    /// registry, the record's own default (the program's, S 00555780).
    /// </summary>
    static double TickSeconds(Sadk.Engine.Registry.Registry registry) =>
        BaseKinds.ConfigOf<GameConfigDef>(registry, BaseKinds.GameConfigKey) is { GameSpeed: > 0 } c ? c.GameSpeed : new GameConfigDef().GameSpeed;

    void Report(string line)
    {
        if (reported.Add(line)) log.Add(line);
    }
}

using System.Xml.Linq;
using Core.Game.Rendering.Audio;
using Core.Game.Rendering.Objects;
using Core.Game.Rendering.Particles;
using Core.Game.Rendering.Terrain;
using Godot;
using Sadk.Engine.Content;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// core.game's building layer (docs/remake/renderer.md §13; sadk-resurrected docs/sim/rendering.md §3.9): every building
/// and ruin is a node tree of its own (<see cref="BuildingNode"/>) under <c>Buildings</c>, made, changed and freed through
/// <see cref="IBuildingSink"/> by the layer's <see cref="Source"/> (the simulation's adapter in a match, the building
/// gallery now). What it draws comes from data: <c>buildings.xml</c> (models, frames, clips), the registry (gfx and tribe
/// names), core.game's <c>visuals/buildings.xml</c> (shaders, military flags).
/// <list type="bullet">
/// <item><description>House: LOD part 0 on the type's skeleton, the house shader (light map, colour map of the building's
/// variation slot, alpha test &gt; 127); the <c>…LOD0</c> part switched by Godot's visibility ranges
/// (<see cref="LodMode"/>).</description></item>
/// <item><description>Construction: the frame's stages <c>0 .. stage − 1</c>, the rising building cut in model space with
/// both sides drawn, opaque and alpha-tested as a finished house; an upgrade cuts the old type away from below while the
/// target rises, the plane at the base from the upgrade's start (<see cref="BuildingRules.HasClipProgress"/>).</description></item>
/// <item><description>Ground decal laid on the drawn terrain surface, rebuilt when the terrain detail changes the
/// surface.</description></item>
/// <item><description>Door and work clips on two animation players, switched off by the building's visibility notifier
/// while no camera sees it and set to the clock's point on <c>screen_entered</c>.</description></item>
/// <item><description>Military flag at the <c>MILFLAG</c> bone; demolition sink with its dust; the fires at the fire points
/// by the hit points, and the work clip's particle events (chimney smoke, sparkles), through the particle layer
/// (renderer.md §16).</description></item>
/// <item><description>Fog of war (renderer.md §4.5): the node is shown while its anchor cell's block is revealed and its
/// fog flag is set (<see cref="FogOfWar.FogOfWarLayer"/>); the shaders darken it.</description></item>
/// </list>
/// </summary>
public sealed class BuildingLayer : IMapLayer, IBuildingSink, IMapChangeListener, Characters.IWorkplaceAnimations, Characters.IBuildingEntrances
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
        // construction (or the upgrade's) progress: the previous and current logic values and when they were written
        public float BuildPrev, BuildCur, UpPrev, UpCur;
        public double BuildWritten = double.NegativeInfinity, UpWritten = double.NegativeInfinity;
        public BuildingVisual? Target;
        public BuildingParts? TargetParts;
        public MeshInstance3D? Frame, TargetFrame, Decal, Flag;
        public Node3D? FlagHolder;
        public AnimationPlayer? DoorPlayer, WorkPlayer;
        public VisibleOnScreenNotifier3D? Notifier;
        public bool WorkRunning;
        public double DoorStart, WorkStart;
        // Building +0x24: the one-shot's seconds left (float, counted down per logic tick)
        public float WorkRemaining;
        // the door (TriggerWorkCycle S 006aa640, Building::Update S 006abcf0) and the <Sound> events of the door and work clips
        public readonly DoorCycle Door = new();
        public ClipSounds? DoorSounds, WorkSounds;
        // CatapultBuilding +firing: a shot's sound was played (CatapultBuilding::Update S 006d6000)
        public bool Firing;
        public float WorkSpeed = 1, WorkOffset;
        public float Demolition = -1;
        public bool Gone;
        // the fire points in the node's space (InitFirePoints S 006ac510) and their emitters (UpdateFireEffects S 006abbb0)
        public Vector3[] FirePoints = Array.Empty<Vector3>();
        public EffectEmitter?[] Fires = Array.Empty<EffectEmitter?>();
        // the particle events of the running work clip (ParticleEvent S 006b05e0, S 006b0710) and the bone nodes they follow
        public List<ClipParticle> Events = new();
        public Dictionary<string, Node3D>? Slots;
        // the fog flag (Building +0xc4): set when the building is made, then the anchor's explored state at every exploration
        // change of the viewing player over it (renderer.md §4.5)
        public bool FogVisible = true;
        // the ground decal being laid on a worker thread, and the type whose decal it is
        public Task<DecalGeometry>? DecalJob;
        public BuildingVisual? DecalVisual;
        // the matrix the decal was last laid at (a setting that lays it again keeps it)
        public Transform3D DecalToWorld;
        // Godot reports a notifier entering or leaving the view, never one that was not in view to begin with: once two
        // frames were drawn with it, its state is read once (renderer.md §4.7)
        public ulong SettleAfter = ulong.MaxValue;
        public bool Settled;
    }

    // a particle event of a work clip: started once when the clip reaches its start, stopped at start + duration
    sealed class ClipParticle
    {
        public required ClipEvent Event;
        public bool Started, Ended;
        public EffectEmitter? Emitter;
    }

    readonly Dictionary<long, Record> records = new();
    readonly List<Record> leaving = new(), pendingDecals = new();
    readonly HashSet<string> reported = new(StringComparer.Ordinal);
    readonly List<string> log = new();
    VariationSlots slots = new();
    MapRenderer? renderer;
    // whether the buildings cast shadows (ShadowCasters.Buildings at the shadow quality level)
    GeometryInstance3D.ShadowCastingSetting cast = GeometryInstance3D.ShadowCastingSetting.On;
    MapData? map;
    BuildingDescriptors? descriptors;
    BuildingLooks? looks;
    BuildingVisuals? visuals;
    IBuildingSource? source;
    IDisposable? connection;
    double tick = 0.1;
    TerrainDetail decalDetail;
    DecalClipMode decalClip;
    Vector3 lightTravel;
    BuildingLodMode lodMode = BuildingLodMode.Part0, settingLod = BuildingLodMode.Part0;
    float objectDetails;
    // the fallback fire points' stream (S 0088da38, seeded 0x5432ace0 on first use and advanced in creation order)
    ParticleRandom fireStream = new(BuildingRules.FireStreamSeed);
    int added, refused, decals;
    long decalTicks;

    public string Name => "core.game.buildings";

    /// <summary>
    /// The buildings' sounds (the door, the collapse, the catapult's shot, the clips' <c>&lt;Sound&gt;</c> events); the shown map's
    /// mod set through the run's audio unless set before.
    /// </summary>
    public WorldSounds? Sounds { get; set; }

    /// <summary>
    /// The logic clock the doors run on (<c>timeInfo[0]</c>, the time of the next tick: <c>Building::TriggerWorkCycle</c>
    /// S 006aa640 and the door step of the per-tick <c>Building::Update</c> S 006abcf0); null: the presentation clock (the
    /// gallery).
    /// </summary>
    public Func<double>? LogicTime { get; set; }

    bool ownSounds;

    float LogicNow() => (float)(LogicTime?.Invoke() ?? PresentationClock.Current.Game);

    /// <summary>
    /// The building nodes' root (<c>Buildings</c>, under the renderer's pausable <see cref="WorldRenderer.Animated"/> node, so
    /// the clips stop with the game).
    /// </summary>
    public Node3D? Root { get; private set; }

    /// <summary>
    /// What feeds the layer. Set before or after a map is shown; the layer connects while a map is shown.
    /// </summary>
    public IBuildingSource? Source
    {
        get => source;
        set
        {
            if (source == value) return;
            Disconnect();
            source = value;
            if (map is not null) Connect();
        }
    }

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

    /// <summary>
    /// A building's box in world space (its parts and frame at rest on its node), or null when there is no such building; a
    /// projectile aims at it (<c>Projectile::ComputeImpactPoint</c> S 006a3610).
    /// </summary>
    public Aabb? WorldBounds(long id) => records.TryGetValue(id, out var r) ? r.Node.Transform * r.Visual.Bounds : null;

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

    public void Show(MapRenderer renderer, MapData map)
    {
        this.renderer = renderer;
        this.map = map;
        var rc = renderer.Context;
        if (Sounds is null)
        {
            Sounds = WorldSounds.Of(rc);
            ownSounds = true;
        }
        descriptors = BuildingDescriptors.Parse(rc.Document("game/settings/buildings.xml"));
        looks = BuildingLooks.Parse(rc.Document("visuals/buildings.xml"));
        float speed = AnimationSpeed(rc.Document("game/settings/graphics.xml"), log);
        RenderGlobals.Set("sadk_anim_speed", speed);
        visuals = new BuildingVisuals(rc, descriptors, looks, speed);
        tick = TickSeconds(map.Registry);
        slots = new VariationSlots();
        fireStream = new ParticleRandom(BuildingRules.FireStreamSeed);
        decalDetail = renderer.Settings.TerrainDetail;
        decalClip = renderer.Settings.DecalClip;
        lodMode = settingLod = renderer.Settings.BuildingLod;
        // the distance switch's preset value (the options panel's cObjectDetails, RenderSettings.ObjectDetails)
        objectDetails = Math.Clamp(renderer.Settings.ObjectDetails, 0, 1);
        cast = ShadowCasters.CastSetting(renderer.Settings.ShadowQuality, ShadowCasters.Buildings);
        Root = new Node3D { Name = "Buildings" };
        renderer.Animated.AddChild(Root);
        occlusion = renderer.Layer<Terrain.GroundOcclusionLayer>();
        lightTravel = LightTravel();
        Connect();
    }

    public void Clear()
    {
        Disconnect();
        occlusion?.RemoveOccluders(OcclusionSource);
        occlusion = null;
        foreach (var r in records.Values.Concat(leaving))
        {
            EndClipSounds(r);
            r.Node.QueueFree();
            if (map is not null) DecalMeshes.Release(map, r);
        }
        if (ownSounds)
        {
            Sounds = null;
            ownSounds = false;
        }
        records.Clear();
        leaving.Clear();
        pendingDecals.Clear();
        if (Root is not null)
        {
            Root.GetParent()?.RemoveChild(Root);
            Root.QueueFree();
            Root = null;
        }
        visuals = null;
        map = null;
        added = refused = decals = 0;
        decalTicks = 0;
    }

    public void Frame(double delta)
    {
        if (renderer is null || map is null) return;
        double now = PresentationClock.Current.Game;
        // this frame's view for the hidden flag (the cull runs in the frame, before the next logic tick reads the flag)
        frustum = renderer.Camera is { } camera && camera.IsInsideTree() ? camera.GetFrustum().ToArray() : null;
        FollowLight();
        FinishDecals();
        foreach (var r in records.Values) Step(r, now, delta);
        for (int i = leaving.Count - 1; i >= 0; i--)
        {
            var r = leaving[i];
            if (r.Gone)
            {
                // the instance goes on the frame after the sink ended (the original: on the next logic tick); its clips' events
                // with it
                EndClipSounds(r);
                if (r.Slot > 0) slots.Return(r.Slot);
                r.Node.QueueFree();
                leaving.RemoveAt(i);
                continue;
            }
            // the sinking model is still updated (Building::UpdateTransform S 006aaab0), and with it its clips' events
            TickClipSounds(r, now);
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
                if (r.TargetParts is { } t) t.CastShadow = c;
                foreach (var mi in new[] { r.Frame, r.TargetFrame, r.Flag })
                    if (mi is not null && GodotObject.IsInstanceValid(mi)) mi.CastShadow = c;
            }
        }
        foreach (var r in records.Values) ApplyFog(r);
        // the terrain detail changes the drawn surface, the clip mode how the decals are cut: the decals are laid again (the
        // buildings stand on sample vertices, which every surface passes through); the old decal is drawn until the new one is
        // there
        if (renderer.Settings.TerrainDetail == decalDetail && renderer.Settings.DecalClip == decalClip) return;
        decalDetail = renderer.Settings.TerrainDetail;
        decalClip = renderer.Settings.DecalClip;
        foreach (var r in records.Values)
            if (r.DecalVisual is not null) LayDecal(r, r.DecalVisual, keepOld: true, toWorld: r.DecalToWorld);
    }

    public void Report(List<string> lines)
    {
        if (map is null) return;
        int ruins = records.Values.Count(r => r.Visual.Ruin);
        lines.Add($"buildings: {records.Count - ruins} buildings, {ruins} ruins shown ({added} added, {refused} refused), "
                  + $"{visuals?.Resolved.Count() ?? 0} types resolved, colour slots in use {slots.InUse}, LOD {lodMode}");
        var all = records.Values.ToList();
        lines.Add($"  in view {all.Count(r => r.Node.InView)}; clips: {all.Count(r => r.DoorPlayer is not null)} door players "
                  + $"({all.Count(r => r.DoorPlayer?.IsPlaying() == true)} playing), {all.Count(r => r.WorkPlayer is not null)} work players "
                  + $"({all.Count(r => r.WorkPlayer?.IsPlaying() == true)} playing); under construction {all.Count(r => r.State.UnderConstruction)}, "
                  + $"upgrading {all.Count(r => r.Target is not null)}, demolishing {leaving.Count}, burning fire points {all.Sum(r => r.Node.BurningFires)}, "
                  + $"flags {all.Count(r => r.Node.FlagMesh >= 0)}; {decals} ground decals laid in "
                  + $"{decalTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0.0} ms");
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
        r.Fires = new EffectEmitter?[r.FirePoints.Length];
        r.Node.FirePoints = r.FirePoints.Length;
        r.Node.OwnerSlot = spawn.Owner;
        r.Node.OwnerColour = spawn.OwnerColour;
        r.Slot = slots.Take();
        r.Parts.ColourOffset = VariationSlots.Offset(r.Slot, descriptors!.Variations);
        r.Node.ColourSlot = r.Slot;
        r.Node.ColourOffset = r.Parts.ColourOffset;
        r.Frame = FrameNode(r.Node, v, "Frame");
        MakePlayers(r);
        // the first state: no glide from zero (prev = current)
        r.BuildPrev = r.BuildCur = spawn.State.Build;
        r.UpPrev = r.UpCur = spawn.State.Upgrade?.Build ?? 0;
        Apply(r, spawn.State, PresentationClock.Current.Game);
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
            if (visuals.Get(decalName) is { } dead) LayDecal(r, dead);
        }
        else if (spawn.Building is not null) Report($"ruin {spawn.Remains}: the dead building {spawn.Building} has no descriptor: no ground decal");
        Occlude(r);
        added++;
        return true;
    }

    public bool Update(long id, BuildingState state)
    {
        if (!records.TryGetValue(id, out var r) || r.Visual.Ruin) return false;
        double now = PresentationClock.Current.Game;
        // Building::Update S 006abcf0 keeps the previous tick's logic value and the new one, and moves between them over the
        // next tick: constrProgress (+0xcc) is written every tick while the building is under construction, upgradeProgress
        // (+0xe0) every tick in which it is not and upgrades; each write puts the current value into the previous one. The
        // states come only when something changed, so a value is written when it changes (a tick that writes the same value
        // again ends the glide, as Interpolate's hold does), and neither is reset when an upgrade starts or ends
        // (BeginUpgrade S 006ab5b0, EndUpgrade S 006ab710 leave them alone)
        if (state.UnderConstruction)
        {
            if (state.Build != r.BuildCur)
            {
                r.BuildPrev = r.BuildCur;
                r.BuildCur = state.Build;
                r.BuildWritten = now;
            }
        }
        else if (state.Upgrade is { } up && up.Build != r.UpCur)
        {
            r.UpPrev = r.UpCur;
            r.UpCur = up.Build;
            r.UpWritten = now;
        }
        Apply(r, state, now);
        return true;
    }

    public bool Remove(long id, BuildingExit exit)
    {
        if (!records.Remove(id, out var r)) return false;
        occlusion?.RemoveOccluder(new(OcclusionSource, id));
        // a vanished building, a ruin and a demolition take their decal along: the terrain blends its ground again and the
        // streets show there again
        if (map is not null) DecalMeshes.Release(map, r);
        if (exit == BuildingExit.Vanish || r.Visual.Ruin)
        {
            EndClipSounds(r);
            if (r.Slot > 0) slots.Return(r.Slot);
            r.Node.QueueFree();
            return true;
        }
        // the dust (StartDemolition S 006ab840); the decal, the frame and the flag go, the building sinks with its fires
        if (r.Spawn is { } sp && map!.Registry.TryGet(BaseKinds.Building, sp.Type, out var entry) && entry.Definition is BuildingDef def)
            Particles?.OneShot(BuildingRules.DemolitionDust(def.Size), r.Base);
        // the collapse at the building's position, unless it is hidden (vftable slot 1, S 006ab260; Hidden)
        if (!Hidden(r)) Sounds?.Play(WorldSounds.Collapse, WorldPosition(r));
        Free(ref r.Decal);
        r.DecalJob = null;
        r.DecalVisual = null;
        Free(ref r.Frame);
        Free(ref r.TargetFrame);
        r.TargetParts?.Free();
        r.TargetParts = null;
        r.Target = null;
        r.FlagHolder?.QueueFree();
        r.FlagHolder = null;
        r.Flag = null;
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
        if (!r.Door.Trigger(LogicNow()) || r.State.UnderConstruction) return true;
        if (r.DoorPlayer is not null) Play(r, r.DoorPlayer, "DoorOpen", PresentationClock.Current.Game, 0, 1);
        else EndDoorSounds(r);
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
    public bool IsWorking(long id) => records.TryGetValue(id, out var r) && r.WorkRunning;

    /// <summary>
    /// The building's yaw (<c>Building +0x28</c>, which <c>CharacterWorker::UpdateWorkplaceWork</c> S 006c88c0 gives the worker's
    /// figure, into <c>CharacterMovement +0xe8</c>): its heading in degrees as a <c>RotationY</c> angle in radians [known:
    /// <c>S2CG::Building::ctor</c> S 006ac810 stores <c>(float)((float)π / 180.0 × heading)</c>, the int heading being
    /// <c>BuildingDesc.heading</c> passed by <c>BuildingRenderer::AddBuilding</c> S 006a2bf0; the x87 product may differ from
    /// <c>DegToRad</c> by about one ulp, presentation only]; null for no such building. The original always takes the
    /// descriptor's heading; a heading per spawn is the remake's own.
    /// </summary>
    public float? Yaw(long id) => records.TryGetValue(id, out var r) ? Mathf.DegToRad(r.Node.Heading) : null;

    // Building::PlayOneShotAnimation S 006aa6f0: unless the one-shot plays already (+0x2c), the Working clip starts (a model, not
    // under construction, a clip of the type: gfxDesc +0x88) at the given speed, and the one-shot plays (+0x2c = 1) with or
    // without a clip; either way the start (+0x20 = now − offset) and the seconds left (+0x24 = duration) are set anew. The
    // catapult's override (S 006d6510: the shot's projectile) is SceneEffects' business.
    public bool Work(long id, float duration, float offset = 0, float speed = 1)
    {
        if (!records.TryGetValue(id, out var r) || r.Demolition >= 0) return false;
        double now = PresentationClock.Current.Game;
        if (!r.WorkRunning)
        {
            if (!r.State.UnderConstruction && r.WorkPlayer is not null)
            {
                r.WorkSpeed = speed;
                r.WorkOffset = offset;
                Play(r, r.WorkPlayer, "Working", now - offset, offset, speed);
            }
            r.WorkRunning = true;
        }
        r.WorkStart = now - offset;
        r.WorkRemaining = duration;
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
        if (!v.Ruin) LayDecal(r, v);
        MakeNotifier(r);
        ApplyFog(r);
        return r;
    }

    // the type's descriptor name [known]: the placement tribe's TribeProperty name (ResourceDb_GetNameCStr S 00687340 on
    // building +0x34), "_", BuildingProperty.gfxName (+0x20, bp_setGfxName S 0054d160), compared exactly
    // (BuildingRenderer::AddBuilding S 006a2bf0; ruins the same with the remains' gfx name, AddRuin S 006a19b0); a miss
    // leaves the building undrawn and is reported once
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
        return $"{tribe.Name}_{gfx}";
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
        r.TargetParts?.SetLod(mode, d.LodBias ?? 0, d.LodScale ?? 1, objectDetails, looks?.LodMargin ?? 0);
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
        if (state.UnderConstruction && (r.Door.Pending || r.WorkRunning)) StopClips(r);
        if (Site(state) != Site(old)) CoverStreets(r);
        Shape(r, now);
        SetFlag(r, state);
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

    // the plot of a building site cuts the streets off at its edge (PlotCover, renderer.md §8.2; the maintainer's choice); a
    // finished building's lets them show through its rim, as the original draws every plot over the streets
    void CoverStreets(Record r)
    {
        if (map is null) return;
        if (Site(r.State) && r.DecalVisual is { Ground: { } g, DecalTexture: { } texture })
            DecalMeshes.CoverStreets(map, r, g.Positions, g.Uvs, r.DecalToWorld, texture);
        else map.PlotCover.Release(r);
    }

    // the ground's baked occlusion (renderer.md §25 item 1), told what each building occludes
    Terrain.GroundOcclusionLayer? occlusion;
    const string OcclusionSource = "buildings";

    // what the building hides of the sky around it: the sphere of its model's box, as high as the site has grown (the mean
    // of its frame and main phase, in quarters, so a rising site composes its texels again four times, not every tick)
    void Occlude(Record r)
    {
        if (occlusion is null) return;
        float grown = r.State.UnderConstruction ? MathF.Floor((r.State.Frame + r.State.Build) / 2 * 4) / 4 : 1;
        occlusion.SetOccluder(new(OcclusionSource, r.Id), Terrain.Occluder.Of(r.Node.Transform * r.Visual.Bounds, r.Base.Y, grown));
    }

    // the frame and the cut for this moment
    void Shape(Record r, double now)
    {
        var s = r.State;
        var n = r.Node;
        if (r.Demolition >= 0) return;
        // Building_HasClipProgress S 006aae30 on the last values written: whether the house is drawn cut
        // (BuildingRenderer::RenderInstances S 006a0380)
        bool clipped = BuildingRules.HasClipProgress(r.BuildCur, r.UpCur);
        if (s.UnderConstruction)
        {
            // the building's own construction: the frame follows the frame phase (RenderConstructionSites S 006a0180); the
            // house is drawn only with clip progress, cut at the plane of constrProgress (GetConstructionClipPlane
            // S 006aabe0), both sides (D3DCULL_NONE); without it nothing of the house is drawn
            n.FrameDone = s.Frame;
            n.Built = s.Build;
            SetStage(r.Frame, r.Visual.StageCount, s.Frame, n);
            float h = BuildingRules.CutHeight(r.Visual.ModelHeight, BuildingRules.Interpolate(r.BuildPrev, r.BuildCur, now - r.BuildWritten, tick));
            r.Parts.Visible = clipped;
            r.Parts.SetCut(clipped ? h : null, 1);
            n.CutHeight = clipped ? h : -1;
            return;
        }
        if (r.Frame is not null) r.Frame.Visible = false;
        if (s.Upgrade is { } up && r.Target is { } target)
        {
            // the target's frame grows with the upgrade's frame phase; with clip progress (from the upgrade's start for any
            // finished building, BuildingRules.HasClipProgress) the old building is kept above the plane of upgradeProgress
            // and the target below it, both at the target's model height and both sides drawn: the plane stands at the base
            // through the frame phase and rises in the main phase; without clip progress the old building is drawn whole
            // and the target not at all
            n.FrameDone = up.Frame;
            n.Built = up.Build;
            SetStage(r.TargetFrame, target.StageCount, up.Frame, n);
            float h = BuildingRules.CutHeight(target.ModelHeight, BuildingRules.Interpolate(r.UpPrev, r.UpCur, now - r.UpWritten, tick));
            r.Parts.Visible = true;
            r.Parts.SetCut(clipped ? h : null, -1);
            if (r.TargetParts is { } tp)
            {
                tp.Visible = clipped;
                tp.SetCut(clipped ? h : null, 1);
            }
            n.CutHeight = clipped ? h : -1;
            return;
        }
        n.FrameDone = n.Built = 1;
        n.Stage = 0;
        n.CutHeight = -1;
        r.Parts.Visible = true;
        r.Parts.SetCut(null, 1);
    }

    static void SetStage(MeshInstance3D? frame, int stageCount, float done, BuildingNode n)
    {
        int stage = BuildingRules.Stage(stageCount, done);
        n.Stage = stage;
        if (frame is null) return;
        frame.Visible = stage > 0;
        frame.SetInstanceShaderParameter("stage", (float)stage);
    }

    // "upgrade started": the target's parts and frame join the node, its decal replaces the building's (S 006ab5b0)
    void BeginUpgrade(Record r, BuildingUpgrade up)
    {
        EndUpgrade(r);
        var tribe = r.Spawn?.Tribe ?? "";
        if (DescriptorName(BaseKinds.Building, up.Target, tribe) is not { } name || visuals!.Get(name) is not { } v) return;
        r.Target = v;
        var holder = new Node3D { Name = "Upgrade" };
        r.Node.AddChild(holder);
        r.TargetParts = new BuildingParts(v, holder) { ColourOffset = r.Parts.ColourOffset, Visible = false, CastShadow = cast };
        r.TargetFrame = FrameNode(holder, v, "Frame");
        ApplyLod(r);
        LayDecal(r, v);
    }

    // "upgrade cancelled" (S 006ab710): the old decal back, the target dropped
    void EndUpgrade(Record r)
    {
        if (r.Target is null) return;
        r.TargetParts?.Holder.QueueFree();
        r.TargetParts = null;
        r.TargetFrame = null;
        r.Target = null;
        if (r.Demolition < 0) LayDecal(r, r.Visual);
    }

    // ── per frame ──────────────────────────────────────────────────────────────────────────────────────────────

    void Step(Record r, double now, double delta)
    {
        if (!r.Settled && r.Notifier is { } notifier && notifier.IsInsideTree())
        {
            ulong drawn = (ulong)Godot.Engine.GetFramesDrawn();
            if (r.SettleAfter == ulong.MaxValue) r.SettleAfter = drawn + 2;
            else if (drawn >= r.SettleAfter)
            {
                r.Settled = true;
                if (!notifier.IsOnScreen()) Hide(r);
            }
        }
        var s = r.State;
        // the cut moves within the tick after each write
        if (s.UnderConstruction && now - r.BuildWritten <= tick * 1.5 || s.Upgrade is not null && now - r.UpWritten <= tick * 1.5)
            Shape(r, now);
        // Building::Update S 006abcf0: a pending door closes once its time has come (PlayStateAnimation(1) S 006aa3b0: the
        // closing clip and its sound, neither under construction)
        if (r.Door.Close(LogicNow()) && !s.UnderConstruction)
        {
            if (r.DoorPlayer is not null) Play(r, r.DoorPlayer, "DoorClose", now, 0, 1);
            else EndDoorSounds(r);
            // unless the building is hidden (vftable slot 1, S 006ab260; Hidden)
            if (!Hidden(r)) Sounds?.Play(WorldSounds.DoorClose, WorldPosition(r));
            TraceDoor(r, "closes");
        }
        // without a logic clock (the gallery) the work countdown runs on the frames
        if (LogicTime is null) CountDownWork(r, (float)delta);
        if (r.WorkRunning) TickClipParticles(r, now);
        TickClipSounds(r, now);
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
        foreach (var r in records.Values) CountDownWork(r, tickLength);
    }

    // Building::Update S 006abcf0: while the one-shot plays (+0x2c), remaining (+0x24) -= dt in float; at 0 or below the slot's
    // clip is removed (the bones keep its last pose, animation-models.md §3.5) and the one-shot's state cleared
    void CountDownWork(Record r, float dt)
    {
        if (!r.WorkRunning) return;
        r.WorkRemaining -= dt;
        if (r.WorkRemaining > 0f) return;
        r.WorkRunning = false;
        r.WorkRemaining = 0f;
        r.WorkPlayer?.Stop(true);
        r.Node.WorkClip = "";
        EndClipParticles(r);
        EndWorkSounds(r);
    }

    void StopClips(Record r)
    {
        EndClipParticles(r);
        EndClipSounds(r);
        r.WorkRunning = false;
        r.DoorPlayer?.Stop(true);
        r.WorkPlayer?.Stop(true);
        r.Node.DoorClip = r.Node.WorkClip = "";
    }

    // ── the clips' <Sound> events (SoundEvent S 006b0550, S 006b01f0; audio.md §3.9) ─────────────────────────────────────

    // the events of a clip just started on a slot (PlayAnimationWithEffects S 006d8670 makes them once per play); the slot's
    // previous animation and its events go first
    void BeginClipSounds(Record r, bool door, BuildingClip? clip)
    {
        if (door) EndDoorSounds(r);
        else EndWorkSounds(r);
        if (Sounds is not { } sounds || clip is null) return;
        var events = clip.Events.Where(e => e.Kind == "Sound").Select(e => (e.Start, e.Duration ?? 0f, e.Name, e.Slot));
        var set = ClipSounds.Of(sounds, events, slot => SoundPlace(r, slot));
        if (door) r.DoorSounds = set;
        else r.WorkSounds = set;
    }

    // an event's world position: its slot's bone when the skeleton has it, else the building's (EventBase::GetWorldTransform)
    Func<Vector3?> SoundPlace(Record r, string? slot)
    {
        var node = Slot(r, slot);
        return () => GodotObject.IsInstanceValid(node) && node.IsInsideTree() ? node.GlobalPosition : null;
    }

    // every frame for every building, in view or not (BuildingRenderer::Update S 0069ff70 updates every active building's
    // model, whose animation callback S 006d8570 ticks the events): the clip's local time, started only while the model is
    // enabled (+0x50: not hidden and fog-visible, Building::SetHidden S 006aa320)
    void TickClipSounds(Record r, double now)
    {
        float g = visuals?.AnimationSpeed ?? 1;
        bool enabled = r.FogVisible && (r.DoorSounds is null && r.WorkSounds is null || !Hidden(r));
        r.DoorSounds?.Tick((float)(g * (now - r.DoorStart)), enabled);
        if (r.WorkRunning)
            r.WorkSounds?.Tick((float)(g * r.WorkOffset + g * r.WorkSpeed * (now - r.WorkStart - r.WorkOffset)), enabled);
    }

    void EndDoorSounds(Record r)
    {
        r.DoorSounds?.End();
        r.DoorSounds = null;
    }

    void EndWorkSounds(Record r)
    {
        r.WorkSounds?.End();
        r.WorkSounds = null;
    }

    void EndClipSounds(Record r)
    {
        EndDoorSounds(r);
        EndWorkSounds(r);
    }

    // ── clips (renderer.md §13) ─────────────────────────────────────────────────────────────────────────────────

    void MakePlayers(Record r)
    {
        if (r.Parts.Skeleton is null) return;
        r.DoorPlayer = Player(r.Node, "DoorPlayer", r.Visual.DoorClips);
        r.WorkPlayer = Player(r.Node, "WorkPlayer", r.Visual.WorkClips);
    }

    AnimationPlayer? Player(BuildingNode node, string name, AnimationLibrary? clips)
    {
        if (clips is null) return null;
        var p = new AnimationPlayer { Name = name, RootNode = "..", Active = true };
        p.AddAnimationLibrary("", clips);
        node.AddChild(p);
        return p;
    }

    // a clip on a slot from `start` (presentation time), `offset` seconds into it, at `speed` times the global speed
    void Play(Record r, AnimationPlayer player, string clip, double start, float offset, float speed)
    {
        var d = r.Visual.Descriptor;
        bool door = player == r.DoorPlayer;
        if (!player.HasAnimation(clip))
        {
            BeginClipSounds(r, door, null);
            return;
        }
        BeginClipSounds(r, door, clip switch { "DoorOpen" => d.DoorOpen, "DoorClose" => d.DoorClose, _ => d.Working });
        float g = visuals?.AnimationSpeed ?? 1;
        player.Stop(true);
        player.SpeedScale = g * speed;
        player.Play(clip);
        player.Seek(g * offset, true);
        if (player == r.DoorPlayer) { r.DoorStart = start; r.Node.DoorClip = clip; }
        else
        {
            r.Node.WorkClip = clip;
            EndClipParticles(r);
            r.Events = (r.Visual.Descriptor.Working?.Events ?? Array.Empty<ClipEvent>())
                .Where(e => e.Kind == "Particle").Select(e => new ClipParticle { Event = e }).ToList();
        }
        player.Active = r.Node.InView;
    }

    // back in view: each running clip shows where it would be by now (a play-once clip holds its last key)
    void Resume(Record r)
    {
        double now = PresentationClock.Current.Game;
        float g = visuals?.AnimationSpeed ?? 1;
        Seek(r.DoorPlayer, g * (now - r.DoorStart));
        Seek(r.WorkPlayer, g * r.WorkOffset + g * r.WorkSpeed * (now - r.WorkStart - r.WorkOffset));

        static void Seek(AnimationPlayer? p, double t)
        {
            if (p is null) return;
            p.Active = true;
            string current = p.CurrentAnimation;
            if (current.Length == 0) return;
            p.Seek(Math.Clamp(t, 0, p.CurrentAnimationLength), true);
        }
    }

    // the building's visibility notifier: its players are off while no camera sees it (renderer.md §4.7, §13)
    void MakeNotifier(Record r)
    {
        var n = new VisibleOnScreenNotifier3D { Name = "Notifier", Layers = RenderLayers.Objects, TopLevel = true };
        // top level: its box is in world space
        r.Node.AddChild(n);
        n.Aabb = NotifierBox(r);
        n.ScreenEntered += () =>
        {
            r.Settled = true;
            r.Node.InView = true;
            Resume(r);
        };
        n.ScreenExited += () =>
        {
            r.Settled = true;
            Hide(r);
        };
        r.Notifier = n;
    }

    // out of every camera's view: the players stop (the clock keeps the clips' time, Resume)
    static void Hide(Record r)
    {
        r.Node.InView = false;
        if (r.DoorPlayer is not null) r.DoorPlayer.Active = false;
        if (r.WorkPlayer is not null) r.WorkPlayer.Active = false;
    }

    Aabb NotifierBox(Record r) => NotifierBoxes.For(r.Node.Transform * r.Visual.Bounds, r.Base.Y, lightTravel);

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
            if (r.Notifier is { } n) n.Aabb = NotifierBox(r);
    }

    // ── particles (renderer.md §16) ─────────────────────────────────────────────────────────────────────────────

    ParticleLayer? Particles => renderer?.Layer<ParticleLayer>();

    // InitFirePoints S 006ac510: the FIRE_03, FIRE_06, ... nodes of the model at rest, else five points of the stream over the
    // building's world bounds; kept in the node's space, so they sink with a demolished building
    Vector3[] FirePointsOf(Record r)
    {
        if (r.Visual.FireBones.Count > 0 && r.Parts.Skeleton is { } sk)
            return r.Visual.FireBones.Select(b => sk.FindBone(b) is int i and >= 0 ? sk.Transform * sk.GetBoneGlobalRest(i).Origin : Vector3.Zero)
                .ToArray();
        var toNode = r.Node.Transform.AffineInverse();
        return BuildingRules.FallbackFirePoints(r.Node.Transform * r.Visual.Bounds, fireStream.Unit).Select(p => toNode * p).ToArray();
    }

    // UpdateFireEffects S 006abbb0: the first `burning` fire points run BuildingFire (a running one is kept), the others are
    // stopped and fade out
    void UpdateFires(Record r)
    {
        if (Particles is not { } particles) return;
        int burning = r.Node.BurningFires;
        for (int i = 0; i < r.Fires.Length; i++)
        {
            var f = r.Fires[i];
            bool live = f is not null && GodotObject.IsInstanceValid(f) && f.Emits;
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

    // the work clip's particle events at this moment of the clip (EventBase::Tick S 006b00f0: local = elapsed · global speed;
    // ParticleEvent::Start S 006b05e0 once at `start`, at the slot's bone plus the turned offset; ParticleEvent::Update
    // S 006b0710 stops the emitting at start + duration; with no duration the effect is let go at once, Stop(false), so an
    // endless one burns on while the clip plays)
    void TickClipParticles(Record r, double now)
    {
        if (r.Events.Count == 0 || Particles is not { } particles) return;
        float g = visuals?.AnimationSpeed ?? 1;
        double clip = g * r.WorkOffset + g * r.WorkSpeed * (now - r.WorkStart - r.WorkOffset);
        foreach (var e in r.Events)
        {
            if (e.Ended) continue;
            var ev = e.Event;
            if (!e.Started && clip >= ev.Start)
            {
                e.Started = true;
                // under the slot's bone (or the building): the offset and the effect turn with it (the quaternion of the
                // event's world matrix, S 006b05e0)
                e.Emitter = particles.Start(ev.Name, Slot(r, ev.Slot), new Transform3D(Basis.Identity, ClipEventOffset(ev.Offset)));
                if (ev.Duration is not > 0)
                {
                    particles.Stop(e.Emitter, immediate: false);
                    if (e.Emitter?.Setup?.Lasts is not null) e.Ended = true;      // runs out by itself
                }
            }
            if (e.Started && ev.Duration is > 0 && clip >= ev.Start + ev.Duration.Value)
            {
                e.Ended = true;
                particles.Stop(e.Emitter, immediate: true);
            }
        }
    }

    // the clip stops: its events go, and their emitters fade out [known]: Building::Update S 006abcf0 (and
    // PlayOneShotAnimation S 006aa6f0 before a restart) calls AnimatedVisual::RemoveAnimation S 006d8500, which deletes the
    // clip's event attachments; the ParticleEvent dtor S 006b0250 calls Particles::Stop(true) S 00696400 (emission stops,
    // the emitter fades out). Events already ended were stopped before, so the dtor's Stop changes nothing for them.
    void EndClipParticles(Record r)
    {
        var particles = Particles;
        foreach (var e in r.Events)
            if (e.Started && !e.Ended) particles?.Stop(e.Emitter, immediate: true);
        r.Events = new List<ClipParticle>();
    }

    // the node an event follows: its slot's bone when the skeleton has it, else the building
    Node3D Slot(Record r, string? slot)
    {
        if (string.IsNullOrEmpty(slot) || r.Parts.Skeleton is not { } sk || sk.FindBone(slot) < 0) return r.Node;
        r.Slots ??= new Dictionary<string, Node3D>(StringComparer.Ordinal);
        if (r.Slots.TryGetValue(slot, out var n) && GodotObject.IsInstanceValid(n)) return n;
        var a = new BoneAttachment3D { Name = $"Fx {slot}", BoneName = slot };
        sk.AddChild(a);
        r.Slots[slot] = a;
        return a;
    }

    /// <summary>
    /// A particle event's <c>offset</c> (three floats, S 006b09f0) in Godot's axes; zero without one.
    /// </summary>
    public static Vector3 ClipEventOffset(string? offset)
    {
        var parts = offset?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();
        float F(int i) => i < parts.Length && float.TryParse(parts[i], System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : 0;
        return new Vector3(F(0), F(1), -F(2));
    }

    // ── ground decal ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Heights changed (renderer.md §10.1, §13): a building over a changed rectangle stands on its cell's vertex at the new
    /// height and its ground decal is laid again on a worker, the old one shown until the new one is there.
    /// </summary>
    public void MapChanged(IReadOnlyList<MapChange> changes)
    {
        if (map is null) return;
        ExplorationChanged(changes);
        var g = map.Geometry;
        var boxes = changes.Where(c => c.Layer == Sadk.Engine.Simulation.MapLayer.Heights).Select(c => g.VertexBox(c.Rect)).ToList();
        if (boxes.Count == 0) return;
        // a building and a ruin alike: vftable slot 5, Building::RefreshGroundPlacement S 006ab420 and
        // Ruin::RefreshGroundPlacement S 006d4f90 (the cell's position again, the GROUND decal removed and laid again)
        foreach (var r in records.Values)
        {
            if (r.Gone) continue;
            var box = r.Node.Transform * r.Visual.Bounds;
            if (!boxes.Any(b => box.Position.X <= b.X1 && box.End.X >= b.X0 && box.Position.Z <= b.Z1 && box.End.Z >= b.Z0)) continue;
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
            if (r.Demolition < 0 && (r.DecalVisual ?? (r.Decal is not null && !r.Visual.Ruin ? r.Visual : null)) is { } v)
                LayDecal(r, v, keepOld: true, toWorld: r.Visual.Ruin ? null : lastBuilt);
            Relaid++;
        }
    }

    // ── hidden ───────────────────────────────────────────────────────────────────────────────────────────────────

    // the planes of the last frame's camera, facing out; null before the first frame
    Plane[]? frustum;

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
        if (renderer?.Layer<FogOfWar.FogOfWarLayer>() is { } fog && !fog.ShowsBlockOf(c.X, c.Y)) return true;
        if (frustum is null || map is null) return false;
        return !Sadk.Presentation.Rendering.MirrorRequests.InFrustum(frustum, BlockBox(r));
    }

    // the anchor block's box: its cells' vertices, merged with the building's own box at rest
    Aabb BlockBox(Record r)
    {
        var g = map!.Geometry;
        const int block = FogOfWar.FogOfWarGrid.BlockCells;
        int x0 = r.Node.Cell.X / block * block, y0 = r.Node.Cell.Y / block * block;
        int x1 = Math.Min(x0 + block, g.Map.Width - 1), y1 = Math.Min(y0 + block, g.Map.Height - 1);
        var box = r.Node.Transform * r.Visual.Bounds;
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
        if (renderer?.Layer<FogOfWar.FogOfWarLayer>()?.Grid is not { } grid) return;
        bool any = false;
        foreach (var c in changes)
        {
            if (c.Layer != Sadk.Engine.Simulation.MapLayer.Exploration) continue;
            any = true;
            foreach (var r in records.Values)
                if (c.Rect.Contains(r.Node.Cell.X, r.Node.Cell.Y)) r.FogVisible = grid.IsExplored(r.Node.Cell.X, r.Node.Cell.Y);
        }
        if (!any) return;
        foreach (var r in records.Values) ApplyFog(r);
    }

    // A building is drawn while its anchor's block is revealed (it is one of the block's objects: TerrainCell::AddObject
    // S 006b6400, hidden by TerrainCell::SetVisible S 006b4f80) and its fog flag is set; the flag is set when the building is
    // made (BuildingRenderer::AddBuilding S 006a2bf0 calls SetFogVisible(true) for a building that is not hidden), so a new
    // building on an unexplored cell of a revealed block is drawn, dark, until an exploration change over its anchor.
    void ApplyFog(Record r)
    {
        if (renderer?.Layer<FogOfWar.FogOfWarLayer>() is not { } fog) return;
        var c = r.Node.Cell;
        r.Node.Visible = fog.ShowsBlockOf(c.X, c.Y) && (r.FogVisible || !fog.Active);
    }

    /// <summary>
    /// How many buildings were laid again on changed ground since the map was shown.
    /// </summary>
    public int Relaid { get; private set; }

    /// <summary>
    /// Lays the decal of a type under the building on the drawn terrain surface, on a worker thread (renderer.md §13); the
    /// mesh joins the building's node in a later frame (<see cref="FinishDecals"/>). At the terrain detail's finest level a
    /// curved surface is split as the terrain splits it; at one triangle per fine triangle (the faithful and the lowest
    /// refined detail) the drawn terrain is flat between the samples and so is the decal. The decal's box is claimed as ground
    /// the refined terrain keeps at that level at every distance (<see cref="DecalMeshes.Claim"/>), under the house too. <paramref name="toWorld"/> is the
    /// matrix the mesh is placed by (null: the building's node's).
    /// </summary>
    void LayDecal(Record r, BuildingVisual v, bool keepOld = false, Transform3D? toWorld = null)
    {
        // laid again over changed ground: the old decal stays until the new one is there
        if (!keepOld) Free(ref r.Decal);
        r.DecalJob = null;
        r.DecalVisual = null;
        if (v.Ground is not { } ground || v.DecalMaterial is null || map is null || renderer is null)
        {
            if (map is not null) DecalMeshes.Release(map, r);
            return;
        }
        r.DecalVisual = v;
        r.DecalToWorld = toWorld ?? r.Node.Transform;
        // the refined terrain keeps the finest level under the plot at every distance (FinestGround)
        DecalMeshes.Claim(map, r, ground.Positions, r.DecalToWorld);
        CoverStreets(r);
        r.DecalJob = DecalMeshes.LayOnWorker(map, decalDetail, decalClip, ground.Positions, ground.Uvs, ground.Normals, r.DecalToWorld,
            t => Interlocked.Add(ref decalTicks, t));
        pendingDecals.Add(r);
    }

    // the decals laid since the last frame join their buildings (a building removed or laid again since drops its job)
    void FinishDecals()
    {
        for (int i = pendingDecals.Count - 1; i >= 0; i--)
        {
            var r = pendingDecals[i];
            if (r.DecalJob is not { } job || r.DecalVisual is not { } v || r.Demolition >= 0
                || !records.TryGetValue(r.Id, out var current) || current != r)
            {
                pendingDecals.RemoveAt(i);
                continue;
            }
            if (!job.IsCompleted) continue;
            pendingDecals.RemoveAt(i);
            r.DecalJob = null;
            if (job.IsFaulted) { Report($"{v.Descriptor.Name}: ground decal: {job.Exception?.InnerException?.Message}"); continue; }
            decals++;
            Free(ref r.Decal);
            if (DecalMeshes.Node(job.Result, v.DecalMaterial!, $"{v.Descriptor.Name}:decal") is not { } mi) continue;
            r.Node.AddChild(mi);
            r.Decal = mi;
        }
    }

    // ── military flag ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The flag (<c>CMilitaryFlagRenderer::DrawFlags</c> S 006d2820): drawn for a building whose own construction is done
    /// and which has one, at the <c>MILFLAG</c> bone, else turned 90° at <c>(centre.x + 0.33 · size.x, 0, centre.z − 0.55 ·
    /// size.z)</c> of the type's bounds in the original's axes; mesh and texture by the flag's state, the cloth in the
    /// owner's colour.
    /// </summary>
    void SetFlag(Record r, BuildingState s)
    {
        var flag = s.UnderConstruction || r.Demolition >= 0 ? null : s.Flag;
        if (flag is null || visuals is null)
        {
            if (r.FlagHolder is not null) r.FlagHolder.Visible = false;
            r.Node.FlagMesh = r.Node.FlagTexture = -1;
            return;
        }
        int meshIndex = BuildingRules.FlagMesh(flag), texIndex = BuildingRules.FlagTexture(flag);
        if (r.FlagHolder is null)
        {
            if (r.Visual.FlagBone is { } bone && r.Parts.Skeleton is { } sk)
            {
                var at = new BoneAttachment3D { Name = "MilitaryFlag", BoneName = bone };
                sk.AddChild(at);
                r.FlagHolder = at;
            }
            else
            {
                // S 006d2820 without the bone: RotationY(90°) and the offset from the type's bounds, in the original's
                // axes (Godot's z is its negation)
                var b = r.Visual.Parts[0].Bounds;
                var c = b.GetCenter();
                r.FlagHolder = new Node3D
                {
                    Name = "MilitaryFlag",
                    Transform = new Transform3D(new Basis(Vector3.Up, -Mathf.Pi / 2), new Vector3(c.X + 0.33f * b.Size.X, 0, c.Z + 0.55f * b.Size.Z)),
                };
                r.Node.AddChild(r.FlagHolder);
            }
            r.Flag = new MeshInstance3D { Name = "Flag", Layers = RenderLayers.Objects, CastShadow = cast };
            r.FlagHolder.AddChild(r.Flag);
        }
        r.FlagHolder.Visible = true;
        if (r.Node.FlagMesh != meshIndex || r.Node.FlagTexture != texIndex)
        {
            var mesh = visuals.FlagMesh(meshIndex, out float unit);
            r.Flag!.Mesh = mesh;
            r.Flag.MaterialOverride = mesh is null ? null : visuals.FlagMaterial(texIndex, unit);
            r.Node.FlagMesh = meshIndex;
            r.Node.FlagTexture = texIndex;
        }
        var colour = r.Spawn?.OwnerColour ?? Colors.White;
        r.Flag!.SetInstanceShaderParameter("flag_color", new Vector3(colour.R, colour.G, colour.B));
    }

    // ── helpers ──────────────────────────────────────────────────────────────────────────────────────────────────

    void Connect()
    {
        if (source is null || connection is not null) return;
        connection = source.Connect(this);
    }

    void Disconnect()
    {
        connection?.Dispose();
        connection = null;
    }

    static void Free(ref MeshInstance3D? mi)
    {
        if (mi is not null && GodotObject.IsInstanceValid(mi))
        {
            mi.GetParent()?.RemoveChild(mi);
            mi.QueueFree();
        }
        mi = null;
    }

    /// <summary>
    /// The clips' speed: <c>graphics.xml &lt;Animations globalSpeed&gt;</c> (<c>Scene::LoadSettingsFromXml</c> S 0067edd0);
    /// 1.0 without the element, the program image's value of <c>g_AnimTimeScale</c> S 00884a6c.
    /// </summary>
    public static float AnimationSpeed(XDocument? graphics, List<string>? problems = null)
    {
        var a = graphics?.Descendants("Animations").FirstOrDefault()?.Attribute("globalSpeed")?.Value;
        if (a is null) return 1f;
        if (float.TryParse(a.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) return v;
        problems?.Add($"graphics.xml: <Animations globalSpeed=\"{a}\"> is no number: 1.0");
        return 1f;
    }

    /// <summary>
    /// Seconds per logic tick, over which a progress moves between two ticks: <c>GameConfig.GameSpeed</c>
    /// (<c>cfg_setGameSpeed</c>; <c>constrProgressRate = 1 / gameSpeed</c>, rendering.md §3.9); without a game config in the
    /// registry, the record's own default (the program's, S 00555780).
    /// </summary>
    static double TickSeconds(Sadk.Engine.Registry.Registry registry) =>
        registry.TryGet(BaseKinds.Config, BaseKinds.GameConfigKey, out var e) && e.Definition is GameConfigDef c && c.GameSpeed > 0
            ? c.GameSpeed : new GameConfigDef().GameSpeed;

    void Report(string line)
    {
        if (reported.Add(line)) log.Add(line);
    }
}

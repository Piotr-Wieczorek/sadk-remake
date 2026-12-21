using System.Diagnostics;
using Core.Game.Rendering.Objects;
using Core.Game.Rendering.Particles;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// A character's render object (docs/remake/renderer.md §4.1): identity, what it is, its visual, its last two motion samples,
/// the clip it plays, its palette, the level and region it is batched in, its visibility, and its proxy node.
/// </summary>
[Sadk.Engine.ModApi]
public sealed class CharacterRecord
{
    public required long Id { get; init; }
    public required CharacterSpec Spec { get; init; }

    /// <summary>
    /// Null when its type cannot be drawn (reported); the record still follows its samples.
    /// </summary>
    public CharacterVisual? Visual { get; init; }

    /// <summary>
    /// The samples of the tick before <see cref="SampleTick"/> and of <see cref="SampleTick"/>.
    /// </summary>
    public CharacterPose Previous { get; internal set; }

    public CharacterPose Current { get; internal set; }
    public int SampleTick { get; internal set; }

    /// <summary>
    /// The clip's name (empty: the rest pose), its index in the skeleton's clip table (-1: the rest pose), whether it plays
    /// once, its speed, its start in ticks and on the presentation clock.
    /// </summary>
    public string Clip { get; internal set; } = "";

    public int ClipIndex { get; internal set; } = -1;
    public bool Once { get; internal set; }
    public float Speed { get; internal set; } = 1;
    public double ClipStartTick { get; internal set; }
    public double ClipStart { get; internal set; }

    /// <summary>
    /// The value its family's shader reads from <c>INSTANCE_CUSTOM.w</c> (<see cref="CharacterLayer.SetInstanceValue"/>).
    /// </summary>
    public float InstanceValue { get; internal set; }

    /// <summary>
    /// The time on the presentation clock its family's shader reads from <c>COLOR.g</c> and <c>.b</c>
    /// (<see cref="CharacterLayer.SetInstanceTime"/>; the ship's swell), null none.
    /// </summary>
    public double? InstanceTime { get; internal set; }

    public (int X, int Y)? Palette { get; internal set; }
    public int Level { get; internal set; }
    public (int X, int Y) Region { get; internal set; }

    /// <summary>
    /// The transform written for the last frame it was drawn.
    /// </summary>
    public Transform3D Transform { get; internal set; } = Transform3D.Identity;

    /// <summary>
    /// Its visibility as its notifier reports it (renderer.md §4.7); null while the switch is off (then always drawn) and for
    /// a record without a visual.
    /// </summary>
    public ObjectView? View { get; internal set; }

    /// <summary>
    /// Whether it holds a slot in its batch.
    /// </summary>
    public bool Drawn => DrawnIndex >= 0;

    /// <summary>
    /// The slot type its clip was chosen for (<c>CharacterAnimation +0x54</c>, <c>requestedType</c>; <see cref="CharacterLayer.PlayType"/>),
    /// -1 for a clip played by name.
    /// </summary>
    public int SlotType { get; internal set; } = -1;

    /// <summary>
    /// The logic cell the fog of war is tested at (<c>SettlerMovement +0x128</c>, read by <c>CharacterMovement::Update</c>
    /// S 006c57b0), null for a character the feed gives none (it is never hidden by the fog).
    /// </summary>
    public Sadk.Engine.Simulation.MapPos? Cell { get; internal set; }

    /// <summary>
    /// <c>CharacterMovement +0x04</c>: its logic cell is explored for the viewing player, or the fog of war is not shown
    /// (<c>CharacterMovement::Update</c> S 006c57b0); true without a <see cref="Cell"/>.
    /// </summary>
    public bool Explored { get; internal set; } = true;

    /// <summary>
    /// <c>CharacterSettler +0x29</c> (<c>bInsideBuilding</c>): it stands on the entrance cell of the building its render logic
    /// targets (<c>UpdateInsideBuildingFlag</c> S 006c7590, the soldier's <c>UpdateAttachedItem</c> S 006c7b50).
    /// </summary>
    public bool Inside { get; internal set; }

    /// <summary>
    /// <c>CCharacter +0xa0</c>, the copy of <c>CharacterSettler +0x2a</c> (aboard a ship, <c>UpdateShipRideFacing</c>
    /// S 006c7140) that <c>CCharacter::UpdateLogic</c> S 006909f0 takes every logic tick.
    /// </summary>
    public bool Aboard { get; internal set; }

    /// <summary>
    /// Whether <c>CCharacter::IsInFrustum</c> S 00690f80 lets it be drawn apart from the view test: explored, not aboard, and
    /// not inside its building unless it plays a work clip (types 4..6) that has time left.
    /// </summary>
    public bool LogicVisible { get; internal set; } = true;

    internal CharacterBatch? Batch;
    internal CharacterNode? Node;
    // CharacterMovement +0x134 cleared (a carrier in his boat: drawn at the logic height, not on the terrain), its step runs
    // (IsMoving S 006c4770), its speed effect flag +0x136 and emitter +0x138, the frame's position (+0x58)
    internal bool NoSnap, Moving, SpeedFlag;
    internal IEffectHandle? SpeedFx;
    internal Vector3 FramePosition;
    internal int DrawnIndex = -1;
    internal bool Still;
    internal Color Colour = new(-1, -1, -1, 1), Custom;
    // in the layer's list of records with a logic state (CharacterLayer.SetLogicState), and not yet forgotten
    internal bool InLogical, Live = true;
    // the world box of the look's bounds last made for a pose (CharacterLayer.BoxAt): the drawn point and the heading it was
    // made for, the box; a sample's previous pose is mostly the current one of the sample before
    internal Vector3 BoxAt;
    internal float BoxHeading;
    internal Aabb Box;
    internal bool HasBox;
    // half the height of its look's first mesh (CharacterLayer.BelowWaterLevel), NaN until first asked
    internal float HalfHeight = float.NaN;
}

/// <summary>
/// The character layer's work since the counters were last taken (<see cref="CharacterLayer.TakeCounters"/>).
/// </summary>
public readonly record struct CharacterCounters(double InterpolationMs, double NodesMs, double UploadMs, double BookkeepingMs,
    int Uploads, int Changes, int LevelChanges);

/// <summary>
/// core.game's character layer (docs/remake/renderer.md §9, §4): settlers, soldiers, oxen, animals and ships, GPU-skinned in
/// batches per (look, level of detail, region) with dense slots. It draws what it is fed and nothing else; the simulation's
/// adapter (or a test driver such as the gallery) feeds it:
/// <code><![CDATA[
/// var characters = renderer.Layer<CharacterLayer>()!;
/// characters.Clock = () => new CharacterClock(sim.Clock.Tick, sim.Clock.Alpha(faithful), sim.Clock.TickInterval);
/// characters.Add(id, new CharacterSpec(CharacterFamily.Settler, "Bavarian_Woodcutter", owner: 0), tick, pose);
/// characters.Sample(id, tick, pose);                         // each tick it moved: prev ← current, current ← pose
/// characters.Play(id, new ClipRequest("Walk", tick, Once: false));
/// characters.Remove(id);
/// ]]></code>
/// Per frame it interpolates the characters in view between their last two samples by the clock's <c>Alpha</c> (the
/// picture one tick behind, never extrapolated, §17), snaps them to the ground, picks each one's level of detail by its eye
/// distance (the original's bands, §3.14 of animation-models.md; the refined setting draws Godot's levels in their place),
/// and uploads the changed batches. The pose itself is computed on the GPU from the clock (<c>sadk/skin.gdshaderinc</c>).
/// Every character has a Godot visibility notifier (a node-free one of the rendering server, its box moved once per tick):
/// out of view of every camera its slot leaves its batch and its per-frame work stops (§4.7).
/// </summary>
public sealed class CharacterLayer : IMapLayer, ICharacterTarget, ICharacterPlaces
{
    /// <summary>
    /// The global with the player colour table (a texture one texel high, one per colour index of the palette, renderer.md
    /// §7.3), declared by core.game.
    /// </summary>
    public const string PlayerColoursGlobal = "sadk_player_colors";

    readonly Dictionary<long, CharacterRecord> records = new();
    readonly Dictionary<(CharacterLook Look, int Level, (int, int) Region), CharacterBatch> batches = new();
    readonly List<CharacterRecord> drawn = new();
    // the characters' visibility notifiers (renderer.md §4.7)
    NotifierSet<CharacterRecord>? notifiers;
    // the records the feed gives a logic state (SetLogicState): their IsInFrustum part is tested every frame
    readonly HashSet<CharacterRecord> logical = new();
    // the records with the speed effect flag set or its emitter running (SetSpeedEffect)
    readonly HashSet<CharacterRecord> speedy = new();
    readonly HashSet<string> reported = new(StringComparer.Ordinal);
    // the events of the clips playing (EventBase::Tick S 006b00f0) and the footsteps (UpdateFootstepSound S 006904f0)
    readonly CharacterClipEvents clipEvents = new();
    readonly CharacterSounds sounds = new();
    // the services the characters' effects and fog come from (renderer.md §2.2), resolved when a map is shown
    IParticles? particles;
    FogOfWar.IFogOfWar? fog;
    // the shown renderer's clock (WorldRenderer.Clock): the clips' presentation time
    PresentationClock presentation = new();
    bool ownSounds;
    readonly List<string> log = new();
    MapRenderer? renderer;
    MapData? map;
    CharacterLibrary? library;
    ImageTexture? playerColours;
    int regionBlocks = 1;
    bool useVisibility, refined;
    // the terrain surface the samples were put on (the terrain layer sets it from the terrain detail)
    Terrain.SurfaceMode heightMode;
    // this frame's counters, for the statistics
    long interpolation, nodes, upload, bookkeeping;
    int uploads, changes, levelChanges;

    public string Name => "core.game.characters";

    /// <summary>
    /// The proxy nodes' root (<c>Characters</c>, a child of the renderer while a map is shown).
    /// </summary>
    public Node3D? Root { get; private set; }

    /// <summary>
    /// The simulation's clock, read once per frame and when a clip starts; null: the picture shows each character's
    /// latest sample.
    /// </summary>
    public Func<CharacterClock>? Clock { get; set; }

    /// <summary>
    /// The ground height at a Godot (x, z), which characters that follow the ground stand on; the shown map's terrain by
    /// default.
    /// </summary>
    public Func<float, float, float>? Ground { get; set; }

    /// <summary>
    /// A level every character draws (the original's console variable <c>Character/ForceLOD</c>); -1: by distance.
    /// </summary>
    public int ForcedLevel { get; set; } = -1;

    /// <summary>
    /// The characters' resources (shared by the render context).
    /// </summary>
    public CharacterLibrary? Library => library;

    public int Count => records.Count;
    public int DrawnCount => drawn.Count;

    /// <summary>
    /// The characters' sounds (footsteps, the clips' <c>&lt;Sound&gt;</c> events); the shown map's mod set through the run's audio
    /// unless set before.
    /// </summary>
    public Audio.WorldSounds? Sounds { get; set; }

    /// <summary>
    /// The footsteps played since the map was shown.
    /// </summary>
    public int Footsteps => sounds.Footsteps;

    /// <summary>
    /// Whether a figure's logic step runs (<c>CharacterMovement::IsMoving</c> S 006c4770: the settler's step progress &gt;= 0):
    /// a figure the feed marks steps with its footstep sound while it walks (<c>CCharacter::UpdateFootstepSound</c> S 006904f0);
    /// one never marked (an animal, a ship) makes none.
    /// </summary>
    public void SetMoving(long id, bool moving)
    {
        if (!records.TryGetValue(id, out var r)) return;
        calls?.Add($"moving {id} {moving}");
        r.Moving = moving;
        sounds.SetMoving(id, moving);
    }

    /// <summary>
    /// The movement's terrain flag (<c>CharacterMovement +0x134</c>, <see cref="CharacterEvasion.SetSnapToTerrain"/>): off, the
    /// samples keep their own height instead of the terrain's (<c>CharacterMovement::Update</c> S 006c57b0).
    /// </summary>
    public void SetSnapToTerrain(long id, bool snap)
    {
        if (!records.TryGetValue(id, out var r)) return;
        calls?.Add($"terrain {id} {snap}");
        r.NoSnap = !snap;
    }

    /// <summary>
    /// The speed effect flag (<c>CharacterMovement +0x136</c>), which <c>CharacterMovement::UpdateLogic</c> S 006c4f40 sets each
    /// tick a figure steps on an explored cell: its sacrifice-scaled speed is above the base speed. The frames show the
    /// <c>SettlerSpeed</c> effect for it (<see cref="UpdateSpeedEffect"/>).
    /// </summary>
    public void SetSpeedEffect(long id, bool on)
    {
        if (records.TryGetValue(id, out var r)) SetSpeedEffect(r, on);
    }

    /// <inheritdoc cref="SetSpeedEffect(long, bool)"/>
    internal void SetSpeedEffect(CharacterRecord r, bool on)
    {
        calls?.Add($"speed {r.Id} {on}");
        if (r.SpeedFlag == on) return;
        r.SpeedFlag = on;
        if (on) speedy.Add(r);
    }

    /// <summary>
    /// <c>CharacterMovement::IsBelowWaterLevel</c> S 006c4820: the drawn height (the terrain's plus the height offset, as the
    /// frames put it), plus the height offset again, plus half the figure's height (the model's box, <c>CCharacter::Init</c>
    /// S 00690760 → the movement's constructor S 006c5540, <c>+0x24</c>) is at or below the sea level. The original reads the
    /// position of the last frame; here the latest sample's [deviation: presentation only, at most a tick apart]. False for
    /// no such character or no map.
    /// </summary>
    public bool BelowWaterLevel(long id) => records.TryGetValue(id, out var r) && BelowWaterLevel(r);

    /// <inheritdoc cref="BelowWaterLevel(long)"/>
    internal bool BelowWaterLevel(CharacterRecord r)
    {
        if (held && map is null) return heldBelowWater?.Invoke(r.Current) ?? false;
        if (map is null || r.Visual is not { } v) return false;
        float half = r.HalfHeight;
        if (float.IsNaN(half))
        {
            if (!figureHeights.TryGetValue(v.Look, out float height))
                figureHeights[v.Look] = height = v.Look.Meshes.Length > 0 ? v.Look.Meshes[0].GetAabb().Size.Y : 0f;
            r.HalfHeight = half = height * 0.5f;
        }
        var p = r.Current;
        return half + p.Height + p.Drawn.Y <= map.Geometry.WaterY;
    }

    /// <summary>
    /// The time of the renderer's presentation clock (<see cref="PresentationClock.Game"/>), the effects' clock.
    /// </summary>
    public double PresentationTime => presentation.Game;

    /// <summary>
    /// A character came into view or left it (its slot joined or left its batch; also when it is added or removed): the
    /// original's <c>CCharacter::SetVisible</c> S 006919b0, which <see cref="CharacterEvasion"/> follows.
    /// </summary>
    public event Action<long, bool>? DrawnChanged;

    /// <summary>
    /// The frames drawn since the map was shown (<see cref="Frame"/> calls with a map). The original's character manager
    /// treats everything before its first frame as a full update (<c>CCharacterMgr +0x167</c>, set by its constructor
    /// S 00694999, cleared at the end of <c>CCharacterMgr::Update</c> S 00692c4c).
    /// </summary>
    public long Frames { get; private set; }
    public int BatchCount => batches.Count;
    public IEnumerable<CharacterRecord> Records => records.Values;

    public void ProvideServices(RenderServices services) => services.Provide<ICharacterPlaces>(this);

    public void Show(MapRenderer r, MapData m)
    {
        renderer = r;
        map = m;
        Frames = 0;
        library = CharacterLibrary.Of(r.Context);
        if (Sounds is null)
        {
            Sounds = Audio.WorldSounds.Of(r.Context);
            ownSounds = true;
        }
        Ground ??= m.Geometry.HeightAt;
        presentation = r.Clock;
        particles = r.Services.Get<IParticles>();
        fog = r.Services.Get<FogOfWar.IFogOfWar>();
        if (fog is not null)
        {
            fogActive = fog.Active;
            fog.Changed += FogChanged;
        }
        regionBlocks = Math.Max(1, r.Settings.RegionBlocks);
        useVisibility = r.Settings.ObjectVisibility;
        refined = r.Settings.CharacterLod == CharacterLodMode.Refined;
        heightMode = m.Geometry.HeightMode;
        Root = new Node3D { Name = "Characters" };
        r.AddChild(Root);
        notifiers = new NotifierSet<CharacterRecord>(RenderLayers.Characters, r.Environment.Sun,
            c => (WorldBox(c), c.Current.Position.Y), Apply);
        RenderGlobals.Set("sadk_anim_own_phase", r.Settings.CharacterOwnPhase);
        // one texel per colour index of the palette (at least one, so the texture exists)
        int count = library.PlayerColours.Length;
        var colours = Image.CreateEmpty(Math.Max(1, count), 1, false, Image.Format.Rgbaf);
        colours.Fill(Colors.White);
        for (int i = 0; i < count; i++)
        {
            var c = library.PlayerColours[i];
            colours.SetPixel(i, 0, new Color(c[0], c[1], c[2]));
        }
        playerColours = ImageTexture.CreateFromImage(colours);
        RenderGlobals.Set(PlayerColoursGlobal, playerColours);
    }

    public void Clear()
    {
        if (fog is not null) fog.Changed -= FogChanged;
        foreach (var r in records.Values.ToList()) Forget(r);
        records.Clear();
        clipEvents.Clear();
        sounds.Clear();
        particles = null;
        fog = null;
        logical.Clear();
        speedy.Clear();
        if (ownSounds)
        {
            Sounds = null;
            ownSounds = false;
        }
        foreach (var b in batches.Values) b.Free();
        batches.Clear();
        drawn.Clear();
        notifiers?.Clear();
        notifiers = null;
        if (Root is not null)
        {
            Root.GetParent()?.RemoveChild(Root);
            Root.Free();
            Root = null;
        }
        Ground = null;
        map = null;
    }

    public void ApplySettings()
    {
        if (renderer is null || map is null) return;
        RenderGlobals.Set("sadk_anim_own_phase", renderer.Settings.CharacterOwnPhase);
        bool wantRefined = renderer.Settings.CharacterLod == CharacterLodMode.Refined;
        if (map.Geometry.HeightMode != heightMode)
        {
            // another terrain surface: the samples go onto it
            heightMode = map.Geometry.HeightMode;
            foreach (var r in records.Values)
            {
                if (r.NoSnap) continue;
                r.Previous = OnGround(r.Spec, r.Previous);
                r.Current = OnGround(r.Spec, r.Current);
            }
            Rebuild();
        }
        if (Math.Max(1, renderer.Settings.RegionBlocks) == regionBlocks && renderer.Settings.ObjectVisibility == useVisibility && wantRefined == refined) return;
        regionBlocks = Math.Max(1, renderer.Settings.RegionBlocks);
        useVisibility = renderer.Settings.ObjectVisibility;
        refined = wantRefined;
        Rebuild();
    }

    // every character leaves its batch and notifier and is placed again (a setting that shapes batches changed)
    void Rebuild()
    {
        foreach (var r in records.Values)
        {
            if (r.Drawn) Unslot(r);
            r.Batch = null;
            notifiers?.Untrack(r);
            r.View = null;
        }
        foreach (var b in batches.Values) b.Free();
        batches.Clear();
        foreach (var r in records.Values) Place(r);
    }

    /// <summary>
    /// The visuals of every character a match of <paramref name="tribes"/> can show, built now (renderer.md §10.5, as
    /// <see cref="Buildings.BuildingLayer.Prepare"/> builds the buildings'): the settlers' colours, each tribe's settlers (its
    /// goods and jobs that are settlers, the pack ox among them, and every other good with a settler type that the character
    /// settings draw for the tribe: carriers, builders, workers; named as <see cref="SettlerFeed.SpecOf"/> names them) and its
    /// ship, and every animal type of the registry: skeletons with their baked clips, meshes and materials. Without it a type is built the first
    /// time one appears, reading its files and baking its clips in the middle of a frame (half a second for one settler type
    /// on a slow machine). The original reads its character definitions under "Loading characters"
    /// (<c>CCharacterMgr::LoadCharacterDefs</c> S 00694c00); preparing the visuals there is the remake's. Yields each type's
    /// name as it is prepared, so the load can draw its progress between them; nothing without a shown map.
    /// </summary>
    public IEnumerable<string> Prepare(IEnumerable<RegistryEntry> tribes, Sadk.Engine.Registry.Registry? registry)
    {
        if (map is null || library is null) yield break;
        // the settlers' colours with their ramp tables, which the first settler's palette would otherwise read mid-frame
        _ = library.Colours;
        yield return "settler colours";
        var done = new HashSet<(string, string)>();
        foreach (var t in tribes)
        {
            if (t.Definition is not TribeDef tribe) continue;
            foreach (var r in tribe.Goods.Concat(tribe.Jobs))
            {
                if (r.Entry?.Definition is not GoodDef { SettlerType: not SettlerType.None } good) continue;
                var spec = SettlerFeed.SpecOf(good, t, 0);
                if (!done.Add((spec.Family, spec.Type))) continue;
                library.Get(spec.Family, spec.Type);
                yield return $"{spec.Family} {spec.Type}";
            }
            // every other settler the tribe draws (the carriers, builders and every building's worker are in neither list):
            // each good with a settler type that settler_config.xml has a character for under the tribe's name
            if (registry is not null && registry.TryGetKind(BaseKinds.Good, out _))
                foreach (var e in registry.Entries(BaseKinds.Good))
                {
                    if (e.Definition is not GoodDef { SettlerType: not SettlerType.None } good) continue;
                    var spec = SettlerFeed.SpecOf(good, t, 0);
                    if (spec.Family == CharacterFamily.Settler && library.Settings.Settler(spec.Type) is null) continue;
                    if (!done.Add((spec.Family, spec.Type))) continue;
                    library.Get(spec.Family, spec.Type);
                    yield return $"{spec.Family} {spec.Type}";
                }
            if (done.Add((CharacterFamily.Ship, tribe.Name)))
            {
                library.Get(CharacterFamily.Ship, tribe.Name);
                yield return $"{CharacterFamily.Ship} {tribe.Name}";
            }
        }
        if (registry is null || !registry.TryGetKind(BaseKinds.Animal, out _)) yield break;
        foreach (var e in registry.Entries(BaseKinds.Animal))
            if (e.Definition is AnimalDef animal && done.Add((CharacterFamily.Animal, animal.GfxName)))
            {
                library.Get(CharacterFamily.Animal, animal.GfxName);
                yield return $"{CharacterFamily.Animal} {animal.GfxName}";
            }
    }

    // ── the interface the simulation feeds ──────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Adds a character at a pose (its first sample: previous = current, no glide from anywhere, sim-boundary.md §6.2).
    /// False when no map is shown or the id is taken; a type that cannot be drawn gets a record without a visual (reported
    /// once). A settler gets a palette from its colour map; a new character is drawn until its notifier has answered.
    /// </summary>
    readonly uint[] newPalette = new uint[256];

    public bool Add(long id, CharacterSpec spec, int tick, CharacterPose pose)
    {
        if (!held && (map is null || library is null) || records.ContainsKey(id)) return false;
        calls?.Add($"add {id} {spec} {tick} {Exact(pose)}");
        var visual = library?.Get(spec.Family, spec.Type);
        pose = OnGround(spec, pose);
        var r = new CharacterRecord { Id = id, Spec = spec, Visual = visual, Previous = pose, Current = pose, SampleTick = tick };
        // the atlas copies the colours: one array serves every settler added
        if (visual?.SlotMap is { } slotMap && visual.Look.Palettes && library!.NewPalette(slotMap, newPalette))
        {
            r.Palette = library.Atlas.Add(newPalette);
            if (r.Palette is null) Report("the palette atlas is full: further settlers share no palette");
        }
        r.Colour = CharacterInstance.Colour(spec.Owner, r.Palette, 1);
        r.Custom = CharacterInstance.Custom(-1, false, 0);
        records[id] = r;
        // a held layer (Hold) makes no proxy node
        if (Root is { } root)
        {
            r.Node = new CharacterNode
            {
                Name = $"Character {id}", Entity = id, Family = spec.Family, Type = spec.Type, Player = spec.Owner,
                Kind = visual?.Look.Kind ?? "", Look = visual?.Look.Key ?? "", SampleTick = tick,
                Palette = r.Palette is { } p ? new Vector2I(p.X, p.Y) : new Vector2I(-1, -1),
            };
            root.AddChild(r.Node);
        }
        Place(r);
        return true;
    }

    /// <summary>
    /// The layer holds the characters it is fed without a shown map: records without visuals or proxy nodes, nothing drawn and
    /// no Godot object made, for runs without Godot (the record consumers' tests and measurements). With
    /// <paramref name="calls"/> it writes each call of the feeds' interface that finds its character into that list, in order,
    /// each with its arguments and every float as its bits: <see cref="Add"/>, <see cref="Remove"/>, the samples, the walking,
    /// terrain and speed effect flags, the logic state, the clips and the instance values. Without a map there is no water
    /// level: <paramref name="belowWater"/> answers the swim test (<see cref="BelowWaterLevel(long)"/>) by a figure's current
    /// pose, none for false.
    /// </summary>
    public void Hold(List<string>? calls = null, Func<CharacterPose, bool>? belowWater = null)
    {
        held = true;
        this.calls = calls;
        heldBelowWater = belowWater;
    }

    // the layer holds characters without a shown map, the list its calls are written to (null: none written) and the swim
    // test it answers (Hold)
    bool held;
    List<string>? calls;
    Func<CharacterPose, bool>? heldBelowWater;

    // a pose with every float as its bits (the calls Hold writes)
    static string Exact(CharacterPose p) =>
        $"{Bits(p.Position.X)},{Bits(p.Position.Y)},{Bits(p.Position.Z)} {Bits(p.Heading)} {Bits(p.Lateral)} {Bits(p.Height)}";

    static string Bits(float f) => BitConverter.SingleToInt32Bits(f).ToString("x8");

    /// <summary>
    /// Removes a character; false when there is none with this id.
    /// </summary>
    public bool Remove(long id)
    {
        if (!records.Remove(id, out var r)) return false;
        calls?.Add($"remove {id}");
        r.SpeedFlag = false;
        StopSpeedEffect(r);
        Forget(r);
        return true;
    }

    /// <summary>
    /// A character's motion sample of a tick: the previous sample becomes the one before (a character without a sample in
    /// the ticks between stood still at its last one), the new one the current. A moving character changes region when its
    /// sample crosses a region border (renderer.md §4.3), and its notifier box moves to cover the step.
    /// </summary>
    public bool Sample(long id, int tick, CharacterPose pose) => Sample(id, tick, pose, false);

    /// <summary>
    /// <see cref="Sample(long, int, CharacterPose)"/>; with <paramref name="snap"/> the heading holds at once: the previous
    /// sample takes the new heading, the position still moves over the tick (a figure turned without turning: the movement's
    /// <c>+0x108</c> sets both yaws of the interpolated pair, <c>UpdateFacing</c> S 006c48c0); with
    /// <paramref name="snapPosition"/> the position holds at once (<c>CharacterMovement::ResetPositionInterpolation</c>
    /// S 006c4870: <c>posPrev = posTarget</c>). <paramref name="previous"/>: the pose of the tick before, when it was never
    /// sampled (a frame's earlier ticks caught up at once, <see cref="CharacterEvasion.CatchUp"/>), as the pair's start.
    /// </summary>
    public bool Sample(long id, int tick, CharacterPose pose, bool snap, bool snapPosition = false, CharacterPose? previous = null)
    {
        if (!records.TryGetValue(id, out var r)) return false;
        calls?.Add($"sample {id} {tick} {Exact(pose)} {snap} {snapPosition} {(previous is { } was ? Exact(was) : "-")}");
        if (previous is { } before) r.Previous = r.NoSnap ? before : OnGround(r.Spec, before);
        else if (tick != r.SampleTick) r.Previous = r.Current;
        r.Current = r.NoSnap ? pose : OnGround(r.Spec, pose);
        if (snap) r.Previous = r.Previous with { Heading = r.Current.Heading };
        if (snapPosition) r.Previous = r.Previous with { Position = r.Current.Position };
        r.SampleTick = tick;
        r.Still = false;
        if (r.Node is { } n) n.SampleTick = tick;
        if (r.Visual is null) return true;
        if (RegionOf(pose.Position) != r.Region)
        {
            bool wasDrawn = r.Drawn;
            if (wasDrawn) r.Batch!.Remove(r.Id);
            LeaveBatch(r);
            r.Region = RegionOf(pose.Position);
            JoinBatch(r);
            if (wasDrawn) r.Batch!.Add(r.Id, r.Transform, r.Colour, r.Custom);
        }
        var box = WorldBox(r);
        r.Batch?.Grow(box);
        notifiers?.Refit(r, box, r.Current.Position.Y);
        return true;
    }

    /// <summary>
    /// Starts a clip (animation-models.md §3.9: a change of clip is a cut, no cross-fade). Its start in ticks is turned into
    /// presentation time against the clock, so a clip that started a tick ago shows a tick of it now. A name the
    /// character's set lacks plays the rest pose (reported once). False when there is no such character.
    /// </summary>
    public bool Play(long id, ClipRequest clip)
    {
        if (!records.TryGetValue(id, out var r)) return false;
        calls?.Add($"clip {id} {clip.Clip} {clip.StartTick} {clip.Once} {Bits(clip.Speed)}");
        r.SlotType = -1;
        r.Clip = clip.Clip;
        r.Once = clip.Once;
        r.Speed = clip.Speed;
        r.ClipStartTick = clip.StartTick;
        int index = r.Visual?.ClipOf(clip.Clip) ?? -1;
        if (index < 0 && r.Visual is { } v) Report($"{v.Family} {v.Type}: no animation \"{clip.Clip}\" (the rest pose instead)");
        r.ClipIndex = index;
        double now = presentation.Game;
        r.ClipStart = Clock?.Invoke() is { } c ? now - (c.PictureTick - clip.StartTick) * c.TickInterval : now;
        r.Colour = CharacterInstance.Colour(r.Spec.Owner, r.Palette, clip.Speed, r.InstanceTime);
        r.Custom = CharacterInstance.Custom(index, clip.Once, r.ClipStart, r.InstanceValue);
        r.Batch?.SetData(id, r.Colour, r.Custom);
        clipEvents.Begin(this, Sounds, particles, r, r.Visual?.Animations.Find(clip.Clip));
        if (r.Node is { } n)
        {
            n.Clip = clip.Clip;
            n.Once = clip.Once;
            n.ClipStartTick = clip.StartTick;
        }
        return true;
    }

    /// <summary>
    /// Starts the clip of a slot type (animation-models.md §3.9): resolved through the character's animation set with the
    /// workplace's building name, the settler's profession (<see cref="CharacterSpec.Profession"/>) and the held good;
    /// <paramref name="once"/> null takes the type's default loop mode (<c>type &gt; 3</c> plays once). False when there is
    /// no such character or the set has no animation for the type.
    /// </summary>
    public bool PlayType(long id, int type, double startTick, bool? once = null, string? item = null, string? building = null, float speed = 1)
    {
        if (!records.TryGetValue(id, out var r)) return false;
        calls?.Add($"type {id} {type} {startTick} {once} {item} {building} {Bits(speed)}");
        if (r.Visual is not { } v) return false;
        if (AnimationChoice.Resolve(v.Animations, v.Slots, type, building, r.Spec.Profession, item, r.Spec.TribeId) is not { } a) return false;
        if (!Play(id, new ClipRequest(a.Name, startTick, once ?? AnimationChoice.PlaysOnce(type), speed))) return false;
        r.SlotType = type;
        r.Still = false;
        return true;
    }

    /// <summary>
    /// A settler figure's logic state of the tick, which the frames' visibility test reads (<c>CCharacter::IsInFrustum</c>
    /// S 00690f80 as <c>CCharacterMgr::Update</c> S 00692a30 calls it every frame after <c>CCharacter::Update</c>): its logic
    /// cell (<c>SettlerMovement +0x128</c>, the fog-of-war test of <c>CharacterMovement::Update</c> S 006c57b0), whether it is
    /// inside its building (<c>CharacterSettler +0x29</c>) and whether it is aboard a ship (<c>CCharacter +0xa0</c>). False
    /// when there is no such character.
    /// </summary>
    public bool SetLogicState(long id, Sadk.Engine.Simulation.MapPos cell, bool inside, bool aboard)
    {
        if (!records.TryGetValue(id, out var r)) return false;
        SetLogicState(r, cell, inside, aboard);
        return true;
    }

    /// <inheritdoc cref="SetLogicState(long, Sadk.Engine.Simulation.MapPos, bool, bool)"/>
    internal void SetLogicState(CharacterRecord r, Sadk.Engine.Simulation.MapPos cell, bool inside, bool aboard)
    {
        calls?.Add($"logic {r.Id} {cell} {inside} {aboard}");
        r.Cell = cell;
        r.Inside = inside;
        r.Aboard = aboard;
        // the set is asked once per record, not every tick (a flag on the record)
        if (r.InLogical) return;
        r.InLogical = true;
        logical.Add(r);
        r.Explored = ExploredAt(cell);
    }

    /// <summary>
    /// Sets the value the character's family shader reads from <c>INSTANCE_CUSTOM.w</c> (<see cref="CharacterInstance"/>; the
    /// ship's swell). It stays through later clips. False when there is no such character.
    /// </summary>
    public bool SetInstanceValue(long id, float value)
    {
        if (!records.TryGetValue(id, out var r)) return false;
        calls?.Add($"value {id} {Bits(value)}");
        if (r.InstanceValue == value) return true;
        r.InstanceValue = value;
        r.Custom = r.Custom with { A = value };
        r.Batch?.SetData(id, r.Colour, r.Custom);
        return true;
    }

    /// <summary>
    /// Sets the time on the presentation clock the character's family shader reads from <c>COLOR.g</c> and <c>.b</c>
    /// (<see cref="CharacterInstance"/>; the start of the ship's swell): the presentation time of tick <paramref name="tick"/>,
    /// placed on the clock as a clip's start is (<see cref="Play"/>), plus <paramref name="offset"/> seconds; without a tick,
    /// <paramref name="offset"/> alone. A character with a palette has no room for it (false), as has an unknown one.
    /// </summary>
    public bool SetInstanceTime(long id, double? tick, double offset)
    {
        if (!records.TryGetValue(id, out var r)) return false;
        calls?.Add($"time {id} {tick} {offset}");
        if (r.Palette is not null) return false;
        double time = offset;
        if (tick is { } t)
        {
            double now = presentation.Game;
            time += Clock?.Invoke() is { } c ? now - (c.PictureTick - t) * c.TickInterval : now;
        }
        r.InstanceTime = time;
        r.Colour = CharacterInstance.Colour(r.Spec.Owner, r.Palette, r.Speed, time);
        r.Batch?.SetData(id, r.Colour, r.Custom);
        return true;
    }

    public CharacterRecord? Get(long id) => records.GetValueOrDefault(id);

    public int? LinkBone(long id) => Get(id)?.Visual?.Link is { } link ? BoneIndex(id, link) : null;

    public bool IsDrawn(long id) => Get(id) is { Drawn: true };

    public bool IsExplored(long id) => Get(id) is not { } r || r.Explored;

    public Vector3? Position(long id) => Get(id)?.Current.Position;

    /// <summary>
    /// Whether a character's clip has time left now (<c>CharacterAnimation::GetCurrentAnimRemainingTime</c> S 006c6370 above 0):
    /// a clip played once until its length on the clip's own axis; a looping clip has none (its remaining time is negative,
    /// <c>GetAnimRemainingTime</c> S 0076ad40), nor has the rest pose or a character that does not exist.
    /// </summary>
    public bool ClipHasTimeLeft(long id) => records.TryGetValue(id, out var r) && ClipHasTimeLeft(r);

    bool ClipHasTimeLeft(CharacterRecord r)
    {
        if (r.Visual is not { } v || !r.Once || r.ClipIndex < 0) return false;
        var clips = v.Look.Skeleton.Baked.Clips;
        if (r.ClipIndex >= clips.Count) return false;
        double now = presentation.Game % CharacterInstance.ClockWrap;
        double time = CharacterInstance.ClipTime(now, r.ClipStart, true, false, library?.GlobalSpeed ?? 1, r.Speed);
        return time < clips[r.ClipIndex].Length;
    }

    /// <summary>
    /// The index of a bone of a character's skeleton by name (the first of that name, <c>CAnimatedObject::GetBoneIndex</c>
    /// S 0076a9f0), or -1 (no such character, no visual, no such bone).
    /// </summary>
    public int BoneIndex(long id, string bone) =>
        records.TryGetValue(id, out var r) && r.Visual is { } v ? v.Look.Skeleton.Baked.Skeleton.FindBone(bone) : -1;

    /// <summary>
    /// Where an attachment on a character's bone is drawn this frame (renderer.md §9, <see cref="CharacterAttachment"/>): the
    /// bone's pose at the character's clip time on the presentation clock, on the transform the character was drawn with
    /// (call it after the layer's <see cref="Frame"/>); <paramref name="bone"/> -1 is the character's own transform. False
    /// when the character is not drawn (out of view, or without a visual), so its attachment is not drawn either.
    /// </summary>
    public bool TryAttachment(long id, int bone, out Transform3D world)
    {
        world = Transform3D.Identity;
        if (!records.TryGetValue(id, out var r) || r.Visual is not { } v || !r.Drawn) return false;
        var look = v.Look;
        if (bone < 0)
        {
            world = CharacterAttachment.World(r.Transform, look.Scale, Transform3D.Identity);
            return true;
        }
        var baked = look.Skeleton.Baked;
        if (bone >= baked.BoneCount) return false;
        double now = presentation.Game % CharacterInstance.ClockWrap;
        float time = (float)CharacterInstance.ClipTime(now, r.ClipStart, r.Once, renderer?.Settings.CharacterOwnPhase ?? false,
            library?.GlobalSpeed ?? 1, r.Speed);
        var pose = CharacterAttachment.BonePose(baked, r.ClipIndex, r.Once, time, bone);
        world = CharacterAttachment.World(r.Transform, look.Scale, CharacterAttachment.ToTransform(pose));
        return true;
    }

    /// <summary>
    /// The top of a character this frame, where the original anchors a soldier's overlay (<c>OverlaySettler::UpdatePositionFromSettler</c>
    /// S 0064ba40): its position plus the height of its world box, <c>(0, size.y, 0)</c>. The original's world box is its model's
    /// box around the bone positions of the pose it shows (<c>KModel::ComputeBoneMatrix</c> S 0072bf20 grows it bone by bone
    /// from the translation of the bone's model-space matrix at <c>+0x18</c>, before the skin matrix at <c>+0x1c</c> is made
    /// from it; bone 0 starts the box), read through <c>KModel::GetBounds</c> S 0072c1a0 into
    /// the shared posed instance (<c>CAnimatedObject::SetWorldTransform</c> S 0076a890) and carried through the character's
    /// world matrix (<c>CharacterAnimation::UpdateWorldBounds</c> S 006c6340); here the same
    /// bones are posed on the CPU at the character's clip time, as <see cref="TryAttachment"/> poses one; a character out of
    /// view stands at its latest sample. False when there is no such character or it has no visual (the original's "no
    /// character", which hides the overlay).
    /// </summary>
    public bool TryTop(long id, out Vector3 top)
    {
        top = Vector3.Zero;
        if (!records.TryGetValue(id, out var r) || r.Visual is not { } v) return false;
        var transform = r.Drawn ? r.Transform : TransformOf(r, r.Current);
        var box = PosedBox(r, v, transform);
        top = transform.Origin + new Vector3(0, box.Size.Y, 0);
        return true;
    }

    // the world box around the bone positions of the pose a character shows now (KModel::ComputeBoneMatrix S 0072bf20,
    // KModel::GetBounds S 0072c1a0, CharacterAnimation::UpdateWorldBounds S 006c6340), on a transform
    Aabb PosedBox(CharacterRecord r, CharacterVisual v, Transform3D transform)
    {
        var baked = v.Look.Skeleton.Baked;
        double now = presentation.Game % CharacterInstance.ClockWrap;
        float time = (float)CharacterInstance.ClipTime(now, r.ClipStart, r.Once, renderer?.Settings.CharacterOwnPhase ?? false,
            library?.GlobalSpeed ?? 1, r.Speed);
        Vector3 min = new(float.MaxValue, float.MaxValue, float.MaxValue), max = -min;
        for (int bone = 0; bone < baked.BoneCount; bone++)
        {
            var m = CharacterAttachment.BonePose(baked, r.ClipIndex, r.Once, time, bone);
            var p = new Vector3(m.M41, m.M42, m.M43);
            min = min.Min(p);
            max = max.Max(p);
        }
        if (baked.BoneCount == 0) min = max = Vector3.Zero;
        return transform * new Aabb(min, max - min);
    }

    // ── per frame ───────────────────────────────────────────────────────────────────────────────────────────────────────

    public void Frame(double delta)
    {
        if (renderer is null || map is null || library is null) return;
        long start = Stopwatch.GetTimestamp();
        var scenario = renderer.GetWorld3D().Scenario;
        UpdateLogicVisibility();
        notifiers?.Frame(scenario);
        long mid = Stopwatch.GetTimestamp();
        var clock = Clock?.Invoke();
        var eye = renderer.Camera.GlobalPosition;
        // the list changes while it is walked (a level change keeps the record drawn; nothing leaves it here)
        for (int i = 0; i < drawn.Count; i++)
        {
            var r = drawn[i];
            var look = r.Visual!.Look;
            bool moving = clock is { } c0 && r.SampleTick >= c0.Tick && r.Previous != r.Current;
            var pose = moving ? CharacterPose.Lerp(r.Previous, r.Current, clock!.Value.Alpha) : r.Current;
            int levels = look.MeshesFor(refined).Length;
            int level = CharacterLod.Band((pose.Position - eye).LengthSquared(), look.LodRanges, levels, ForcedLevel);
            // inside its building with a work clip (types 4..6) the figure stands at the ground's height under the middle of
            // its posed box, whatever its pose's height (CCharacter::Update S 00690bd0), every frame
            bool insideWork = r.Inside && r.SlotType is >= 4 and <= 6 && r.ClipIndex >= 0;
            if (level != r.Level)
            {
                // the slot moves to the level's batch; the record stays in the list of drawn ones
                levelChanges++;
                r.Batch!.Remove(r.Id);
                LeaveBatch(r);
                r.Level = level;
                JoinBatch(r);
                r.Transform = InsideWork(r, TransformOf(r, pose), insideWork);
                r.FramePosition = pose.Drawn;
                r.Batch!.Add(r.Id, r.Transform, r.Colour, r.Custom);
                r.Batch.Grow(WorldBox(r));
                r.Still = !moving && !insideWork;
            }
            else if (moving || !r.Still)
            {
                r.Transform = InsideWork(r, TransformOf(r, pose), insideWork);
                r.FramePosition = pose.Drawn;
                r.Batch!.SetTransform(r.Id, r.Transform);
                r.Still = !moving && !insideWork;
            }
            else continue;
            if (r.Node is { } n)
            {
                long t = Stopwatch.GetTimestamp();
                n.Transform = r.Transform;
                n.Level = level;
                nodes += Stopwatch.GetTimestamp() - t;
            }
        }
        long uploadStart = Stopwatch.GetTimestamp();
        interpolation += uploadStart - mid;
        foreach (var b in batches.Values)
        {
            if (b.FogStale) ApplyFog(b);
            if (b.Flush(scenario)) uploads++;
        }
        library.Atlas.Flush();
        upload += Stopwatch.GetTimestamp() - uploadStart;
        UpdateSpeedEffect();
        Framed?.Invoke();
        clipEvents.Tick(this, presentation.Game, library.GlobalSpeed);
        sounds.Tick(Sounds, drawn, eye, (float)presentation.GameDelta, library.GlobalSpeed);
        bookkeeping += mid - start;
        Frames++;
    }

    /// <summary>
    /// Raised at the end of every frame's placement, before the batches' effects and sounds: the transforms are this frame's
    /// (the carriers' boats are placed then, <see cref="CarrierBoats.Frame"/>).
    /// </summary>
    public event Action? Framed;

    // CharacterMovement::Update S 006c57b0, its effect part, for the drawn figures: on an explored cell (+0x04) with the speed
    // flag the effect runs (StepSpeedEffect); without the flag or explored cell it is stopped at once (Stop(true)) and started
    // again when wanted (StartByName, active, emitting). A figure out of view stops it too [inferred: the original updates only
    // the figures it draws]
    void UpdateSpeedEffect()
    {
        if (speedy.Count == 0) return;
        double now = presentation.Game;
        speedScratch.Clear();
        speedScratch.AddRange(speedy);
        foreach (var r in speedScratch)
        {
            if (r.Drawn && r.Explored && r.SpeedFlag)
            {
                var at = new Transform3D(EffectEmitter.RotationOf(r.Transform.Basis), r.FramePosition);
                r.SpeedFx = StepSpeedEffect(particles, r.SpeedFx, r.Moving, at, now);
                continue;
            }
            StopSpeedEffect(r);
        }
    }

    /// <summary>
    /// One frame of a figure's <c>SettlerSpeed</c> effect while it is wanted (drawn, on an explored cell, with the speed flag;
    /// <c>CharacterMovement::Update</c> S 006c57b0, its effect part): at the frame's position (<c>+0x58</c>) turned with the
    /// figure (<c>+0x64</c>) it emits while the step runs (progress &gt;= 0) and pauses while the figure stands
    /// (<c>SetEmitterLooping</c>). Returns the handle to keep.
    /// <para>
    /// The figure holds its effect while it stands (the particle layer parks a held emitter, it never frees it); a handle that
    /// is no longer <see cref="IEffectHandle.Alive"/> all the same (the shown map cleared, or a mod's particle service that
    /// frees its own way) is dropped and the effect started anew, never touched: a freed node throws
    /// <c>ObjectDisposedException</c>, which would cost every frame the figure walks the rest of its work.
    /// </para>
    /// </summary>
    public static IEffectHandle? StepSpeedEffect(IParticles? particles, IEffectHandle? fx, bool moving, Transform3D at, double now)
    {
        if (fx is { Alive: false }) fx = null;
        if (!moving)
        {
            fx?.SetEmitting(false, now);
            return fx;
        }
        if (fx is null) return particles?.Start("SettlerSpeed", null, at);
        fx.TurnTo(at);
        fx.SetEmitting(true, now);
        return fx;
    }

    readonly List<CharacterRecord> speedScratch = new();
    // the height of each look's first mesh (the movement's +0x24)
    readonly Dictionary<CharacterLook, float> figureHeights = new();

    void StopSpeedEffect(CharacterRecord r)
    {
        if (r.SpeedFx is { } e) particles?.Stop(e, true);
        r.SpeedFx = null;
        if (!r.SpeedFlag) speedy.Remove(r);
    }

    // CCharacter::Update S 00690bd0: with the inside flag, a work type (4..6) and a clip, the height is the terrain's under the
    // centre of the animation's world box (AABB::GetCenter of CharacterAnimation +0x18, TerrainGrid::SampleHeightAndNormal);
    // the original takes the box of the frame before (UpdateWorldBounds S 006c6340 runs after the height), here the box of
    // this frame's pose on this frame's transform [deviation: one frame later in the original; presentation only]
    Transform3D InsideWork(CharacterRecord r, Transform3D transform, bool insideWork)
    {
        if (!insideWork || r.Visual is not { } v || Ground is not { } ground) return transform;
        var centre = PosedBox(r, v, transform).GetCenter();
        return transform with { Origin = transform.Origin with { Y = ground(centre.X, centre.Z) } };
    }

    // CCharacter::IsInFrustum S 00690f80 without its sphere test (Godot's notifiers take that part), every frame for the
    // records with a logic state: the movement's +0x04 (the fog of war at the logic cell; +0x28 is always set once the
    // movement is built, S 006c5540), then not aboard (+0xa0), then inside the building (+0x29) only while a work type 4..6
    // plays a clip with time left (S 006c6370 > 0; the original then tests ten times the bounding radius [deviation: the
    // notifier's box is the look's, presentation only]); a change slots or unslots the figure as CCharacter::SetVisible
    // S 006919b0 does (DrawnChanged)
    void UpdateLogicVisibility()
    {
        foreach (var r in logical)
        {
            r.Explored = ExploredAt(r.Cell!.Value);
            bool visible = r.Explored && !r.Aboard && (!r.Inside || r.SlotType is >= 4 and <= 6 && ClipHasTimeLeft(r));
            if (r.Node is { } n)
            {
                n.Explored = r.Explored;
                n.Inside = r.Inside;
                n.Aboard = r.Aboard;
                n.LogicVisible = visible;
            }
            if (visible == r.LogicVisible) continue;
            r.LogicVisible = visible;
            changes++;
            if (!visible) Unslot(r);
            else if (r.Batch is not null && (r.View?.Drawn ?? true))
            {
                r.Transform = TransformOf(r, r.Current);
                r.Still = false;
                Slot(r);
            }
        }
    }

    // whether the fog of war was drawn when the batches were last tested against it
    bool fogActive;

    // A batch is drawn while any terrain block its figures stood on is revealed, hidden whole otherwise (renderer.md §4.5): a
    // figure on a cell the viewing player has not explored is not drawn (settlers: CharacterMovement::Update S 006c57b0 and
    // CCharacter::IsInFrustum S 00690f80; animals: Animal::UpdateVisibility S 006cdfb0; ships: Ship::UpdateEnabledFlag
    // S 006a4e60), and a block none of whose cells is explored is not revealed; within a drawn batch the shaders hide each
    // figure by its own cell, and a settler leaves its batch on the processor (UpdateLogicVisibility).
    void ApplyFog(CharacterBatch b) => b.SetFogHidden(fog is { Active: true } f && !b.Blocks.AnyShown(f));

    // blocks were revealed (only hidden batches can change) or the fog of war was switched (every batch)
    void FogChanged()
    {
        if (fog is null) return;
        bool all = fog.Active != fogActive;
        fogActive = fog.Active;
        foreach (var b in batches.Values)
            if (all || b.FogHidden) ApplyFog(b);
    }

    // CharacterMovement::Update S 006c57b0: +0x04 = 1 while the landscape's fog-of-war overlay is off, else
    // Exploration::IsExplored at the settler's logic cell for the viewing player
    bool ExploredAt(Sadk.Engine.Simulation.MapPos cell) =>
        fog is null || fog.ShowsCell(cell.X, cell.Y);

    // the instance transform: the model scale, the heading (a Direct3D RotationY is a Godot turn by its negative), the
    // position moved sideways by the lateral offset along the turned +x (CharacterMovement::Update S 006c57b0); a figure
    // playing a swim type (2, 3) at the sea level (CCharacter::Update S 00690bd0)
    Transform3D TransformOf(CharacterRecord r, CharacterPose pose)
    {
        float s = r.Visual!.Look.Scale;
        return new Transform3D(new Basis(Vector3.Up, -pose.Heading).Scaled(new Vector3(s, s, s)), DrawnAt(r, pose));
    }

    // where the instance transform puts a pose: its drawn point, at the sea level for a swim type
    Vector3 DrawnAt(CharacterRecord r, CharacterPose pose)
    {
        var at = pose.Drawn;
        if (r.SlotType is 2 or 3 && map is not null) at.Y = map.Geometry.WaterY;
        return at;
    }

    // A sample of a character that follows the ground, on the ground. The original snaps the interpolated position every
    // frame (rendering.md §3.10); the remake snaps each sample and interpolates the height with the position, which differs
    // only where the ground bends within one tick's step (a few tenths of a unit at walking speed) and costs a height per
    // tick instead of per frame. The height is the one at the drawn point: the original adds the lateral offset before it
    // snaps (S 006c57b0).
    CharacterPose OnGround(CharacterSpec spec, CharacterPose pose)
    {
        if (!spec.FollowGround || Ground is not { } ground) return pose;
        var at = pose.Drawn;
        return pose with { Position = pose.Position with { Y = ground(at.X, at.Z) } };
    }

    /// <summary>
    /// What the layer did since the last call: its CPU time in milliseconds for the interpolation, levels and slot writes
    /// (the proxy nodes' share counted apart, though inside it), for the batch uploads and for the visibility bookkeeping
    /// (notifiers placed and settled, their reports), and the counts of batch uploads, visibility changes and level changes.
    /// </summary>
    public CharacterCounters TakeCounters()
    {
        double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
        bookkeeping += notifiers?.TakeReportTicks() ?? 0;
        var result = new CharacterCounters(Ms(interpolation), Ms(nodes), Ms(upload), Ms(bookkeeping), uploads, changes, levelChanges);
        interpolation = nodes = upload = bookkeeping = 0;
        uploads = changes = levelChanges = 0;
        return result;
    }

    public void Report(List<string> lines)
    {
        if (map is null || library is null) return;
        var families = records.Values.GroupBy(r => r.Spec.Family).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}");
        lines.Add($"characters: {records.Count} ({string.Join(", ", families)}), {drawn.Count} drawn in {batches.Count} batches, "
                  + $"{records.Values.Count(r => r.Visual is null)} without a visual");
        lines.Add($"  hidden by their logic (IsInFrustum S 00690f80): {logical.Count(r => !r.LogicVisible && r.Inside)} inside, "
                  + $"{logical.Count(r => !r.LogicVisible && r.Aboard)} aboard, {logical.Count(r => !r.Explored)} unexplored");
        string Skeleton(CharacterSkeleton s) =>
            $"{System.IO.Path.GetFileNameWithoutExtension(s.Path.Replace('\\', '/'))} {s.Baked.BoneCount} bones {s.Baked.Clips.Count} clips "
            + $"{s.Baked.FrameCount} frames {s.Bytes / 1048576.0:0.0} MB";
        lines.Add($"  skeletons: {string.Join(", ", library.Skeletons.Select(Skeleton))}");
        lines.Add($"  levels of detail: {(refined ? "refined (Godot's levels)" : "the original's")}; palettes {library.Atlas.Used} of {library.Atlas.Capacity}");
        var looks = records.Values.Select(r => r.Visual?.Look).OfType<CharacterLook>().Distinct().ToList();
        lines.Add($"  looks: {looks.Count}; triangles per level: " + string.Join("; ", looks.Take(6).Select(l =>
            $"{System.IO.Path.GetFileNameWithoutExtension(l.Key.Split('|')[1].Replace('\\', '/'))} {string.Join("/", l.TrianglesFor(refined))}")));
        foreach (var l in library.Log) lines.Add("  " + l);
        foreach (var l in log) lines.Add("  " + l);
    }

    // ── batches and slots ───────────────────────────────────────────────────────────────────────────────────────────────

    // the record joins its batch, holds a slot while drawn, and gets its notifier
    void Place(CharacterRecord r)
    {
        if (r.Visual is null) return;
        r.Region = RegionOf(r.Current.Position);
        r.Level = Math.Min(r.Level, r.Visual.Look.MeshesFor(refined).Length - 1);
        r.Transform = TransformOf(r, r.Current);
        r.Still = false;
        if (refined) library!.Refine(r.Visual.Look);
        JoinBatch(r);
        r.Batch!.Grow(WorldBox(r));
        if ((r.View?.Drawn ?? true) && r.LogicVisible) Slot(r);
        r.View = useVisibility ? notifiers?.Track(r) : null;
    }

    void JoinBatch(CharacterRecord r)
    {
        var look = r.Visual!.Look;
        var key = (look, r.Level, r.Region);
        if (!batches.TryGetValue(key, out var b))
            batches[key] = b = new CharacterBatch(look, look.MeshesFor(refined)[r.Level], r.Level, r.Region, map!.Geometry.FogBlocksAt);
        b.Join();
        r.Batch = b;
    }

    // the record leaves its batch's members; a batch left without members stays, drawing nothing, for the next character of
    // its look, level and region: freeing its drawing instance waited for the rendering server, 30 ms on integrated graphics
    // each time an animal or a settler left a region as the last of its look (the batches go with Clear)
    void LeaveBatch(CharacterRecord r)
    {
        if (r.Batch is not { } b) return;
        r.Batch = null;
        b.Leave();
    }

    void Slot(CharacterRecord r)
    {
        if (r.Drawn || r.Batch is null) return;
        r.Batch.Add(r.Id, r.Transform, r.Colour, r.Custom);
        r.DrawnIndex = drawn.Count;
        drawn.Add(r);
        if (r.Node is { } n) { n.Drawn = true; n.Transform = r.Transform; }
        DrawnChanged?.Invoke(r.Id, true);
    }

    void Unslot(CharacterRecord r)
    {
        if (!r.Drawn) return;
        r.Batch?.Remove(r.Id);
        int last = drawn.Count - 1;
        var moved = drawn[last];
        drawn[r.DrawnIndex] = moved;
        moved.DrawnIndex = r.DrawnIndex;
        drawn.RemoveAt(last);
        r.DrawnIndex = -1;
        if (r.Node is { } n) n.Drawn = false;
        DrawnChanged?.Invoke(r.Id, false);
    }

    // everything of a record goes: slot, batch membership (a batch without members goes), notifier, palette, node
    void Forget(CharacterRecord r)
    {
        r.Live = false;
        clipEvents.End(r.Id);
        sounds.Remove(r.Id);
        logical.Remove(r);
        r.InLogical = false;
        if (r.Drawn) Unslot(r);
        LeaveBatch(r);
        notifiers?.Untrack(r);
        if (r.Palette is { } p) library?.Atlas.Remove(p);
        r.Palette = null;
        if (r.Node is { } n)
        {
            n.GetParent()?.RemoveChild(n);
            n.Free();
            r.Node = null;
        }
    }

    // the world box of a record over its last step: the look's pose bounds at the previous and the current sample
    Aabb WorldBox(CharacterRecord r)
    {
        var a = BoxAt(r, r.Previous);
        return r.Previous == r.Current ? a : a.Merge(BoxAt(r, r.Current));
    }

    // the look's bounds on the instance transform of a pose (TransformOf), kept for the last pose asked: the box of a sample's
    // previous pose is the one its current pose had at the sample before. The same arithmetic as Godot's Transform3D * Aabb
    // (WorldBoxes.Transformed), without its indexers
    Aabb BoxAt(CharacterRecord r, CharacterPose pose)
    {
        var at = DrawnAt(r, pose);
        if (r.HasBox && BitEqual(at, r.BoxAt) && BitConverter.SingleToInt32Bits(pose.Heading) == BitConverter.SingleToInt32Bits(r.BoxHeading))
            return r.Box;
        float s = r.Visual!.Look.Scale;
        var box = WorldBoxes.Transformed(new Transform3D(new Basis(Vector3.Up, -pose.Heading).Scaled(new Vector3(s, s, s)), at),
            r.Visual.Look.Bounds);
        r.BoxAt = at;
        r.BoxHeading = pose.Heading;
        r.Box = box;
        r.HasBox = true;
        return box;
    }

    static bool BitEqual(Vector3 a, Vector3 b) =>
        BitConverter.SingleToInt32Bits(a.X) == BitConverter.SingleToInt32Bits(b.X)
        && BitConverter.SingleToInt32Bits(a.Y) == BitConverter.SingleToInt32Bits(b.Y)
        && BitConverter.SingleToInt32Bits(a.Z) == BitConverter.SingleToInt32Bits(b.Z);

    (int X, int Y) RegionOf(Vector3 p) => map!.Geometry.RegionOf(p, regionBlocks);

    // ── visibility (renderer.md §4.7) ───────────────────────────────────────────────────────────────────────────────────

    void Apply(CharacterRecord r, ViewChange change)
    {
        if (change == ViewChange.None) return;
        changes++;
        if (r.Node is { } n) n.InView = r.View?.InView ?? true;
        if (change == ViewChange.Show)
        {
            // back in view: its slot returns with its current state; the pose comes from the clock in the shader (a figure its
            // logic hides, IsInFrustum S 00690f80, stays out)
            if (!r.LogicVisible) return;
            r.Transform = TransformOf(r, r.Current);
            r.Still = false;
            Slot(r);
        }
        else Unslot(r);
    }

    void Report(string line)
    {
        if (reported.Add(line)) log.Add(line);
    }
}

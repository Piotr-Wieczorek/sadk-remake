using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// What a presentation adapter feeds into the character layer (<see cref="CharacterLayer"/> implements it; a test records it).
/// </summary>
public interface ICharacterTarget
{
    /// <summary>
    /// <see cref="CharacterLayer.Add"/>.
    /// </summary>
    bool Add(long id, CharacterSpec spec, int tick, CharacterPose pose);

    /// <summary>
    /// <see cref="CharacterLayer.Sample(long, int, CharacterPose)"/>.
    /// </summary>
    bool Sample(long id, int tick, CharacterPose pose);

    /// <summary>
    /// <see cref="CharacterLayer.Play"/>.
    /// </summary>
    bool Play(long id, ClipRequest clip);

    /// <summary>
    /// <see cref="CharacterLayer.SetInstanceValue"/>.
    /// </summary>
    bool SetInstanceValue(long id, float value);

    /// <summary>
    /// <see cref="CharacterLayer.SetInstanceTime"/>.
    /// </summary>
    bool SetInstanceTime(long id, double? tick, double offset);

    /// <summary>
    /// <see cref="CharacterLayer.Remove"/>.
    /// </summary>
    bool Remove(long id);
}

/// <summary>
/// The ships' swell phase (<c>S2CG::Ship +0x74</c>, animation-models.md §3.17): each new ship takes the phase of a global
/// (S 0088d9b0, 0 at the start of the process), which then advances by <see cref="Step"/> (the constructor S 006a5222, at
/// S 006a547b); <c>Ship::UpdateVisuals</c> S 006a5cc0 advances a finished ship's phase by
/// <c>frame time × 0.25 × 2π</c> (the double 0.25 at S 007e5df8, the float 2π at S 00882840; <see cref="Rate"/>) and leaves
/// it standing while the ship is unfinished. The global is never reset, so the ships of a second match go on from the
/// first's (presentation only); <see cref="Process"/> is that global, a test takes its own.
/// </summary>
public sealed class ShipSwell
{
    /// <summary>
    /// The global's step: the float π (S 007fccfc) times the double 2/7 (S 007fa378, 0.2857142984867096), rounded once to a
    /// float as the x87 at 24-bit precision does (<c>FLD float; FMUL double</c>): 0.89759797.
    /// </summary>
    public static readonly float Step = (float)((double)3.14159274f * 0.2857142984867096);

    /// <summary>
    /// The phase's advance per second of presentation time (the game clock): 0.25 × 2π.
    /// </summary>
    public const double Rate = 0.25 * 6.2831855f;

    /// <summary>
    /// The seconds after which every term of the swell repeats (sin φ; sin(0.66 φ + 0.2), sin(0.4 φ + 0.4) at rest;
    /// sin(2.5 φ + 0.2), sin(1.7 φ + 0.4) under way: all repeat after φ = 100π): 200, which divides the shaders' hour.
    /// </summary>
    public const double Period = 200;

    /// <summary>
    /// The process's global, as the original keeps it across matches.
    /// </summary>
    public static ShipSwell Process { get; } = new();

    float next;

    /// <summary>
    /// The phase the next ship starts with.
    /// </summary>
    public float Next => next;

    /// <summary>
    /// A new ship's phase; the global advances by <see cref="Step"/> (a float addition, as the x87 at 24-bit precision).
    /// </summary>
    public float Take()
    {
        float phase = next;
        next += Step;
        return phase;
    }

    /// <summary>
    /// The swell of a ship at presentation time <paramref name="time"/> as <c>characters/ship.gdshader</c> draws it
    /// (<c>Ship::UpdateVisuals</c> S 006a5cc0): with the instance value <paramref name="value"/> (1 at rest, 2 under way, below
    /// 0.5 on the slipway) and the instance time <paramref name="start"/>, the phase <c>((time − start) mod 200) × Rate</c>; the
    /// tilt turns about x by −pitch after turning about z by roll (D3DX's roll, then pitch, in Godot's axes), with
    /// <c>pitch = (sin(f1 φ + 0.2) + 1) a1</c>, <c>roll = (sin(f2 φ + 0.4) + 1) a2</c> (at rest 0.66, 0.4, 0.01, 0.02; under way
    /// 2.5, 1.7, 0.04, 0.08); the lift <c>(sin φ + 1) × 0.06</c>. On the slipway no tilt and the lift of the phase at time 0.
    /// For the picks, which test the matrix the original builds with the swell in it (the remake draws the swell in the shader).
    /// </summary>
    public static (Basis Tilt, float Lift) Tilt(float value, double start, double time)
    {
        if (value < 0.5f) return (Basis.Identity, (MathF.Sin((float)(PositiveMod(-start, Period) * 0.25 * 6.2831855)) + 1f) * 0.06f);
        bool way = value > 1.5f;
        float phase = (float)(PositiveMod(time - start, Period) * 0.25 * 6.2831855);
        float pitch = (MathF.Sin((way ? 2.5f : 0.66f) * phase + 0.2f) + 1f) * (way ? 0.04f : 0.01f);
        float roll = (MathF.Sin((way ? 1.7f : 0.4f) * phase + 0.4f) + 1f) * (way ? 0.08f : 0.02f);
        var tilt = new Basis(Vector3.Right, -pitch) * new Basis(Vector3.Back, roll);
        return (tilt, (MathF.Sin(phase) + 1f) * 0.06f);
    }

    // GLSL's mod: x − y · floor(x / y)
    static double PositiveMod(double x, double y) => x - y * Math.Floor(x / y);

    /// <summary>
    /// The instance time's offset that gives a ship of phase <paramref name="phase"/> its phase at the swell's start: the
    /// shader's phase is <c>Rate × (t − time)</c>, so the time is the start minus <c>phase / Rate</c>, taken within one
    /// <see cref="Period"/>.
    /// </summary>
    public static double Offset(float phase)
    {
        double s = phase / Rate % Period;
        return s == 0 ? 0 : Period - s;
    }
}

/// <summary>
/// The presentation adapter from the simulation's ships to the character layer (docs/remake/sim-boundary.md §4.2 step 3, §5,
/// §6.2; the original's <c>S2CG::Ship</c>, animation-models.md §3.17): each published tick record in order, its events first,
/// then its motion samples.
/// <list type="bullet">
/// <item><c>EntityAdded</c> of a ship → <see cref="ICharacterTarget.Add"/> in the family <see cref="CharacterFamily.Ship"/>
/// with the owner's tribe name (<c>tp_setName</c>, the <c>tribe</c> of <c>ships.xml &lt;Ship&gt;</c>), colour and tribe from
/// <c>PlayerAdded</c>, on its cell's vertex at the water level;</item>
/// <item>a motion sample → <see cref="ICharacterTarget.Sample"/>: the point between the step's two vertices at the progress,
/// at the water level (<c>Ship::UpdateVisuals</c> S 006a5cc0 puts the ship on <c>TerrainGrid::GetSeaLevelHeight</c>
/// S 00687050), turned by its yaw plus a quarter turn (<c>UpdateVisuals</c> S 006a5e12); the yaw (0 from the constructor
/// S 006a51e0) turns toward the hex direction of a step between two cells (<see cref="CharacterTurn.HexYaw"/>, wrapped by
/// <c>NormalizeYawAngles</c> S 006a4f50) by at most <see cref="CharacterTurn.Step"/> every tick
/// (<c>StepYawTowardTarget</c> S 006a4eb0 from <c>Ship::Update</c> S 006a54c0);</item>
/// <item>the clip (<c>Ship::Update</c> S 006a54c0): <c>move</c> while under way, else <c>sink</c> (once, held) in the ship
/// states 6 and 7, else <c>idle</c>; a change of clip starts the new one at the tick;</item>
/// <item>the swell (<c>UpdateVisuals</c>): the instance value 1 at rest, 2 under way, read by
/// <c>characters/ship.gdshader</c>, from the ship's own phase (<see cref="ShipSwell"/>, taken when the ship is added) handed
/// as the instance time (<see cref="ICharacterTarget.SetInstanceTime"/>): from the tick it is added finished or is launched
/// the phase advances, on the slipway it stands;</item>
/// <item>a ship still on the slipway (<see cref="ShipConstruction"/>; <c>S2CG::Ship +0xd4</c>): no swell, the hull cut by the
/// clip plane of its fade value <c>1 − remainingMain</c> (the instance value <see cref="ShipConstruction.InstanceValue"/>,
/// eased over the tick by <see cref="Frame"/>), and its frame drawn up to the stage of <c>remainingFrame</c> through
/// <see cref="IShipFrameTarget"/>; both go when the ship is finished (<c>!Ship constructed</c>);</item>
/// <item><c>EntityRemoved</c> of a ship → <see cref="ICharacterTarget.Remove"/> (and its frame's removal).</item>
/// </list>
/// The ship's state and construction come with the records (<see cref="ShipRenderInputsChanged"/>, docs/remake/sim-boundary.md
/// §4.4); a ship the records said nothing of is finished and afloat. The feed reads nothing of the world; the simulation never
/// waits for the presentation, and nothing here goes back.
/// </summary>
public sealed class ShipFeed : IShipInputs
{
    /// <summary>
    /// The quarter turn <c>Ship::UpdateVisuals</c> adds to the hex direction's yaw (S 006a5e12: the float at S 007fccfc over
    /// 180 times π / 2, 1.5707964).
    /// </summary>
    public const float YawOffset = MathF.PI / 2;

    sealed class Hull
    {
        public CharacterPose Pose;
        // S2CG::Ship +0x40 curPos: the last tick's point between the cells' vertices on the ground (Ship::Update S 006a54c0,
        // TerrainGrid::CellToWorldPos), the centre of the pick sphere (IntersectRayBoundingSphere S 006a5020)
        public Vector3 Ground;
        // the yaw (S2CG::Ship +0x5c .. +0x68) and whether the record brought a new position
        public CharacterTurn Turn = CharacterTurn.At(0f);
        public bool Placed;
        public string Type = "";
        public string Clip = "";
        public float Swell = -1;
        public bool Moving;
        // on the slipway: the fade values of the last two ticks and the tick of the newer, the frame's subset count (−1 none
        // shown) and stage
        public bool Unfinished;
        public float ClipPrevious, ClipCurrent;
        public int ClipTick = int.MinValue;
        public int Stages = -1, Stage = -1;
        public float Value = float.NaN;
        // the swell's phase taken at the start (ShipSwell) and whether its advance has started (finished)
        public float Phase;
        public bool Swelling;
        // what the records last said of the logic ship (ShipRenderInputsChanged), null before the first
        public ShipRenderInputs? Inputs;
    }

    readonly ICharacterTarget layer;
    readonly IShipFrameTarget? frames;
    readonly ShipSwell swell;
    readonly Func<FinePos, Vector3> vertex;
    readonly float waterY;
    readonly Dictionary<int, (int Colour, RegistryEntry? Tribe)> players = new();
    readonly Dictionary<long, Hull> hulls = new();

    /// <summary>
    /// A feed into <paramref name="layer"/> that places the ships with the map's vertices at its water plane.
    /// </summary>
    public ShipFeed(ICharacterTarget layer, MapGeometry geometry, IShipFrameTarget? frames = null, ShipSwell? swell = null)
        : this(layer, p => geometry.Vertex(p.X, p.Y), geometry.WaterY, frames, swell) { }

    /// <summary>
    /// A feed with the vertex positions and the water height given; the frames of the ships on the slipway go to
    /// <paramref name="frames"/> (none drawn without); the ships' phases come from <paramref name="swell"/> (a new sequence
    /// from 0 without).
    /// </summary>
    public ShipFeed(ICharacterTarget layer, Func<FinePos, Vector3> vertex, float waterY, IShipFrameTarget? frames = null,
                    ShipSwell? swell = null)
    {
        this.layer = layer;
        this.vertex = vertex;
        this.waterY = waterY;
        this.frames = frames;
        this.swell = swell ?? new ShipSwell();
    }

    /// <summary>
    /// The ships the feed knows.
    /// </summary>
    public int Count => hulls.Count;

    /// <summary>
    /// A ship's render inputs as the records last said them (the match's <see cref="IShipInputs"/>); false for a ship the feed
    /// does not draw or the records said nothing of yet (finished and afloat).
    /// </summary>
    public bool TryGet(EntityId entity, out ShipRenderInputs values)
    {
        if (hulls.TryGetValue(entity.Value, out var h) && h.Inputs is { } known)
        {
            values = known;
            return true;
        }
        values = default;
        return false;
    }

    /// <summary>
    /// The clip a ship plays now (empty for an unknown ship).
    /// </summary>
    public string ClipOf(long id) => hulls.TryGetValue(id, out var h) ? h.Clip : "";

    /// <summary>
    /// The swell value a ship has now (−1 for an unknown ship).
    /// </summary>
    public float SwellOf(long id) => hulls.TryGetValue(id, out var h) ? h.Swell : -1;

    /// <summary>
    /// The swell phase a ship started with (NaN for an unknown ship).
    /// </summary>
    public float PhaseOf(long id) => hulls.TryGetValue(id, out var h) ? h.Phase : float.NaN;

    /// <summary>
    /// A ship's point on the ground (<c>S2CG::Ship +0x40</c> curPos: the last tick's point between its cells' world points,
    /// <c>Ship::Update</c> S 006a54c0), the centre the pick sphere is offset from; null for an unknown ship.
    /// </summary>
    public Vector3? GroundOf(long id) => hulls.TryGetValue(id, out var h) ? h.Ground : null;

    /// <summary>
    /// A ship's yaw (without the quarter turn of the drawing), null for an unknown one.
    /// </summary>
    public CharacterTurn? TurnOf(long id) => hulls.TryGetValue(id, out var h) ? h.Turn : null;

    /// <summary>
    /// Whether a known ship is on the slipway.
    /// </summary>
    public bool IsUnfinished(long id) => hulls.TryGetValue(id, out var h) && h.Unfinished;

    /// <summary>
    /// The frame stage a ship on the slipway shows (−1 for a finished or unknown ship, or one without a frame).
    /// </summary>
    public int StageOf(long id) => hulls.TryGetValue(id, out var h) && h.Unfinished ? h.Stage : -1;

    /// <summary>
    /// The hull's fade value of the last tick of a ship on the slipway (−1 for a finished or unknown ship).
    /// </summary>
    public float ClipOfHull(long id) => hulls.TryGetValue(id, out var h) && h.Unfinished ? h.ClipCurrent : -1;

    /// <summary>
    /// Per frame: eases the fade value of every ship on the slipway from the previous tick's value to the last one
    /// (<see cref="ShipConstruction.Ease"/>), <paramref name="alpha"/> of the way while the picture shows the tick
    /// <paramref name="pictureTick"/> the value was written for or an earlier one (the character layer's clock), and hands
    /// it to the hull's shader.
    /// </summary>
    public void Frame(int pictureTick, float alpha)
    {
        foreach (var (id, h) in hulls)
        {
            if (!h.Unfinished) continue;
            float clip = h.ClipTick >= pictureTick ? ShipConstruction.Ease(h.ClipPrevious, h.ClipCurrent, alpha) : h.ClipCurrent;
            SetValue(id, h, ShipConstruction.InstanceValue(clip));
        }
    }

    /// <summary>
    /// Takes every frame away (the map is closed).
    /// </summary>
    public void Clear()
    {
        foreach (var (id, h) in hulls)
            if (h.Stages >= 0) frames?.Remove(id);
        hulls.Clear();
    }

    /// <summary>
    /// One published record: its events, then its motion samples, then every ship's clip, swell and slipway from what the
    /// records last said of it.
    /// </summary>
    public void Apply(TickRecord record)
    {
        int tick = record.Tick;
        foreach (var e in record.Events.Span)
            switch (e)
            {
                case PlayerAdded p:
                    players[p.Index] = (p.Colour, p.Tribe);
                    break;
                case EntityAdded a when a.Kind == EntityKind.Ship:
                    Add(a, tick);
                    break;
                case ShipRenderInputsChanged i when hulls.TryGetValue(i.Ship.Value, out var known):
                    known.Inputs = i.Inputs;
                    break;
                case EntityRemoved r when r.Kind == EntityKind.Ship:
                    if (hulls.Remove(r.Id.Value, out var gone))
                    {
                        if (gone.Stages >= 0) frames?.Remove(r.Id.Value);
                        layer.Remove(r.Id.Value);
                    }
                    break;
            }
        foreach (var m in record.Motion.Span)
        {
            if (!hulls.TryGetValue(m.Id.Value, out var h)) continue;
            var from = Water(m.From);
            var to = Water(m.To);
            h.Pose = h.Pose with { Position = from.Lerp(to, Mathf.Clamp(m.Progress, 0f, 1f)) };
            // Ship::Update S 006a54c0: under way the two cells' world points lerped by the progress (unclamped), else the cell's
            h.Ground = m.Moving ? vertex(m.From).Lerp(vertex(m.To), m.Progress) : vertex(m.From);
            h.Moving = m.Moving;
            h.Placed = true;
            // Ship::Update S 006a54c0: a step between two cells sets the yaw target (GetHexDirectionTo, the yaw table)
            if (m.Moving && m.From != m.To)
            {
                h.Turn.Target = CharacterTurn.HexYaw(m.Heading);
                h.Turn.Wrap();
            }
        }
        foreach (var (id, h) in hulls)
        {
            // every ship's yaw steps every tick (StepYawTowardTarget S 006a4eb0)
            bool turned = h.Turn.Update();
            if (h.Placed || turned)
            {
                h.Pose = h.Pose with { Heading = h.Turn.Current + YawOffset };
                layer.Sample(id, tick, h.Pose);
                h.Placed = false;
            }
            Animate(id, h, tick);
        }
    }

    void Add(EntityAdded a, int tick)
    {
        var (colour, tribe) = players.GetValueOrDefault(a.Owner, (-1, null));
        string type = (tribe?.Definition as TribeDef)?.Name ?? "";
        var h = new Hull { Pose = new CharacterPose(Water(a.FinePos), YawOffset), Type = type, Ground = vertex(a.FinePos) };
        if (!layer.Add(a.Id.Value, new CharacterSpec(CharacterFamily.Ship, type, colour, tribe?.Id), tick, h.Pose)) return;
        // the constructor takes the global's phase (S 006a547b) for every S2CG::Ship, in the order the ships come
        h.Phase = swell.Take();
        hulls[a.Id.Value] = h;
        // its clip, swell and slipway follow at the record's end, with the render inputs the record carries for it
    }

    // Ship::Update S 006a54c0: under way → move (state 1), else sink (2, played once and held) in the ship states 6 and 7, else
    // idle (0); the same function latches +0xd4 (unfinished: either remaining-work value above 0) and the fade value
    // 1 − remainingMain each tick; UpdateVisuals S 006a5cc0: no swell while the ship is unfinished
    void Animate(long id, Hull h, int tick)
    {
        var view = h.Inputs;
        string clip = h.Moving ? "move" : view?.State is 6 or 7 ? "sink" : "idle";
        if (clip != h.Clip)
        {
            h.Clip = clip;
            layer.Play(id, new ClipRequest(clip, tick, clip == "sink"));
        }
        if (view is { Finished: false } unfinished) Slipway(id, h, tick, unfinished);
        else
        {
            if (h.Unfinished) Launch(id, h);
            if (!h.Swelling)
            {
                // the phase advances from this tick on
                h.Swelling = true;
                layer.SetInstanceTime(id, tick, ShipSwell.Offset(h.Phase));
            }
            float value = h.Moving ? 2 : 1;
            if (value != h.Swell)
            {
                h.Swell = value;
                SetValue(id, h, value);
            }
            // [TODO] S 006a5cc0: the status overlay mesh of a finished ship (kind 1 while the logic ship's +0x30 object's flag
            // +8 is set, else 0 while its cargo +0x38 is not empty, else 2 while +0x40's flag +8 is set; ShipMgr +0x6c meshes
            // on the ship's node matrices, swapped when the kind changes) is not built
            // [TODO] S 006a5cc0: the particle emitters are not built: ShipFX while under way, ShipSpeedUp / ShipSpeedDown
            // while the ship's fast (+0xfc) / slow (+0xfd) flag is set (Ship_SpawnParticleEffect S 006a5bf0, placed by
            // S 006a4a20 at the yaw; released when the speed state ends or the ship is disabled or not visible), and the
            // sacrifice effects' emitter transforms (+0x104 / +0x10c, EffectList::UpdateEmitterTransforms)
        }
    }

    // a tick of a ship on the slipway: its fade value (eased by Frame), its frame and the frame's stage
    void Slipway(long id, Hull h, int tick, ShipRenderInputs view)
    {
        float clip = ShipConstruction.Clip(view.RemainingMain);
        if (!h.Unfinished)
        {
            // the first value: the constructor starts the fade at it (S 006a5222: from = to = 1 − remainingMain)
            h.Unfinished = true;
            h.Swell = -1;
            h.ClipPrevious = h.ClipCurrent = clip;
            h.ClipTick = tick;
            h.Stages = frames?.Add(id, h.Type, h.Pose, h.Phase) ?? -1;
            h.Stage = -1;
            SetValue(id, h, ShipConstruction.InstanceValue(clip));
            // the phase stands: the shader reads it at time 0 (characters/ship.gdshader)
            h.Swelling = false;
            layer.SetInstanceTime(id, null, ShipSwell.Offset(h.Phase));
        }
        else if (tick != h.ClipTick)
        {
            h.ClipPrevious = h.ClipCurrent;
            h.ClipCurrent = clip;
            h.ClipTick = tick;
        }
        if (h.Stages < 0) return;
        int stage = ShipConstruction.FrameStage(h.Stages, view.RemainingFrame);
        if (stage == h.Stage) return;
        h.Stage = stage;
        frames!.SetStage(id, stage);
    }

    // the ship left the slipway (!Ship constructed): the frame goes, the hull is whole
    void Launch(long id, Hull h)
    {
        h.Unfinished = false;
        if (h.Stages >= 0) frames?.Remove(id);
        h.Stages = h.Stage = -1;
    }

    void SetValue(long id, Hull h, float value)
    {
        if (value == h.Value) return;
        h.Value = value;
        layer.SetInstanceValue(id, value);
    }

    Vector3 Water(FinePos p) => vertex(p) with { Y = waterY };
}

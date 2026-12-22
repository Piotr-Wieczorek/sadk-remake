using Core.Game.Rendering.Streets;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Simulation;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// The original's street evasion: figures that walk the same street step aside for each other (the carrier and the second
/// carrier of an upgraded street, a settler passing a carrier). It lives entirely in the presentation (S2CG): the offset is
/// a field of the render movement (<c>ai::render::CharacterMovement +0x10c</c>), written only by
/// <c>CharacterMovement::SetLateralOffset</c> S 006c4790 from <c>CCharacter::ResolveStreetAvoidance</c> S 006912e0 and by
/// <c>CharacterMovement::UpdateLogic</c> S 006c4f40, read only by those two, <c>CharacterMovement::Update</c> S 006c57b0 and
/// two debug drawers; the settlers' simulation never sees it.
/// <list type="bullet">
/// <item><b>Who.</b> A figure belongs to the street of its walk (<c>CCharacter::SetPath</c> S 006905e0 on the scene's path
/// callback, <c>CharacterMovement::SetPath</c> S 006c5160: a street walk, not a fine walk), registered in the street's list
/// in the order it came (<c>CharacterStreetSlot::Add</c> S 00693030 appends, <c>Remove</c> S 00692340 puts the last entry
/// in the gap). Each entry is active while the figure is drawn (<c>CCharacter::SetVisible</c> S 006919b0).</item>
/// <item><b>When.</b> Once per tick, after every figure's logic update, each street in view resolves its active entries
/// pairwise, unforced (<c>CCharacterMgr::Update</c> S 00692a30 → <c>ResolveStreetCollisions</c> S 006925f0); a figure that
/// comes into view resolves its street forced (S 006919b0); a figure that joins a street before the manager's first frame
/// resolves every pair of it forced (<c>AssignStreetSlot</c> S 00693200).</item>
/// <item><b>The pair rule</b> (<see cref="Resolve"/>): within <c>evadeStart</c> bounding radii of the first, the moving
/// figures step to their right, half the push each when both move toward each other, all of it when only one moves.</item>
/// <item><b>The curve.</b> The offset is a target that the figure's next logic update takes over and the frames interpolate
/// over that tick; while the figure walks it shrinks by 0.75 units per second and drops to 0 below 0.2
/// (<see cref="UpdateLogic"/>).</item>
/// </list>
/// The feed hands each figure's pose through <see cref="Sample"/> and calls <see cref="Tick"/> with the last record of a frame
/// (after <see cref="CatchUp"/> on the frame's earlier ticks); the layer gets the poses with their lateral offsets.
/// </summary>
public sealed class CharacterEvasion
{
    /// <summary>
    /// One figure as the pair rule reads it: its logic position (<c>CharacterMovement +0x4c</c>, with its last offset), its
    /// forward (<c>+0xec</c>), its bounding radius (<c>CCharacter +0x24</c>), whether its step runs
    /// (<c>CharacterMovement::IsMoving</c> S 006c4770) and its current offset target (<c>+0x10c</c>).
    /// </summary>
    public readonly record struct Body(Vector3 Position, Vector3 Forward, float Radius, bool Moving, float Lateral);

    sealed class Walker(long id)
    {
        public readonly long Id = id;
        // CCharacter +0x24: the bounding sphere radius of the first mesh, the ox's times 0.66 (S 00690760)
        public float Radius;
        // the feed's pose (posTarget of the step) and the motion sample's state
        public CharacterPose Pose;
        public bool Moving, Fine;
        public long SampleStreet = -1;
        public MotionSample Last;
        // the cells of a walk along no street, as the last path change handed them over (SettlerPathChanged.Cells)
        public IReadOnlyList<MapPos>? RouteCells;
        // the step's hex direction of this tick (StepTileToTile: none when the step has no direction)
        public byte StepHeading;
        // CharacterMovement +0x10 spline (with its cells), +0x18 splineStartSeg, +0x1c splineEndSeg
        public RouteSpline? Spline;
        public IReadOnlyList<MapPos>? SplineCells;
        public uint StartSeg, EndSeg;
        // CharacterMovement +0x120 heightOffset (the target), +0x124 heightPrev, +0x128 heightCur
        public float Height, HeightPrev, HeightCur;
        // ResetPositionInterpolation S 006c4870 is due: the next pose holds its position over the tick
        public bool SnapPosition;
        // +0x135 (near either end of the spline, StepAlongSpline) and +0x134 cleared (not on the terrain, a carrier in a boat)
        public bool AtPathEnd, NoSnap;
        // CharacterMovement +0x4c logicPos; the offset UpdateLogic added
        public Vector3 LogicPos, Baked;
        // the yaw (+0xe4 .. +0x108, CharacterTurn) and whether this tick's step set its target (StepTileToTile: a step with a
        // direction); the rotation matrix +0xa4 and the forward +0xec are those of Turn.Current
        public CharacterTurn Turn;
        public bool StepTurned;
        public float Facing => Turn.Current;
        // CharacterMovement +0x10c lateralOffset (the target), +0x110 lateralPrev, +0x114 lateralCur
        public float Lateral, LateralPrev, LateralCur;
        // CCharacter +0x0c visible (with movement +0x04, the fog), false until the manager's first frame after the creation
        // (the constructor S 00691710); +0x14 the street slot (movement +0 routeSpline)
        public bool Visible, Fresh = true;
        public long Street = -1;
        public Entry? Entry;
        // the pose handed to the layer last, and whether the feed's pose changed since
        public CharacterPose Sent;
        public bool Dirty;
        // the pose drawn at the end of the tick before a frame's last (CatchUp), the start of the pair the frames interpolate
        public CharacterPose PairFrom;
        public int PairTick = int.MinValue;
        // in the list of path changes the next logic update handles (pathChanged)
        public bool PathPending;
        // at rest (Rests): its logic update changes nothing and its drawn pose is the one sent, until an input changes
        public bool Quiet;
    }

    sealed class Entry(Walker walker, bool active)
    {
        public readonly Walker Walker = walker;
        public bool Active = active;
    }

    readonly CharacterLayer layer;
    readonly Dictionary<long, Walker> walkers = new();
    readonly Dictionary<long, List<Entry>> streets = new();
    // the drawn streets' cells and splines (StreetSet::AddStreetFromRoute S 0069f570, CStreet::BuildSpline S 006cd320)
    readonly Dictionary<long, (IReadOnlyList<MapPos> Cells, RouteSpline Spline)> drawnStreets = new();
    readonly Dictionary<CharacterLook, float> radii = new();
    readonly List<Walker> pathChanged = new();
    readonly List<bool> active = new();
    readonly List<(int First, int Second)> pairs = new();
    int lastTick = int.MinValue;
    float radiusScale, evadeStart;
    bool ready, reported;

    public CharacterEvasion(CharacterLayer layer)
    {
        this.layer = layer;
        layer.DrawnChanged += SetVisible;
    }

    /// <summary>
    /// The view's frustum planes (Godot's, pointing outward) and a street's drawn world box: the per-tick pass skips a
    /// street whose box lies outside (<c>CStreet::IsVisibleOrFlag4C</c> S 006ccdf0 with <c>Frustum::TestAABB</c> S 004e0540).
    /// Without a frustum, or for a street without a box, the street is resolved.
    /// </summary>
    public Func<ReadOnlySpan<Plane>>? Frustum { get; set; }

    /// <inheritdoc cref="Frustum"/>
    public Func<long, Aabb?>? StreetBounds { get; set; }

    /// <summary>
    /// The map's geometry: the world positions of the cells the route splines run through (<c>TerrainGrid::CellToWorldPos</c>)
    /// and the sea level of the water streets' splines; null: no splines, every step is straight.
    /// </summary>
    public MapGeometry? Geometry { get; set; }

    /// <summary>
    /// The streets' looks by number: a street not drawn has no spline, one at the sea level a spline at the water's height
    /// (the base game's four looks unless the feeds set the match's).
    /// </summary>
    public Streets.StreetLookTable StreetLooks { get; set; } = Streets.StreetLookTable.BaseGame;

    /// <summary>
    /// The street in object layer 2 of a cell (<c>NNet::System::GetStreetAtPos</c> S 00665100: the cell in the map, the
    /// layer's reference valid), −1 for none; the match mode reads the world's map view. Null: the street of the motion
    /// sample's walk is taken.
    /// </summary>
    public Func<MapPos, long>? StreetAt { get; set; }

    /// <summary>
    /// How many pairs set offsets (the original's statistic, <c>g 0088d510</c>).
    /// </summary>
    public long Resolved { get; private set; }

    /// <summary>
    /// The figures known, and the streets with figures.
    /// </summary>
    public int Count => walkers.Count;
    public int StreetCount => streets.Count;

    /// <summary>
    /// A figure's current offset target, or 0 for an unknown one.
    /// </summary>
    public float LateralOf(long id) => walkers.TryGetValue(id, out var w) ? w.Lateral : 0f;

    /// <summary>
    /// The pose last handed to the layer for a figure (its offset and height as the frames interpolate them), null for an
    /// unknown one.
    /// </summary>
    public CharacterPose? SentOf(long id) => walkers.TryGetValue(id, out var w) ? w.Sent : null;

    /// <summary>
    /// The street a figure is registered on (-1: none).
    /// </summary>
    public long StreetOf(long id) => walkers.TryGetValue(id, out var w) ? w.Street : -1;

    // ── the figures ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A figure the layer has just added (<c>CCharacter::ctor</c> S 00691710, <c>Init</c> S 00690760 and the movement's
    /// constructor S 006c5540: not visible, no street, no offset, the logic position where it stands, the radius of its look).
    /// It takes the layer's view state at the end of the tick (<see cref="Tick"/>), as the original's next frame sets it.
    /// </summary>
    public void Add(long id, CharacterPose pose)
    {
        var record = layer.Get(id);
        var w = new Walker(id)
        {
            Radius = RadiusOf(record), Pose = pose, LogicPos = pose.Position, Turn = InitialTurn(pose.Heading, Facings ?? InitialFacings),
            Sent = pose,
        };
        // the constructor raises a logic position at or below the sea level to it (TerrainGrid::GetSeaLevelHeight); the drawn
        // pose is the ground's all the same (the frames snap it to the terrain)
        if (Geometry is { } g && w.LogicPos.Y <= g.WaterY) w.LogicPos = w.LogicPos with { Y = g.WaterY };
        walkers[id] = w;
    }

    /// <summary>
    /// A figure removed (<c>CCharacter::Release</c> S 00691870: its street entry goes, <c>AssignStreetSlot(0)</c>).
    /// </summary>
    public void Remove(long id)
    {
        if (!walkers.Remove(id, out var w)) return;
        Assign(w, -1);
        if (!w.PathPending) return;
        w.PathPending = false;
        pathChanged.Remove(w);
    }

    /// <summary>
    /// A figure's motion sample of the tick: whether its step runs, whether it walks fine, and the street of a street walk
    /// (the street of its path: <see cref="MotionSample.Street"/>). The step itself is made in the figure's logic update
    /// (<see cref="Tick"/>): along its route spline when it has one (<c>CharacterMovement::StepAlongSpline</c> S 006c4d90),
    /// else straight, turning the figure toward the step's hex direction (<c>StepTileToTile</c> S 006c4bf0: the target is
    /// <see cref="CharacterTurn.HexYaw"/> of <c>MapPos::GetHexDirectionTo</c>, the sample's <see cref="MotionSample.Heading"/>;
    /// a step without a direction leaves the target), after what the render logic set in the tick (the original's step
    /// runs after it, <c>CCharacter::UpdateLogic</c> S 006909f0).
    /// </summary>
    public void Motion(long id, MotionSample m)
    {
        if (walkers.TryGetValue(id, out var w)) TakeMotion(w, in m);
    }

    /// <summary>
    /// <see cref="Motion(long, MotionSample)"/> and then <see cref="Sample"/> of the same figure, the way the settler feed hands
    /// a motion sample over, with one lookup of the figure.
    /// </summary>
    public void MotionAndSample(long id, in MotionSample m, int tick, CharacterPose pose)
    {
        if (!walkers.TryGetValue(id, out var w))
        {
            layer.Sample(id, tick, pose);
            return;
        }
        TakeMotion(w, in m);
        TakeSample(w, tick, pose);
    }

    static void TakeMotion(Walker w, in MotionSample m)
    {
        w.Moving = m.Moving;
        w.Fine = (m.Flags & MotionFlags.FineMode) != 0;
        w.SampleStreet = m.Street.IsValid ? m.Street.Value : -1;
        w.Last = m;
        w.StepTurned = m.Moving && m.From != m.To;
        w.StepHeading = m.Heading;
        w.Quiet = false;
    }

    /// <summary>
    /// A street was attached (<c>StreetAdded</c>, the scene's callback → <c>StreetSet::AddStreetFromRoute</c> S 0069f570): a
    /// street of two cells or more is drawn, and its drawn street keeps a route spline through the cells' world positions
    /// (<c>CStreet::ctor</c> S 006cd480 → <c>BuildSpline</c> S 006cd320 → <c>RouteSpline::ctor</c> S 006d7a80), held at the
    /// sea level for a water street (type 2). The figures walking it follow that spline (<see cref="Tick"/>).
    /// </summary>
    public void StreetAdded(StreetAdded street)
    {
        var look = StreetLooks.Of(street.StreetType);
        if (Geometry is not { } g || street.Path.Count < 2 || !look.Drawn) return;
        var cells = street.Path.ToArray();
        bool water = look.AtSeaLevel;
        var points = cells.Select(c => water ? g.CellCenter(c) with { Y = g.WaterY } : g.CellCenter(c)).ToArray();
        drawnStreets[street.Id.Value] = (cells, new RouteSpline(points, points.Select(_ => Vector3.Up).ToArray()));
    }

    /// <summary>
    /// The movement's height target (<c>CharacterMovement +0x120</c>, the death sink of <c>CharacterSettler::Update</c>
    /// S 006c7640); the next logic update hands it to the frames (<c>heightPrev ← heightCur ← heightOffset</c>).
    /// </summary>
    public void SetHeight(long id, float height)
    {
        if (!walkers.TryGetValue(id, out var w) || Same(w.Height, height)) return;
        w.Height = height;
        w.Quiet = false;
    }

    /// <summary>
    /// <c>CharacterMovement::ResetPositionInterpolation</c> S 006c4870, which <c>CCharacter::UpdateLogic</c> S 006909f0 calls
    /// after the movement's logic update when the figure stops being aboard a ship: the position of the tick is not glided
    /// to (<c>posPrev = posTarget</c>).
    /// </summary>
    public void SnapPosition(long id)
    {
        if (!walkers.TryGetValue(id, out var w)) return;
        w.SnapPosition = true;
        w.Quiet = false;
    }

    /// <summary>
    /// The movement's path-end flag (<c>CharacterMovement +0x135</c>): its last step along a route spline was in the first half
    /// of the spline's first segment or the second half of its last (<c>StepAlongSpline</c> S 006c4d90); kept while it
    /// stands or steps straight. Its only reader is the carrier's boat (<c>CharacterCarrier::Update</c> S 006c9250).
    /// </summary>
    public bool AtPathEnd(long id) => walkers.TryGetValue(id, out var w) && w.AtPathEnd;

    /// <summary>
    /// The movement's terrain flag (<c>CharacterMovement +0x134</c>, set by its constructor S 006c5540; only the carrier's boat
    /// writes it, <c>CharacterCarrier::Update</c> S 006c9250): off, the frames draw the figure at its logic height (the water
    /// street's spline at the sea level) instead of on the terrain (<c>CharacterMovement::Update</c> S 006c57b0).
    /// </summary>
    public void SetSnapToTerrain(long id, bool snap)
    {
        if (!walkers.TryGetValue(id, out var w) || w.NoSnap == !snap) return;
        w.NoSnap = !snap;
        w.Dirty = true;
        w.Quiet = false;
        layer.SetSnapToTerrain(id, snap);
    }

    // ── the yaw ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    // RandomizeInitialFacing S 006c53f0 draws from a generator of its own, a function static seeded with 0x7c0 once per
    // process (ctor_WithSeed S 006ec4a0, SetSeed S 006ec2a0), for every figure the process creates
    static readonly Sadk.Engine.Simulation.SimRandom InitialFacings = new(0x7c0);

    /// <summary>
    /// The generator the new figures' facings are drawn from (<see cref="InitialTurn(float, Sadk.Engine.Simulation.SimRandom)"/>);
    /// null: the process's own, seeded once as the original's. Two evasions that are to draw alike in one process (the record
    /// consumers' equivalence tests) get one each.
    /// </summary>
    public Sadk.Engine.Simulation.SimRandom? Facings { get; set; }

    /// <summary>
    /// The yaw of a new figure (<c>CharacterMovement::ctor</c> S 006c5540 → <c>RandomizeInitialFacing</c> S 006c53f0): drawn
    /// at <paramref name="drawn"/> (yaw 0 in the original, which draws the figure unturned until its first logic update), its
    /// target a random hex direction (<c>RandomGenerator::NextInRange(0, 5)</c> S 006ec3a0) taken at once by the first update
    /// (the snap flag). The constructor has no spline yet, so the original's other branch (toward an end of the spline) is
    /// never taken.
    /// </summary>
    public static CharacterTurn InitialTurn(float drawn) => InitialTurn(drawn, InitialFacings);

    /// <inheritdoc cref="InitialTurn(float)"/>
    public static CharacterTurn InitialTurn(float drawn, Sadk.Engine.Simulation.SimRandom facings)
    {
        var turn = CharacterTurn.At(drawn);
        turn.Target = CharacterTurn.HexYaw((int)(facings.Next() % 6));
        turn.Snap = true;
        return turn;
    }

    /// <summary>
    /// The movement's yaw target is written (<c>CharacterMovement +0xe8</c>) with its snap flag (<c>+0x108</c>): the stack
    /// direction of a put-down or pick-up (<c>CCharacter::UpdateLogic</c> S 006909f0, no snap), the workplace's yaw
    /// (<c>CharacterWorker::UpdateWorkplaceWork</c> S 006c88c0, snapped). The figure turns at its next logic update.
    /// </summary>
    public void Face(long id, float yaw, bool snap)
    {
        if (!walkers.TryGetValue(id, out var w)) return;
        w.Turn.Target = yaw;
        w.Turn.Snap = snap;
        w.Quiet = false;
    }

    /// <summary>
    /// <c>CharacterMovement::FaceTowards(point, false)</c> S 006c4b50: the target is the yaw from the figure's logic position
    /// (<c>+0x4c</c>, with the offset its last step took) toward the world point (<see cref="CharacterTurn.Towards"/>), the
    /// snap flag cleared. False for an unknown figure or the point it stands on (no target).
    /// </summary>
    public bool FaceTowards(long id, Vector3 point)
    {
        if (!walkers.TryGetValue(id, out var w) || CharacterTurn.Towards(w.LogicPos, point) is not { } yaw) return false;
        // a figure at rest that faces where it faced already stays at rest (the render logic faces a standing figure's
        // look-at cell every tick)
        if (w.Turn.Snap || !Same(w.Turn.Target, yaw)) w.Quiet = false;
        w.Turn.Target = yaw;
        w.Turn.Snap = false;
        return true;
    }

    /// <summary>
    /// A figure's turning state (its yaw drawn this tick is <see cref="CharacterTurn.Current"/>); null for an unknown one.
    /// </summary>
    public CharacterTurn? TurnOf(long id) => walkers.TryGetValue(id, out var w) ? w.Turn : null;

    /// <summary>
    /// A figure's logic position (<c>CharacterMovement +0x4c</c>, with the offset its last step took), where a standing figure
    /// is drawn; null for an unknown one.
    /// </summary>
    public Vector3? LogicPosition(long id) => walkers.TryGetValue(id, out var w) ? w.LogicPos : null;

    /// <summary>
    /// The feed's pose of a figure for the tick, in place of <see cref="CharacterLayer.Sample(long, int, CharacterPose)"/>: before this tick's
    /// <see cref="Tick"/> it is handed over there, after it at once with the figure's offset. Its heading is not used: a
    /// known figure is drawn at its own yaw (<see cref="Face"/>, <see cref="FaceTowards"/>, the steps of <see cref="Motion"/>).
    /// </summary>
    public void Sample(long id, int tick, CharacterPose pose)
    {
        if (!walkers.TryGetValue(id, out var w))
        {
            layer.Sample(id, tick, pose);
            return;
        }
        TakeSample(w, tick, pose);
    }

    void TakeSample(Walker w, int tick, CharacterPose pose)
    {
        w.Pose = pose;
        w.Dirty = true;
        w.Quiet = false;
        if (tick <= lastTick) Send(w, tick);
    }

    /// <summary>
    /// The simulation notified a new path (the scene's callback slot +0x5c, <c>Scene::OnSettlerPathChanged</c> S 00681690 →
    /// <c>CCharacter::SetPath(true)</c> S 006905e0); handled in the record's <see cref="Tick"/>, after its motion samples.
    /// <paramref name="cells"/> are the cells of a walk along no street (<see cref="SettlerPathChanged.Cells"/>), which a
    /// spline of the walk's own runs through; the rough path's count, index and ends come with the motion samples
    /// (<see cref="MotionSample.PathCount"/>).
    /// </summary>
    public void PathChanged(long id, IReadOnlyList<MapPos>? cells = null)
    {
        if (!walkers.TryGetValue(id, out var w)) return;
        w.RouteCells = cells;
        // once in the list, in the order of the first change (a flag, not a search of the list: a late big match changes
        // hundreds of paths a frame)
        if (w.PathPending) return;
        w.PathPending = true;
        pathChanged.Add(w);
    }

    /// <summary>
    /// A street was removed: every figure on it drops its path and leaves the street's list (<c>CCharacterMgr</c> S 00692f20
    /// → <c>CCharacter::OnRouteRemoved</c> S 00690650).
    /// </summary>
    public void StreetRemoved(long street)
    {
        // Scene::OnStreetRemoved S 0067f160: the drawn street goes
        drawnStreets.Remove(street);
        if (!streets.TryGetValue(street, out var list)) return;
        foreach (var e in list.ToArray())
        {
            // CharacterMovement::SetPath(false) S 006c5160: the spline is let go, no new one
            var w = e.Walker;
            w.Spline = null;
            w.SplineCells = null;
            w.StartSeg = w.EndSeg = 0;
            w.Quiet = false;
            Assign(w, -1);
        }
        // [TODO] S 00690650: the render logic's notification (virtual +0x1c with the route) is not followed: its only
        //        override is the carrier's boat (CharacterCarrier, S 006c9250), which is not built
    }

    // CCharacter::SetVisible S 006919b0: the entry's active flag follows; a figure that becomes active resolves its street
    // forced, without the view test
    void SetVisible(long id, bool drawn)
    {
        if (!walkers.TryGetValue(id, out var w) || w.Fresh || w.Visible == drawn) return;
        Show(w, drawn);
    }

    void Show(Walker w, bool drawn)
    {
        if (w.Visible == drawn) return;
        w.Visible = drawn;
        if (w.Entry is not { } e) return;
        e.Active = drawn;
        if (drawn) ResolveStreet(streets[w.Street], force: true);
    }

    // ── the tick ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The ticks a frame's earlier records ran, up to <paramref name="tick"/> (the one before the frame's last): their path
    /// changes (<c>CCharacter::SetPath</c>), then every figure's logic update made once for all of them
    /// (<see cref="UpdateLogic"/> with their count: the height, lateral and yaw parts stepped per tick with the inputs the
    /// records left, the step's position the last sample's), and the pose then drawn kept as the start of the pair the frames
    /// interpolate toward the frame's last tick (<see cref="Tick"/>). The original updates the movement every tick
    /// (<c>CCharacterMgr::UpdateLogicAll</c> S 006929e0 → <c>CharacterMovement::UpdateLogic</c> S 006c4f40) and draws once per
    /// frame between its last two (<c>CharacterMovement::Update</c> S 006c57b0); the street pass runs once per frame there as
    /// here (<c>CCharacterMgr::Update</c> S 00692a30). Nothing before the first tick; nothing when no tick is owed.
    /// </summary>
    public void CatchUp(int tick)
    {
        if (lastTick == int.MinValue || tick <= lastTick) return;
        int steps = tick - lastTick;
        TakePathChanges();
        float seconds = (float)(layer.Clock?.Invoke().TickInterval ?? 0.0);
        foreach (var w in walkers.Values)
        {
            // a figure at rest: its logic update would change nothing, and what it draws is what it sent
            if (w.Quiet)
            {
                w.PairFrom = w.Sent;
                w.PairTick = tick;
                continue;
            }
            UpdateLogic(w, seconds, steps);
            w.PairFrom = Drawn(w);
            w.PairTick = tick;
            if (w.PairFrom != w.Sent) w.Dirty = true;
        }
        lastTick = tick;
    }

    // the path changes noted since the last logic update, in the order of their first change (CCharacter::SetPath)
    void TakePathChanges()
    {
        foreach (var w in pathChanged)
        {
            w.PathPending = false;
            SetPath(w);
        }
        pathChanged.Clear();
    }

    /// <summary>
    /// The end of a published record: the path changes of the tick (<c>CCharacter::SetPath</c>), every figure's logic update
    /// (<c>CCharacterMgr::UpdateLogicAll</c> S 006929e0 → <c>CharacterMovement::UpdateLogic</c> S 006c4f40, its lateral
    /// part), the pass over the streets in view that the original runs in its next frame (<c>CCharacterMgr::Update</c>
    /// S 00692a30, once per tick: <c>+0x166</c> set by <c>UpdateLogicAll</c>, cleared after the pass), then the poses to the
    /// layer.
    /// </summary>
    public void Tick(int tick)
    {
        TakePathChanges();
        float seconds = (float)(layer.Clock?.Invoke().TickInterval ?? 0.0);
        // one tick since the last (CatchUp took the frame's earlier ones); none for a record of commands between the same ticks
        int steps = lastTick == int.MinValue ? 1 : Math.Max(0, tick - lastTick);
        using (FrameProfile.Time("evasion.logic"))
            if (steps > 0)
                foreach (var w in walkers.Values)
                    if (!w.Quiet) UpdateLogic(w, seconds, steps);
        // the pass runs when a model cache animated something (S 00692a30: the sum of CModelCache::Update S 006ad380 > 0);
        // without a drawn figure no entry is active, so no pair would be resolved anyway
        bool culled = streets.Count > 0 && Frustum is not null;
        var planes = culled ? Frustum!() : default;
        using (FrameProfile.Time("evasion.streets"))
            foreach (var (id, list) in streets)
            {
                // a list of fewer than two figures has no pair (ResolveStreet): its street's box is not asked for
                if (list.Count < 2) continue;
                // [TODO] S 006ccdf0: a street without a drawn box here (a water street, drawn as buoys) counts as in view; the
                // original tests its route spline (CStreet +8), not followed for water streets
                if (culled && StreetBounds?.Invoke(id) is { } box && !InFrustum(box, planes)) continue;
                ResolveStreet(list, force: false);
            }
        // the frame's SetVisible of each figure (S 00692a30): a new figure takes the layer's view state now
        foreach (var w in walkers.Values)
            if (w.Fresh)
            {
                w.Fresh = false;
                Show(w, layer.Get(w.Id)?.Drawn ?? false);
            }
        using (FrameProfile.Time("evasion.send"))
            foreach (var w in walkers.Values)
            {
                // at rest: neither dirty nor snapped, and its drawn pose is the one sent
                if (w.Quiet) continue;
                if (w.Dirty || w.SnapPosition || Drawn(w) != w.Sent) Send(w, tick);
                // sent or not, what it draws is what it sent now; at rest until an input changes
                w.Quiet = Rests(w);
            }
        lastTick = tick;
    }

    /// <summary>
    /// Whether a figure's logic update (<see cref="UpdateLogic"/>) would change nothing, for any count of ticks: its step does
    /// not run and none is pending, its height and lateral pairs hold their targets bit for bit, and its yaw rests
    /// (<see cref="CharacterTurn.Rests"/>). Such a figure is skipped until one of its inputs changes (a motion sample, a pose,
    /// a facing, a height, an offset, a snap, a path); every writer of those clears its <c>Quiet</c>.
    /// </summary>
    static bool Rests(Walker w) =>
        !w.Moving && !w.StepTurned && !w.Dirty && !w.SnapPosition
        && Same(w.HeightPrev, w.Height) && Same(w.HeightCur, w.Height)
        && Same(w.LateralPrev, w.Lateral) && Same(w.LateralCur, w.Lateral)
        && w.Turn.Rests;

    // the same float bit for bit (an assignment of one to the other changes nothing, -0 and +0 apart)
    static bool Same(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

    /// <summary>
    /// <c>CharacterMovement::UpdateLogic</c> S 006c4f40 for one figure, its height, lateral, step and yaw parts: the height and
    /// the lateral targets become the interpolations' ends (<c>heightPrev ← heightCur ← heightOffset</c>, <c>lateralPrev ←
    /// lateralCur ← lateralOffset</c>); while the step runs, the step's position (<see cref="StepAlongSpline"/> on a route
    /// spline, else the feed's straight one, <c>StepTileToTile</c> S 006c4bf0) plus the offset along the figure's +x of the
    /// last facing (only while the offset is at least 0.2 either way) is the logic position, and the offset shrinks by
    /// <c>0.75 × seconds per tick</c> toward 0 (it may pass 0), or becomes 0 below 0.2; standing, both are kept (the original
    /// draws a standing figure at its logic position: <c>posTarget = logicPos</c>). The yaw's target is wrapped standing, or
    /// moving when the step set it (<c>WrapYaw</c> S 006c4a40 from the standing branch and from both steps), and the yaw turns
    /// toward it (<c>UpdateFacing</c> S 006c48c0, <see cref="CharacterTurn"/>), after the offset took the figure's side from
    /// the yaw of the tick before. <paramref name="steps"/> ticks at once (<see cref="CatchUp"/>): the step's position and yaw
    /// target once, from the last sample; the height, lateral and yaw parts once per tick until they settle.
    /// </summary>
    static void UpdateLogic(Walker w, float seconds, int steps = 1)
    {
        bool turned = false;
        if (w.Moving)
        {
            if (w.Spline is { } spline && StepAlongSpline(w, spline, new WalkPath(w.Last.PathCount, w.Last.PathIndex))) turned = true;
            else if (w.StepTurned)
            {
                // StepTileToTile S 006c4bf0: a step with a hex direction sets the target
                w.Turn.Target = CharacterTurn.HexYaw(w.StepHeading);
                turned = true;
            }
        }
        // the ticks of a frame's earlier records (CatchUp) step with the inputs they left; once nothing moves any more, the
        // rest would change nothing
        for (int i = 0; i < steps; i++)
        {
            w.HeightPrev = w.HeightCur;
            w.HeightCur = w.Height;
            w.LateralPrev = w.LateralCur;
            w.LateralCur = w.Lateral;
            if (w.Moving)
            {
                w.LogicPos = w.Pose.Position;
                // the rotation matrix of the last UpdateFacing (+0xa4), turned before this tick's
                float next = NextLateral(w.Lateral, seconds, out bool offset);
                w.Baked = offset ? CharacterPose.Side(w.Facing) * w.Lateral : Vector3.Zero;
                w.LogicPos += w.Baked;
                w.Lateral = next;
                // the speed effect flag (+0x136) is the settler feed's (CharacterLayer.SetSpeedEffect)
            }
            if (!w.Moving || turned) w.Turn.Wrap();
            // CharacterMovement::UpdateFacing S 006c48c0 ends every update: the yaw turns, the forward of the new yaw
            w.Turn.Update();
            if (i > 0 && Settled(w)) break;
        }
        w.StepTurned = false;
    }

    // a figure whose further logic updates with the same inputs change nothing: its heights and offsets at their targets, no
    // offset, its yaw at its target
    static bool Settled(Walker w) =>
        w.HeightPrev == w.Height && w.HeightCur == w.Height && w.Lateral == 0f && w.LateralCur == 0f && w.LateralPrev == 0f
        && w.Baked == Vector3.Zero && !w.Turn.Snap && w.Turn.Current == w.Turn.Target && w.Turn.Previous == w.Turn.Current;

    /// <summary>
    /// <c>CharacterMovement::StepAlongSpline</c> S 006c4d90: the step's place on the route spline from the logic path's
    /// count and index (<c>SettlerMovement +0x44</c> picks the street path's cells <c>+0x90</c> and index <c>+0x84</c>, else
    /// the free path's <c>+0x58</c> and <c>+0x68</c>): with <c>splineStartSeg &lt; splineEndSeg</c> (unsigned) the segment
    /// <c>start − index − 2 + count</c> at the progress, forward; else the segment <c>end + index</c> at <c>1 − progress</c>,
    /// backward (the tangent negated). The position becomes the step's (<c>posTarget</c>), the yaw target the yaw of the
    /// tangent (<c>Math_YawFromDirection</c> S 006eece0), wrapped by the caller. False (the straight step instead) for a
    /// segment beyond the spline, which the original never reaches (it would read past its cells) [deviation: no such case
    /// in the original's flow]. It sets the path-end flag <c>+0x135</c> (<see cref="PathEnd"/>, <see cref="AtPathEnd(long)"/>).
    /// </summary>
    static bool StepAlongSpline(Walker w, RouteSpline spline, WalkPath path)
    {
        if (SplineStep(spline, w.StartSeg, w.EndSeg, path, w.Last.Progress) is not { } step) return false;
        var (segment, t, _) = SplineSegment(w.StartSeg, w.EndSeg, path, w.Last.Progress);
        w.AtPathEnd = PathEnd(segment, t, w.SplineCells?.Count ?? 0);
        w.Pose = w.Pose with { Position = step.Position };
        w.Turn.Target = step.Yaw;
        return true;
    }

    /// <summary>
    /// The path-end flag of <c>StepAlongSpline</c> S 006c4d90 (<c>+0x135</c>): the segment 0 below the parameter 0.5, or the
    /// last segment (<c>count − 2</c> of a spline of <paramref name="count"/> cells) above it.
    /// </summary>
    public static bool PathEnd(uint segment, float t, int count) =>
        segment == 0 && !(0.5f <= t) || segment == unchecked((uint)(count - 2)) && t > 0.5f;

    /// <summary>
    /// The arithmetic of <c>StepAlongSpline</c> S 006c4d90 (see <see cref="StepAlongSpline"/>): the step's position on the
    /// spline and the yaw of its tangent, forward or backward by the segment range; null for a segment beyond the spline.
    /// </summary>
    public static (Vector3 Position, float Yaw)? SplineStep(RouteSpline spline, uint startSeg, uint endSeg, WalkPath path, float progress)
    {
        var (segment, t, sign) = SplineSegment(startSeg, endSeg, path, progress);
        if (segment >= (uint)spline.Count) return null;
        var (position, tangent) = spline.PositionAndTangent((int)segment, t);
        // Godot to the original's axes: z negated
        return (position, CharacterTurn.YawFromDirection(sign * tangent.X, sign * tangent.Y, -(sign * tangent.Z)));
    }

    /// <summary>
    /// The segment of <c>StepAlongSpline</c> S 006c4d90, its parameter and the tangent's sign: forward (start below end,
    /// unsigned) <c>start − index − 2 + count</c> at the progress, else <c>end + index</c> at <c>1 − progress</c>, backward.
    /// </summary>
    public static (uint Segment, float T, float Sign) SplineSegment(uint startSeg, uint endSeg, WalkPath path, float progress) =>
        startSeg < endSeg
            ? (unchecked(startSeg - (uint)path.Index - 2 + (uint)path.Count), progress, 1f)
            : (unchecked(endSeg + (uint)path.Index), 1f - progress, -1f);

    /// <summary>
    /// The segment range <c>CharacterMovement::SetPath</c> S 006c5160 finds for a spline and the walked path: both ends start
    /// at the spline's count; over the spline's cells in order, a cell equal to the path's first cell (its back, the start)
    /// sets the start, else one equal to its last cell (its front, the target) sets the end, a later hit replacing an earlier
    /// one.
    /// </summary>
    public static (uint Start, uint End) SegmentRange(IReadOnlyList<MapPos> splineCells, IReadOnlyList<MapPos> pathCells) =>
        SegmentRange(splineCells, pathCells[^1], pathCells[0]);

    /// <summary>
    /// <see cref="SegmentRange(IReadOnlyList{MapPos}, IReadOnlyList{MapPos})"/> from the walked path's two ends: its first cell
    /// <paramref name="first"/> (its back, the start: <see cref="MotionSample.PathStart"/>) and its last <paramref name="last"/>
    /// (its front, the target: <see cref="MotionSample.PathTarget"/>).
    /// </summary>
    public static (uint Start, uint End) SegmentRange(IReadOnlyList<MapPos> splineCells, MapPos first, MapPos last)
    {
        uint start = (uint)splineCells.Count, end = start;
        for (int seg = 0; seg < splineCells.Count; seg++)
        {
            if (splineCells[seg] == first) start = (uint)seg;
            else if (splineCells[seg] == last) end = (uint)seg;
        }
        return (start, end);
    }

    /// <summary>
    /// A walking figure's offset target after its logic update (<c>CharacterMovement::UpdateLogic</c> S 006c4f40): at least
    /// 0.2 either way (the floats ±0.2 as doubles, S 007fb558, S 007e6d70) it shrinks toward 0 by <c>0.75 × seconds</c> (the
    /// double 0.75 at S 007e2a68, the tick's seconds <c>frameTime[2]</c> = <c>GameConfig +4</c>; it may pass 0) and
    /// <paramref name="offset"/> says that the logic position takes the old offset; below that it is 0.
    /// </summary>
    public static float NextLateral(float lateral, float seconds, out bool offset)
    {
        offset = lateral <= -0.2f || lateral >= 0.2f;
        if (!offset) return 0f;
        return lateral <= 0f ? (float)(seconds * 0.75 + lateral) : (float)(lateral - seconds * 0.75);
    }

    // what the layer draws: standing, at the logic position (the step's end and the offset added last); the offset that
    // the frames interpolate is the one taken over this tick
    // (off the terrain, a standing figure keeps the height of its logic position, the spline's)
    static CharacterPose Drawn(Walker w) =>
        new(w.Moving ? w.Pose.Position : StandingAt(w), w.Turn.Current, w.LateralCur, w.HeightCur);

    static Vector3 StandingAt(Walker w) =>
        w.NoSnap ? (w.Pose.Position + w.Baked) with { Y = w.LogicPos.Y } : w.Pose.Position + w.Baked;

    void Send(Walker w, int tick)
    {
        var pose = Drawn(w);
        // a snapped yaw is not turned over the tick (the pair holds one yaw); a collapsed position interpolation holds the
        // position; after a frame's earlier ticks (CatchUp) the pair starts at the pose of the tick before
        CharacterPose? from = w.PairTick == tick - 1 ? w.PairFrom : null;
        w.PairTick = int.MinValue;
        layer.Sample(w.Id, tick, pose, w.Turn.Holds, w.SnapPosition, from);
        w.SnapPosition = false;
        w.Sent = pose;
        w.Dirty = false;
    }

    /// <summary>
    /// <c>CCharacter::SetPath(true)</c> S 006905e0 with <c>CharacterMovement::SetPath</c> S 006c5160, from the logic state the
    /// record ends with:
    /// <list type="number">
    /// <item><description>the old spline goes; without a fine walk on (<c>+0xd4</c>), on a street walk (path mode 2) the
    /// drawn street of the street in object layer 2 at the step's cell, else at its target cell
    /// (<c>GetStreetAtEitherPos</c> S 00665160, <c>StreetSet::FindStreetByLogicStreet</c> S 0069ee30) gives the route
    /// (<c>+0x00</c>, the street the figure is registered on) and its spline, the vector being the street's cells; on a free
    /// walk whose step runs the vector is the free path's cells;</description></item>
    /// <item><description>no spline but a vector of more than two cells: a spline of its own through them;</description></item>
    /// <item><description>without a spline the segment range is <c>0 .. count − 1</c> of the vector (unused: the steps are
    /// straight); with one and a running step both ends start at the spline's count and the path's first cell (its back)
    /// and last cell (its front) are looked for among the spline's cells in order, a cell equal to the first one never
    /// being tested against the last one, a later hit replacing an earlier one;</description></item>
    /// <item><description>a changed route moves the figure to that street's list (<c>AssignStreetSlot</c>).</description></item>
    /// </list>
    /// The original then collapses the position's interpolation onto the logic position, which the figure's logic update of
    /// the same tick starts the step from anyway.
    /// </summary>
    void SetPath(Walker w)
    {
        w.Quiet = false;
        w.Spline = null;
        w.SplineCells = null;
        w.StartSeg = w.EndSeg = 0;
        long route = -1;
        var m = w.Last;
        if (!w.Fine)
        {
            IReadOnlyList<MapPos>? vector = null;
            if (w.SampleStreet >= 0)
            {
                // every logic street of two cells or more is drawn (AddStreetFromRoute S 0069f570), so the route is the street;
                // its spline is known once the feed handed the street over (StreetAdded)
                long street = StreetAtEither(m, w.SampleStreet);
                route = street;
                if (street >= 0 && drawnStreets.TryGetValue(street, out var drawn))
                {
                    vector = drawn.Cells;
                    w.Spline = drawn.Spline;
                    w.SplineCells = drawn.Cells;
                }
            }
            // a walk along no street: the path's cells as its change handed them over
            else if (m.Moving && w.RouteCells is { } free) vector = free;
            if (w.Spline is null && vector is { Count: > 2 } && Geometry is { } g)
            {
                w.Spline = SplineOf(vector, g);
                w.SplineCells = vector;
            }
            if (w.Spline is not null && w.SplineCells is { } cells && m.Moving && m.PathCount > 0)
                (w.StartSeg, w.EndSeg) = SegmentRange(cells, m.PathStart, m.PathTarget);
        }
        if (route != w.Street) Assign(w, route);
    }

    // a free walk's spline through its cells' centres, every up vector straight up. Without a lambda: one over the geometry would
    // make its closure where SetPath begins, at every path change
    static RouteSpline SplineOf(IReadOnlyList<MapPos> cells, MapGeometry g)
    {
        var points = new Vector3[cells.Count];
        var ups = new Vector3[cells.Count];
        for (int i = 0; i < points.Length; i++)
        {
            points[i] = g.CellCenter(cells[i]);
            ups[i] = Vector3.Up;
        }
        return RouteSpline.Over(points, ups);
    }

    // NNet::System::GetStreetAtEitherPos S 00665160 at the rough step's cell and its target cell (movement +0x28, +0x30);
    // without the map's layer, the street of the sample's walk
    long StreetAtEither(MotionSample m, long sampleStreet)
    {
        if (StreetAt is not { } at) return sampleStreet;
        long street = at(HexGrid.CellOfVertex(m.From));
        return street >= 0 ? street : at(HexGrid.CellOfVertex(m.To));
    }

    // CCharacterMgr::AssignStreetSlot S 00693200: out of the old list (the last entry fills the gap), into the new one at its
    // end, active while drawn; before the manager's first frame every pair of the new list is resolved forced
    void Assign(Walker w, long street)
    {
        if (w.Street >= 0 && streets.TryGetValue(w.Street, out var old))
        {
            for (int i = old.Count - 1; i >= 0; i--)
                if (old[i].Walker == w)
                {
                    old[i] = old[^1];
                    old.RemoveAt(old.Count - 1);
                    break;
                }
            if (old.Count == 0) streets.Remove(w.Street);
        }
        w.Street = -1;
        w.Entry = null;
        if (street < 0) return;
        if (!streets.TryGetValue(street, out var list)) streets[street] = list = new List<Entry>();
        var entry = new Entry(w, w.Visible);
        list.Add(entry);
        w.Street = street;
        w.Entry = entry;
        if (layer.Frames == 0 && list.Count > 1)
            for (int i = 0; i < list.Count; i++)
                for (int j = i + 1; j < list.Count; j++)
                    Pair(list[i].Walker, list[j].Walker, force: true);
    }

    /// <summary>
    /// <c>CCharacterMgr::ResolveStreetCollisions</c> S 006925f0 over one street's list: every active entry with every active
    /// one after it, in list order. Faithful to a slip of the original: while the entries right after the first one are
    /// inactive, the outer loop is moved past them and one entry further, so the first active entry after an inactive run
    /// is never the first of a pair (with <c>A, b, C, D</c>, <c>b</c> inactive, the pair <c>C, D</c> is skipped).
    /// </summary>
    void ResolveStreet(List<Entry> list, bool force)
    {
        if (list.Count < 2 || !Ready()) return;
        active.Clear();
        foreach (var e in list) active.Add(e.Active);
        Pairs(active, pairs);
        foreach (var (a, b) in pairs)
            Pair(list[a].Walker, list[b].Walker, force);
    }

    /// <summary>
    /// The pairs <c>ResolveStreetCollisions</c> S 006925f0 resolves for a list's active flags, in its order (see
    /// <see cref="ResolveStreet"/>), into <paramref name="into"/>, which it clears first (a street with two figures asks every
    /// tick: no iterator per call).
    /// </summary>
    public static void Pairs(IReadOnlyList<bool> active, List<(int First, int Second)> into)
    {
        into.Clear();
        int n = active.Count;
        if (n < 2) return;
        for (int i = 0; i < n; i++)
        {
            if (!active[i]) continue;
            int first = i;
            bool none = true;
            for (int j = first + 1; j < n; j++)
            {
                if (!active[j])
                {
                    if (none) i = j + 1;
                }
                else
                {
                    none = false;
                    into.Add((first, j));
                }
            }
        }
    }

    void Pair(Walker a, Walker b, bool force)
    {
        if (!Ready()) return;
        var bodyA = new Body(a.LogicPos, CharacterPose.Forward(a.Facing), a.Radius, a.Moving, a.Lateral);
        var bodyB = new Body(b.LogicPos, CharacterPose.Forward(b.Facing), b.Radius, b.Moving, b.Lateral);
        if (!Resolve(bodyA, bodyB, force, radiusScale, evadeStart, out float la, out float lb)) return;
        if (!Same(a.Lateral, la)) a.Quiet = false;
        if (!Same(b.Lateral, lb)) b.Quiet = false;
        a.Lateral = la;
        b.Lateral = lb;
        Resolved++;
    }

    /// <summary>
    /// <c>CCharacter::ResolveStreetAvoidance</c> S 006912e0: the new offset targets of two figures of one street, the first
    /// being the earlier entry; false when it leaves both as they are. With <c>g</c> = <c>evadeRadiusScale</c>
    /// (S 008816e4), <c>R</c> = the first figure's radius:
    /// <list type="number">
    /// <item>nothing unless one moves or the call is forced; two moving figures facing the same way (forwards' dot product
    /// above 0) only when forced;</item>
    /// <item>nothing unless the squared distance of the logic positions is below <c>(R × evadeStart)²</c> (S 008816e8);</item>
    /// <item>the push <c>p = (1 − d²/r²) × R × g</c>;</item>
    /// <item>both moving (or forced): both get <c>p/2</c>, negative when the sum of their offsets is; one moving: it gets
    /// <c>p</c> with the sign of its own offset (0 counts as positive), the standing one 0;</item>
    /// <item>forced and facing the same way: the one with the smaller offset (the second on a tie) takes the other side;</item>
    /// <item>each is clamped to its own <c>±radius × g</c>.</item>
    /// </list>
    /// A positive offset is to the figure's right: two figures meeting head-on both step right and pass.
    /// </summary>
    public static bool Resolve(in Body a, in Body b, bool force, float radiusScale, float start, out float aLateral, out float bLateral)
    {
        aLateral = a.Lateral;
        bLateral = b.Lateral;
        bool am = a.Moving, bm = b.Moving;
        if (!am && !bm && !force) return false;
        // the x87 sums in extended precision and stores single floats where the original does (double here)
        float dot = (float)((double)b.Forward.Y * a.Forward.Y + (double)b.Forward.X * a.Forward.X + (double)b.Forward.Z * a.Forward.Z);
        bool opposite = dot <= 0f;
        if (am && bm && !opposite && !force) return false;
        float r = a.Radius * start;
        float r2 = r * r;
        float dx = b.Position.X - a.Position.X, dy = b.Position.Y - a.Position.Y, dz = b.Position.Z - a.Position.Z;
        float d2 = (float)((double)dy * dy + (double)dx * dx + (double)dz * dz);
        if (!(d2 < r2)) return false;
        float q = (float)(1.0 - (double)d2 / r2);
        float push = (float)((double)q * a.Radius * radiusScale);
        float mine = 0f, theirs = 0f;
        if (am && bm || force)
        {
            float sum = b.Lateral + a.Lateral;
            // FMUL by the doubles 0.5 (S 007d4a90) and -0.5 (S 007f94c0)
            mine = theirs = sum >= 0f ? push * 0.5f : push * -0.5f;
        }
        else if (am) mine = a.Lateral >= 0f ? push : -push;
        else theirs = b.Lateral >= 0f ? push : -push;
        if (!opposite && (am && bm || force) && (mine >= 0f && theirs >= 0f || mine <= 0f && theirs <= 0f))
        {
            if (MathF.Abs(a.Lateral) - MathF.Abs(b.Lateral) < 0f) mine = -mine;
            else theirs = -theirs;
        }
        mine = Clamp(mine, a.Radius * radiusScale);
        theirs = Clamp(theirs, b.Radius * radiusScale);
        aLateral = mine;
        bLateral = theirs;
        return true;
    }

    static float Clamp(float value, float limit)
    {
        if (value == 0f) return value;
        if (limit < value) return limit;
        return value < -limit ? -limit : value;
    }

    // ── the radius ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>BoundingSphere::FromPointsStrided</c> S 0076b900 as <c>CMesh::ComputeBoundingSphere</c> S 0076bd80 calls it on a
    /// loaded mesh: the centroid of the vertex positions (summed in order, divided by the count) and the distance to the
    /// farthest one. The original's vertices carry the model scale (<c>CMesh::Load</c> with <c>&lt;Characters scale&gt;</c>
    /// or the <c>&lt;Donkey scale&gt;</c>, S 00694480, S 00693880); the converted ones are at scale 1 and are scaled here.
    /// </summary>
    public static float BoundingRadius(ReadOnlySpan<System.Numerics.Vector3> positions, float scale)
    {
        if (positions.Length == 0) return 0f;
        float cx = 0f, cy = 0f, cz = 0f;
        foreach (var p in positions)
        {
            cx = p.X * scale + cx;
            cy = p.Y * scale + cy;
            cz = p.Z * scale + cz;
        }
        float inv = 1f / positions.Length;
        cx = inv * cx;
        cy *= inv;
        cz *= inv;
        float r2 = 0f;
        foreach (var p in positions)
        {
            float dx = p.X * scale - cx, dy = p.Y * scale - cy, dz = p.Z * scale - cz;
            float d2 = dz * dz + dy * dy + dx * dx;
            if (r2 < d2) r2 = d2;
        }
        return MathF.Sqrt(r2);
    }

    /// <summary>
    /// The radius of a figure (<c>CCharacter::Init</c> S 00690760: the bounding sphere of its first mesh; a carrier drawn as
    /// the pack animal, <c>CharacterCarrier::IsDonkey</c> S 006c8d60, times the double 0.66 at S 007f98e8).
    /// </summary>
    public static float RadiusOf(float meshRadius, bool donkey) => RadiusOf(meshRadius, donkey ? CoreGameOxClass.Share : 1.0);

    /// <summary>
    /// The radius of a figure whose class counts a share of its mesh's radius (<see cref="CharacterClass.RadiusShare"/>).
    /// </summary>
    public static float RadiusOf(float meshRadius, double share) => share == 1.0 ? meshRadius : (float)(meshRadius * share);

    float RadiusOf(CharacterRecord? record)
    {
        if (record?.Visual?.Look is not { } look || look.Levels.Length == 0) return 0f;
        if (!radii.TryGetValue(look, out float r)) radii[look] = r = BoundingRadius(look.Levels[0].Positions, look.Scale);
        return RadiusOf(r, record.Visual?.Class?.RadiusShare ?? 1.0);
    }

    // settler_config.xml <Characters evadeRadiusScale evadeStart> (S 008816e4, S 008816e8, read at S 00695130); without the
    // two attributes nothing evades (reported once)
    bool Ready()
    {
        if (ready) return true;
        var settings = layer.Library?.Settings;
        if (settings is null) return false;
        if (settings.EvadeRadiusScale is { } g && settings.EvadeStart is { } s)
        {
            radiusScale = g;
            evadeStart = s;
            return ready = true;
        }
        if (!reported) GD.PushWarning("settler_config.xml: <Characters evadeRadiusScale evadeStart> missing: figures do not evade");
        reported = true;
        return false;
    }

    /// <summary>
    /// Whether a box is not entirely outside a frustum (<c>Frustum::TestAABB</c> S 004e0540 returns 1, outside, as soon as
    /// the box's vertex farthest along a plane's inner side lies behind it). Godot's planes point outward.
    /// </summary>
    public static bool InFrustum(Aabb box, ReadOnlySpan<Plane> planes)
    {
        var min = box.Position;
        var max = box.End;
        foreach (var plane in planes)
        {
            var n = plane.Normal;
            var inner = new Vector3(n.X > 0 ? min.X : max.X, n.Y > 0 ? min.Y : max.Y, n.Z > 0 ? min.Z : max.Z);
            if (plane.IsPointOver(inner)) return false;
        }
        return true;
    }
}

/// <summary>
/// The rough path a settler walks, as the original's render movement steps along it (<c>StepAlongSpline</c> S 006c4d90): the
/// number of cells of the path its mode selects (<c>SettlerMovement +0x44</c>: the street path's <c>+0x90</c> in street mode,
/// else the free path's <c>+0x58</c>; kept target first) and the index of the step's target cell in them (<c>+0x84</c>,
/// <c>+0x68</c>), as the motion sample carries them (<see cref="MotionSample.PathCount"/>, <see cref="MotionSample.PathIndex"/>).
/// </summary>
public readonly record struct WalkPath(int Count, int Index);

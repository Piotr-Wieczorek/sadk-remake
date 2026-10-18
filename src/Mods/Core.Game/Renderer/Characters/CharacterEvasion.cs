using Godot;
using Sadk.Engine.Simulation;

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
/// The feed hands each figure's pose through <see cref="Sample"/> and calls <see cref="Tick"/> once per published record;
/// the layer gets the poses with their lateral offsets.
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
    }

    sealed class Entry(Walker walker, bool active)
    {
        public readonly Walker Walker = walker;
        public bool Active = active;
    }

    readonly CharacterLayer layer;
    readonly Dictionary<long, Walker> walkers = new();
    readonly Dictionary<long, List<Entry>> streets = new();
    readonly Dictionary<CharacterLook, float> radii = new();
    readonly List<Walker> pathChanged = new();
    readonly List<bool> active = new();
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
    public Func<IReadOnlyList<Plane>>? Frustum { get; set; }

    /// <inheritdoc cref="Frustum"/>
    public Func<long, Aabb?>? StreetBounds { get; set; }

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
        var w = new Walker(id) { Radius = RadiusOf(record), Pose = pose, LogicPos = pose.Position, Turn = InitialTurn(pose.Heading), Sent = pose };
        // [TODO] S 006c5540: the constructor raises a logic position below the sea level to it; the feed's first pose is not
        // clamped
        walkers[id] = w;
    }

    /// <summary>
    /// A figure removed (<c>CCharacter::Release</c> S 00691870: its street entry goes, <c>AssignStreetSlot(0)</c>).
    /// </summary>
    public void Remove(long id)
    {
        if (!walkers.Remove(id, out var w)) return;
        Assign(w, -1);
        pathChanged.Remove(w);
    }

    /// <summary>
    /// A figure's motion sample of the tick: whether its step runs, whether it walks fine, and the street of a street walk
    /// (the street of its path: <see cref="MotionSample.Street"/>). A running step between two positions turns the figure
    /// toward the step's hex direction (<c>CharacterMovement::StepTileToTile</c> S 006c4bf0: the target is
    /// <see cref="CharacterTurn.HexYaw"/> of <c>MapPos::GetHexDirectionTo</c>, the sample's <see cref="MotionSample.Heading"/>;
    /// a step without a direction leaves the target), after what the render logic set in the tick (the original's step
    /// runs after it, <c>CCharacter::UpdateLogic</c> S 006909f0).
    /// </summary>
    public void Motion(long id, MotionSample m)
    {
        if (!walkers.TryGetValue(id, out var w)) return;
        w.Moving = m.Moving;
        w.Fine = (m.Flags & MotionFlags.FineMode) != 0;
        w.SampleStreet = m.Street.IsValid ? m.Street.Value : -1;
        w.StepTurned = m.Moving && m.From != m.To;
        if (w.StepTurned) w.Turn.Target = CharacterTurn.HexYaw(m.Heading);
        // [TODO] S 006c4d90: on a street's route spline the original faces along the spline's tangent (StepAlongSpline,
        //        Math_YawFromDirection); the feed has no spline, so a street walk turns by its steps' hex directions
    }

    // ── the yaw ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    // RandomizeInitialFacing S 006c53f0 draws from a generator of its own, a function static seeded with 0x7c0 once per
    // process (ctor_WithSeed S 006ec4a0, SetSeed S 006ec2a0), for every figure the process creates
    static readonly Sadk.Engine.Simulation.SimRandom InitialFacings = new(0x7c0);

    /// <summary>
    /// The yaw of a new figure (<c>CharacterMovement::ctor</c> S 006c5540 → <c>RandomizeInitialFacing</c> S 006c53f0): drawn
    /// at <paramref name="drawn"/> (yaw 0 in the original, which draws the figure unturned until its first logic update), its
    /// target a random hex direction (<c>RandomGenerator::NextInRange(0, 5)</c> S 006ec3a0) taken at once by the first update
    /// (the snap flag). The constructor has no spline yet, so the original's other branch (toward an end of the spline) is
    /// never taken.
    /// </summary>
    public static CharacterTurn InitialTurn(float drawn)
    {
        var turn = CharacterTurn.At(drawn);
        turn.Target = CharacterTurn.HexYaw((int)(InitialFacings.Next() % 6));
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
    }

    /// <summary>
    /// <c>CharacterMovement::FaceTowards(point, false)</c> S 006c4b50: the target is the yaw from the figure's logic position
    /// (<c>+0x4c</c>, with the offset its last step took) toward the world point (<see cref="CharacterTurn.Towards"/>), the
    /// snap flag cleared. False for an unknown figure or the point it stands on (no target).
    /// </summary>
    public bool FaceTowards(long id, Vector3 point)
    {
        if (!walkers.TryGetValue(id, out var w) || CharacterTurn.Towards(w.LogicPos, point) is not { } yaw) return false;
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
        w.Pose = pose;
        w.Dirty = true;
        if (tick <= lastTick) Send(w, tick);
    }

    /// <summary>
    /// The simulation notified a new path (the scene's callback slot +0x5c, <c>Scene::OnSettlerPathChanged</c> S 00681690 →
    /// <c>CCharacter::SetPath(true)</c> S 006905e0); handled in the record's <see cref="Tick"/>, after its motion samples.
    /// </summary>
    public void PathChanged(long id)
    {
        if (walkers.TryGetValue(id, out var w) && !pathChanged.Contains(w)) pathChanged.Add(w);
    }

    /// <summary>
    /// A street was removed: every figure on it drops its path and leaves the street's list (<c>CCharacterMgr</c> S 00692f20
    /// → <c>CCharacter::OnRouteRemoved</c> S 00690650).
    /// </summary>
    public void StreetRemoved(long street)
    {
        if (!streets.TryGetValue(street, out var list)) return;
        foreach (var e in list.ToArray()) Assign(e.Walker, -1);
        // [TODO] S 00690650: the render logic's notification (virtual +0x1c with the route) is not followed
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
    /// The end of a published record: the path changes of the tick (<c>CCharacter::SetPath</c>), every figure's logic update
    /// (<c>CCharacterMgr::UpdateLogicAll</c> S 006929e0 → <c>CharacterMovement::UpdateLogic</c> S 006c4f40, its lateral
    /// part), the pass over the streets in view that the original runs in its next frame (<c>CCharacterMgr::Update</c>
    /// S 00692a30, once per tick: <c>+0x166</c> set by <c>UpdateLogicAll</c>, cleared after the pass), then the poses to the
    /// layer.
    /// </summary>
    public void Tick(int tick)
    {
        foreach (var w in pathChanged) SetPath(w);
        pathChanged.Clear();
        float seconds = (float)(layer.Clock?.Invoke().TickInterval ?? 0.0);
        foreach (var w in walkers.Values) UpdateLogic(w, seconds);
        // the pass runs when a model cache animated something (S 00692a30: the sum of CModelCache::Update S 006ad380 > 0);
        // without a drawn figure no entry is active, so no pair would be resolved anyway
        var planes = streets.Count > 0 ? Frustum?.Invoke() : null;
        foreach (var (id, list) in streets)
        {
            // [TODO] S 006ccdf0: a street without a drawn box here (a water street, drawn as buoys) counts as in view; the
            // original tests its route spline (CStreet +8), not followed for water streets
            if (planes is not null && StreetBounds?.Invoke(id) is { } box && !InFrustum(box, planes)) continue;
            ResolveStreet(list, force: false);
        }
        // the frame's SetVisible of each figure (S 00692a30): a new figure takes the layer's view state now
        foreach (var w in walkers.Values)
            if (w.Fresh)
            {
                w.Fresh = false;
                Show(w, layer.Get(w.Id)?.Drawn ?? false);
            }
        foreach (var w in walkers.Values)
            if (w.Dirty || Drawn(w) != w.Sent) Send(w, tick);
        lastTick = tick;
    }

    /// <summary>
    /// <c>CharacterMovement::UpdateLogic</c> S 006c4f40 for one figure, its lateral part and its yaw: the target becomes the
    /// interpolation's end (<c>lateralPrev ← lateralCur ← lateralOffset</c>); while the step runs, the logic position is the
    /// step's position plus the offset along the figure's +x of the last facing (only while the offset is at least 0.2 either
    /// way), and the offset shrinks by <c>0.75 × seconds per tick</c> toward 0 (it may pass 0), or becomes 0 below 0.2;
    /// standing, both are kept (the original draws a standing figure at its logic position: <c>posTarget = logicPos</c>).
    /// The yaw's target is wrapped standing, or moving when the step set it (<c>WrapYaw</c> S 006c4a40 from the standing branch
    /// and from <c>StepTileToTile</c>), and the yaw turns toward it (<c>UpdateFacing</c> S 006c48c0, <see cref="CharacterTurn"/>),
    /// after the offset took the figure's side from the yaw of the tick before.
    /// </summary>
    static void UpdateLogic(Walker w, float seconds)
    {
        w.LateralPrev = w.LateralCur;
        w.LateralCur = w.Lateral;
        if (w.Moving)
        {
            // [TODO] S 006c4bf0 / S 006c4d90: the step position follows the street's route spline in the original
            // (StepAlongSpline); the feed's pose is the straight line between the step's vertices (StepTileToTile)
            w.LogicPos = w.Pose.Position;
            // the rotation matrix of the last UpdateFacing (+0xa4), turned before this tick's
            float next = NextLateral(w.Lateral, seconds, out bool offset);
            w.Baked = offset ? CharacterPose.Side(w.Facing) * w.Lateral : Vector3.Zero;
            w.LogicPos += w.Baked;
            w.Lateral = next;
            // [TODO] S 006c4f40: the speed effect flag (+0x136, the sacrifice-raised settler speed) is not followed here
        }
        if (!w.Moving || w.StepTurned) w.Turn.Wrap();
        w.StepTurned = false;
        // CharacterMovement::UpdateFacing S 006c48c0 ends every update: the yaw turns, the forward of the new yaw
        w.Turn.Update();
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
    static CharacterPose Drawn(Walker w) =>
        new(w.Moving ? w.Pose.Position : w.Pose.Position + w.Baked, w.Turn.Current, w.LateralCur);

    void Send(Walker w, int tick)
    {
        var pose = Drawn(w);
        // a snapped yaw is not turned over the tick (the pair holds one yaw)
        layer.Sample(w.Id, tick, pose, w.Turn.Holds);
        w.Sent = pose;
        w.Dirty = false;
    }

    // CCharacter::SetPath S 006905e0 with CharacterMovement::SetPath S 006c5160: the street of a street walk that is not a
    // fine walk (the logic street at either step cell, StreetSet::FindStreetByLogicStreet), none otherwise; a change moves
    // the figure to that street's list
    void SetPath(Walker w)
    {
        long street = !w.Fine && w.SampleStreet >= 0 ? w.SampleStreet : -1;
        if (street != w.Street) Assign(w, street);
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
        foreach (var (a, b) in Pairs(active))
            Pair(list[a].Walker, list[b].Walker, force);
    }

    /// <summary>
    /// The pairs <c>ResolveStreetCollisions</c> S 006925f0 resolves for a list's active flags, in its order (see
    /// <see cref="ResolveStreet"/>).
    /// </summary>
    public static IEnumerable<(int First, int Second)> Pairs(IReadOnlyList<bool> active)
    {
        int n = active.Count;
        if (n < 2) yield break;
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
                    yield return (first, j);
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
    public static float RadiusOf(float meshRadius, bool donkey) => donkey ? (float)(meshRadius * 0.66) : meshRadius;

    float RadiusOf(CharacterRecord? record)
    {
        if (record?.Visual?.Look is not { } look || look.Levels.Length == 0) return 0f;
        if (!radii.TryGetValue(look, out float r)) radii[look] = r = BoundingRadius(look.Levels[0].Positions, look.Scale);
        return RadiusOf(r, record.Spec.Family == CharacterFamily.Ox);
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
    public static bool InFrustum(Aabb box, IReadOnlyList<Plane> planes)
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

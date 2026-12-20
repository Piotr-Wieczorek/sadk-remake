using Core.Game.Entities;
using Core.Game.Map;
using Godot;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Objects;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.LivingMap;

/// <summary>
/// The growing, falling and disappearing deposits of a running world on the map objects layer (rendering.md §3.12;
/// sim-boundary.md §4.4, §6.2): a deposit shown with a growth below 1, announced as disappearing or given a course
/// (<see cref="DepositGrowthChanged"/>) is followed, a felled one falls. A followed deposit's growth and removal counter come
/// from the tick records alone: the values of its last event, stepped once per tick record by what the event says a tick
/// adds (<see cref="Step"/>); nothing here reads the world. Once per frame with records its object's transform is set from the
/// one it was placed with (<see cref="Update"/>):
/// <list type="bullet">
/// <item><description>growth (<c>TreeInstance::UpdateAnimation</c> S 006dcb10, <c>WheatInstance::UpdateAnimation</c> S 006dc590):
/// the model axes scaled by <c>min(1, w·g)</c> across and <c>min(1, h·g)</c> up, with the factors of the element type in
/// <c>visuals/map-objects.xml</c> (<see cref="MapObjectVisuals.GrowthOf"/>), from its growth;</description></item>
/// <item><description>the fall (<see cref="StartFalling"/>, <see cref="Tick"/>): turned in its model space about the fall
/// axis by the fall angle (<c>TreeInstance::UpdateAnimation</c> state 3);</description></item>
/// <item><description>removal (<c>MapObjLayer::AnimateMeshesAndLevelFades</c> S 0068d160): lowered by
/// <c>depletedTicks / 20</c> of its model's height, so it sinks into the ground over its last 20 updates (the 20 is the
/// executable's removal update, <see cref="RemovalTicks"/> the match's); a fallen tree sinks lying (the original lowers the
/// instance's current matrix).</description></item>
/// </list>
/// A deposit stops being followed when it is grown and not disappearing, or gone; a fall is kept until the deposit goes or
/// is shown anew. The original fades each change over 0.1 s; here the value steps once per tick [presentation only]
/// [TODO] renderer.md §7.4: the fall angle in the instance data, turned per frame in the vertex shader.
/// </summary>
public sealed class DepositGrowth
{
    sealed class Fall
    {
        public TreeFall Tree;
        public bool Dirty = true;
    }

    // a followed deposit's growth and removal counter as the records last gave them, and what a tick adds to each
    // (DepositGrowthChanged; a deposit shown starts at its event's growth, the counter 0 and nothing added)
    struct Course
    {
        public float Growth, GrowthPerTick;
        public int DepletedTicks, DepletedPerTick;
    }

    readonly MapObjectVisuals visuals;
    readonly Dictionary<EntityId, Transform3D?> followed = new();
    readonly List<EntityId> followedIds = new();
    readonly Dictionary<EntityId, Course> courses = new();
    readonly List<EntityId> stepping = new();
    readonly Dictionary<EntityId, Fall> falls = new();
    // the sink of the followed deposits that fall (their last depletion)
    readonly Dictionary<EntityId, float> sinks = new();
    readonly List<EntityId> done = new();
    // the followed deposits turned since the last update, whose object has the new yaw already
    readonly HashSet<EntityId> turned = new();

    public DepositGrowth(MapObjectVisuals visuals) => this.visuals = visuals;

    /// <summary>
    /// The element types' presentation data (<c>visuals/map-objects.xml</c>).
    /// </summary>
    public MapObjectVisuals Visuals => visuals;

    /// <summary>
    /// The update at which the world removes a depleted deposit, over which it sinks: the match's
    /// <see cref="Sadk.Engine.Content.GathererLimitsSection.DepletedRemovalTicks"/> (<see cref="FeedTarget.RemovalTicksOf"/>), the
    /// section's default, the executable's 20 (<see cref="FeedTarget.DefaultRemovalTicks"/>, S 00540340), by default.
    /// </summary>
    public int RemovalTicks { get; init; } = FeedTarget.DefaultRemovalTicks;

    /// <summary>
    /// <c>g_AnimTimeScale</c> S 00884a6c (<c>graphics.xml &lt;Animations globalSpeed&gt;</c>), which slows the start of a fall.
    /// </summary>
    public float AnimSpeed { get; set; } = 1f;

    /// <summary>
    /// A fall started (<see cref="StartFalling"/>): the deposit and the world position of its object. The original plays the
    /// sound <c>0x1c27b83</c> there (<c>SoundSystem::Play3D</c> S 0056a2f0 from <c>TreeInstance::StartFalling</c> S 006dd050).
    /// </summary>
    public event Action<EntityId, Vector3>? FallStarted;

    /// <summary>
    /// The deposits followed now.
    /// </summary>
    public int Count => followed.Count;

    /// <summary>
    /// The deposits felled (falling or fallen).
    /// </summary>
    public int Felled => falls.Count;

    /// <summary>
    /// One event of a published tick record, after the map objects took it (so a shown deposit's object exists).
    /// </summary>
    public void Apply(SimEvent e)
    {
        switch (e)
        {
            case DepositShown s:
                // shown again (sown anew): a new object with a new placement
                followed.Remove(s.Id);
                courses.Remove(s.Id);
                falls.Remove(s.Id);
                sinks.Remove(s.Id);
                if (s.Growth < 1.0f) Follow(s.Id, new Course { Growth = s.Growth });
                break;
            case DepositDepleted d:
                // its course follows in the record (DepositGrowthChanged); a grown deposit's growth is not below 1
                if (!followed.ContainsKey(d.Id)) Follow(d.Id, new Course { Growth = 1.0f, DepletedTicks = d.DepletedTicks });
                break;
            case DepositGrowthChanged g:
                Follow(g.Deposit, new Course
                {
                    Growth = g.Growth, GrowthPerTick = g.GrowthPerTick, DepletedTicks = g.DepletedTicks, DepletedPerTick = g.DepletedPerTick,
                });
                break;
            case EntityTurned t when followed.ContainsKey(t.Id):
                turned.Add(t.Id);
                break;
            case EntityRemoved r when r.Kind == EntityKind.Deposit:
                followed.Remove(r.Id);
                courses.Remove(r.Id);
                falls.Remove(r.Id);
                sinks.Remove(r.Id);
                break;
        }
    }

    void Follow(EntityId id, Course course)
    {
        followed.TryAdd(id, null);
        courses[id] = course;
    }

    /// <summary>
    /// A tick passed (a tick's record, before its events): every followed deposit's growth and removal counter take what its
    /// last <see cref="DepositGrowthChanged"/> says a tick adds (float32, <c>step + growth</c>, as the simulation's own
    /// course), so they equal the world's at the end of the record's tick once its events are applied.
    /// </summary>
    public void Step()
    {
        if (courses.Count == 0) return;
        stepping.Clear();
        foreach (var (id, c) in courses)
            if (c.GrowthPerTick != 0f || c.DepletedPerTick != 0) stepping.Add(id);
        foreach (var id in stepping)
        {
            var c = courses[id];
            if (c.GrowthPerTick != 0f) c.Growth = c.GrowthPerTick + c.Growth;
            c.DepletedTicks += c.DepletedPerTick;
            courses[id] = c;
        }
    }

    /// <summary>
    /// A followed deposit's growth and removal counter as the records give them now; null for one not followed (grown and
    /// not disappearing, or unknown).
    /// </summary>
    public (float Growth, int DepletedTicks)? CourseOf(EntityId id) =>
        courses.TryGetValue(id, out var c) ? (c.Growth, c.DepletedTicks) : null;

    /// <summary>
    /// A deposit's object as a worker's render logic reads it (<c>MapObjLayer::GetInstanceByUniqueAndType</c>, the instance
    /// matrix's translation, its state): null when the map objects layer draws none for it.
    /// </summary>
    public WorkObject? Find(EntityId id, ObjectLayer layer, MapData map)
    {
        if (layer.Get(new ObjectId(id.Value)) is not { } record) return null;
        var type = map.Settings.Elements.TryGetValue(record.Element, out var element) ? element.Type : null;
        var state = falls.TryGetValue(id, out var fall) ? fall.Tree.Fallen ? WorkObjectState.Fallen : WorkObjectState.Falling : WorkObjectState.Standing;
        return new WorkObject(record.Transform.Origin, visuals.Fells(type), state);
    }

    /// <summary>
    /// <c>TreeInstance::StartFalling</c> S 006dd050, the one place a fall starts (<see cref="TreeFall.Start"/>), then
    /// <see cref="FallStarted"/> at the object (the original's sound). The worker hands the horizontal direction from the
    /// object to himself (<c>UpdateFellingObject</c> S 006c87d0), in Godot's axes. The object falls from the transform it
    /// stood with (sinking or not).
    /// <para>
    /// The original's branch on the tree's effect emitter (<c>TreeInstance +0x124</c>: its emitting byte <c>+0xa1</c> cleared)
    /// is dead code, so nothing is ported for it [known]: the only writes of <c>+0x124</c> are the null of the constructor
    /// S 006dca49 and of the destructor S 006dc908 (every <c>[reg + 0x124]</c> store of the binary checked); its other readers,
    /// <c>Tick</c> S 006dcf79 / S 006dcf94 and <c>SetHidden</c> S 006dcea5, test it for null first, except the sway's end in
    /// <c>Tick</c>, which is unreachable as well (the sway byte <c>+0xe8</c> is only ever written 0, S 006dca2f and S 006dcf70).
    /// </para>
    /// </summary>
    public bool StartFalling(EntityId id, Vector3 direction, ObjectLayer layer)
    {
        if (falls.ContainsKey(id) || layer.Get(new ObjectId(id.Value)) is not { } record) return false;
        var placed = followed.TryGetValue(id, out var basis) && basis is { } b ? b : record.Transform;
        if (TreeFall.Start(placed, direction, AnimSpeed) is not { } tree) return false;
        falls[id] = new Fall { Tree = tree };
        FallStarted?.Invoke(id, record.Transform.Origin);
        return true;
    }

    /// <summary>
    /// The trees' logic tick (<c>TreeInstance::Tick</c> S 006dcf00, before the characters' render logic of the tick,
    /// <c>Scene::SyncLogicTick</c> S 00680550): every falling one steps (<see cref="TreeFall.Tick"/>).
    /// </summary>
    public void Tick(float ticksPerSecond)
    {
        foreach (var fall in falls.Values)
            if (fall.Tree.Tick(ticksPerSecond)) fall.Dirty = true;
    }

    /// <summary>
    /// Sets the followed and the falling deposits' objects from what the records said last, after a frame's records.
    /// </summary>
    public void Update(ObjectLayer layer, MapData map)
    {
        if (followed.Count == 0 && falls.Count == 0) return;
        done.Clear();
        // the keys copied into a kept list: the loop writes the dictionary
        followedIds.Clear();
        followedIds.AddRange(followed.Keys);
        foreach (var id in followedIds)
        {
            var placed = followed[id];
            var oid = new ObjectId(id.Value);
            if (layer.Get(oid) is not { } record || !courses.TryGetValue(id, out var growth))
            {
                done.Add(id);
                continue;
            }
            var basis = placed ?? record.Transform;
            if (placed is null) followed[id] = basis;
            else if (turned.Contains(id)) followed[id] = basis = ObjectLayer.Facing(basis, record.Yaw);
            var t = basis;
            var type = map.Settings.Elements.TryGetValue(record.Element, out var element) ? element.Type : null;
            if (visuals.GrowthOf(type) is { } f && growth.Growth < 1.0f)
            {
                float g = Math.Max(0f, growth.Growth);
                float across = f.Width > 0 ? Math.Min(1f, f.Width * g) : 1f, up = f.Height > 0 ? Math.Min(1f, f.Height * g) : 1f;
                t = new Transform3D(basis.Basis * Basis.FromScale(new Vector3(across, up, across)), basis.Origin);
            }
            float sink = 0;
            if (growth.DepletedTicks > 0 && record.Visual is { } v)
                sink = Math.Min(1f, growth.DepletedTicks / (float)Math.Max(1, RemovalTicks)) * v.Bounds.Size.Y * basis.Basis.Scale.Y;
            if (falls.TryGetValue(id, out var fall))
            {
                // a felled one is drawn with its fall below, sunk as far
                if (!sinks.TryGetValue(id, out float was) || was != sink) fall.Dirty = true;
                sinks[id] = sink;
            }
            else
            {
                if (sink > 0) t = new Transform3D(t.Basis, t.Origin - new Vector3(0, sink, 0));
                layer.UpdateObject(oid, t);
            }
            if (growth.Growth >= 1.0f && growth.DepletedTicks == 0) done.Add(id);
        }
        turned.Clear();
        foreach (var id in done)
        {
            followed.Remove(id);
            courses.Remove(id);
        }
        foreach (var (id, fall) in falls)
        {
            if (!fall.Dirty) continue;
            fall.Dirty = false;
            var t = fall.Tree.Transform;
            if (sinks.TryGetValue(id, out float sink) && sink > 0) t = new Transform3D(t.Basis, t.Origin - new Vector3(0, sink, 0));
            layer.UpdateObject(new ObjectId(id.Value), t);
        }
    }
}

/// <summary>
/// <see cref="IWorkObjects"/> over the map objects layer and the deposits' falls.
/// </summary>
public sealed class DepositWorkObjects(DepositGrowth growth, ObjectLayer layer, MapData map) : IWorkObjects
{
    /// <inheritdoc/>
    public WorkObject? Find(long deposit) => growth.Find(new EntityId(deposit), layer, map);

    /// <inheritdoc/>
    public bool StartFalling(long deposit, Vector3 direction) => growth.StartFalling(new EntityId(deposit), direction, layer);
}

/// <summary>
/// A felled tree (<c>S2CG::TreeInstance</c> states 3 and 4; rendering.md §3.12) [presentation only]: the transform it stood
/// with (its base matrix), the fall axis in its model space (<c>+0xf8</c>, Godot's axes), the angular speed (<c>+0xe4</c>)
/// and the angle of the tick before and of this tick (<c>+0xd4</c>, <c>+0xd8</c>).
/// </summary>
public struct TreeFall
{
    /// <summary>
    /// The transform the tree stood with.
    /// </summary>
    public Transform3D Placed;

    /// <summary>
    /// The fall axis in the model space (not normalised after the inverse base matrix turned it).
    /// </summary>
    public Vector3 Axis;

    /// <summary>
    /// The angular speed and the angles of the tick before and of this tick, in radians.
    /// </summary>
    public float Speed, Previous, Angle;

    /// <summary>
    /// State 4: fallen.
    /// </summary>
    public bool Fallen;

    // S 006dcd94: the float pi (S 007fccfc) / 180.0 * 90.0 in doubles
    const double FallenAngle = 3.1415927410125732 / 180.0 * 90.0;

    /// <summary>
    /// <c>TreeInstance::StartFalling</c> S 006dd050: state 3, the angular speed <c>(π/2) / (g_AnimTimeScale · 20)</c>, the
    /// fall axis (<c>SetFallAxis</c> S 006dcfd0: the direction normalised and turned into the model space by the inverse of
    /// the base matrix, not normalised again); null for a direction of length 0 [deviation: the original normalises it to
    /// not-a-number].
    /// <para>
    /// The axis is the direction itself, so the tree turns about the line from the worker through it and falls across that
    /// line, not away from the worker (<c>Matrix44::RotationAxis</c> S 006e8fa0) [as the original].
    /// </para>
    /// </summary>
    public static TreeFall? Start(Transform3D placed, Vector3 direction, float animSpeed)
    {
        float length = MathF.Sqrt(direction.X * direction.X + direction.Y * direction.Y + direction.Z * direction.Z);
        if (length == 0f) return null;
        float scaled = animSpeed * 20.0f;
        return new TreeFall { Placed = placed, Axis = placed.Basis.Inverse() * (direction / length), Speed = 1.5707964f / scaled };
    }

    /// <summary>
    /// <c>TreeInstance::UpdateFalling</c> S 006dcd40 once per logic tick while falling: the angle grows by the speed over the
    /// tick's inverse length (<c>timeInfo[3]</c>, 10 per second), the speed by 1.2 (float), and at
    /// <c>angle ≥ (float)π / 180 · 90</c> it has fallen (state 4). True when it stepped.
    /// </summary>
    public bool Tick(float ticksPerSecond)
    {
        if (Fallen) return false;
        float step = Speed / ticksPerSecond;
        Speed *= 1.2f;
        Previous = Angle;
        Angle += step;
        if (Angle >= FallenAngle) Fallen = true;
        return true;
    }

    /// <summary>
    /// The angle drawn: this tick's while falling; fallen, the matrix is no longer set (<c>UpdateAnimation</c> S 006dcb10
    /// state 4), so it lies at the angle it was last drawn with, the tick before's [inferred: the last frame of state 3 is
    /// drawn at the end of its tick].
    /// </summary>
    public readonly float Drawn => Fallen ? Previous : Angle;

    /// <summary>
    /// <c>UpdateAnimation</c> S 006dcb10 state 3: <c>RotationAxis(axis, angle) · base</c>, the model turned before its
    /// placement.
    /// </summary>
    public readonly Transform3D Transform => new(Placed.Basis * Turn(Axis, Drawn), Placed.Origin);

    /// <summary>
    /// The turn of a fall in the model space (<c>Matrix44::RotationAxis</c> S 006e8fa0 as written, the axis taken as it is),
    /// in Godot's axes: the original's row-vector matrix transposed and mirrored in z. For a unit axis it is Godot's
    /// right-handed turn by the angle about the axis.
    /// </summary>
    public static Basis Turn(Vector3 axis, float angle)
    {
        // the original's axes: z mirrored
        float x = axis.X, y = axis.Y, z = -axis.Z;
        float c = MathF.Cos(angle), s = MathF.Sin(angle), t = 1.0f - c;
        // m[row, column] of S 006e8fa0
        float m00 = c + t * x * x, m01 = x * y * t - s * z, m02 = s * y + z * x * t;
        float m10 = x * y * t + s * z, m11 = y * y * t + c, m12 = z * y * t - s * x;
        float m20 = z * x * t - s * y, m21 = z * y * t + s * x, m22 = z * z * t + c;
        // a row vector times m is the column map mᵀ; mirrored: C[i, j] = g_i g_j m[j, i] with g = (1, 1, -1)
        return new Basis(
            new Vector3(m00, m01, -m02),
            new Vector3(m10, m11, -m12),
            new Vector3(-m20, -m21, m22));
    }
}

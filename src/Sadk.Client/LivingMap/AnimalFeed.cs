using Godot;
using Core.Game.Map;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Objects;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.LivingMap;

/// <summary>
/// The animals of a running world on the character layer (sim-boundary.md §5, §6.2; rendering.md §3.12; [known]
/// <c>S2CG::AnimalMgr</c>: <c>CreateAnimal</c> S 0069af90, <c>UpdateLogic</c> S 0069ad10, which ticks every animal's
/// <c>S2CG::Animal::UpdateLogic</c> S 006ce2c0; <c>Animal::ctor</c> S 006ce090): an animal's <see cref="EntityAdded"/> adds a character of the family
/// <see cref="CharacterFamily.Animal"/> whose type is the animal type's <c>gfxName</c> (the element of <c>animals.xml</c>), its
/// <see cref="EntityRemoved"/> takes it away; with each tick record an animal's <see cref="MotionSample"/> of the record
/// (<see cref="TickRecord.Motion"/>: every tick while its step runs, else when it changed) becomes a pose sample (the world
/// position between its step's two cells by the step's progress). The feed reads nothing of the world. An animal turns toward
/// the hex direction of a step between two cells (<see cref="CharacterTurn.HexYaw"/>, target wrapped,
/// <c>NormalizeTargetHeading</c> S 006cdee0) by at most <see cref="CharacterTurn.Step"/> per tick
/// (<c>Animal::StepHeading</c> S 006cde40, every tick, standing too), from the yaw 0 of its constructor (S 006ce090), or from the
/// direction the map gives it (<see cref="EntityAdded.Direction"/>, the remake's).
/// The clip follows the motion (clip table S 008818d0: <c>Stand1</c>, <c>Stand2</c>, <c>Walk</c>, <c>Dying</c>): a new animal
/// stands in <c>Stand1</c> with no draw (the constructor); <c>Walk</c> starts when a step runs (the logic's progress
/// <c>+0x4c</c> is 0 or more, also when the step's two cells are the same: then the target heading stays); on the edge from
/// walking to standing (progress below 0) one of <c>Stand1</c>, <c>Stand2</c> is drawn (<c>NextInRange(0, 1)</c>, index
/// <c>r != 0</c>) from the presentation's idle generator, which, as the original's function static
/// (S 0088decc, made on first use with the seed 0x5432ACE0), lives as long as the process and is shared by every animal;
/// <c>Dying</c> plays once when the logic state becomes 5, 7, 8 or 9 (<see cref="EntityStateChanged"/>). Once it has
/// played out, the dead animal sinks (<see cref="Sink"/>).
/// </summary>
public sealed class AnimalFeed
{
    sealed class Fed
    {
        public EntityId Id;
        // the newest motion sample of the records and whether the record at hand brought it
        public MotionSample Last;
        public bool Fresh;
        // a sample, a turn or a sink since the last pose handed to the layer
        public bool PoseDue;
        // on the list of the animals a logic tick has work for; taken away (its entry on that list is dropped)
        public bool Active, Removed;
        public bool Walking, Dead;
        // the heading (+0x48 .. +0x54)
        public CharacterTurn Turn;
        // +0xd6 sinking, +0xd8 sinkOffset
        public bool Sinking;
        public float SinkOffset;
    }

    readonly Dictionary<EntityId, Fed> animals = new();

    // the animals a logic tick can change: those with a new sample, those still turning and the dead. An animal at rest
    // whose heading stands leaves the list, so a tick's work follows what moves, not how many animals the map has
    readonly List<Fed> active = new();

    void Wake(Fed fed)
    {
        if (fed.Active) return;
        fed.Active = true;
        active.Add(fed);
    }

    /// <summary>
    /// The seed of the idle generator (<c>Animal::UpdateLogic</c> S 006ce2c0: <c>ctor_WithSeed(0x5432ace0)</c> at S 006ce4b4).
    /// </summary>
    public const uint IdleSeed = 0x5432ACE0;

    // the presentation's own stream for the idle choice, never the world's generator: one for the process, made on first use
    // (the function static S 0088decc)
    static SimRandom? idles;
    static readonly object idleLock = new();

    /// <summary>
    /// The animals fed now.
    /// </summary>
    public int Count => animals.Count;

    /// <summary>
    /// One event of a published tick record.
    /// </summary>
    public void Apply(SimEvent e, int tick, CharacterLayer layer, MapGeometry geometry)
    {
        switch (e)
        {
            case EntityAdded a when a.Kind == EntityKind.Animal:
            {
                if (a.Type?.Definition is not AnimalDef def) return;
                // the direction the map gives it, else the constructor's heading 0
                float yaw = a.Direction is { } d ? MapObjectPlacer.YawOf(d) : 0f;
                var pose = new CharacterPose(World(geometry, a.FinePos), yaw);
                layer.Remove(a.Id.Value);
                if (animals.Remove(a.Id, out var before)) before.Removed = true;
                if (!layer.Add(a.Id.Value, new CharacterSpec(CharacterFamily.Animal, def.GfxName), tick, pose)) return;
                var made = new Fed
                {
                    Id = a.Id,
                    Last = new MotionSample(a.Id, a.FinePos, a.FinePos, -1, EntityId.None, 0, MotionFlags.None),
                    Turn = CharacterTurn.At(yaw),
                };
                animals[a.Id] = made;
                Wake(made);
                // Animal::ctor S 006ce090: animIds[0] with no draw
                layer.Play(a.Id.Value, new ClipRequest("Stand1", tick, false));
                break;
            }
            // turned where it stands (the map editor): at once, as it was made
            case EntityTurned t when animals.TryGetValue(t.Id, out var still) && !still.Walking && !still.Dead:
                still.Turn = CharacterTurn.At(t.Direction is { } to ? MapObjectPlacer.YawOf(to) : 0f);
                layer.Sample(t.Id.Value, tick, new CharacterPose(World(geometry, still.Last.From), still.Turn.Current), snap: true);
                Wake(still);
                break;
            case EntityRemoved r when r.Kind == EntityKind.Animal:
                if (animals.Remove(r.Id, out var gone))
                {
                    gone.Removed = true;
                    layer.Remove(r.Id.Value);
                }
                break;
            // S 006ce2c0: the logic state +0x88 is 5, 7, 8 or 9
            case EntityStateChanged s when animals.TryGetValue(s.Entity, out var fed) && s.State is 5 or 7 or 8 or 9 && !fed.Dead:
                fed.Dead = true;
                Wake(fed);
                layer.Play(s.Entity.Value, new ClipRequest("Dying", tick, true));
                break;
        }
    }

    /// <summary>
    /// A record's motion samples and, for a tick's record, the animals' logic tick (<c>Animal::UpdateLogic</c> S 006ce2c0, every
    /// animal on every logic tick): the heading of a living animal steps once, a dead one sinks, and every fed animal that got
    /// a sample, turned or sank gets a pose, and a new clip when it starts or ends a walk. After the record's events
    /// (<see cref="Apply(SimEvent, int, CharacterLayer, MapGeometry)"/>).
    /// <para>
    /// The pose goes to the layer with the frame's last record (<see cref="TickRecord.MoreFollow"/>), as the settlers' does:
    /// the frame draws only the newest, so at a high game speed the layer takes one pose per animal and frame, not one per
    /// tick. The heading, the sink and the clips follow every tick.
    /// </para>
    /// <para>
    /// Only the animals a tick can change are walked: one with a new sample, one whose heading still turns, a dead one. For
    /// an animal at rest whose heading has reached its target the tick changes nothing (<see cref="CharacterTurn.Update"/>
    /// leaves a standing yaw as it is), so it is left out until its next sample.
    /// </para>
    /// </summary>
    public void Apply(TickRecord record, CharacterLayer layer, MapGeometry geometry)
    {
        foreach (var m in record.Motion.Span)
        {
            if (!animals.TryGetValue(m.Id, out var moved)) continue;
            moved.Last = m;
            moved.Fresh = true;
            Wake(moved);
        }
        if (record.Tick < 0 || record.BetweenTicks)
        {
            // no logic tick in this record; when it ends the frame, the poses owed from the frame's ticks go out with it
            if (!record.MoreFollow)
                foreach (var owing in active)
                    if (owing.PoseDue && !owing.Removed) Pose(owing, poseTick, layer, geometry);
            return;
        }
        int tick = poseTick = record.Tick;
        int kept = 0;
        for (int i = 0; i < active.Count; i++)
        {
            var fed = active[i];
            if (fed.Removed) continue;
            var id = fed.Id;
            var m = fed.Last;
            // Animal::UpdateLogic S 006ce2c0: standing when the progress is below 0 (or not a number); walking otherwise, also
            // between a cell and itself (direction 8), at cell + (next − cell) × progress, unclamped
            bool walking = m.Progress >= 0;
            // a step between two cells sets the target (GetHexDirectionTo of the cells, the sample's heading; the yaw table);
            // the heading steps in every tick of a living animal, a dying one keeps it
            if (walking && m.From != m.To)
            {
                fed.Turn.Target = CharacterTurn.HexYaw(m.Heading);
                fed.Turn.Wrap();
            }
            bool changed = fed.Dead ? Sink(fed, id, layer) : fed.Turn.Update();
            bool touched = fed.Fresh || changed;
            fed.Fresh = false;
            fed.PoseDue |= touched;
            if (fed.PoseDue && !record.MoreFollow) Pose(fed, tick, layer, geometry);
            // a dead animal stays (its sink waits for the clip, then runs every tick), a living one while it moves or turns
            // or still owes the layer its pose
            if (fed.Dead || touched || fed.PoseDue) active[kept++] = fed;
            else fed.Active = false;
            if (!touched) continue;
            if (!fed.Dead && walking != fed.Walking)
            {
                if (walking) layer.Play(id.Value, new ClipRequest("Walk", tick, false));
                else Stand(layer, id, tick);
            }
            fed.Walking = walking;
        }
        active.RemoveRange(kept, active.Count - kept);
    }

    // the tick of the last logic tick's record: the tick of a pose that goes out with a later record without one
    int poseTick;

    // the animal's pose as its newest sample and its heading give it, to the layer
    static void Pose(Fed fed, int tick, CharacterLayer layer, MapGeometry geometry)
    {
        fed.PoseDue = false;
        var m = fed.Last;
        var from = World(geometry, m.From);
        var position = m.Progress >= 0 ? from + (World(geometry, m.To) - from) * m.Progress : from;
        layer.Sample(fed.Id.Value, tick, new CharacterPose(position, fed.Turn.Current, 0f, fed.SinkOffset));
    }

    /// <summary>
    /// <c>Animal::UpdateLogic</c> S 006ce2c0 once dying, every logic tick: the first time the sink starts unless the animal
    /// has no drawn model or no <c>Dying</c> clip (<c>CAnimatedObject::FindTrackByAnim</c> −1) or the clip has time left
    /// (<c>GetAnimRemainingTime</c> S 0076ad40 &gt; 0), and the test is made again in the next tick; once started, the offset
    /// (<c>+0xd8</c>) goes down by the tick's seconds (<c>tickInfo[2]</c>) times the double 0.4000000059604645 (S 007e7820,
    /// the float 0.4) in the FPU's precision, stored as a float, and the interpolated pair (<c>+0xdc</c>, <c>+0xe0</c>) takes
    /// it, which <c>Animal::UpdateTransform</c> S 006ce610 adds to the drawn height. True when it sank.
    /// </summary>
    static bool Sink(Fed fed, EntityId id, CharacterLayer layer)
    {
        if (!fed.Sinking)
        {
            fed.Sinking = layer.Get(id.Value) is { Visual: not null, ClipIndex: >= 0 } && !layer.ClipHasTimeLeft(id.Value);
            if (!fed.Sinking) return false;
        }
        if (layer.Clock?.Invoke() is not { } clock) return false;
        fed.SinkOffset = NextSink(fed.SinkOffset, (float)clock.TickInterval);
        return true;
    }

    /// <summary>
    /// One tick of a dead animal's sink (<c>Animal::UpdateLogic</c> S 006ce2c0): <c>offset − seconds × 0.4</c> with the double
    /// at S 007e7820 (0.4000000059604645), stored as a float.
    /// </summary>
    public static float NextSink(float offset, float seconds) => (float)(offset - (double)seconds * 0.4000000059604645);

    // the walk-to-stand edge: animIds[NextInRange(0, 1) != 0]
    static void Stand(CharacterLayer layer, EntityId id, int tick)
    {
        uint r;
        lock (idleLock) r = (idles ??= new SimRandom(IdleSeed)).Next(2);
        layer.Play(id.Value, new ClipRequest(r == 0 ? "Stand1" : "Stand2", tick, false));
    }

    static Vector3 World(MapGeometry g, FinePos v) => g.Vertex(v.X, v.Y);

    /// <summary>
    /// Forgets every animal (the match ended).
    /// </summary>
    public void Clear()
    {
        animals.Clear();
        active.Clear();
    }
}

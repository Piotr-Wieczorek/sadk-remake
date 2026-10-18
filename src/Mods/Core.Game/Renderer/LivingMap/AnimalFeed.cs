using Godot;
using Core.Game.Rendering.Characters;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.LivingMap;

/// <summary>
/// The animals of a running world on the character layer (sim-boundary.md §5, §6.2; rendering.md §3.12; [known]
/// <c>S2CG::AnimalMgr</c>: <c>CreateAnimal</c> S 0069af90, <c>UpdateLogic</c> S 0069ad10, which ticks every animal's
/// <c>S2CG::Animal::UpdateLogic</c> S 006ce2c0; <c>Animal::ctor</c> S 006ce090): an animal's <see cref="EntityAdded"/> adds a character of the family
/// <see cref="CharacterFamily.Animal"/> whose type is the animal type's <c>gfxName</c> (the element of <c>animals.xml</c>), its
/// <see cref="EntityRemoved"/> takes it away; after each frame's ticks every animal's <see cref="MotionSample"/> that changed
/// becomes a pose sample (the world position between its step's two cells by the step's progress). An animal turns toward
/// the hex direction of a step between two cells (<see cref="CharacterTurn.HexYaw"/>, target wrapped,
/// <c>NormalizeTargetHeading</c> S 006cdee0) by at most <see cref="CharacterTurn.Step"/> per tick
/// (<c>Animal::StepHeading</c> S 006cde40, every tick, standing too), from the yaw 0 of its constructor (S 006ce090).
/// The clip follows the motion (clip table S 008818d0: <c>Stand1</c>, <c>Stand2</c>, <c>Walk</c>, <c>Dying</c>): a new animal
/// stands in <c>Stand1</c> with no draw (the constructor); <c>Walk</c> starts when a step runs (the logic's progress
/// <c>+0x4c</c> is 0 or more, also when the step's two cells are the same: then the target heading stays); on the edge from
/// walking to standing (progress below 0) one of <c>Stand1</c>, <c>Stand2</c> is drawn (<c>NextInRange(0, 1)</c>, index
/// <c>r != 0</c>) from the presentation's idle generator, which, as the original's function static
/// (S 0088decc, made on first use with the seed 0x5432ACE0), lives as long as the process and is shared by every animal;
/// <c>Dying</c> plays once when the logic state becomes 5, 7, 8 or 9 (<see cref="EntityStateChanged"/>).
/// <para>
/// [TODO] S 006ce2c0: once <c>Dying</c> has finished the original sinks the dead animal (<c>+0xd8 −= dt × 0.4</c>, the float
/// at S 007e7820); the character layer has no vertical offset for it yet.
/// </para>
/// </summary>
public sealed class AnimalFeed
{
    sealed class Fed
    {
        public MotionSample Last;
        public bool Walking, Dead;
        // the heading (+0x48 .. +0x54) and the last tick it was stepped in
        public CharacterTurn Turn;
        public int Tick;
    }

    readonly Dictionary<EntityId, Fed> animals = new();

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
                var pose = new CharacterPose(World(geometry, a.FinePos), 0);
                layer.Remove(a.Id.Value);
                if (!layer.Add(a.Id.Value, new CharacterSpec(CharacterFamily.Animal, def.GfxName), tick, pose)) return;
                animals[a.Id] = new Fed
                {
                    Last = new MotionSample(a.Id, a.FinePos, a.FinePos, -1, EntityId.None, 0, MotionFlags.None),
                    Turn = CharacterTurn.At(0f), Tick = tick,
                };
                // Animal::ctor S 006ce090: animIds[0] with no draw
                layer.Play(a.Id.Value, new ClipRequest("Stand1", tick, false));
                break;
            }
            case EntityRemoved r when r.Kind == EntityKind.Animal:
                if (animals.Remove(r.Id)) layer.Remove(r.Id.Value);
                break;
            // S 006ce2c0: the logic state +0x88 is 5, 7, 8 or 9
            case EntityStateChanged s when animals.TryGetValue(s.Entity, out var fed) && s.State is 5 or 7 or 8 or 9 && !fed.Dead:
                fed.Dead = true;
                layer.Play(s.Entity.Value, new ClipRequest("Dying", tick, true));
                break;
        }
    }

    /// <summary>
    /// The motion samples of the world's last tick: every fed animal whose sample changed or that turns gets a pose, and a new
    /// clip when it starts or ends a walk. The heading steps once per tick since the last call; the targets of ticks between
    /// two calls are not seen (only the last tick's sample is read).
    /// </summary>
    public void Sample(IWorldView world, CharacterLayer layer, MapGeometry geometry)
    {
        int tick = world.Tick;
        foreach (var (id, fed) in animals)
        {
            if (!world.TryGet<IMotionView>(id, out var view)) continue;
            var m = view.Motion;
            int steps = Math.Clamp(tick - fed.Tick, 0, MaxSteps);
            if (m == fed.Last && steps == 0) continue;
            fed.Tick = tick;
            var from = World(geometry, m.From);
            var to = World(geometry, m.To);
            // Animal::UpdateLogic S 006ce2c0: standing when the progress is below 0 (or not a number); walking otherwise, also
            // between a cell and itself (direction 8), at cell + (next − cell) × progress, unclamped
            bool walking = m.Progress >= 0;
            var position = walking ? from + (to - from) * m.Progress : from;
            // a step between two cells sets the target (GetHexDirectionTo of the cells, the sample's heading; the yaw table);
            // the heading steps in every tick of a living animal, a dying one keeps it
            if (walking && m.From != m.To)
            {
                fed.Turn.Target = CharacterTurn.HexYaw(m.Heading);
                fed.Turn.Wrap();
            }
            bool turned = false;
            if (!fed.Dead)
                for (int i = 0; i < steps; i++) turned |= fed.Turn.Update();
            if (m == fed.Last && !turned) continue;
            layer.Sample(id.Value, tick, new CharacterPose(position, fed.Turn.Current));
            if (!fed.Dead && walking != fed.Walking)
            {
                if (walking) layer.Play(id.Value, new ClipRequest("Walk", tick, false));
                else Stand(layer, id, tick);
            }
            fed.Walking = walking;
            fed.Last = m;
        }
    }

    // the heading steps one call takes at most: after the wrap a turn is at most π, which 8 steps of 0.43982297 cover, so more
    // steps would change nothing
    const int MaxSteps = 8;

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
    public void Clear() => animals.Clear();
}

using Godot;
using Core.Game.Rendering.Characters;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.LivingMap;

/// <summary>
/// The animals of a running world on the character layer (sim-boundary.md §5, §6.2; rendering.md §3.12, <c>S2CG</c> animal
/// manager S 006ce2c0 [inferred]): an animal's <see cref="EntityAdded"/> adds a character of the family
/// <see cref="CharacterFamily.Animal"/> whose type is the animal type's <c>gfxName</c> (the element of <c>animals.xml</c>), its
/// <see cref="EntityRemoved"/> takes it away; after each frame's ticks every animal's <see cref="MotionSample"/> that changed
/// becomes a pose sample (the world position between its step's two cells by the step's progress). An animal turns toward
/// the hex direction of a step between two cells (<see cref="CharacterTurn.HexYaw"/>, target wrapped,
/// <c>NormalizeTargetHeading</c> S 006cdee0) by at most <see cref="CharacterTurn.Step"/> per tick
/// (<c>Animal::StepHeading</c> S 006cde40, every tick, standing too), from the yaw 0 of its constructor (S 006ce090).
/// The clip follows the motion: <c>Walk</c> while a step runs, a standing animal one of <c>Stand1</c>, <c>Stand2</c> drawn from
/// a presentation stream of its own (the original's animal manager seeds a private generator with 0x5432ACE0), and
/// <c>Dying</c> once when it starts to die (state 5, <see cref="EntityStateChanged"/>). The original then sinks a dead animal
/// at 0.4 units per second; not built yet.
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
    // the presentation's own stream for the idle choice; never the world's generator
    readonly SimRandom idles = new(SimRandom.DefaultSeed);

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
                Stand(layer, a.Id, tick);
                break;
            }
            case EntityRemoved r when r.Kind == EntityKind.Animal:
                if (animals.Remove(r.Id)) layer.Remove(r.Id.Value);
                break;
            case EntityStateChanged s when animals.TryGetValue(s.Entity, out var fed) && s.State == 5 && !fed.Dead:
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
            bool walking = m.Progress >= 0 && m.From != m.To;
            var position = walking ? from.Lerp(to, Math.Clamp(m.Progress, 0f, 1f)) : from;
            // Animal::UpdateLogic S 006ce2c0: a step between two cells sets the target (GetHexDirectionTo of the cells, the
            // sample's heading; the yaw table); the heading steps in every tick of a living animal, a dying one keeps it
            if (walking)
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

    void Stand(CharacterLayer layer, EntityId id, int tick) =>
        layer.Play(id.Value, new ClipRequest(idles.Next(2) == 0 ? "Stand1" : "Stand2", tick, false));

    static Vector3 World(MapGeometry g, FinePos v) => g.Vertex(v.X, v.Y);

    /// <summary>
    /// Forgets every animal (the match ended).
    /// </summary>
    public void Clear() => animals.Clear();
}
